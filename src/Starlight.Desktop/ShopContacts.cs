using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using System.Diagnostics;

namespace Starlight.Desktop;

public sealed class ShopContacts : Window
{
    // Only public project contacts belong here. No account or order details are sent.
    private static readonly Uri Discord = new("https://discord.gg/pPP4Vcbm8X");
    private static readonly Uri Email = new("mailto:rostfrolov2021@gmail.com");
    internal Action<Uri> OpenContact { get; set; } = uri =>
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });

    private const string DiscordLogo = "M 4,5 L 9,3 L 10,5 Q 12,4.5 14,5 L 15,3 L 20,5 Q 23,10 23,17 L 18,20 L 16,17 Q 12,19 8,17 L 6,20 L 1,17 Q 1,10 4,5 Z M 10,12 A 1.8,2.1 0 1 1 6.4,12 A 1.8,2.1 0 1 1 10,12 Z M 17.6,12 A 1.8,2.1 0 1 1 14,12 A 1.8,2.1 0 1 1 17.6,12 Z";
    private const string Envelope = "M 1,4 L 23,4 L 12,12 Z M 1,6 L 12,14 L 23,6 L 23,20 L 1,20 Z";

    public ShopContacts(MainViewModel.ShopCard card)
    {
        var text = UiText.Current;
        Title = text["ShopAdmin"];
        Width = 492;
        CanResize = false;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var body = new StackPanel { Margin = new Thickness(24), Spacing = 10 };
        body.Children.Add(new TextBlock { Text = Title, FontSize = 23, FontWeight = FontWeight.Bold });
        if (!card.Support)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 15 };
            row.Children.Add(new Image { Source = card.Art, Width = 74, Height = 74 });
            row.Children.Add(new StackPanel {
                VerticalAlignment = VerticalAlignment.Center, Spacing = 4,
                Children = {
                    new TextBlock { Text = card.Name, FontSize = 17, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = card.Detail + "   ·   " + card.Price, Foreground = Brush.Parse("#FFB5C8") }
                }
            });
            body.Children.Add(new Border { Child = row, Background = Brush.Parse("#30243A"),
                Padding = new Thickness(13, 3), CornerRadius = new CornerRadius(12), Margin = new Thickness(0,6) });
        }
        var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,2,0,6),
            Foreground = Brush.Parse("#C8BFD9"), Text = text["ShopPrompt"] };
        body.Children.Add(hint);
        void Channel(string label, string icon, string color, Uri uri)
        {
            var logo = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(10),
                Background = Brush.Parse(color), Child = new PathIcon { Data = Geometry.Parse(icon), Foreground = Brushes.White, Width = 21, Height = 21 } };
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            var address = uri.Scheme == "mailto" ? uri.OriginalString[7..] : uri.Host + uri.AbsolutePath;
            var name = new StackPanel { Margin = new Thickness(12,0), Spacing = 2, VerticalAlignment = VerticalAlignment.Center,
                Children = {
                    new TextBlock { Text = label, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = address, Foreground = Brush.Parse("#D0C4E1"), FontSize = 12 }
                } };
            var arrow = new TextBlock { Text = "↗", FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(name,1); Grid.SetColumn(arrow,2);
            line.Children.Add(logo); line.Children.Add(name); line.Children.Add(arrow);
            var button = new Button { Content = line, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch };
            button.Click += (_,_) => {
                try { OpenContact(uri); }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or NotSupportedException)
                { hint.Text = text["ShopLinkError"]; }
            };
            var copy = new Button { Content = new PathIcon { Data = Geometry.Parse("M 7,2 H 21 V 16 H 18 V 4 H 7 Z M 3,7 H 16 V 22 H 3 Z M 5,9 V 20 H 14 V 9 Z"), Width = 17, Height = 17 },
                VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(6,0,0,0) };
            ToolTip.SetTip(copy, text["ShopCopy"]);
            Avalonia.Automation.AutomationProperties.SetName(copy, text["ShopCopy"] + " · " + label);
            copy.Click += async (_,_) => {
                try
                {
                    if (Clipboard == null) { hint.Text = text["ShopCopyError"]; return; }
                    await Clipboard.SetTextAsync(uri.Scheme == "mailto" ? address : uri.AbsoluteUri);
                    hint.Text = text["ShopCopied"];
                }
                catch (Exception) { hint.Text = text["ShopCopyError"]; }
            };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            Grid.SetColumn(copy, 1);
            row.Children.Add(button); row.Children.Add(copy);
            body.Children.Add(row);
        }
        Channel("Discord", DiscordLogo, "#5865F2", Discord);
        Channel(text["ShopMail"], Envelope, "#9557B9", Email);
        var close = new Button { Content = text["ShopBack"], Margin = new Thickness(0,8,0,0),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        close.Click += (_,_) => Close();
        body.Children.Add(close);
        KeyDown += (_,e) => { if (e.Key == Key.Escape) Close(); };
        Content = body;
    }
}
