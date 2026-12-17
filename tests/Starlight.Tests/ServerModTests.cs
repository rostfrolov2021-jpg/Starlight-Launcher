using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Starlight.Domain;
using Starlight.Infrastructure;

static class ServerModTests
{
    public static async Task<int> RunAsync(string root)
    {
        var passed=0;
        void Check(bool ok,string test)
        {
            if(!ok)throw new Exception("FAIL "+test);
            Console.WriteLine("PASS "+test);passed++;
        }
        var paths=new PathService(Path.Combine(root,"server-mod-tests",Guid.NewGuid().ToString("N")));
        var handler=new Handler();
        using var http=new HttpClient(handler);
        var mods=new ServerMods(paths,new Downloads(http));
        var ct=CancellationToken.None;
        var server=new LocalServer(Guid.NewGuid(),"Test","1.21.1",ServerKind.NeoForge);
        var folder=paths.Server(server.Id);
        Directory.CreateDirectory(folder);
        Check(Enum.GetValues<ServerKind>().Where(ServerMods.Supported).ToHashSet().SetEquals(
            [ServerKind.Fabric,ServerKind.Forge,ServerKind.NeoForge,ServerKind.Arclight,ServerKind.Youer]),"mods tab core list");
        Check(InvitationPolicy.RequiredLoader(server.Kind)==ModLoader.NeoForge && PluginCatalog.Loaders(server.Kind).Length==0,"NeoForge invitations and no Bukkit");
        Check(ServerCores.SelectNeoForge("1.21.1",["21.1.123","21.1.130-beta","21.1.9","21.11.345"])=="21.1.123" &&
            ServerCores.SelectNeoForge("26.1.2",["26.1.2.9","26.1.2.12","26.1.1.30"])=="26.1.2.12","stable numeric NeoForge versions");
        var hybrid=server with {Kind=ServerKind.Arclight};
        try {await mods.SearchAsync("",hybrid,0,ct);throw new Exception("Guessed loader");}
        catch(InvalidOperationException){Check(mods.Scan(hybrid).Count==0,"unknown hybrid allows local list only");}
        foreach(var loader in new[]{"forge","neoforge","fabric"})
        {
            await JsonStore.WriteAsync(Path.Combine(folder,"launch.json"),new ServerLaunch(21,[],"","arclight-"+loader+"-1.21.1.jar"));
            await mods.SearchAsync("",hybrid,0,ct);
            Check(handler.Query.Contains("categories:"+loader),"Arclight "+loader);
        }
        var page=await mods.SearchAsync("test",server,1,ct);
        Check(new[]{"offset=20","project_type:mod","versions:1.21.1","categories:neoforge","server_side:required","server_side:optional"}.All(handler.Query.Contains),"server mod facets");
        var project=page.Projects.Single();
        var progress=new Progress<TransferProgress>();
        handler.ClientDependency=true;
        try {await mods.InstallAsync(server,project,progress,ct);throw new Exception("Allowed client dependency");}
        catch(InvalidOperationException){Check(mods.Scan(server).Count==0,"client dependency rejected before changes");}
        handler.ClientDependency=false;
        await mods.InstallAsync(server,project,progress,ct);
        var files=mods.Scan(server);
        Check(files.Count==2 && !Directory.Exists(paths.Mods(server.Id)) && !Directory.Exists(Path.Combine(folder,"plugins")),"server dependencies isolated");
        var file=files.Single(m=>m.FileName=="main.jar");
        try {mods.Toggle(server with {Kind=ServerKind.Paper},file);throw new Exception("unsupported core accepted");}
        catch(IOException){Check(File.Exists(file.FullPath),"unsupported core leaves files intact");}
        mods.Toggle(server,file);
        var disabled=mods.Scan(server).Single(f=>!f.Enabled);
        Check(disabled.FileName=="main.jar.disabled","disable server mod");
        mods.Toggle(server,disabled);
        await mods.RemoveAsync(server,file,ct);
        Check(mods.Scan(server).Single().FileName=="dep.jar","remove one server mod");
        await File.WriteAllTextAsync(file.FullPath,"manual");
        try {await mods.InstallAsync(server,project,progress,ct);throw new Exception("manual file overwritten");}
        catch(IOException){Check(File.ReadAllText(file.FullPath)=="manual","manual JAR preserved");}
        return passed;
    }
    private sealed class Handler:HttpMessageHandler
    {
        public string Query="";
        public bool ClientDependency;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var uri=request.RequestUri!;
            Query=Uri.UnescapeDataString(uri.Query);
            var id=uri.AbsolutePath.Contains("/dep/") || uri.AbsolutePath.EndsWith("/dep")?"dep":"main";
            var bytes=System.Text.Encoding.UTF8.GetBytes(id);
            HttpContent content;
            if(uri.Host=="cdn.modrinth.com")content=new ByteArrayContent(bytes);
            else if(uri.AbsolutePath.EndsWith("/search"))content=JsonContent.Create(new{total_hits=21,hits=new[]{new{author="Test",project_id=id,title=id,description="Mod"}}});
            else if(uri.AbsolutePath.EndsWith("/version"))
                content=JsonContent.Create(new[]{new{project_id=id,id="v1",version_type="release",game_versions=new[]{"1.21.1"},loaders=new[]{"neoforge"},
                    files=new[]{new{primary=true,filename=id+".jar",url="https://cdn.modrinth.com/data/"+id+"/versions/v1/"+id+".jar",
                        hashes=new{sha512=Convert.ToHexString(SHA512.HashData(bytes))}}},
                    dependencies=id=="main"?new object[]{new{dependency_type="required",project_id="dep",version_id=(string?)null}}:Array.Empty<object>()}});
            else content=JsonContent.Create(new{project_type="mod",server_side=ClientDependency && id=="dep"?"unsupported":"optional"});
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=content});
        }
    }
}
