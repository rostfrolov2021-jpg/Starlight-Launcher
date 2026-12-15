using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Concentus.Enums;
using Concentus.Structs;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR.Client;

namespace Starlight.Infrastructure;

public sealed class VoiceCodec : IDisposable
{
    private readonly OpusEncoder encoder = OpusEncoder.Create(48000, 1, OpusApplication.OPUS_APPLICATION_VOIP);
    private readonly OpusDecoder decoder = OpusDecoder.Create(48000, 1);
    private readonly AesGcm aes;
    private readonly byte direction;
    private ulong outgoing, incoming;
    public VoiceCodec(string secret, bool caller)
    {
        var key = Convert.FromHexString(secret);
        try { aes = new AesGcm(key, 16); }
        finally { CryptographicOperations.ZeroMemory(key); }
        direction = (byte)(caller ? 1 : 2);
        encoder.Bitrate = 24000;
    }
    public byte[] Encode(short[] pcm)
    {
        var compressed = new byte[1275];
        var length = encoder.Encode(pcm, 0, 960, compressed, 0, compressed.Length);
        var packet = new byte[28 + length];
        packet[0] = direction;
        BinaryPrimitives.WriteUInt64LittleEndian(packet.AsSpan(4, 8), ++outgoing);
        aes.Encrypt(packet.AsSpan(0, 12), compressed.AsSpan(0, length), packet.AsSpan(28), packet.AsSpan(12, 16));
        return packet;
    }
    public short[]? Decode(byte[] packet)
    {
        if (packet.Length is < 29 or > 1500 || packet[0] != 3 - direction) return null;
        var sequence = BinaryPrimitives.ReadUInt64LittleEndian(packet.AsSpan(4, 8));
        if (sequence <= incoming) return null;
        var plain = new byte[packet.Length - 28];
        try { aes.Decrypt(packet.AsSpan(0, 12), packet.AsSpan(28), packet.AsSpan(12, 16), plain); }
        catch (CryptographicException) { return null; }
        incoming = sequence;
        var pcm = new short[960];
        return decoder.Decode(plain, 0, plain.Length, pcm, 0, pcm.Length, false) == pcm.Length ? pcm : null;
    }
    public void Dispose() => aes.Dispose();
}

