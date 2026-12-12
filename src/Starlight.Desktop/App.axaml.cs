using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Starlight.Desktop;
public sealed partial class App : Application
{
    public override void Initialize()
    {
        UiText.Current.Load(new Starlight.Infrastructure.PathService(Environment.GetEnvironmentVariable("STARLIGHT_HOME")).Config);
        AvaloniaXamlLoader.Load(this);
    }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }
}
