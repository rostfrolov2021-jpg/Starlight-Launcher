using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reactive;
using Avalonia.Threading;
using Microsoft.AspNetCore.SignalR.Client;
using ReactiveUI;
using Serilog;
using Starlight.Domain;
using Starlight.Infrastructure;

namespace Starlight.Desktop;

public sealed partial class MainViewModel : ReactiveObject, IAsyncDisposable
{
    private readonly PathService paths = new(Environment.GetEnvironmentVariable("STARLIGHT_HOME"));
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(15) };
    private readonly InstanceService instances;
    private readonly GameService game;
    private readonly ServerService servers;
    private readonly ModService mods;
    private readonly Authentication auth;
    private readonly AccountVault vault;
    private readonly SocialClient social;
    private readonly VoiceService voice = new();
    private readonly IModProvider[] providers;
    private readonly CancellationTokenSource lifetime = new();

    private FileSystemWatcher? watcher;
    private readonly DispatcherTimer modDebounce = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private Process? gameProcess, serverProcess;
    private LocalServer? runningServer;
    private bool settingsLoaded;
    private bool disposed;
    private LauncherSettings settings = new();
    private bool vaultUnlocked;

    private readonly Queue<string> logLines = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> pendingLogs = new();
    private readonly DispatcherTimer logTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    public string RootPath => paths.Root;
    public ObservableCollection<Instance> Instances { get; } = [];
    public ObservableCollection<Account> Accounts { get; } = [];
    public ObservableCollection<string> Versions { get; } = [];
    public ObservableCollection<LocalMod> Mods { get; } = [];
    public ObservableCollection<ModProject> SearchResults { get; } = [];
    public ObservableCollection<LocalServer> Servers { get; } = [];
    public ObservableCollection<Friend> Friends { get; } = [];
    public ModLoader[] Loaders { get; } = Enum.GetValues<ModLoader>();
    public ServerKind[] ServerKinds { get; } = Enum.GetValues<ServerKind>();
    public string[] Sources => [UiText.T("Все"), "Modrinth", "CurseForge"];
    private int page;
    public int Page { get => page; set { this.RaiseAndSetIfChanged(ref page, value); this.RaisePropertyChanged(nameof(IsLibrary)); this.RaisePropertyChanged(nameof(IsMods)); this.RaisePropertyChanged(nameof(IsResources)); if (IsResources) RefreshResources(); this.RaisePropertyChanged(nameof(IsServers)); RefreshPlugins(); this.RaisePropertyChanged(nameof(IsSocial)); this.RaisePropertyChanged(nameof(IsAccounts)); this.RaisePropertyChanged(nameof(IsSettings)); this.RaisePropertyChanged(nameof(IsLogs)); this.RaisePropertyChanged(nameof(IsCatalog)); this.RaisePropertyChanged(nameof(IsUpdates)); this.RaisePropertyChanged(nameof(IsShop)); if (IsShop) _ = RefreshWalletAsync(); } }
    public bool IsLibrary => Page == 0; public bool IsMods => Page == 1; public bool IsServers => Page == 2; public bool IsSocial => Page == 3; public bool IsAccounts => Page == 4; public bool IsSettings => Page == 5; public bool IsLogs => Page == 6;
    private string status = UiText.T("Добро пожаловать в Starlight");
    public string Status { get => UiText.T(status); set => this.RaiseAndSetIfChanged(ref status, value); }
    private bool busy;
    public bool Busy { get => busy; set => this.RaiseAndSetIfChanged(ref busy, value); }
    private double progress;
    public double Progress { get => progress; set => this.RaiseAndSetIfChanged(ref progress, value); }
    private string logs = UiText.T("Здесь появятся сообщения Minecraft и локального сервера.");
    public string Logs { get => logs; set => this.RaiseAndSetIfChanged(ref logs, value); }
    private Instance? selectedInstance;
    public Instance? SelectedInstance { get => selectedInstance; set { if (selectedInstance?.Id != value?.Id) { SearchResults.Clear(); SelectedResult = null; ResourceResults.Clear(); SelectedResource=null; } this.RaiseAndSetIfChanged(ref selectedInstance, value); this.RaisePropertyChanged(nameof(HasSelectedInstance)); this.RaisePropertyChanged(nameof(InstanceInfo)); WatchMods(); RefreshResources(); } }
    public string InstanceInfo => SelectedInstance is { } i ? UiText.F($"Minecraft {i.MinecraftVersion}  /  {i.Loader}  /  {i.MemoryMb} МБ") : UiText.T("Создайте первую сборку и отправляйтесь в свой мир");
    private Account? selectedAccount;
    public Account? SelectedAccount { get => selectedAccount; set => this.RaiseAndSetIfChanged(ref selectedAccount, value); }
    private LocalMod? selectedMod;
    public LocalMod? SelectedMod { get => selectedMod; set => this.RaiseAndSetIfChanged(ref selectedMod, value); }
    private ModProject? selectedResult;
    public ModProject? SelectedResult { get => selectedResult; set => this.RaiseAndSetIfChanged(ref selectedResult, value); }
    private LocalServer? selectedServer;
    public LocalServer? SelectedServer { get => selectedServer; set { this.RaiseAndSetIfChanged(ref selectedServer, value); this.RaisePropertyChanged(nameof(HasSelectedServer)); this.RaisePropertyChanged(nameof(InviteHint)); ReadServerPanel(); RefreshPlugins(); } }
    private Friend? selectedFriend;
    public Friend? SelectedFriend { get => selectedFriend; set { this.RaiseAndSetIfChanged(ref selectedFriend, value); ShowConversation(); } }
    private string chat = UiText.T("Сообщения видны только участникам беседы и не сохраняются сервером.");
    public string Chat { get => chat; set => this.RaiseAndSetIfChanged(ref chat, value); }
    private string socialStatus = UiText.T("Не подключено");
    public string SocialStatus { get => UiText.T(socialStatus); set => this.RaiseAndSetIfChanged(ref socialStatus, value); }
    private string voiceStatus = UiText.T("Голосовой вызов не активен");
    public string VoiceStatus { get => UiText.T(voiceStatus); set => this.RaiseAndSetIfChanged(ref voiceStatus, value); }
    public bool Muted { get => voice.Muted; set { voice.Muted = value; this.RaisePropertyChanged(); } }
    public bool Deafened { get => voice.Deafened; set { voice.Deafened = value; this.RaisePropertyChanged(); } }
    public double Volume { get => voice.Volume; set { voice.Volume = value; this.RaisePropertyChanged(); } }
    public string NewName { get; set; } = UiText.T("Мой новый мир");
    public string? NewVersion { get; set; }
    public ModLoader NewLoader { get; set; }
    private string newIcon = "grass-block";
    public string NewIcon { get => newIcon; set => this.RaiseAndSetIfChanged(ref newIcon,value); }
    public string LoaderVersion { get; set; } = "";
    public decimal NewMemory { get; set; } = 4096;
    public string Nickname { get; set; } = "Player";
    public string VaultPassword { get; set; } = "";
    public string SearchQuery { get; set; } = "";
    private string source = "Все";
    public string Source { get => UiText.T(source); set { if (!changingLanguage && !string.IsNullOrEmpty(value)) source = UiText.Russian(value); } }
    public string ServerName { get; set; } = UiText.T("Мой сервер");
    private ServerKind newServerKind; public ServerKind NewServerKind { get => newServerKind; set { this.RaiseAndSetIfChanged(ref newServerKind, value); ServerPort = value == ServerKind.Nukkit ? 19132 : 25565; this.RaisePropertyChanged(nameof(ServerPort)); this.RaisePropertyChanged(nameof(CoreHint)); this.RaisePropertyChanged(nameof(CreateInviteHint)); this.RaisePropertyChanged(nameof(InviteHint)); } }
    public decimal ServerPort { get; set; } = 25565;
    public bool AcceptedEula { get; set; }
    public string MicrosoftClientId { get; set; } = "";
    public string CurseForgeKey { get; set; } = "";
    public string SocialUrl { get; set; } = "http://localhost:5088";
    public string Contact { get; set; } = "";
    public string SocialName { get; set; } = "";
    public string SocialPassword { get; set; } = "";
    private string friendName = "";
    public string FriendName { get => friendName; set { this.RaiseAndSetIfChanged(ref friendName, value ?? ""); friendSearchTimer.Stop(); FriendSearchResults.Clear(); SelectedSearchUser = null; if (friendName.Trim().Length >= 3) friendSearchTimer.Start(); else FriendSearchStatus = UiText.T("От трёх символов ника или полный ID."); } }
    private string messageText = "";
    public string MessageText { get => messageText; set => this.RaiseAndSetIfChanged(ref messageText,value ?? ""); }
    public decimal NatPort { get; set; } = 5089;
    public AsyncCommand CreateInstance { get; }
    public AsyncCommand Launch { get; }
    public AsyncCommand AddOffline { get; }
    public AsyncCommand MicrosoftLogin { get; }
    public AsyncCommand UnlockVault { get; }
    public AsyncCommand SaveAccounts { get; }
    public AsyncCommand SearchMods { get; }
    public AsyncCommand InstallMod { get; }
    public AsyncCommand ToggleMod { get; }
    public AsyncCommand DeleteMod { get; }
    public AsyncCommand OpenMods { get; }
    public AsyncCommand CreateServer { get; }
    public AsyncCommand StartServer { get; }
    public AsyncCommand StopServer { get; }
    public AsyncCommand ShareServer { get; }
    public AsyncCommand SaveSettings { get; }
    public AsyncCommand ConnectSocial { get; }
    public AsyncCommand RegisterSocial { get; }
    public AsyncCommand AddFriend { get; }
    public AsyncCommand AcceptFriend { get; }
    public AsyncCommand RemoveFriend { get; }
    public AsyncCommand RefreshFriends { get; }
    public AsyncCommand SendMessage { get; }
    public AsyncCommand CreateGroup { get; }
    public AsyncCommand JoinFriend { get; }
    public AsyncCommand CallFriend { get; }
    public AsyncCommand AcceptCall { get; }
    public AsyncCommand EndCall { get; }
    public AsyncCommand OpenData { get; }
    public AsyncCommand RefreshVersions { get; }
    public ReactiveCommand<Unit, Unit> Cancel { get; }
    public ReactiveCommand<string, Unit> Navigate { get; }
    public MainViewModel()
    {
        UiText.Current.LanguageChanged += OnUiLanguageChanged;
        http.DefaultRequestHeaders.UserAgent.ParseAdd("StarlightLauncher/1.6.4 (+https://github.com/rostfrolov2021-jpg/Starlight-Launcher)");
        var downloads = new Downloads(http); InitializeResources(downloads); InitializePlugins(downloads); instances = new(paths); var java = new JavaService(paths, downloads);
        game = new(paths, downloads, java, instances); servers = new(paths, downloads, game, java); mods = new(paths, downloads);
        auth = new(http); vault = new(paths); social = new(AccountHttp);
        InitializeDistribution(downloads); InitializeServerPanel(); InitializeSocialPanel();
        providers = [new ModrinthProvider(downloads), new CurseForgeProvider(http, () => CurseForgeKey, () => linkedService)];
        Navigate = ReactiveCommand.Create<string>(value => Page = int.Parse(value));
        Cancel = ReactiveCommand.Create(() => SelectedJob?.Source.Cancel());
        CreateInstance = Command("Создание сборки", Work.None, async ct => { var item = await instances.CreateAsync(NewName, NewVersion ?? "", NewLoader, (int)NewMemory, NewIcon, ct, LoaderVersion); Instances.Add(item); SelectedInstance = item; });
        Launch = Command("Запуск игры", Work.Game | Work.Runtime | Work.Accounts, ct => LaunchAsync(ct));
        AddOffline = Command("Добавление профиля", Work.Accounts, async ct => { var account = Authentication.Offline(Nickname.Trim()); AddAccount(account); await SaveSettingsAsync(ct); });
        MicrosoftLogin = Command("Вход Microsoft", Work.Accounts, LoginMicrosoftAsync);
        UnlockVault = Command("Открытие хранилища", Work.Accounts, async ct => { var accounts = await Task.Run(() => vault.ReadAsync(VaultPassword, ct), ct); foreach (var a in accounts) AddAccount(a); vaultUnlocked = true; });
        SaveAccounts = Command("Сохранение профилей", Work.Accounts, async ct => {
            if (!vaultUnlocked && File.Exists(Path.Combine(paths.Config, "accounts.enc"))) throw new InvalidOperationException(UiText.T("Сначала разблокируйте существующее хранилище."));
            await Task.Run(() => vault.SaveAsync(Accounts, VaultPassword, ct), ct); vaultUnlocked = true;
        });
        RefreshVersions = Command("Версии игры", Work.Versions, LoadVersionsAsync);
        SearchMods = Command("Поиск модов", Work.Mods, SearchAsync);
        InstallMod = Command("Установка мода", Work.Game, async ct => { EnsureGameStopped(); var result = SelectedResult ?? throw new InvalidOperationException(UiText.T("Выберите мод.")); await mods.InstallAsync(providers.First(p => p.Name == result.Source), result, RequireInstance(), Report(), ct); RefreshMods(); });
        ToggleMod = Command("Настройка мода", Work.Game, _ => { EnsureGameStopped(); ModService.Toggle(SelectedMod ?? throw new InvalidOperationException(UiText.T("Выберите мод."))); RefreshMods(); return Task.CompletedTask; });
        DeleteMod = Command("Удаление мода", Work.Game, _ => { EnsureGameStopped(); ModService.Delete(SelectedMod ?? throw new InvalidOperationException(UiText.T("Выберите мод.")), paths.Cache); RefreshMods(); return Task.CompletedTask; });
        OpenMods = Command("Открытие", Work.None, _ => { Shell.Open(paths.Mods(RequireInstance().Id)); return Task.CompletedTask; });
        CreateServer = Command("Создание сервера", Work.Server | Work.Runtime, async ct => { var s = await servers.CreateAsync(ServerName, NewVersion ?? "", NewServerKind, AcceptedEula, (int)ServerPort, Report(), ct, NewServerIcon); Servers.Add(s); SelectedServer = s; });
        StartServer = Command("Запуск сервера", Work.Server | Work.Runtime, StartManagedServerAsync);
        StopServer = Command("Остановка сервера", Work.Server | Work.Sharing, async ct => { await StopSharingAsync(ct); if (serverProcess is { HasExited: false }) await ServerService.StopAsync(serverProcess, ct); });
        ShareServer = Command("Приглашение", Work.Server | Work.Sharing | Work.Game, ShareServerAsync); StopSharing = Command("Закрытие приглашения", Work.Sharing, StopSharingAsync);
        SaveSettings = Command("Сохранение настроек", Work.Settings, SaveSettingsAsync);
        RequestMail = SocialCommand(ct => MailStepAsync(false,ct));
        VerifyMail = SocialCommand(ct => MailStepAsync(true,ct));
        ConnectSocial = SocialCommand(ct => ConnectAsync(false, ct)); RegisterSocial = SocialCommand(ct => ConnectAsync(true, ct));
        AddFriend = SocialCommand(async ct => { await social.RequestFriendAsync(SelectedSearchUser?.Id ?? FriendName, ct); FriendName = ""; await LoadFriendsAsync(ct); FriendActionStatus = UiText.T("Заявка отправлена. Друг увидит её после входа в этот же сервис."); });
        AcceptFriend = SocialCommand(async ct => { var friend = RequireFriend(); if (!friend.Pending) throw new InvalidOperationException(UiText.T("Выберите входящую заявку.")); await social.RequireHub().InvokeAsync("AcceptFriend", friend.Id, ct); await LoadFriendsAsync(ct); FriendActionStatus = UiText.T("Друг добавлен. Теперь можно общаться."); });
        RemoveFriend = SocialCommand(async ct => { await social.RequireHub().InvokeAsync("RemoveFriend", RequireFriend().Id, ct); await LoadFriendsAsync(ct); FriendActionStatus = UiText.T("Друг или заявка удалены."); });
        RefreshFriends = new(RefreshFriendsSafelyAsync);
        SendMessage = SocialCommand(async ct => { var friend = SendToGroup ? null : RequireFriend(); if (friend is { Pending: true } or { Outgoing: true }) throw new InvalidOperationException(UiText.T("Сначала примите заявку в друзья.")); var target = SendToGroup ? SelectedGroup?.Id ?? throw new InvalidOperationException(UiText.T("Выберите группу.")) : friend!.Id; var sent = MessageText; await social.RequireHub().InvokeAsync("SendMessage", target, sent, ct); if (Conversation == target && MessageText == sent) MessageText = ""; else if (drafts.GetValueOrDefault(target)==sent) drafts.Remove(target); if (ViewingOlder && Conversation==target) await LoadPageAsync(0); this.RaisePropertyChanged(nameof(MessageText)); });
        CreateGroup = SocialCommand(CreateSpaceAsync);
        JoinFriend = Command("Подключение к другу", Work.Game | Work.Runtime | Work.Accounts | Work.Sharing, JoinFriendAsync);
        InitializeStudio();
        InitializeConversations();
        CallFriend = SocialCommand(StartCallAsync);
        AcceptCall = SocialCommand(async ct => {
            if (Incoming) await social.RequireHub().InvokeAsync("AnswerCall", call!.Id, ct);
        });
        EndCall = new(() => FinishCallAsync("Вызов завершён", true));
        OpenData = Command("Открытие", Work.None, _ => { Shell.Open(paths.Root); return Task.CompletedTask; });
        social.FriendsChanged += () => Dispatcher.UIThread.Post(() => { _ = RefreshFriendsSafelyAsync(); });
        social.GroupCreated += roomId => Dispatcher.UIThread.Post(() => { if (!disposed) _ = LoadSpacesAsync(); });
        social.Notice += text => Dispatcher.UIThread.Post(() => SocialStatus = text);
        modDebounce.Tick += (_, _) => { modDebounce.Stop(); try { RefreshMods(); } catch (IOException e) { AppendLog(e.Message); } };
        logTimer.Tick += (_, _) => { var any = false; while (pendingLogs.TryDequeue(out var line)) { any = true; logLines.Enqueue(line); if (logLines.Count > 500) logLines.Dequeue(); } if (any) Logs = string.Join(Environment.NewLine, logLines); };
        logTimer.Start();
    }
    public async Task InitializeAsync() => await RunAsync(async ct => {
        settings = await JsonStore.ReadAsync<LauncherSettings>(Path.Combine(paths.Config, "settings.json"), ct) ?? new();
        settingsLoaded = true;
        MicrosoftClientId = settings.MicrosoftClientId; CurseForgeKey = settings.CurseForgeApiKey; SocialUrl = settings.SocialUrl; Contact = settings.Contact;
        NatPort = settings.NatPort is >= 1024 and <= 65535 ? settings.NatPort : 5089; ApplyUserAgent();
        foreach (var property in new[] { nameof(MicrosoftClientId), nameof(CurseForgeKey), nameof(SocialUrl), nameof(Contact), nameof(NatPort) }) this.RaisePropertyChanged(property);
        foreach (var i in await instances.ListAsync(ct)) Instances.Add(i);
        SelectedInstance = Instances.FirstOrDefault(i => i.Id == settings.SelectedInstance) ?? Instances.FirstOrDefault();
        foreach (var server in await servers.ListAsync(ct)) Servers.Add(server); SelectedServer = Servers.FirstOrDefault();
        var offline = await JsonStore.ReadAsync<List<Account>>(Path.Combine(paths.Config, "offline.json"), ct) ?? [];
        foreach (var a in offline.Where(a => !a.IsMicrosoft)) AddAccount(a);
        SelectedAccount = Accounts.FirstOrDefault(a => a.Uuid == settings.SelectedAccount) ?? Accounts.FirstOrDefault();
        await Task.WhenAll(LoadDistributionAsync(ct), LoadVersionsAsync(ct));
    }, "Загрузка лаунчера", Work.Versions | Work.Service | Work.Updates | Work.Settings);
    private async Task LoadVersionsAsync(CancellationToken ct)
    {
        var list = await game.VersionsAsync(ct); Versions.Clear(); foreach (var v in list.Where(v => v.Type == "release")) Versions.Add(v.Id);
        NewVersion ??= Versions.FirstOrDefault(); this.RaisePropertyChanged(nameof(NewVersion));
    }
    private async Task LaunchAsync(CancellationToken ct, int? port = null)
    {
        EnsureGameStopped(); var launchInstance = RequireInstance(); var account = SelectedAccount ?? throw new InvalidOperationException(UiText.T("Добавьте и выберите аккаунт."));
        account = await auth.RefreshAsync(account, MicrosoftClientId, ct); AddAccount(account);
        if (account.IsMicrosoft && vaultUnlocked) await vault.SaveAsync(Accounts, VaultPassword, ct);
        gameProcess?.Dispose(); gameProcess = await game.LaunchAsync(launchInstance, account, Report(), AppendLog, ct, port);
        gameProcess.Exited += (_, _) => Dispatcher.UIThread.Post(() => {
            if (social.Connected) Command("Статус игры", Work.None, async token => { await social.SetGameActivityAsync(false, token); await social.CloseGuestConnectionAsync(); }).Execute(null);
        });
        if (social.Connected) await social.SetGameActivityAsync(true, ct);
    }
    private void AddAccount(Account account) { var existing = Accounts.FirstOrDefault(a => a.Uuid == account.Uuid); if (existing != null) Accounts.Remove(existing); Accounts.Add(account); SelectedAccount = account; }
    private Instance RequireInstance() => SelectedInstance ?? throw new InvalidOperationException(UiText.T("Выберите сборку."));
    private Friend RequireFriend() => SelectedFriend ?? throw new InvalidOperationException(UiText.T("Выберите друга."));
    private void EnsureGameStopped() { if (gameProcess is { HasExited: false }) throw new InvalidOperationException(UiText.T("Сначала закройте запущенный Minecraft.")); }
    private void WatchMods()
    {
        watcher?.Dispose(); watcher = null; Mods.Clear(); if (SelectedInstance == null) return;
        var directory = paths.Mods(SelectedInstance.Id); Directory.CreateDirectory(directory);
        watcher = new FileSystemWatcher(directory) { NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite };
        FileSystemEventHandler change = (_, _) => Dispatcher.UIThread.Post(() => { modDebounce.Stop(); modDebounce.Start(); });
        watcher.Changed += change; watcher.Created += change; watcher.Deleted += change; watcher.Renamed += (_, _) => change(null!, null!);
        watcher.EnableRaisingEvents = true; RefreshMods();
    }
    private void RefreshMods() { if (SelectedInstance == null) return; Mods.Clear(); foreach (var mod in ModService.Scan(paths.Mods(SelectedInstance.Id))) Mods.Add(mod); }
    private async Task SearchAsync(CancellationToken ct)
    {
        var searched = RequireInstance(); var query = SearchQuery; var source = Source;
        SearchResults.Clear(); var errors = new List<string>();
        foreach (var provider in providers.Where(p => source == UiText.T("Все") || source == p.Name))
        {
            if (provider.Name == "CurseForge" && string.IsNullOrWhiteSpace(CurseForgeKey) && linkedService == null && Source == UiText.T("Все")) continue;
            try
            {
                var results = await provider.SearchAsync(query,searched,ct);
                if (SelectedInstance?.Id != searched.Id || SearchQuery != query || Source != source) { SearchResults.Clear(); return; }
                foreach (var result in results) SearchResults.Add(result);
            }
            catch (HttpRequestException e) { errors.Add(provider.Name + ": " + e.Message); }
        }
        if (errors.Count > 0) throw new InvalidOperationException(string.Join("; ", errors));
    }
    private readonly SemaphoreSlim settingsWriter = new(1);
    private async Task SaveSettingsAsync(CancellationToken ct)
    {
        await settingsWriter.WaitAsync(ct);
        try { await WriteSettingsAsync(ct); }
        finally { settingsWriter.Release(); }
    }
    private async Task WriteSettingsAsync(CancellationToken ct)
    {
        settings = new(MicrosoftClientId.Trim(), CurseForgeKey.Trim(), SocialUrl.Trim(), (int)NewMemory, Contact.Trim(), SelectedInstance?.Id, SelectedAccount?.Uuid, (int)NatPort, UpdateFeedUrl.Trim(), CheckUpdatesOnStartup, linkedService != null);
        await JsonStore.WriteAsync(Path.Combine(paths.Config, "settings.json"), settings, ct);
        await JsonStore.WriteAsync(Path.Combine(paths.Config, "offline.json"), Accounts.Where(a => !a.IsMicrosoft).ToList(), ct);
        ApplyUserAgent();
    }
    private void ApplyUserAgent()
    {
        http.DefaultRequestHeaders.UserAgent.Clear(); http.DefaultRequestHeaders.UserAgent.ParseAdd("StarlightLauncher/1.6.4 (+https://github.com/rostfrolov2021-jpg/Starlight-Launcher)");
        if (Uri.TryCreate(Contact, UriKind.Absolute, out var uri) && uri.Scheme == "https") http.DefaultRequestHeaders.UserAgent.ParseAdd("(" + uri.AbsoluteUri + ")");
    }
    private async Task ConnectAsync(bool register, CancellationToken ct)
    {
        if (social.Connected) return;
        await writingCalls;
        ClearConversations();
        SocialStatus = register ? UiText.T("Создаю аккаунт Starlight…") : UiText.T("Подключаю аккаунт Starlight…");
        try { await EnsureSocialServiceAsync(ct); social.NatPort = (int)NatPort; await social.ConnectAsync(SocialUrl, SocialName, SocialPassword, register, ct);
            await FinishSignInAsync(ct); }
        catch (Exception e) { SocialStatus = e is OperationCanceledException ? UiText.T("Подключение отменено") : e.Message; throw; }
    }
    private async Task FinishSignInAsync(CancellationToken ct)
    {
            SocialName=social.Session!.Name;
            this.RaisePropertyChanged(nameof(SocialName));
            SocialStatus = $"Вход выполнен · {social.Session!.Name}";
            SocialPassword = ""; this.RaisePropertyChanged(nameof(SocialPassword));
            AccountChanged(); LoadCalls();
            try { await SaveDeviceAsync(ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { SocialStatus = "Вход выполнен, но его не удалось сохранить на этом компьютере."; }
            await LoadFriendsAsync(ct);
    }
    private async Task LoadFriendsAsync(CancellationToken ct)
    {
        await friendsGate.WaitAsync(ct);
        try
        {
            var session = social.Session; var list = await social.FriendsAsync(ct); if (session != social.Session) return; var selected = SelectedFriend?.Id;
            var oldRequests = Friends.Where(f => f.Pending).Select(f => f.Id).ToHashSet();
            changingFriends = true;
            Friends.Clear(); foreach (var f in list.OrderByDescending(f => f.Pending).ThenBy(f => f.Outgoing).ThenBy(f => f.Name)) Friends.Add(f);
            SelectedFriend = Friends.FirstOrDefault(f => f.Id == selected) ?? Friends.FirstOrDefault(f => !f.Pending && !f.Outgoing); this.RaisePropertyChanged(nameof(SelectedFriend));
            changingFriends=false; this.RaisePropertyChanged(nameof(ChatFriends)); ShowConversation();
            if (list.Any(f => f.Pending && !oldRequests.Contains(f.Id))) FriendActionStatus = UiText.T("Есть новая заявка в друзья. Выберите её и нажмите «Принять».");
            this.RaisePropertyChanged(nameof(SocialIdentity)); this.RaisePropertyChanged(nameof(SocialScope));
        }
        finally { changingFriends=false; friendsGate.Release(); }
    }
    private void AppendLog(string line) { if (pendingLogs.Count < 2000) pendingLogs.Enqueue(line); Log.Information("{GameOutput}", line); }
    public async ValueTask DisposeAsync()
    {
        UiText.Current.LanguageChanged -= OnUiLanguageChanged;
        disposed = true;
        await lifetime.CancelAsync(); modDebounce.Stop(); logTimer.Stop(); friendsTimer.Stop(); friendSearchTimer.Stop(); watcher?.Dispose();
        await Task.WhenAll(Jobs.Select(job => job.Done.Task).ToArray());
        await socialActionGate.WaitAsync(); await friendsGate.WaitAsync(); await friendSearchGate.WaitAsync();
        if (call != null) await FinishCallAsync("Вызов завершён",false);
        await writingCalls; await voice.DisposeAsync(); await social.DisposeAsync();
        if (publishedPack != null) await publishedPack.DisposeAsync();
        if (serviceProcess is { HasExited: false }) { serviceProcess.Kill(true); await serviceProcess.WaitForExitAsync(); } serviceProcess?.Dispose();
        if (serverProcess is { HasExited: false }) { using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60)); try { await ServerService.StopAsync(serverProcess, timeout.Token); } catch (Exception e) { Log.Warning("Server shutdown: {Type}", e.GetType().Name); } }
        await consoleGate.WaitAsync(); consoleGate.Release(); if (settingsLoaded) await SaveSettingsAsync(CancellationToken.None); serverProcess?.Dispose(); gameProcess?.Dispose(); http.Dispose(); lifetime.Dispose();
    }
}
