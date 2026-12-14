using System.Security.Cryptography;
using System.Text.Json;
using ReactiveUI;
using Starlight.Domain;
using Starlight.Infrastructure;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    private sealed record DeviceFile(string Service, DeviceTicket Ticket);
    private string DevicePath => Path.Combine(paths.Config,"social-device.bin");
    private bool rememberLogin = OperatingSystem.IsWindows();
    public bool CanRememberLogin => OperatingSystem.IsWindows();
    public bool RememberLogin { get => rememberLogin; set => this.RaiseAndSetIfChanged(ref rememberLogin,value); }
    public bool HasSavedLogin => CanRememberLogin && File.Exists(DevicePath);
    public AsyncCommand RetryLogin { get; private set; } = null!;
    public AsyncCommand ForgetLogin { get; private set; } = null!;
    private static readonly byte[] Entropy = "Starlight.Desktop.Device.v1"u8.ToArray();
    private DeviceFile? ReadDevice()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(DevicePath)) return null;
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(DevicePath), Entropy, DataProtectionScope.CurrentUser);
        try { return JsonSerializer.Deserialize<DeviceFile>(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    private void DeleteDevice()
    {
        File.Delete(DevicePath);
        this.RaisePropertyChanged(nameof(HasSavedLogin));
    }
    private async Task SaveDeviceAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (!RememberLogin) { DeleteDevice(); return; }
        var service = social.BaseUri!.AbsoluteUri;
        var ticket = await social.RememberAsync(ct);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new DeviceFile(service, ticket));
        var temp = DevicePath + "." + Guid.NewGuid().ToString("N");
        try
        {
            var encrypted = ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
            await File.WriteAllBytesAsync(temp, encrypted, ct);
            File.Move(temp, DevicePath, true);
            this.RaisePropertyChanged(nameof(HasSavedLogin));
        }
        finally { CryptographicOperations.ZeroMemory(bytes); File.Delete(temp); }
    }
    private async Task RestoreLoginAsync(CancellationToken ct)
    {
        if (!HasSavedLogin || social.Connected) return;
        await writingCalls;
        ClearConversations();
        try
        {
            var saved = ReadDevice();
            if (saved == null || saved.Ticket.Expires <= DateTimeOffset.UtcNow)
                throw new UnauthorizedAccessException("Срок входа истёк. Войдите ещё раз.");
            // Never send a remembered device key to a different account server.
            if (saved.Service != ApiClient.ServiceUri(SocialUrl).AbsoluteUri)
            {
                SocialStatus = "Вход сохранён для другого сервиса. Проверьте адрес в настройках.";
                return;
            }
            SocialStatus = "Восстанавливаем подключение к друзьям…";
            social.NatPort = (int)NatPort;
            await EnsureSocialServiceAsync(ct);
            await social.ResumeAsync(saved.Service, saved.Ticket, ct);
            SocialName = social.Session!.Name;
            this.RaisePropertyChanged(nameof(SocialName));
            SocialStatus = "Вход выполнен · " + SocialName;
            AccountChanged(); LoadCalls(); await LoadFriendsAsync(ct);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or CryptographicException or JsonException)
        {
            DeleteDevice(); SocialStatus = "Сохранённый вход недоступен. Войдите заново.";
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            SocialStatus = "Сервис не отвечает. Вход сохранён. Нажмите «Повторить вход».";
        }
    }
    private async Task AutoLoginAsync(CancellationToken ct)
    {
        if (!HasSavedLogin || !await socialActionGate.WaitAsync(0,ct)) return;
        try { await RestoreLoginAsync(ct); }
        finally { socialActionGate.Release(); }
    }
    private async Task LogoutAsync(CancellationToken ct)
    {
        await FinishCallAsync("Вызов завершён", false);
        var revoked = true;
        try
        {
            if (social.Connected && ReadDevice() is { } saved && saved.Service == social.BaseUri?.AbsoluteUri && saved.Ticket.Id == social.Session?.Id)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                await social.ForgetAsync(saved.Ticket,timeout.Token);
            }
        }
        catch (Exception) { revoked = false; }
        finally
        {
            DeleteDevice();
            await writingCalls;
            await social.DisconnectAsync();
            if (publishedPack != null) { await publishedPack.DisposeAsync(); publishedPack = null; }
            ClearConversations(); AccountChanged();
            SocialStatus = revoked ? "Вы вышли из аккаунта" : "Вход на этом ПК удалён. Сервер не подтвердил отзыв ключа.";
        }
    }
}
