using System.IO.Compression;
using System.Text.Json;
using Starlight.Domain;

namespace Starlight.Infrastructure;

public sealed record PluginPage(IReadOnlyList<ModProject> Projects, int Total);
public sealed record PluginBuild(string FileName, string Url, string Sha512, string Version, string Loader, string[] Required);

public sealed class PluginCatalog(PathService paths, Downloads downloads)
{
    private const string Api="https://api.modrinth.com/v2/";
    public const int PageSize=20;
    private static string Escape(object data)=>Uri.EscapeDataString(JsonSerializer.Serialize(data));
    public static string[] Loaders(ServerKind kind)=>kind switch
    {
        ServerKind.Paper=>["paper","spigot","bukkit"],
        ServerKind.Spigot=>["spigot","bukkit"],
        ServerKind.Youer or ServerKind.Arclight=>["bukkit"],
        _=>[]
    };

    public async Task<PluginPage> SearchAsync(string query,LocalServer? filter,int page,CancellationToken ct)
    {
        var facets=new List<string[]>{new[]{"project_type:plugin"}};
        if(filter!=null)
        {
            var loaders=Loaders(filter.Kind);
            if(loaders.Length==0) return new([],0);
            facets.Add(loaders.Select(l=>"categories:"+l).ToArray());
            facets.Add(["versions:"+filter.Version]);
        }
        return await SearchPageAsync(downloads,query,facets,page,ct);
    }
    internal static async Task<PluginPage> SearchPageAsync(Downloads downloads,string query,List<string[]> facets,int page,CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(page);
        var url=Api+"search?limit="+PageSize+"&offset="+checked(page*PageSize)+"&query="+Uri.EscapeDataString(query.Trim())+"&facets="+Escape(facets);
        var json=await downloads.JsonAsync(url,ct);
        var projects=json.GetProperty("hits").EnumerateArray().Select(hit=>new ModProject(
            "Modrinth · "+hit.GetProperty("author").GetString(),hit.GetProperty("project_id").GetString()!,
            hit.GetProperty("title").GetString()!,hit.GetProperty("description").GetString()??"",
            hit.TryGetProperty("icon_url",out var icon)?icon.GetString():null)).ToArray();
        return new(projects,json.GetProperty("total_hits").GetInt32());
    }

    public async Task<PluginBuild?> ResolveAsync(LocalServer server,ModProject project,CancellationToken ct)
    {
        var loaders=Loaders(server.Kind);
        if(loaders.Length==0) return null;
        var versions=await downloads.JsonAsync(Api+"project/"+Uri.EscapeDataString(project.Id)+"/version?loaders="+
            Escape(loaders)+"&game_versions="+Escape(new[]{server.Version}),ct);
        foreach(var v in versions.EnumerateArray().OrderByDescending(x=>x.GetProperty("date_published").GetDateTimeOffset()))
        {
            if(v.GetProperty("version_type").GetString()!="release" || v.GetProperty("project_id").GetString()!=project.Id ||
                !v.GetProperty("game_versions").EnumerateArray().Any(x=>x.GetString()==server.Version)) continue;
            var loader=loaders.FirstOrDefault(l=>v.GetProperty("loaders").EnumerateArray().Any(x=>x.GetString()==l));
            if(loader==null) continue;
            foreach(var f in v.GetProperty("files").EnumerateArray())
            {
                if(!f.GetProperty("primary").GetBoolean()) continue;
                var name=f.GetProperty("filename").GetString()!;
                if(!name.EndsWith(".jar",StringComparison.OrdinalIgnoreCase)) continue;
                var url=f.GetProperty("url").GetString()!;
                var hash=f.GetProperty("hashes").GetProperty("sha512").GetString();
                if(!Uri.TryCreate(url,UriKind.Absolute,out var uri) || uri.Scheme!="https" || !uri.IsDefaultPort ||
                    uri.Host!="cdn.modrinth.com" || uri.UserInfo.Length!=0 ||
                    !uri.AbsolutePath.StartsWith("/data/"+project.Id+"/versions/",StringComparison.Ordinal) ||
                    hash is not {Length:128} || !hash.All(Uri.IsHexDigit)) throw new InvalidDataException("Modrinth: URL / SHA-512");
                var required=v.GetProperty("dependencies").EnumerateArray()
                    .Where(d=>d.GetProperty("dependency_type").GetString()=="required")
                    .Select(d=>d.GetProperty("project_id").GetString()??"Modrinth").Distinct().ToArray();
                return new(name,url,hash,v.GetProperty("version_number").GetString()!,loader,required);
            }
        }
        return null;
    }

