namespace Starlight.Domain;

public static class InvitationPolicy
{
    public static ModLoader? RequiredLoader(ServerKind kind, string? build = null) => kind switch
    {
        ServerKind.Vanilla or ServerKind.Spigot or ServerKind.Paper => null,
        ServerKind.Forge => ModLoader.Forge,
        ServerKind.Fabric => ModLoader.Fabric,
        ServerKind.Youer or ServerKind.NeoForge => ModLoader.NeoForge,
        ServerKind.Arclight when build?.Contains("neoforge",StringComparison.OrdinalIgnoreCase) == true => ModLoader.NeoForge,
        ServerKind.Arclight when build?.Contains("fabric",StringComparison.OrdinalIgnoreCase) == true => ModLoader.Fabric,
        ServerKind.Arclight when build?.Contains("forge",StringComparison.OrdinalIgnoreCase) == true => ModLoader.Forge,
        ServerKind.Arclight => throw new InvalidOperationException("Не определён загрузчик Arclight. Проверьте файл launch.json сервера."),
        _ => throw new InvalidOperationException("Для Nukkit нужен клиент Bedrock и прямой доступ по UDP.")
    };
    public static Instance SelectPack(IEnumerable<Instance> instances, Instance? selected, string version, ModLoader loader)
    {
        var matches = instances.Where(i => i.MinecraftVersion == version && i.Loader == loader).ToArray();
        if (matches.FirstOrDefault(i => i.Id == selected?.Id) is { } current) return current;
        return matches.Length switch {
            1 => matches[0],
            0 => throw new InvalidOperationException($"Для приглашения создайте клиентскую сборку {loader} {version} с модами сервера."),
            _ => throw new InvalidOperationException($"В «Моих сборках» выберите одну из сборок {loader} {version} для друзей.")
        };
    }
}
