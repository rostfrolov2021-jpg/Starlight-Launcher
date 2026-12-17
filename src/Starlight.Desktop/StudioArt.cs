using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Starlight.Desktop;

public static class StudioArt
{
    public const string Root = "avares://Starlight/Assets/Studio/";
    private static readonly Dictionary<string,IImage> Cache = [];
    public static readonly string[] Icons = AssetLoader.GetAssets(new Uri(Root + "build-icons/"),null)
        .Where(x => x.AbsolutePath.EndsWith(".png",StringComparison.OrdinalIgnoreCase))
        .Select(x => Path.GetFileNameWithoutExtension(x.AbsolutePath)).Order().ToArray();
    public static IImage Picture(string path)
    {
        if (Cache.TryGetValue(path,out var image)) return image;
        using var stream = AssetLoader.Open(new Uri(Root+path));
        if (path == "loaders/forge.svg")
        {
            var geometry = XDocument.Load(stream).Descendants().Single(x => x.Name.LocalName=="path").Attribute("d")!.Value;
            image = new DrawingImage { Drawing = new GeometryDrawing { Brush=Brushes.AntiqueWhite, Geometry=Geometry.Parse(geometry) } };
        }
        else
        {
            var bitmap = new Bitmap(stream);
            image = path switch {
                "hat.webp" => new Sprite(bitmap, new Rect(286,190,202,136)),
                "chests/common.png" or "chests/legend.png" => new Sprite(bitmap,new Rect(44,30,166,222)),
                "chests/epic.png" => new Sprite(bitmap,new Rect(44,30,166,222)),
                _ => bitmap
            };
        }
        return Cache[path] = image;
    }
    private sealed class Sprite(IImage sheet,Rect region) : IImage
    {
        public Size Size => region.Size;
        public void Draw(DrawingContext context, Rect sourceRect, Rect destRect)
            => context.DrawImage(sheet,sourceRect.Translate(region.Position - new Point()),destRect);
    }
    public static IImage Icon(string? key) => Picture("build-icons/" + (Icons.Contains(key) ? key : "grass-block") + ".png");
    public static string Loader(string? kind) => kind switch
    {
        "Forge" => "loaders/forge.svg", "NeoForge" => "loaders/neoforge.png",
        "Youer" => "loaders/youer.png", "Arclight" => "loaders/arclight.jpg",
        "Fabric" => "loaders/fabric.png", "Paper" => "build-icons/bookshelf.png",
        "Spigot" => "build-icons/cogwheel.png", "Nukkit" => "loaders/nukkit.png",
        _ => "loaders/vanilla.png"
    };
}

public sealed class ArtConverter : IValueConverter
{
    public static readonly ArtConverter Instance = new();
    public object Convert(object? value, Type type, object? parameter, CultureInfo culture) =>
        parameter?.ToString() == "loader" ? StudioArt.Picture(StudioArt.Loader(value?.ToString())) : StudioArt.Icon(value?.ToString());
    public object ConvertBack(object? value, Type type, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class ArtworkPicker : Window
{
    public ArtworkPicker(bool emoji, string? selected)
    {
        Title = emoji ? UiText.T("Эмодзи") : UiText.T("Выберите иконку");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 590; Height = 540; MinWidth = 380; MinHeight = 360;
        var tiles = new WrapPanel();
        var heading = new TextBlock {Text=Title, FontWeight=FontWeight.Bold,FontSize=23,Margin=new Thickness(6,0,0,18)};
        var cancel = new Button {Content=UiText.T("Отмена"), HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,14,0,0)};
        cancel.Click += (_,_)=>Close(null);
        var main = new DockPanel { Margin = new Thickness(21) };
        DockPanel.SetDock(heading,Dock.Top); DockPanel.SetDock(cancel,Dock.Bottom);
        main.Children.Add(heading); main.Children.Add(cancel);
        main.Children.Add(new ScrollViewer { Content=tiles, HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        var keys = emoji ? Enumerable.Range(1,55).Select(n=>n.ToString("00",CultureInfo.InvariantCulture)) : StudioArt.Icons.AsEnumerable();
        foreach (var key in keys)
        {
            var tile = new Button {
                Content=new Image {Source=emoji ? StudioArt.Picture($"emoji/{key}.webp") : StudioArt.Icon(key),Width=51,Height=51},
                Margin=new Thickness(4), Padding=new Thickness(6), Width=66,Height=66,
                HorizontalContentAlignment=HorizontalAlignment.Center, CornerRadius=new CornerRadius(10),
                Background=Brush.Parse(key==selected ? "#704683" : "#2A243B"),
                BorderThickness=new Thickness(1), BorderBrush=Brush.Parse(key==selected ? "#F3C780" : "#413752") };
            ToolTip.SetTip(tile,emoji ? "Eltaller · "+key : key.Replace('-',' '));
            tile.Click += (_,_)=>Close(key); tiles.Children.Add(tile);
        }
        KeyDown += (_,e)=> { if (e.Key==Avalonia.Input.Key.Escape) Close(null); };
        Content=main;
    }
}

public sealed class IllustratedChat : ScrollViewer
{
    public static readonly StyledProperty<string> TranscriptProperty = AvaloniaProperty.Register<IllustratedChat,string>(nameof(Transcript),"");
    public string Transcript { get=>GetValue(TranscriptProperty); set=>SetValue(TranscriptProperty,value); }
    private readonly SelectableTextBlock body = new() { TextWrapping=TextWrapping.Wrap, LineHeight=25, Padding=new Thickness(12,8) };
    private static readonly Regex EmojiPattern = new(@":eltaller(0[1-9]|[1-4][0-9]|5[0-5]):", RegexOptions.CultureInvariant);
    public IllustratedChat()
    {
        Content=body; HorizontalScrollBarVisibility=Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property!=TranscriptProperty) return;
        var text = Transcript ?? "";
        var inlines = body.Inlines!;
        inlines.Clear();
        var start=0; var count=0;
        foreach (Match match in EmojiPattern.Matches(text))
        {
            if (++count>250) break;
            if (match.Index>start) inlines.Add(new Run(text[start..match.Index]));
            inlines.Add(new InlineUIContainer(new Image {Source=StudioArt.Picture("emoji/"+match.Groups[1].Value+".webp"),Width=32,Height=32,Margin=new Thickness(2)}));
            start=match.Index+match.Length;
        }
        if (start<text.Length) inlines.Add(new Run(text[start..]));
        Dispatcher.UIThread.Post(ScrollToEnd, DispatcherPriority.Background);
    }
}
