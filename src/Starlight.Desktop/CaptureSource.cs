using System.Runtime.InteropServices;
using SkiaSharp;
#if WINDOWS
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
#endif

namespace Starlight.Desktop;

// The OS picker is the only source of a window handle. Never substitute desktop pixels.
internal sealed class CaptureSource
{
    public string Name { get; }
    private CaptureSource(string name) => Name = name;
    public static CaptureSource Monitor() => new(UiText.Current["PrimaryMonitor"]);
#if WINDOWS
    private readonly GraphicsCaptureItem? item;
    internal CaptureSource(GraphicsCaptureItem target) : this(target.DisplayName) => item=target;
    public static async Task<CaptureSource?> PickAsync(nint owner)
    {
        if (!GraphicsCaptureSession.IsSupported()) throw new PlatformNotSupportedException();
        var picker = new GraphicsCapturePicker();
        WinRT.Interop.InitializeWithWindow.Initialize(picker,owner);
        var selected = await picker.PickSingleItemAsync();
        return selected == null ? null : new CaptureSource(selected);
    }
    [DllImport("d3d11.dll",ExactSpelling=true)]
    private static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags,
        nint levels, uint count, uint version, out nint device, out int feature, nint context);
    [DllImport("d3d11.dll",ExactSpelling=true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
    private static IDirect3DDevice CreateDevice()
    {
        nint device=0, dxgi=0, projected=0;
        try
        {
            if (D3D11CreateDevice(0,1,0,32,0,0,7,out device,out _,0)<0)
                Marshal.ThrowExceptionForHR(D3D11CreateDevice(0,5,0,32,0,0,7,out device,out _,0));
            var iid=new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(device,ref iid,out dxgi));
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi,out projected));
            return WinRT.MarshalInterface<IDirect3DDevice>.FromAbi(projected);
        }
        finally
        {
            if(projected!=0) Marshal.Release(projected);
            if(dxgi!=0) Marshal.Release(dxgi);
            if(device!=0) Marshal.Release(device);
        }
    }
    private static void CheckSize(Windows.Graphics.SizeInt32 size)
    {
        if(size.Width<=0 || size.Height<=0 || (long)size.Width*size.Height>33554432)
            throw new IOException();
    }
    private static async Task<byte[]> EncodeAsync(Direct3D11CaptureFrame frame)
    {
        using var image=await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface,BitmapAlphaMode.Ignore);
        int w=image.PixelWidth,h=image.PixelHeight;
        var buffer=new byte[checked(w*h*4)];
        image.CopyToBuffer(buffer.AsBuffer());
        var ratio=Math.Min(1,Math.Min(960d/w,540d/h));
        var pinned=GCHandle.Alloc(buffer,GCHandleType.Pinned);
        try
        {
            using var original=new SKBitmap();
            if(!original.InstallPixels(new SKImageInfo(w,h,SKColorType.Bgra8888,SKAlphaType.Opaque),pinned.AddrOfPinnedObject(),w*4))
                throw new IOException();
            using var scaled=original.Resize(original.Info.WithSize(Math.Max(1,(int)(ratio*w)),Math.Max(1,(int)(ratio*h))),SKFilterQuality.Low);
            return DisplayCapture.Encode(scaled ?? throw new IOException());
        }
        finally { pinned.Free(); }
    }
    private async Task CaptureAsync(GraphicsCaptureItem target,Func<byte[],Task> send,CancellationToken ct)
    {
        var size=target.Size;
        CheckSize(size);
        using var device=CreateDevice();
        const DirectXPixelFormat format=DirectXPixelFormat.B8G8R8A8UIntNormalized;
        using var pool=Direct3D11CaptureFramePool.CreateFreeThreaded(device,format,2,size);
        using var capture=pool.CreateCaptureSession(target);
        int closed=0;
        void Closed(GraphicsCaptureItem sender,object args)=>Interlocked.Exchange(ref closed,1);
        target.Closed+=Closed;
        try
        {
            capture.StartCapture();
            var last=Environment.TickCount64;
            byte[]? previous=null;
            while (!ct.IsCancellationRequested && Volatile.Read(ref closed)==0)
            {
                if (previous==null && Environment.TickCount64-last>12000) throw new IOException();
                byte[]? jpeg=null;
                var resize=false;
                using (var frame=pool.TryGetNextFrame())
                {
                    if(frame!=null)
                    {
                        var current=frame.ContentSize;
                        CheckSize(current);
                        if(current.Width!=size.Width || current.Height!=size.Height)
                        {
                            size=current;
                            resize=true;
                        }
                        else jpeg=await EncodeAsync(frame);
                    }
                }
                if(resize)
                {
                    previous=null; last=Environment.TickCount64;
                    pool.Recreate(device,format,2,size);
                }
                // Windows may not emit frames for a still window. Keep the viewer alive.
                if(jpeg!=null) previous=jpeg;
                else if(Environment.TickCount64-last>=2000) jpeg=previous;
                if(jpeg!=null && Volatile.Read(ref closed)==0)
                {
                    ct.ThrowIfCancellationRequested();
                    await send(jpeg);
                    last=Environment.TickCount64;
                }
                await Task.Delay(jpeg==null ? 60 : 300,ct);
            }
        }
        finally { target.Closed-=Closed; }
    }
#else
    public static Task<CaptureSource?> PickAsync(nint owner) => throw new PlatformNotSupportedException();
#endif
    public async Task RunAsync(Func<byte[],Task> send,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
#if WINDOWS
        if(item!=null) { await CaptureAsync(item,send,ct); return; }
#endif
        while(!ct.IsCancellationRequested)
        {
            await send(DisplayCapture.Read());
            await Task.Delay(300,ct);
        }
    }
}
