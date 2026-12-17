using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace Starlight.Desktop;
public sealed partial class MainWindow : Window
{
    private readonly MainViewModel model = new();
    private bool closing;
    private async void ShowShopCard(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        if (sender is Button { DataContext: MainViewModel.ShopCard card })
            await new ShopContacts(card).ShowDialog(this);
    }

    public MainWindow()
    {
        AvaloniaXamlLoader.Load(this); DataContext = model;
        CallWindow? popup = null;
        model.CallChanged += () => {
            if (model.HasCall && !closing && popup == null)
            {
                popup = new CallWindow(model);
                popup.Closed += (_,_) => popup = null;
                popup.Show(this);
            }
            else if (!model.HasCall) popup?.Close();
        };
        model.ChooseArtwork = (emoji, selected) => new ArtworkPicker(emoji, selected).ShowDialog<string?>(this);
        model.CopyText = text => Clipboard?.SetTextAsync(text) ?? Task.CompletedTask;
        model.CloseForUpdate = () => Dispatcher.UIThread.Post(Close);
        model.ConfirmMultiplayer = async (title, text) => {
            var dialog = new Window { Title = title, Width = 560, Height = 520, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var cancel = new Button { Content = UiText.T("Отмена") }; var confirm = new Button { Content = UiText.T("Продолжить") };
            cancel.Click += (_, _) => dialog.Close(false); confirm.Click += (_, _) => dialog.Close(true);
            var buttons = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Margin = new Thickness(0,16,0,0), Children = { cancel, confirm } };
            DockPanel.SetDock(buttons, Dock.Bottom);
            dialog.Content = new DockPanel { Margin = new Thickness(24), Children = { buttons, new ScrollViewer { Content = new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap } } } };
            return await dialog.ShowDialog<bool>(this);
        };
        model.ConfirmGrant = async summary => {
            var dialog = new Window { Title = UiText.Current["GrantConfirm"], Width = 460, SizeToContent = SizeToContent.Height,
                CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var cancel = new Button { Content = UiText.T("Отмена") };
            var confirm = new Button { Content = UiText.Current["GrantAction"] };
            cancel.Click += (_, _) => dialog.Close(false);
            confirm.Click += (_, _) => dialog.Close(true);
            dialog.Content = new StackPanel { Margin = new Thickness(22), Spacing = 18, Children = {
                new TextBlock { Text = dialog.Title, FontSize = 20 },
                new ScrollViewer { MaxHeight = 230, Content = new TextBlock { Text = summary, TextWrapping = Avalonia.Media.TextWrapping.Wrap } },
                new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, Children = { cancel, confirm } }
            }};
            return await dialog.ShowDialog<bool>(this);
        };
        model.ConfirmServerDelete = async server => {
            var dialog = new Window { Title = UiText.T("Удалить сервер?"), Width = 460, SizeToContent = SizeToContent.Height, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var cancel = new Button { Content = UiText.T("Отмена") };
            var confirm = new Button { Content = UiText.T("Удалить из списка") };
            cancel.Click += (_, _) => dialog.Close(false); confirm.Click += (_, _) => dialog.Close(true);
            dialog.Content = new StackPanel { Margin = new Thickness(24), Spacing = 16, Children = {
                new TextBlock { Text = UiText.T("Удалить «") + server.Name + "»?", FontSize = 20, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new TextBlock { Text = UiText.T("Мир, плагины и настройки сохранятся в архиве. Удаление можно отменить кнопкой в списке серверов."), TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12, Children = { cancel, confirm } }
            } };
            return await dialog.ShowDialog<bool>(this);
        };
        model.PickPackFile = async () => {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = UiText.T("Импорт сборки"), AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType(UiText.T("Сборки Minecraft")) { Patterns = ["*.mrpack", "*.zip"] }] });
            return files.FirstOrDefault()?.TryGetLocalPath();
        };
        model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Page)) DispatcherTimer.RunOnce(() => this.FindControl<ScrollViewer>("MainScroll")!.Offset = default, TimeSpan.FromMilliseconds(100)); };
        Opened += async (_, _) => {
            if (Environment.GetEnvironmentVariable("STARLIGHT_LANGUAGE_SMOKE_DIR") is { Length: > 0 } localeDirectory)
            {
                Directory.CreateDirectory(localeDirectory);
                model.Page = 5;
                model.Source = "Modrinth"; model.PackLoader = "Forge"; model.PackSort = UiText.T("Новые");
                foreach (var language in new[] { "en", "ru" }) {
                    model.SelectedLanguage = model.LanguageOptions.First(option => option.Code == language);
                    await Task.Delay(300);
                    var expected = language == "en" ? "Settings" : "Настройки";
                    var navLabels = this.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("nav"))
                        .SelectMany(b => b.GetVisualDescendants().OfType<TextBlock>()).Select(b => b.Text).ToList();
                    if (!navLabels.Contains(expected) || !navLabels.Contains(language == "en" ? "Shop" : "Магазин"))
                        throw new InvalidOperationException("Language did not update the live navigation: " + language);
                    if (model.Source != "Modrinth" || model.PackLoader != "Forge" || UiText.Russian(model.PackSort) != "Новые")
                        throw new InvalidOperationException("Language change reset catalog filters");
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
                    bitmap.Render(this); bitmap.Save(Path.Combine(localeDirectory, language + ".png"));
                    model.Page = 9;
                    await Task.Delay(300);
                    var packs = model.RubyPacks.Where(item => !item.Support).ToArray();
                    if (model.Rubies != "0" || model.CanGrant || packs.Length != 11 ||
                        packs.Any(p => int.Parse(p.Detail.Split(' ')[0]) != 10 * int.Parse(p.Price.Split(' ')[0])))
                        throw new InvalidOperationException("Wrong shop balance or price");
                    bitmap.Render(this); bitmap.Save(Path.Combine(localeDirectory, "shop-" + language + ".png"));
                    var products = this.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("product")).ToArray();
                    if (products.Length != 15) throw new InvalidOperationException("Missing shop cards");
                    {
                        var button = products.Single(b => ReferenceEquals(b.DataContext, packs[3]));
                        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        await Task.Delay(320);
                        var popup = OwnedWindows.OfType<ShopContacts>().Single();
                        var labels = popup.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToArray();
                        if (!labels.Contains(UiText.Current["ShopAdmin"]) || !labels.Contains("Discord")
                            || !labels.Contains(UiText.Current["ShopMail"]) || labels.Contains("Telegram"))
                            throw new InvalidOperationException("Unexpected contact methods");
                        var destinations = new List<string>();
                        popup.OpenContact = uri => destinations.Add(uri.OriginalString);
                        foreach (var link in popup.GetVisualDescendants().OfType<Button>().Where(b => b.Content is Grid))
                            link.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        if (!destinations.SequenceEqual(new[] { "https://discord.gg/pPP4Vcbm8X", "mailto:rostfrolov2021@gmail.com" }))
                            throw new InvalidOperationException("Incorrect shop links");
                        using var shot = new RenderTargetBitmap(new PixelSize((int)popup.Bounds.Width, (int)popup.Bounds.Height), new Vector(96,96));
                        shot.Render(popup); shot.Save(Path.Combine(localeDirectory, "contact-" + language + ".png"));
                        popup.Close();
                    }
                    model.Page = 5;
                }
                if(Environment.GetEnvironmentVariable("STARLIGHT_CORE_ICON_SMOKE")=="1")
                {
                    model.Page=2;
                    foreach(var kind in new[]{Starlight.Domain.ServerKind.Youer,Starlight.Domain.ServerKind.Arclight,Starlight.Domain.ServerKind.Nukkit})
                    {
                        var sample=new Starlight.Domain.LocalServer(Guid.NewGuid(),kind.ToString(),
                            kind==Starlight.Domain.ServerKind.Nukkit?"Bedrock":"1.21.1",kind);
                        model.Servers.Add(sample);
                        model.SelectedServer=sample;
                        await Task.Delay(350);
                        var logo=StudioArt.Picture(StudioArt.Loader(kind.ToString()));
                        if(!this.GetVisualDescendants().OfType<Image>().Any(i=>i.IsEffectivelyVisible && i.Width==32 && i.Source==logo))
                            throw new Exception("Missing core logo "+kind);
                    }
                    await Task.Delay(300);
                    using var frame=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96));
                    frame.Render(this);frame.Save(Path.Combine(localeDirectory,"server-icons.png"));
                }
                if(Environment.GetEnvironmentVariable("STARLIGHT_PLUGIN_SMOKE")=="1")
                {
                    Width=1050;
                    var sample=new Starlight.Domain.LocalServer(Guid.NewGuid(),"Test Paper","1.21.4",Starlight.Domain.ServerKind.Paper);
                    var dir=new Starlight.Infrastructure.PathService(Environment.GetEnvironmentVariable("STARLIGHT_HOME"));
                    Directory.CreateDirectory(dir.Server(sample.Id));
                    model.Servers.Add(sample);
                    model.SelectedServer=sample;
                    model.Page=2;
                    model.ServerTab=3;
                    await Task.Delay(250);
                    for(int i=0;i<70 && model.PluginResults.Count==0;i++) await Task.Delay(300);
                    if(model.PluginResults.Count==0) throw new Exception("Empty catalog: "+model.PluginSearchNote);
                    await Task.Delay(750);
                    using var frame=new RenderTargetBitmap(new PixelSize((int)Bounds.Width,(int)Bounds.Height),new Vector(96,96));
                    frame.Render(this);frame.Save(Path.Combine(localeDirectory,"plugins.png"));
                    var testFolder=Path.Combine(dir.Server(sample.Id),"plugins");
                    Directory.CreateDirectory(testFolder);
                    File.WriteAllText(Path.Combine(testFolder,"Example.jar.disabled"),"");
                    model.PluginTab=1;
                    model.InstalledPlugin=model.InstalledPlugins.Single();
                    await Task.Delay(350);
                    if(!this.GetVisualDescendants().OfType<Button>().Any(b=>b.IsEffectivelyVisible && b.Command==model.OpenPluginsFolder))
                        throw new Exception("Plugin controls missing");
                    if(model.PluginToggleText!=UiText.Current["PlEnable"])throw new Exception("Wrong plugin state");
                    frame.Render(this);frame.Save(Path.Combine(localeDirectory,"installed.png"));
                    var modsTab=this.GetVisualDescendants().OfType<TabItem>().Single(t=>t.Name=="ServerModsTab");
                    if(modsTab.IsVisible)throw new Exception("Paper has mods tab");
                    var neo=sample with {Id=Guid.NewGuid(),Kind=Starlight.Domain.ServerKind.NeoForge,Name="Test NeoForge",Version="1.21.1"};
                    Directory.CreateDirectory(dir.Server(neo.Id));
                    model.Servers.Add(neo);
                    model.SelectedServer=neo;
                    model.ServerTab=4;
                    await Task.Delay(300);
                    for(int i=0;i<45 && model.PluginResults.Count==0;i++) await Task.Delay(300);
                    if(!modsTab.IsEffectivelyVisible || !modsTab.IsSelected || model.PluginResults.Count==0 || model.PluginTab!=0)
                        throw new Exception("Missing NeoForge catalog: "+model.PluginSearchNote);
                    await Task.Delay(750);
                    frame.Render(this);frame.Save(Path.Combine(localeDirectory,"mods.png"));
                    model.SelectedServer=sample;
                    await Task.Delay(200);
                    if(model.ServerTab!=0 || modsTab.IsVisible || model.PluginResults.Count!=0)
                        throw new Exception("Stale mod tab on Paper");
                }
                await File.WriteAllTextAsync(Path.Combine(localeDirectory, "result.txt"), "PASS English/Russian navigation, zero balance, packs, prices and contact dialogs");
                Close(); return;
            }
            await model.InitializeAsync();
            if (Environment.GetEnvironmentVariable("STARLIGHT_SMOKE_WORKFLOW") == "1")
            {
                async Task Run(AsyncCommand command) { command.Execute(null); while (!command.CanExecute(null)) await Task.Delay(100); }
                await Run(model.StartLocalService);
                var connected = model.ServiceStatus.StartsWith(UiText.T("Подключено:"), StringComparison.Ordinal);
                model.PackQuery = "Simply Optimized"; await Run(model.FindPacks);
                model.SelectedPack = model.Packs.FirstOrDefault(); await Run(model.LoadPackVersions);
                await File.WriteAllTextAsync(Path.Combine(model.RootPath, "workflow-result.json"), System.Text.Json.JsonSerializer.Serialize(new { connected, packs = model.Packs.Count, versions = model.PackVersions.Count, model.Status }));
            }
            if (Environment.GetEnvironmentVariable("STARLIGHT_SCREENSHOT_DIR") is { Length: > 0 } screenshotDirectory)
            {
                Directory.CreateDirectory(screenshotDirectory);
                for (var page = 0; page < 11; page++)
                {
                    model.Page = page; await Task.Delay(250);
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
                    bitmap.Render(this); bitmap.Save(Path.Combine(screenshotDirectory, $"page-{page}.png"));
                }
                model.Page = 0;
            }
            if (Environment.GetEnvironmentVariable("STARLIGHT_SCREENSHOT") is { Length: > 0 } screenshot)
            {
                DispatcherTimer.RunOnce(() => {
                    using var bitmap = new RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height), new Vector(96, 96));
                    bitmap.Render(this); bitmap.Save(screenshot);
                }, TimeSpan.FromSeconds(1));
            }
            if (Environment.GetEnvironmentVariable("STARLIGHT_SMOKE_EXIT") == "1")
                DispatcherTimer.RunOnce(Close, TimeSpan.FromSeconds(2));
        };
        Closing += async (_, args) => {
            if (closing) return;
            args.Cancel = true; closing = true;
            try { await model.DisposeAsync(); } finally { Close(); }
        };
    }
}
