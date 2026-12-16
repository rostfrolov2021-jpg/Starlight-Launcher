using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Avalonia.Threading;
using ReactiveUI;
using Starlight.Domain;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    private static string OwnerFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Starlight", "Private", "admin.credential.xml");
    public bool HasOwnerLogin => OperatingSystem.IsWindows() && File.Exists(OwnerFile);
    public AsyncCommand OwnerLogin { get; private set; } = null!;
    public AsyncCommand GrantRubies { get; private set; } = null!;
    public Func<string, Task<bool>>? ConfirmGrant { get; set; }
    private static readonly HttpClient AccountHttp = new(new HttpClientHandler { AllowAutoRedirect = false });
    private SocialSession? walletSession;
    private int walletRequest;
    private string rubies = "0", player = "", amount = "", grantStatus = "";
    private bool canGrant;
    private RubyGrant? pendingGrant;
    public bool CanGrant { get => canGrant; private set => this.RaiseAndSetIfChanged(ref canGrant, value); }
    public string Rubies { get => rubies; private set => this.RaiseAndSetIfChanged(ref rubies, value); }
    public string Player { get => player; set => this.RaiseAndSetIfChanged(ref player, value); }
    public string GrantAmount { get => amount; set => this.RaiseAndSetIfChanged(ref amount, value); }
    public string GrantStatus { get => grantStatus; private set => this.RaiseAndSetIfChanged(ref grantStatus, value); }
    private void InitializeWallet()
    {
        ApplyPromo = new(ApplyPromoAsync);
        OpenPanel = new(ShowPanelAsync);
        GrantRubies = new AsyncCommand(GrantAsync);
        OwnerLogin = SocialCommand(OwnerLoginAsync);
        social.WalletChanged += () => Dispatcher.UIThread.Post(() => { if (!disposed) _ = RefreshWalletAsync(); });
    }

    private async Task OwnerLoginAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows() || !HasOwnerLogin || SignedIn) return;
        const string official = "https://starlight-social.onrender.com/";
        SocialStatus = UiText.Current["AdminConnecting"];
        try
        {
            await writingCalls;
            if (SignedIn) return;
            ClearConversations();
            var password = XDocument.Load(OwnerFile).Descendants()
                .Single(x => x.Name.LocalName == "SS" && (string?)x.Attribute("N") == "Password");
            var bytes = ProtectedData.Unprotect(Convert.FromHexString(password.Value), null, DataProtectionScope.CurrentUser);
            try { await social.ConnectAsync(official, "admin", Encoding.Unicode.GetString(bytes), false, ct); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
            SocialName = "admin";
            SocialPassword = "";
            this.RaisePropertyChanged(nameof(SocialName));
            this.RaisePropertyChanged(nameof(SocialPassword));
            SocialStatus = UiText.Current["AdminSignedIn"];
            AccountChanged(); LoadCalls();
            await LoadFriendsAsync(ct);
        }
        catch (Exception) { SocialStatus = UiText.Current["AdminLoginFailed"]; }
    }

    private async Task<T> WalletRequestAsync<T>(SocialSession session, string path, object? grant = null)
    {
        if (!SignedIn || social.Session != session || social.BaseUri == null) throw new InvalidOperationException();
        using var message = new HttpRequestMessage(grant == null ? HttpMethod.Get : HttpMethod.Post, new Uri(social.BaseUri, path));
        message.Headers.Authorization = new("Bearer", session.Token);
        if (grant != null) message.Content = JsonContent.Create(grant);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var response = await AccountHttp.SendAsync(message, timeout.Token);
        return await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<T>(timeout.Token) ?? throw new InvalidDataException();
    }

    private async Task RefreshWalletAsync()
    {
        var current = SignedIn ? social.Session : null;
        var request = ++walletRequest;
        if (walletSession != current)
        {
            walletSession = current;
            CanGrant = false;
            Rubies = "0";
            PromoText=PromoResult=PairingCode="";
            UpdateBenefits(null);
            Player = GrantAmount = GrantStatus = "";
            pendingGrant = null;
        }
        if (current == null || disposed) return;
        try
        {
            var state = await WalletRequestAsync<WalletState>(current, "wallet");
            if (request != walletRequest || current != social.Session || !SignedIn) return;
            Rubies = state.Balance;
            CanGrant = state.CanGrant;
            UpdateBenefits(state.Benefits);
        }
        catch (Exception)
        {
            if (request != walletRequest) return;
            CanGrant = false;
            Rubies = "—";
        }
    }

    private async Task GrantAsync()
    {
        if (!CanGrant || !SignedIn || social.Session is not { } session || ConfirmGrant == null) return;
        var query = Player.Trim();
        var value = GrantAmount.Trim().TrimStart('0');
        if (query.Length is < 3 or > 36 || value.Length == 0 || !value.All(char.IsAsciiDigit))
        {
            GrantStatus = UiText.Current["GrantInvalid"];
            return;
        }
        try
        {
            GrantStatus = UiText.Current["GrantLookup"];
            var recipient = await WalletRequestAsync<SocialUser>(session, "wallet/player?query=" + Uri.EscapeDataString(query));
            if (session != social.Session || !CanGrant) return;
            GrantStatus = "";
            if (!await ConfirmGrant($"{recipient.Name}\nID  {recipient.Id}\n\n{UiText.Current["GrantQuantity"]}  {value}")) return;
            if (session != social.Session || !CanGrant || !SignedIn) return;
            if (pendingGrant?.Recipient != recipient.Id || pendingGrant.Amount != value)
                pendingGrant = new(Guid.NewGuid(), recipient.Id, value);
            GrantStatus = UiText.Current["GrantSending"];
            var result = await WalletRequestAsync<RubyReceipt>(session, "wallet/grant", pendingGrant);
            if (session != social.Session) return;
            pendingGrant = null;
            GrantStatus = $"{result.Name}   +{value}   ·   {UiText.Current["RubyBalance"]}   {result.Balance}";
            if (GrantAmount.Trim().TrimStart('0') == value) GrantAmount = "";
            if (recipient.Id == session.Id) await RefreshWalletAsync();
        }
        catch (Exception e)
        {
            if (session == social.Session)
                GrantStatus = UiText.Current[e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound }
                    ? "GrantMissing" : "GrantFailed"];
        }
    }
}