    public string Folder(LocalServer server)
    {
        var root=paths.Server(server.Id);
        var folder=Path.Combine(root,"plugins");
        if(!Directory.Exists(root) || IsLink(root) || IsLink(folder)) throw new IOException("Проверьте папку сервера и plugins.");
        return folder;
    }
    internal static bool IsLink(string path)=>new FileInfo(path).LinkTarget!=null ||
        ((Directory.Exists(path)||File.Exists(path)) && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint));
    private static bool Jar(string file)=>file.EndsWith(".jar",StringComparison.OrdinalIgnoreCase);
    public IReadOnlyList<LocalMod> Scan(LocalServer server)
    {
        var folder=Folder(server);
        if(!Directory.Exists(folder)) return [];
        return Directory.EnumerateFiles(folder).Where(p=>Jar(p)||JarDisabled(p)).Where(p=>!IsLink(p))
            .Select(p=>new FileInfo(p)).Select(f=>new LocalMod(f.Name,f.FullName,Jar(f.Name),f.Length))
            .OrderBy(f=>f.FileName,StringComparer.OrdinalIgnoreCase).ToArray();
    }
    private static bool JarDisabled(string file)=>file.EndsWith(".jar.disabled",StringComparison.OrdinalIgnoreCase);
    private string CheckedPath(LocalServer server,LocalMod item)
    {
        var path=PathService.SafeChild(Folder(server),item.FileName);
        if(path!=item.FullPath || !(item.Enabled?Jar(path):JarDisabled(path)) || IsLink(path) || !File.Exists(path))
            throw new IOException("Обновите список плагинов.");
        return path;
    }
    public void Toggle(LocalServer server,LocalMod item)
    {
        var file=CheckedPath(server,item);
        File.Move(file,item.Enabled?file+".disabled":file[..^9]);
    }
    public void Remove(LocalServer server,LocalMod item)=>File.Delete(CheckedPath(server,item));

    public async Task InstallAsync(LocalServer server,PluginBuild build,IProgress<TransferProgress>? progress,CancellationToken ct)
    {
        if(!Loaders(server.Kind).Contains(build.Loader) || !Jar(build.FileName) || build.Sha512.Length!=128)
            throw new InvalidDataException("Несовместимый плагин.");
        var folder=Folder(server);
        var destination=PathService.SafeChild(folder,build.FileName);
        Directory.CreateDirectory(folder);
        if(File.Exists(destination)||File.Exists(destination+".disabled")) throw new IOException("Этот файл уже есть в plugins.");
        var temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".part");
        try
        {
            await downloads.FileAsync(build.Url,temp,build.Sha512,"SHA512",progress,ct);
            string? Identifier(string path)
            {
                using var zip=ZipFile.OpenRead(path);
                var entry=zip.GetEntry("plugin.yml") ?? (server.Kind==ServerKind.Paper?zip.GetEntry("paper-plugin.yml"):null);
                if(entry==null || entry.Length>262144) return null;
                using var reader=new StreamReader(entry.Open());
                while(reader.ReadLine() is {} line)
                    if(line.StartsWith("name:",StringComparison.OrdinalIgnoreCase))
                        return line[5..].Split('#')[0].Trim().Trim('"','\'');
                return null;
            }
            await Task.Run(()=>{
                var id=Identifier(temp);
                if(string.IsNullOrWhiteSpace(id)) throw new InvalidDataException("В JAR нет совместимого описания плагина.");
                foreach(var file in Scan(server))
                {
                    ct.ThrowIfCancellationRequested();
                    string? existing;
                    try {existing=Identifier(file.FullPath);} catch(InvalidDataException) {continue;}
                    if(id.Equals(existing,StringComparison.OrdinalIgnoreCase))
                        throw new IOException($"Плагин {id} уже есть в папке: {file.FileName}");
                }
            },ct);
            ct.ThrowIfCancellationRequested();
            File.Move(temp,destination);
        }
        finally {if(File.Exists(temp)) File.Delete(temp);}
    }
}
