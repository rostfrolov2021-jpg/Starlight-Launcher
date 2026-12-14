using Avalonia.Threading;
using ReactiveUI;
using Starlight.Infrastructure;
using Starlight.Domain;
using System.Collections.ObjectModel;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    private readonly SemaphoreSlim friendsGate = new(1);
    private readonly SemaphoreSlim socialActionGate = new(1);
    private readonly DispatcherTimer friendsTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly DispatcherTimer friendSearchTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private readonly SemaphoreSlim friendSearchGate = new(1);
    public ObservableCollection<SocialUser> FriendSearchResults { get; } = [];
    public bool HasFriendSearchResults => FriendSearchResults.Count > 0;
    private SocialUser? selectedSearchUser;
    public SocialUser? SelectedSearchUser { get => selectedSearchUser; set { this.RaiseAndSetIfChanged(ref selectedSearchUser, value); } }
    private string friendSearchStatus = UiText.T("От трёх символов ника или полный ID.");
    public string FriendSearchStatus { get => UiText.T(friendSearchStatus); set => this.RaiseAndSetIfChanged(ref friendSearchStatus, value); }
    private string friendActionStatus = UiText.T("Добавляйте друзей по имени аккаунта Starlight или ID.");
    public string FriendActionStatus { get => UiText.T(friendActionStatus); set => this.RaiseAndSetIfChanged(ref friendActionStatus, value); }
    public string SocialIdentity => social.Session is { } session ? $"{session.Name} · ID {session.Id}" : UiText.T("Войдите в аккаунт Starlight");
    public string SocialScope => (social.BaseUri ?? (Uri.TryCreate(SocialUrl, UriKind.Absolute, out var configured) ? configured : null)) is { } uri ? uri.IsLoopback
        ? UiText.T("Локальный режим: аккаунты доступны только этому компьютеру. Для друзей на разных компьютерах нужен общий сервис друзей.")
        : UiText.T("Сервис друзей: ") + uri.GetLeftPart(UriPartial.Authority) : UiText.T("У вас с другом должен быть один и тот же сервис друзей.");
    public AsyncCommand CopySocialId { get; private set; } = null!;
    public AsyncCommand ConnectOfficialSocial { get; private set; } = null!;
    private void InitializeSocialPanel()
    {
        FriendSearchResults.CollectionChanged += (_, _) => this.RaisePropertyChanged(nameof(HasFriendSearchResults));
        ConnectOfficialSocial = Command("Сервис друзей", Work.Service | Work.Settings, async ct => { await DiscoverOfficialSocialAsync(true, ct); });
        friendSearchTimer.Tick += (_, _) => { friendSearchTimer.Stop(); _ = SearchFriendsSafelyAsync(); };
        CopySocialId = SocialCommand(async _ => { var id = social.Session?.Id ?? throw new InvalidOperationException(UiText.T("Сначала войдите в аккаунт Starlight.")); if (CopyText != null) await CopyText(id); FriendActionStatus = UiText.T("Ваш ID скопирован."); });
        friendsTimer.Tick += (_, _) => { if (!disposed && social.Connected && friendsGate.CurrentCount > 0) _ = RefreshFriendsSafelyAsync(); };
        friendsTimer.Start();
    }
    private async Task DiscoverOfficialSocialAsync(bool requested, CancellationToken ct)
    {
        if (social.Connected) { if (requested) FriendActionStatus = UiText.T("Сначала перезапустите лаунчер, чтобы сменить сервис аккаунта."); return; }
        if (!requested && !SocialDiscovery.IsLocal(SocialUrl)) return;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(5));
            Uri? endpoint;
            try { endpoint = await SocialDiscovery.ResolveAsync(http, timeout.Token); }
            catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or OperationCanceledException)
            {
                endpoint = new Uri("https://starlight-social.onrender.com/");
            }
            if (endpoint == null) { if (requested) FriendActionStatus = UiText.T("Общий сервис ещё не опубликован владельцем. Сейчас доступен локальный режим."); return; }
            // Keep the shared address even when the host is temporarily down; never create a second local account silently.
            SocialUrl = endpoint.AbsoluteUri; linkedService = SocialUrl;
            this.RaisePropertyChanged(nameof(SocialUrl)); this.RaisePropertyChanged(nameof(SocialScope));
            FriendActionStatus = UiText.T("Выбран общий сервис друзей. Войдите или зарегистрируйтесь в нём. Локальные аккаунты остаются на этом ПК.");
            await SaveSettingsAsync(ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            if (requested) FriendActionStatus = UiText.T("Не удалось получить адрес общего сервиса: ") + SocialClient.FriendlyError(e);
        }
    }
    private async Task SearchFriendsSafelyAsync()
    {
        var query = FriendName.Trim();
        try
        {
            await friendSearchGate.WaitAsync(lifetime.Token);
            try
            {
                if (disposed || query != FriendName.Trim()) return;
                if (!social.Connected) { FriendSearchStatus = UiText.T("Войдите в Starlight, чтобы искать друзей."); return; }
                FriendSearchStatus = UiText.T("Поиск…");
                var session = social.Session;
                var found = await social.SearchUsersAsync(query, lifetime.Token);
                if (session != social.Session || query != FriendName.Trim()) return;
                FriendSearchResults.Clear(); foreach (var user in found) FriendSearchResults.Add(user);
                SelectedSearchUser = found.FirstOrDefault(u => u.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
                    (Guid.TryParse(query, out var guid) && guid.ToString("N") == u.Id));
                FriendSearchStatus = SelectedSearchUser != null ? "Найден аккаунт · " + SelectedSearchUser.Name : found.Length > 0 ? UiText.T("Выберите пользователя и отправьте заявку.") : UiText.T("Совпадений нет в этом сервисе друзей.");
            }
            finally { friendSearchGate.Release(); }
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { FriendSearchStatus = SocialClient.FriendlyError(error); }
    }
    private AsyncCommand SocialCommand(Func<CancellationToken, Task> action) => new(async () => {
        if (disposed) return;
        if (!await socialActionGate.WaitAsync(0)) { Status = "Выполняется другое действие с аккаунтом Starlight."; return; }
        try { await action(lifetime.Token); }
        catch (OperationCanceledException) { }
        catch (Exception error) { FriendActionStatus = SocialClient.FriendlyError(error); Status = FriendActionStatus; }
        finally { socialActionGate.Release(); }
    });
    private async Task RefreshFriendsSafelyAsync()
    {
        try { if (!disposed && social.Connected) await LoadFriendsAsync(lifetime.Token); }
        catch (OperationCanceledException) { }
        catch (Exception error) { FriendActionStatus = SocialClient.FriendlyError(error); }
        AccountChanged();
    }
}
