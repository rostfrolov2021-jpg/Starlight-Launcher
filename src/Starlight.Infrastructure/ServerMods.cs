using Starlight.Domain;

namespace Starlight.Infrastructure;

public sealed class ServerMods(PathService paths,Downloads downloads)
{
    private readonly ModService service=new(paths,downloads);
    private readonly ModrinthProvider provider=new(downloads,serverOnly:true);
    public static bool Supported(ServerKind kind)=>kind is ServerKind.Fabric or ServerKind.Forge or ServerKind.NeoForge or ServerKind.Arclight or ServerKind.Youer;

    public static string Folder(PathService paths,LocalServer server)
    {
        var root=paths.Server(server.Id);
        var folder=Path.Combine(root,"mods");
        if(!Supported(server.Kind) || !Directory.Exists(root) || PluginCatalog.IsLink(root) || PluginCatalog.IsLink(folder))
            throw new IOException("Проверьте ядро и папку mods сервера.");
        return folder;
    }
    internal static string Inventory(PathService paths,LocalServer server)
    {
        var file=Path.Combine(paths.Server(server.Id),"installed-mods.json");
        if(PluginCatalog.IsLink(file))throw new IOException("Проверьте installed-mods.json сервера.");
        return file;
    }
    private async Task<Instance> TargetAsync(LocalServer server,CancellationToken ct)
    {
        Folder(paths,server);
        var launch=server.Kind==ServerKind.Arclight ?
            await JsonStore.ReadAsync<ServerLaunch>(Path.Combine(paths.Server(server.Id),"launch.json"),ct) : null;
        var loader=InvitationPolicy.RequiredLoader(server.Kind,launch?.Build) ?? throw new InvalidOperationException("Нет загрузчика модов.");
        return new(server.Id,server.Name,server.Version,loader);
    }
    public async Task<PluginPage> SearchAsync(string query,LocalServer server,int page,CancellationToken ct)
    {
        var target=await TargetAsync(server,ct);
        List<string[]> facets=[["project_type:mod"],["versions:"+server.Version],
            ["categories:"+target.Loader.ToString().ToLowerInvariant()],["server_side:required","server_side:optional"]];
        return await PluginCatalog.SearchPageAsync(downloads,query,facets,page,ct);
    }
    public async Task InstallAsync(LocalServer server,ModProject project,IProgress<TransferProgress> progress,CancellationToken ct)
        =>await service.InstallToAsync(provider,project,await TargetAsync(server,ct),progress,ct,server);

    public IReadOnlyList<LocalMod> Scan(LocalServer server)
    {
        var folder=Folder(paths,server);
        return Directory.Exists(folder)?ModService.Scan(folder,Inventory(paths,server)):[];
    }
    private void Validate(LocalServer server,LocalMod item)
    {
        if(!Scan(server).Any(f=>f.FullPath==item.FullPath && f.FileName==item.FileName && f.Enabled==item.Enabled))
            throw new IOException("Обновите список модов.");
    }
    public void Toggle(LocalServer server,LocalMod item)
    {
        Validate(server,item);
        ModService.Toggle(item);
    }
    public async Task RemoveAsync(LocalServer server,LocalMod item,CancellationToken ct)
    {
        var file=Inventory(paths,server);
        var records=await JsonStore.ReadAsync<List<ModService.InstalledMod>>(file,ct);
        Validate(server,item);
        ModService.Delete(item,paths.Cache);
        var name=item.Enabled?item.FileName:item.FileName[..^9];
        if(records!=null && records.RemoveAll(r=>r.FileName==name)>0)
            await JsonStore.WriteAsync(file,records,CancellationToken.None);
    }
}
