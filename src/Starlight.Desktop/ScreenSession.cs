using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.SignalR.Client;
using SkiaSharp;

namespace Starlight.Desktop;

// Lives only as long as an accepted call. Never write frames to disk.
internal sealed class ScreenSession : IDisposable
{
    private readonly HubConnection hub;
    private readonly string id;
    private readonly byte[] key;
    private readonly IDisposable subscription;
    private CancellationTokenSource? sending;
    private volatile byte[]? latest;
    private long lastFrame;
    private volatile string? failure;
    public bool Sharing => sending != null;
    public byte[]? Latest => Environment.TickCount64 - Volatile.Read(ref lastFrame) < 6000 ? latest : null;
    public string? Failure => failure;
    public ScreenSession(HubConnection hub, string id, string secret)
    {
        this.hub = hub;
        this.id = id;
        key = SHA256.HashData(Encoding.ASCII.GetBytes("Starlight/screen/1/" + secret));
        subscription = hub.On<string,byte[]>("ScreenFrame", (call, packet) => {
            if (call != id || packet == null) return;
            if (packet.Length == 0) { latest = null; return; }
            if (packet.Length is < 29 or > 115000) return;
            var bytes = new byte[packet.Length - 28];
            try
            {
                using var cipher = new AesGcm(key,16);
                cipher.Decrypt(packet.AsSpan(0,12), packet.AsSpan(28), packet.AsSpan(12,16), bytes);
                using var stream = new MemoryStream(bytes);
                using var image = SKCodec.Create(stream);
                if (image is { EncodedFormat: SKEncodedImageFormat.Jpeg } &&
                    image.Info.Width is > 0 and <= 960 && image.Info.Height is > 0 and <= 540)
                {
                    Volatile.Write(ref lastFrame,Environment.TickCount64);
                    latest = bytes;
                }
            }
            catch (Exception e) when (e is CryptographicException or ArgumentException or InvalidOperationException) { }
        });
    }
    public string SourceName { get; private set; } = "";
    private bool disposed;
    public void Start(CaptureSource selected)
    {
        if (disposed || Sharing || !OperatingSystem.IsWindows()) return;
        SourceName=selected.Name;
        failure = null;
        var source = sending = new CancellationTokenSource();
        var ct = source.Token;
        _ = Task.Run(async () => {
            try
            {
                using var cipher = new AesGcm(key,16);
                await selected.RunAsync(async jpeg => {
                    var packet = new byte[28+jpeg.Length];
                    RandomNumberGenerator.Fill(packet.AsSpan(0,12));
                    cipher.Encrypt(packet.AsSpan(0,12), jpeg, packet.AsSpan(28), packet.AsSpan(12,16));
                    ct.ThrowIfCancellationRequested();
                    await hub.InvokeAsync("SendScreen",id,packet,ct);
                },ct);
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (sending==source) Stop(); });
            }
            catch (Exception) when (ct.IsCancellationRequested) { }
            catch (Exception)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => {
                    if (sending != source) return;
                    failure = UiText.Current["ShareFailed"];
                    Stop();
                });
            }
        });
    }
    public void Stop()
    {
        if (sending is not { } source) return;
        sending = null;
        source.Cancel(); source.Dispose();
        _ = ClearAsync();
    }
    private async Task ClearAsync()
    {
        try { await hub.SendAsync("SendScreen",id,Array.Empty<byte>()); }
        catch (Exception) { /* Disconnected calls clear their own view. */ }
    }
    public void Dispose()
    {
        disposed=true;
        Stop();
        subscription.Dispose();
        latest = null;
        CryptographicOperations.ZeroMemory(key);
    }
}

internal static class DisplayCapture
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Header
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, Bits;
        public uint Compression, Bytes, X, Y, Used, Important;
    }
    [DllImport("user32")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32")] private static extern int ReleaseDC(nint hwnd, nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32")] private static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32")] private static extern bool StretchBlt(nint dest, int x,int y,int w,int h,nint src,int sx,int sy,int sw,int sh,uint op);
    [DllImport("gdi32")] private static extern int GetDIBits(nint dc,nint bmp,uint start,uint count,nint bits,ref Header header,uint usage);
    public static byte[] Read()
    {
        int w = GetSystemMetrics(0), h = GetSystemMetrics(1);
        if (w <= 0 || h <= 0) throw new IOException();
        double scale = Math.Min(1, Math.Min(960d/w,540d/h));
        int width = (int)(w*scale), height = (int)(h*scale);
        using var pixels = new SKBitmap(width,height,SKColorType.Bgra8888,SKAlphaType.Opaque);
        var desktop = GetDC(0);
        if (desktop == 0) throw new IOException();
        var dc = CreateCompatibleDC(desktop);
        var bitmap = CreateCompatibleBitmap(desktop,width,height);
        try
        {
            if (dc == 0 || bitmap == 0) throw new IOException();
            var prev = SelectObject(dc,bitmap);
            if (prev == 0) throw new IOException();
            SetStretchBltMode(dc,4);
            var ok = StretchBlt(dc,0,0,width,height,desktop,0,0,w,h,0x00CC0020);
            SelectObject(dc,prev);
            var info = new Header { Size=40, Width=width, Height= -height, Planes=1, Bits=32 };
            if (!ok || GetDIBits(dc,bitmap,0,(uint)height,pixels.GetPixels(),ref info,0) != height)
                throw new IOException();
        }
        finally { DeleteObject(bitmap); DeleteDC(dc); ReleaseDC(0,desktop); }
        return Encode(pixels);
    }
    public static byte[] Encode(SKBitmap pixels)
    {
        foreach (int quality in new[]{64,42,22,10})
        {
            using var jpeg = pixels.Encode(SKEncodedImageFormat.Jpeg,quality);
            if (jpeg is { Size: > 0 and <= 114972 }) return jpeg.ToArray();
        }
        throw new IOException();
    }
}