public sealed class VoiceService : IAsyncDisposable
{
    private CancellationTokenSource? stop;
    private Task? worker;
    private long localAt = -1000, remoteAt = -1000;
    public bool LocalSpeaking => !Muted && Environment.TickCount64 - Volatile.Read(ref localAt) < 330;
    public bool RemoteSpeaking => !Deafened && Environment.TickCount64 - Volatile.Read(ref remoteAt) < 330;
    public bool Muted { get; set; }
    public bool Deafened { get; set; }
    public double Volume { get; set; } = 0.8;
    public event Action<string,string>? Failed;
    public static string NewSecret() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    public void Start(HubConnection hub, string id, string secret, bool caller)
    {
        if (worker != null) throw new InvalidOperationException("Вызов уже активен.");
        stop = new CancellationTokenSource();
        var token = stop.Token;
        worker = Task.Run(() => RunAsync(hub, id, secret, caller, token));
    }
    private async Task RunAsync(HubConnection hub, string id, string secret, bool caller, CancellationToken ct)
    {
        uint capture = 0, playback = 0;
        try
        {
            using var codec = new VoiceCodec(secret, caller);
            var frames = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(8) { FullMode = BoundedChannelFullMode.DropOldest });
            using var subscription = hub.On<string, byte[]>("VoiceFrame", (call, frame) => {
                if (id == call) frames.Writer.TryWrite(frame);
            });
            if (Sdl.Init(0x10) != 0) throw new IOException("Не удалось инициализировать аудио SDL.");
            var spec = new Sdl.AudioSpec { Frequency = 48000, Format = 0x8010, Channels = 1, Samples = 960 };
            ct.ThrowIfCancellationRequested();
            capture = Sdl.Open(null, 1, ref spec, out _, 0);
            playback = Sdl.Open(null, 0, ref spec, out _, 0);
            if (capture == 0 || playback == 0) throw new IOException("Микрофон или устройство воспроизведения недоступны.");
            Sdl.Pause(capture, 0); Sdl.Pause(playback, 0);
            var raw = new byte[1920]; var pcmInput = new short[960];
            while (!ct.IsCancellationRequested)
            {
                while (frames.Reader.TryRead(out var packet))
                {
                    if (Deafened) { Sdl.Clear(playback); continue; }
                    if (codec.Decode(packet) is not { } pcm) continue;
                    if (pcm.Any(v => Math.Abs((int)v) > 600)) Volatile.Write(ref remoteAt, Environment.TickCount64);
                    for (var i = 0; i < pcm.Length; i++) pcm[i] = (short)(pcm[i] * Math.Clamp(Volume, 0, 1));
                    if (Sdl.Queued(playback) > 9600) Sdl.Clear(playback);
                    Buffer.BlockCopy(pcm, 0, raw, 0, raw.Length);
                    Sdl.Queue(playback, raw, (uint)raw.Length);
                }
                if (Sdl.Queued(capture) > 19200) Sdl.Clear(capture);
                if (Sdl.Queued(capture) >= raw.Length && Sdl.Dequeue(capture, raw, (uint)raw.Length) == raw.Length && !Muted)
                {
                    Buffer.BlockCopy(raw, 0, pcmInput, 0, raw.Length);
                    if (pcmInput.Any(v => Math.Abs((int)v) > 600)) Volatile.Write(ref localAt, Environment.TickCount64);
                    await hub.SendAsync("SendVoice", id, codec.Encode(pcmInput), ct);
                }
                await Task.Delay(5, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e) { Failed?.Invoke(id, "Голос: " + e.Message); }
        finally { if (capture != 0) Sdl.Close(capture); if (playback != 0) Sdl.Close(playback); }
    }
    public async ValueTask DisposeAsync()
    {
        var source = stop; var task = worker;
        stop = null; worker = null;
        if (source == null) return;
        source.Cancel();
        if (task != null) await task;
        source.Dispose();
    }
}

internal static class Sdl
{
    static Sdl()
    {
        NativeLibrary.SetDllImportResolver(typeof(Sdl).Assembly, (name, assembly, path) => {
            if (name != "starlight_sdl") return IntPtr.Zero;
            foreach (var candidate in new[] { "SDL2", "SDL2.dll", "libSDL2-2.0.so.0", "libSDL2.dylib" })
                if (NativeLibrary.TryLoad(candidate, assembly, path, out var library)) return library;
            return IntPtr.Zero;
        });
    }
    [StructLayout(LayoutKind.Sequential)] internal struct AudioSpec { public int Frequency; public ushort Format; public byte Channels; public byte Silence; public ushort Samples; public ushort Padding; public uint Size; public IntPtr Callback; public IntPtr Userdata; }
    [DllImport("starlight_sdl", EntryPoint = "SDL_InitSubSystem", CallingConvention = CallingConvention.Cdecl)] internal static extern int Init(uint flags);
    [DllImport("starlight_sdl", EntryPoint = "SDL_OpenAudioDevice", CallingConvention = CallingConvention.Cdecl)] internal static extern uint Open([MarshalAs(UnmanagedType.LPUTF8Str)] string? device, int capture, ref AudioSpec desired, out AudioSpec obtained, int changes);
    [DllImport("starlight_sdl", EntryPoint = "SDL_PauseAudioDevice", CallingConvention = CallingConvention.Cdecl)] internal static extern void Pause(uint device, int pause);
    [DllImport("starlight_sdl", EntryPoint = "SDL_CloseAudioDevice", CallingConvention = CallingConvention.Cdecl)] internal static extern void Close(uint device);
    [DllImport("starlight_sdl", EntryPoint = "SDL_GetQueuedAudioSize", CallingConvention = CallingConvention.Cdecl)] internal static extern uint Queued(uint device);
    [DllImport("starlight_sdl", EntryPoint = "SDL_ClearQueuedAudio", CallingConvention = CallingConvention.Cdecl)] internal static extern void Clear(uint device);
    [DllImport("starlight_sdl", EntryPoint = "SDL_QueueAudio", CallingConvention = CallingConvention.Cdecl)] internal static extern int Queue(uint device, byte[] data, uint length);
    [DllImport("starlight_sdl", EntryPoint = "SDL_DequeueAudio", CallingConvention = CallingConvention.Cdecl)] internal static extern uint Dequeue(uint device, byte[] data, uint length);
}
