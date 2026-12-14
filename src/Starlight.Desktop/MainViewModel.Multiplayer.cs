using Starlight.Domain;
using Starlight.Infrastructure;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    public string InviteHint => InvitationHint(SelectedServer?.Kind ?? NewServerKind);
    public string CreateInviteHint => InvitationHint(NewServerKind);
    private static string InvitationHint(ServerKind kind) => kind switch {
        ServerKind.Vanilla or ServerKind.Paper or ServerKind.Spigot => "Приглашение без сборки. Плагины остаются на сервере.",
        ServerKind.Nukkit => "Bedrock · подключение по UDP, без Java-приглашения.",
        _ => "При приглашении Starlight подберёт клиентскую сборку по версии и загрузчику. Перед передачей вы увидите список файлов."
    };
    private PublishedFriendPack? publishedPack;
    public Func<string, string, Task<bool>>? ConfirmMultiplayer { get; set; }
    public AsyncCommand StopSharing { get; private set; } = null!;
    private async Task StopSharingAsync(CancellationToken ct)
    {
        try { await social.StopHostingAsync(ct); }
        finally { if (publishedPack != null) { await publishedPack.DisposeAsync(); publishedPack = null; } }
        SocialStatus = UiText.T("Приглашение закрыто");
    }
    private async Task ShareServerAsync(CancellationToken ct)
    {
        social.RequireHub();
        if (serverProcess is not { HasExited: false } || runningServer == null) throw new InvalidOperationException(UiText.T("Сначала запустите сервер."));
        var server = runningServer;
        if (SelectedServer?.Id != server.Id) throw new InvalidOperationException("Выберите запущенный сервер.");
        var launch = server.Kind == ServerKind.Arclight
            ? await JsonStore.ReadAsync<ServerLaunch>(Path.Combine(paths.Server(server.Id),"launch.json"),ct) : null;
        var required = InvitationPolicy.RequiredLoader(server.Kind,launch?.Build);
        if (required == null)
        {
            await StopSharingAsync(ct);
            if (serverProcess is not { HasExited:false }) throw new InvalidOperationException("Сервер остановлен.");
            await social.HostAsync(server.Port,server.Name,ct,minecraft:server.Version);
            SocialStatus = $"Игра открыта друзьям · {server.Name} · без сборки";
            return;
        }
        var instance = InvitationPolicy.SelectPack(Instances,SelectedInstance,server.Version,required.Value);
        var packs = new FriendPacks(paths); var files = packs.Files(instance);
        if (ConfirmMultiplayer == null || !await ConfirmMultiplayer(UiText.T("Открыть игру друзьям?"), UiText.T("Сборка: ") + instance.Name + " · Minecraft " + instance.MinecraftVersion + " · " + instance.Loader + UiText.T("\n\nДрузья смогут скачать перечисленные файлы и подключиться к запущенному серверу. Проверьте, что конфигурации не содержат личных ключей и что вы можете распространять эти файлы. Миры и плагины сервера не передаются.\n\n") + (files.Length == 0 ? UiText.T("Дополнительных файлов нет.") : string.Join("\n", files)))) return;
        Status = UiText.T("Подготовка сборки для друзей…");
        var snapshot = await packs.PublishAsync(instance, files, ct);
        try
        {
            await StopSharingAsync(ct);
            if (serverProcess is not { HasExited:false }) throw new InvalidOperationException("Сервер остановлен.");
            await social.HostAsync(server.Port, server.Name, ct, snapshot, server.Version);
            publishedPack = snapshot;
        }
        catch { await snapshot.DisposeAsync(); throw; }
        SocialStatus = UiText.T("Игра открыта друзьям · ") + instance.Name;
    }
    private async Task JoinFriendAsync(CancellationToken ct)
    {
        try { await JoinFriendCoreAsync(ct); }
        catch { await social.CloseGuestConnectionAsync(); throw; }
    }
    private async Task JoinFriendCoreAsync(CancellationToken ct)
    {
        EnsureGameStopped();
        if (SelectedAccount == null) throw new InvalidOperationException(UiText.T("Сначала выберите игровой аккаунт."));
        var friend = RequireFriend(); var room = friend.Room ?? throw new InvalidOperationException(UiText.T("Друг не публикует сервер."));
        var pack = await social.GetRoomPackAsync(room, ct);
        if (pack != null)
        {
            FriendPacks.Validate(pack);
            if (ConfirmMultiplayer == null || !await ConfirmMultiplayer(UiText.T("Сборка друга"), UiText.F($"{friend.Name} предлагает «{pack.Name}»\nMinecraft {pack.Minecraft} · {pack.Loader} {pack.LoaderVersion}\n{pack.Files} файлов · {pack.Bytes / 1048576d:F1} МБ\n\nСборка загрузится в отдельную папку и запустится с нужной версией игры. Моды и скрипты выполняют код на компьютере — продолжайте только если доверяете другу и сборке."))) return;
            using var transfer = CancellationTokenSource.CreateLinkedTokenSource(ct); transfer.CancelAfter(TimeSpan.FromMinutes(30));
            var downloadPort = await social.JoinAsync(room, transfer.Token, true);
            var installed = await new FriendPacks(paths).ReceiveAsync(pack, downloadPort, settings.MemoryMb, Report(), transfer.Token);
            Instances.Add(installed); SelectedInstance = installed;
        }
        else if (friend.Minecraft is { Length: > 0 } version)
        {
            var vanilla = Instances.FirstOrDefault(i => i.Loader == ModLoader.Vanilla && i.MinecraftVersion == version);
            if (vanilla == null)
            {
                if (!System.Text.RegularExpressions.Regex.IsMatch(version, @"^[0-9]+(\.[0-9]+){1,3}$"))
                    throw new InvalidDataException("Друг указал неизвестную версию Minecraft.");
                vanilla = await instances.CreateAsync("Minecraft " + version, version, ModLoader.Vanilla, settings.MemoryMb, "✦", ct);
                Instances.Add(vanilla);
            }
            SelectedInstance = vanilla;
        }
        var port = await social.JoinAsync(room, ct); await LaunchAsync(ct, port);
    }
}
