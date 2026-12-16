using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Starlight.Domain;
using Starlight.Infrastructure;

static class PluginTests
{
    public static async Task<int> RunAsync(string root,bool live=false)
    {
        int passed=0;
        void Check(bool ok,string name) {if(!ok)throw new Exception("FAIL "+name); Console.WriteLine("PASS "+name);passed++;}
        var paths=new PathService(Path.Combine(root,"plugin-tests",Guid.NewGuid().ToString("N")));
        var paper=new LocalServer(Guid.NewGuid(),"My Paper","1.21.4",ServerKind.Paper);
        var spigot=paper with {Id=Guid.NewGuid(),Kind=ServerKind.Spigot};
        Directory.CreateDirectory(paths.Server(paper.Id));Directory.CreateDirectory(paths.Server(spigot.Id));
        var handler=new PluginHandler();
        using var http=live ? new HttpClient() : new HttpClient(handler);
        http.DefaultRequestHeaders.UserAgent.ParseAdd("StarlightLauncher/1.6.3 (+https://github.com/rostfrolov2021-jpg/Starlight-Launcher)");
        var catalog=new PluginCatalog(paths,new Downloads(http));
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct=timeout.Token;
        if(live)
        {
            var all=await catalog.SearchAsync("",null,0,ct);
            Check(all.Total>0 && all.Projects.Count>0,"live Modrinth plugin catalog");
            var list=await catalog.SearchAsync("VeinMiner",paper,0,ct);
            var found=list.Projects.First(p=>p.Id=="OhduvhIc");
            var release=await catalog.ResolveAsync(paper,found,ct)??throw new Exception("missing release");
            await catalog.InstallAsync(paper,release,null,ct);
            Check(catalog.Scan(paper).Single().FileName==release.FileName,"live release downloaded and verified without execution");
            catalog.Remove(paper,catalog.Scan(paper).Single());
            return passed;
        }
        var page=await catalog.SearchAsync("test +",paper,1,ct);
        Check(page.Total==53 && handler.Query.Contains("offset=20") && handler.Query.Contains("project_type:plugin") &&
            handler.Query.Contains("categories:paper") && handler.Query.Contains("versions:1.21.4") && handler.Query.Contains("test +"),"paged plugin search");
        await catalog.SearchAsync("",null,0,ct);
        Check(!handler.Query.Contains("versions:") && !handler.Query.Contains("categories:"),"unfiltered catalog");
        var item=page.Projects.Single();
        Check(await catalog.ResolveAsync(spigot,item,ct)==null,"reject Paper-only files on Spigot");
        var build=await catalog.ResolveAsync(paper,item,ct)??throw new Exception("no build");
        Check(build.Version=="1.0" && build.Required.SequenceEqual(new[]{"dep"}),"latest stable matching JAR and dependency");
        Check(new[]{ServerKind.Forge,ServerKind.Vanilla,ServerKind.Fabric,ServerKind.Nukkit}.All(k=>PluginCatalog.Loaders(k).Length==0),"no Java plugin install on incompatible server");
        Check(PluginCatalog.Loaders(ServerKind.Arclight).SequenceEqual(new[]{"bukkit"}) &&
              PluginCatalog.Loaders(ServerKind.Youer).SequenceEqual(new[]{"bukkit"}),"conservative hybrid compatibility");
        async Task Reject(PluginBuild bad,string label)
        {
            try {await catalog.InstallAsync(paper,bad,null,ct);}
            catch(Exception ex) when(ex is InvalidDataException or IOException) {Check(true,label);return;}
            throw new Exception("FAIL "+label);
        }
        await Reject(build with {FileName="../escape.jar"},"no traversal");
        await Reject(build with {Sha512=new string('0',128)},"no invalid hash");
        Check(!Directory.EnumerateFiles(catalog.Folder(paper)).Any(),"rollback partial downloads");
        await catalog.InstallAsync(paper,build,null,ct);
        var installed=catalog.Scan(paper).Single();
        Check(installed.Enabled && catalog.Scan(spigot).Count==0,"install on selected server only");
        try {catalog.Remove(spigot,installed);throw new Exception("cross-server removal");}catch(IOException){Check(true,"cross-server actions rejected");}
        catalog.Toggle(paper,installed);
        var off=catalog.Scan(paper).Single();
        Check(!off.Enabled && off.FileName=="demo.jar.disabled","disable JAR");
        await Reject(build with {FileName="new.jar"},"duplicate plugin name rejected even when disabled");
        catalog.Toggle(paper,off);
        Check(catalog.Scan(paper).Single().Enabled,"enable JAR");
        var data=Path.Combine(catalog.Folder(paper),"demo");
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data,"config.yml"),"keep");
        catalog.Remove(paper,installed);
        Check(catalog.Scan(paper).Count==0 && File.Exists(Path.Combine(data,"config.yml")),"removing plugin preserves config");
        return passed;
    }
    private sealed class PluginHandler:HttpMessageHandler
    {
        public string Query="";
        private readonly byte[] content=Jar();
        private static byte[] Jar()
        {
            using var bytes=new MemoryStream();
            using(var archive=new ZipArchive(bytes,ZipArchiveMode.Create,true))
            {
                using var file=new StreamWriter(archive.CreateEntry("plugin.yml").Open());
                file.WriteLine("name: Demo");
            }
            return bytes.ToArray();
        }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var url=request.RequestUri!;Query=Uri.UnescapeDataString(url.Query);
            var response=new HttpResponseMessage(HttpStatusCode.OK);
            object Version(string type,string number,string game)=>new {
                version_type=type,version_number=number,date_published="2026-01-01T00:00:00Z",
                project_id="plugin1",loaders=new[]{"paper"}, game_versions=new[]{game},
                files=new[]{new {primary=true,filename="demo.jar",url="https://cdn.modrinth.com/data/plugin1/versions/a/demo.jar",
                    hashes=new {sha512=Convert.ToHexString(SHA512.HashData(content))}}},
                dependencies=new[]{new {dependency_type="required",project_id="dep"}}};
            response.Content=url.AbsolutePath switch {
                "/v2/search"=>JsonContent.Create(new {total_hits=53,hits=new[]{new {project_id="plugin1",author="Team",title="Demo",description="Sample"}}}),
                "/v2/project/plugin1/version"=>JsonContent.Create(new[]{Version("beta","2.0","1.21.4"),Version("release","1.1","1.21.1"),Version("release","1.0","1.21.4")}),
                "/data/plugin1/versions/a/demo.jar"=>new ByteArrayContent(content),
                _=>throw new Exception("unexpected URL")
            };
            return Task.FromResult(response);
        }
    }
}
