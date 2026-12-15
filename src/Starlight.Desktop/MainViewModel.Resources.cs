using ReactiveUI;
using System.Collections.ObjectModel;
using Starlight.Domain;
using Starlight.Infrastructure;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    private ResourceCatalog resources = null!;
    public bool IsResources => Page == 10;
    public ObservableCollection<ModProject> ResourceResults { get; } = [];
    public ObservableCollection<LocalMod> LocalResources { get; } = [];
    public string ResourceQuery { get; set; } = "";
    private ModProject? resource;
    private string resourceStatus = "";
    public ModProject? SelectedResource { get=>resource; set=>this.RaiseAndSetIfChanged(ref resource,value); }
    public string ResourceStatus { get=>resourceStatus; set=>this.RaiseAndSetIfChanged(ref resourceStatus,value); }
    public AsyncCommand FindResources { get; private set; } = null!;
    public AsyncCommand AddResource { get; private set; } = null!;
    public AsyncCommand OpenResources { get; private set; } = null!;
    private const ResourceKind Texture = ResourceKind.ResourcePack;
    private void InitializeResources(Downloads downloads)
    {
        resources = new(paths,downloads);
        FindResources = Command("Modrinth",Work.Mods,async ct=>{
            var instance = RequireInstance(); var query = ResourceQuery;
            ResourceResults.Clear(); SelectedResource=null;
            ResourceStatus = UiText.Current["ChatLoadingSearch"];
            try {
                var results=await resources.SearchAsync(Texture,query,instance,ct);
                if (instance.Id!=SelectedInstance?.Id || query!=ResourceQuery) { ResourceStatus=""; return; }
                foreach (var item in results) ResourceResults.Add(item);
                ResourceStatus=results.Count==0 ? UiText.Current["NoResources"] : "";
            }
            catch { ResourceStatus=""; throw; }
        });
        AddResource = Command("Modrinth",Work.Game,async ct=>{
            var instance=RequireInstance();
            var selected=SelectedResource ?? throw new InvalidOperationException(UiText.Current["ChooseResource"]);
            await resources.InstallAsync(Texture,selected,instance,Report(),ct);
            if (instance.Id==SelectedInstance?.Id) { RefreshResources(); ResourceStatus=UiText.Current["ResourceDone"]; }
        });
        OpenResources = Command("resourcepacks",Work.None,_=>{
            var dir=resources.Directory(RequireInstance(),Texture);
            Directory.CreateDirectory(dir); Shell.Open(dir);
            return Task.CompletedTask;
        });
    }
    private void RefreshResources()
    {
        LocalResources.Clear(); ResourceStatus="";
        if (SelectedInstance==null || !IsResources) return;
        try { foreach (var item in ResourceCatalog.Scan(resources.Directory(SelectedInstance,Texture))) LocalResources.Add(item); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ResourceStatus=e.Message; }
    }
}
