using System.IO.Compression;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Layout;
using SkiaSharp;
using Starlight.Domain;

namespace Starlight.Desktop;

public sealed class CatalogCard : Grid
{
    private static readonly HttpClient Images = new(new HttpClientHandler { AllowAutoRedirect=false, UseCookies=false })
        { Timeout=TimeSpan.FromSeconds(10), MaxResponseContentBufferSize=2*1024*1024 };
    private static readonly SemaphoreSlim Pool=new(5);
    private static readonly Dictionary<string,Bitmap> Cache=[];
    private readonly Image art=new() {Width=55,Height=55};
    private readonly TextBlock title=new() {FontWeight=FontWeight.SemiBold, TextTrimming=TextTrimming.CharacterEllipsis};
    private readonly TextBlock subtitle=new() {FontSize=11,Foreground=Brush.Parse("#C4A7E8"),TextTrimming=TextTrimming.CharacterEllipsis};
    private readonly TextBlock details=new() {TextWrapping=TextWrapping.Wrap,MaxLines=2,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=12,Foreground=Brush.Parse("#D1CADD")};
    private int revision;
    public CatalogCard()
    {
        Margin=new Thickness(0,7);
        ColumnDefinitions=new ColumnDefinitions("66,*");
        var stack=new StackPanel {Spacing=3, Children={title,subtitle,details}};
        SetColumn(stack,1);
        Children.Add(art); Children.Add(stack);
        DataContextChanged+=(_,_)=>UpdateCard();
    }
    private async void UpdateCard()
    {
        var version=++revision;
        string? url, description;
        LocalMod? local=null;
        string key;
        switch (DataContext)
        {
            case ModProject m: (title.Text,subtitle.Text,description,url,key)=(m.Name,m.Source,m.Description,m.IconUrl,"cogwheel"); break;
            case PackProject p: (title.Text,subtitle.Text,description,url,key)=(p.Name,p.Subtitle,p.Description,p.IconUrl,"backpack"); break;
            case LocalMod l: local=l; (title.Text,subtitle.Text,description,url,key)=(l.FileName,l.Label,l.Description,l.IconUrl,"crafting-table"); break;
            default: return;
        }
        art.Source=StudioArt.Icon(key);
        details.Text=string.IsNullOrWhiteSpace(description) ? UiText.Current[local==null ? "NoDescription":"LocalDetails"] : description.Trim();
        ToolTip.SetTip(title,title.Text);
        ToolTip.SetTip(details,details.Text);
        if (url!=null && Cache.TryGetValue(url,out var cached)) {art.Source=cached;return;}
        await Pool.WaitAsync();
        try
        {
            if (version!=revision) return;
            byte[]? bytes=null;
            if (local!=null && (url==null || string.IsNullOrWhiteSpace(description)))
            {
                var info=await Task.Run(()=>ReadJar(local.FullPath));
                if (version!=revision) return;
                if (!string.IsNullOrWhiteSpace(info.Description)) {details.Text=info.Description; ToolTip.SetTip(details,details.Text);}
                bytes=info.Icon;
            }
            if (bytes==null && Uri.TryCreate(url,UriKind.Absolute,out var uri) && uri.Scheme=="https" && uri.IsDefaultPort &&
                (uri.Host is "cdn.modrinth.com" or "cdn-raw.modrinth.com" || uri.Host.EndsWith(".forgecdn.net",StringComparison.Ordinal)))
            {
                if(Cache.TryGetValue(url!, out cached)){art.Source=cached;return;}
                bytes=await Images.GetByteArrayAsync(uri);
            }
            if (bytes==null || version!=revision) return;
            var icon=await Task.Run(()=>Decode(bytes));
            if (icon==null) return;
            if (version!=revision) { icon.Dispose(); return; }
            if (url!=null) { if(Cache.Count>=160) Cache.Remove(Cache.Keys.First()); Cache[url]=icon; }
            art.Source=icon;
        }
        catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException or InvalidDataException or ArgumentException or InvalidOperationException or JsonException or UnauthorizedAccessException or NotSupportedException or KeyNotFoundException) { }
        finally { Pool.Release(); }
    }
    private static Bitmap? Decode(byte[] bytes)
    {
        using var stream=new MemoryStream(bytes);
        using var codec=SKCodec.Create(stream);
        if (codec==null || codec.Info.Width is <1 or >2048 || codec.Info.Height is <1 or >2048) return null;
        using var input=new MemoryStream(bytes);
        return Bitmap.DecodeToWidth(input,Math.Min(112, Math.Max(1, 160 * codec.Info.Width / codec.Info.Height)));
    }
    private static (string? Description,byte[]? Icon) ReadJar(string file)
    {
        using var archive=ZipFile.OpenRead(file);
        byte[]? Get(string name,int max)
        {
            if (archive.GetEntry(name) is not { } entry || entry.Length<=0 || entry.Length>max) return null;
            using var stream=entry.Open();
            var result=new byte[entry.Length]; stream.ReadExactly(result); return result;
        }
        if (Get("fabric.mod.json",131072) is { } fabric)
        {
            using var doc=JsonDocument.Parse(fabric);
            var root=doc.RootElement;
            string? path=null;
            if (root.TryGetProperty("icon",out var icon))
            {
                if (icon.ValueKind==JsonValueKind.String) path=icon.GetString();
                if (icon.ValueKind==JsonValueKind.Object) path=icon.EnumerateObject().LastOrDefault().Value.GetString();
            }
            return (root.TryGetProperty("description",out var d) ? d.GetString() : null, path==null ? null : Get(path,2097152));
        }
        var toml=Get("META-INF/mods.toml",131072) ?? Get("META-INF/neoforge.mods.toml",131072);
        if (toml==null) return default;
        var text=System.Text.Encoding.UTF8.GetString(toml);
        string? Value(string field)
        {
            var row=text.Split('\n').Select(x=>x.Trim()).FirstOrDefault(x=>x.StartsWith(field,StringComparison.Ordinal) && x.Contains('='));
            if(row==null) return null;
            var value=row[(row.IndexOf('=')+1)..].Trim().Trim('"','\'');
            return value.Length==0 ? null : value;
        }
        return (Value("description"),Value("logoFile") is {} logo ? Get(logo,2097152) : null);
    }
}
