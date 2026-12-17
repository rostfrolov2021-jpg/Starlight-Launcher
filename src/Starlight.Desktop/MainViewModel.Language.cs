using ReactiveUI;
namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    public sealed class LanguageOption(string code, string nativeLabel) : ReactiveObject
    {
        public string Code => code;
        public string Label => code == "system" ? UiText.Current["SystemLanguage"] : nativeLabel;
        public void Refresh() => this.RaisePropertyChanged(nameof(Label));
    }
    public LanguageOption[] LanguageOptions { get; } = [new("system", ""), new("ru", "Русский"), new("en", "English")];
    private bool changingLanguage;
    public LanguageOption SelectedLanguage {
        get => LanguageOptions.First(option => option.Code == UiText.Current.Choice);
        set {
            if (changingLanguage || value == null || value.Code == UiText.Current.Choice) return;
            try { changingLanguage = true; UiText.Current.SetLanguage(value.Code); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Status = error.Message; this.RaisePropertyChanged(); }
            finally { changingLanguage = false; }
        }
    }
    private void OnUiLanguageChanged(object? sender, EventArgs e)
    {
        // List values stay in the service's original vocabulary; only their display text changes.
        this.RaisePropertyChanged(nameof(Sources));
        this.RaisePropertyChanged(nameof(PackLoaders));
        this.RaisePropertyChanged(nameof(PackSorts));
        this.RaisePropertyChanged(nameof(Source));
        this.RaisePropertyChanged(nameof(PackLoader));
        this.RaisePropertyChanged(nameof(PackSort));
        foreach (var option in LanguageOptions) option.Refresh();
        this.RaisePropertyChanged(nameof(SelectedLanguage));
        RefreshStudio();
        this.RaisePropertyChanged(nameof(LimitText)); this.RaisePropertyChanged(nameof(ChatTitle));
        // Refresh computed labels without replacing profiles, conversations or game logs.
        NotifyAddonLabels();
        foreach (var name in new[] { nameof(InstanceInfo), nameof(CoreHint), nameof(PluginTarget), nameof(PluginToggleText), nameof(ServerAddresses), nameof(SocialIdentity), nameof(SocialScope),
            nameof(Status), nameof(SocialStatus), nameof(VoiceStatus), nameof(PackSummary), nameof(ServiceStatus), nameof(UpdateStatus),
            nameof(LoginHint), nameof(FriendSearchStatus), nameof(FriendActionStatus), nameof(ServerState), nameof(ServerOptionsStatus) })
            this.RaisePropertyChanged(name);
    }
}
