using System.Collections.ObjectModel;
using ReactiveUI;
using Starlight.Domain;
using Starlight.Infrastructure;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    private PluginCatalog plugins=null!;
    private ServerMods serverMods=null!;
    private const int PluginsIndex=3, ModsIndex=4;
    private bool InMods=>ServerTab==ModsIndex;
    public bool SupportsServerMods=>SelectedServer is {} server && ServerMods.Supported(server.Kind);
    public bool ShowPluginFilter=>!InMods && SupportsCurrentAddon;
    private string AddonText(string key)=>UiText.Current[(InMods?"Sm":"Pl")+key];
    public string AddonFind=>AddonText("Find");
    public string AddonStop=>AddonText("Stop");
    public string AddonEmpty=>AddonText("Empty");
    public string AddonLocalHint=>AddonText("LocalHint");
    private void NotifyAddonLabels()
    {
        this.RaisePropertyChanged(nameof(AddonFind));this.RaisePropertyChanged(nameof(AddonStop));
        this.RaisePropertyChanged(nameof(AddonEmpty));this.RaisePropertyChanged(nameof(AddonLocalHint));
    }
    private CancellationTokenSource? pluginSearch;
    private int pluginPage,pluginTotal,serverTab,pluginTab;
    private bool filterPlugins=true,pluginLoading;
    private string pluginQuery="",pluginNote="",pluginSearchNote="";
    private ModProject? selectedPlugin;
    private LocalMod? installedPlugin;
    public ObservableCollection<ModProject> PluginResults { get; }=[];
    public ObservableCollection<LocalMod> InstalledPlugins { get; }=[];
    public int ServerTab
    {
        get=>serverTab;
        set
        {
            if(value==ModsIndex && !SupportsServerMods)value=0;
            if(value==serverTab)return;
            if(InMods || value==ModsIndex)
            {
                PluginQuery="";
                this.RaiseAndSetIfChanged(ref pluginTab,0,nameof(PluginTab));
            }
            this.RaiseAndSetIfChanged(ref serverTab,value);
            RefreshPlugins();
        }
    }
    public int PluginTab {get=>pluginTab;set{this.RaiseAndSetIfChanged(ref pluginTab,value);RefreshPlugins();}}
    public bool SupportsCurrentAddon=>InMods ? SupportsServerMods : SelectedServer is {} s && PluginCatalog.Loaders(s.Kind).Length!=0;
    public string PluginTarget=>SelectedServer is {} s ? $"{s.Kind} · {s.Version}  /  "+(InMods ? UiText.Current["SmTarget"] : SupportsCurrentAddon ?
        string.Join(", ",PluginCatalog.Loaders(s.Kind)) : UiText.Current["PlUnsupported"]) : UiText.Current["PlChoose"];
    public bool CompatiblePlugins {get=>filterPlugins;set{this.RaiseAndSetIfChanged(ref filterPlugins,value); RefreshPlugins();}}
    public string PluginQuery {get=>pluginQuery;set=>this.RaiseAndSetIfChanged(ref pluginQuery,value);}
    public ModProject? SelectedPlugin {get=>selectedPlugin;set{this.RaiseAndSetIfChanged(ref selectedPlugin,value);this.RaisePropertyChanged(nameof(HasPluginSelection));this.RaisePropertyChanged(nameof(CanInstallPlugin));}}
    public LocalMod? InstalledPlugin {get=>installedPlugin;set {this.RaiseAndSetIfChanged(ref installedPlugin,value);this.RaisePropertyChanged(nameof(PluginToggleText));this.RaisePropertyChanged(nameof(CanChangePlugin));}}
    public bool HasPluginSelection=>SelectedPlugin!=null;
    public bool CanInstallPlugin=>HasPluginSelection && SupportsCurrentAddon && !SelectedServerRunning;
    public bool CanChangePlugin=>InstalledPlugin!=null && SupportsCurrentAddon && !SelectedServerRunning;
    public string PluginToggleText=>UiText.Current[InstalledPlugin?.Enabled==false?"PlEnable":"PlDisable"];
    public string PluginNote {get=>pluginNote;set=>this.RaiseAndSetIfChanged(ref pluginNote,value);}
    public string PluginSearchNote {get=>pluginSearchNote;set=>this.RaiseAndSetIfChanged(ref pluginSearchNote,value);}
    public bool PluginPrev=>!pluginLoading && pluginPage>0;
    public bool PluginNext=>!pluginLoading && (pluginPage+1)*PluginCatalog.PageSize<pluginTotal;
    public AsyncCommand SearchPlugins {get;private set;}=null!;
    public AsyncCommand PreviousPlugins {get;private set;}=null!;
    public AsyncCommand NextPlugins {get;private set;}=null!;
    public AsyncCommand InstallPlugin {get;private set;}=null!;
    public AsyncCommand OpenPlugin {get;private set;}=null!;
    public AsyncCommand ReloadPlugins {get;private set;}=null!;
    public AsyncCommand OpenPluginsFolder {get;private set;}=null!;
    public AsyncCommand TogglePlugin {get;private set;}=null!;
    public AsyncCommand RemovePlugin {get;private set;}=null!;
    private string lastPluginQuery="";
    private void InitializePlugins(Downloads downloads)
    {
        plugins=new(paths,downloads);
        serverMods=new(paths,downloads);
        PropertyChanged+=(_,args)=>{
            if(args.PropertyName==nameof(SelectedServerRunning))
            {
                this.RaisePropertyChanged(nameof(CanInstallPlugin));
                this.RaisePropertyChanged(nameof(CanChangePlugin));
            }
        };
        SearchPlugins=new(()=>FindPluginsAsync(0));
        PreviousPlugins=new(()=>FindPluginsAsync(Math.Max(0,pluginPage-1)));
        NextPlugins=new(()=>FindPluginsAsync(pluginPage+1));
        ReloadPlugins=new(()=>{PluginNote="";ScanPlugins();return Task.CompletedTask;});
        OpenPlugin=Command("Modrinth",Work.None,_=>{
            if(SelectedPlugin is {} item) Shell.Open("https://modrinth.com/"+(InMods?"mod/":"plugin/")+Uri.EscapeDataString(item.Id));
            return Task.CompletedTask;
        });
        OpenPluginsFolder=Command("Сервер",Work.None,_=>{
            if(SelectedServer is {} s && SupportsCurrentAddon) {var folder=InMods?ServerMods.Folder(paths,s):plugins.Folder(s);Directory.CreateDirectory(folder);Shell.Open(folder);}
            return Task.CompletedTask;
        });
        InstallPlugin=PluginCommand(async (s,ct)=>{
            var project=SelectedPlugin??throw new InvalidOperationException(AddonText("Select"));
            if(InMods)
            {
                var summary=$"{project.Name}\n{s.Name} · {s.Kind} {s.Version}\n\n"+AddonText("Notice");
                if(ConfirmMultiplayer==null || !await ConfirmMultiplayer(AddonText("Confirm"),summary) ||
                    !InMods || SelectedServer!=s || SelectedServerRunning)return;
                PluginNote=AddonText("Downloading");
                await serverMods.InstallAsync(s,project,Report(),ct);
                if(InMods && SelectedServer==s){PluginTab=1;PluginNote=AddonText("Installed")+" · "+project.Name;}
                return;
            }
            PluginNote=UiText.Current["PlChecking"];
            var build=await plugins.ResolveAsync(s,project,ct);
            if(SelectedServer!=s || InMods)return;
            if(build==null) throw new InvalidOperationException(UiText.Current["PlUnavailable"]);
            var info=$"{project.Name} · {build.Version}\n{build.FileName}\n\n{s.Name} · {s.Kind} {s.Version}\n"+UiText.Current["PlNotice"];
            if(build.Required.Length>0) info+="\n\n"+UiText.Current["PlRequires"]+"\n"+
                string.Join("\n",build.Required.Select(id=>"https://modrinth.com/project/"+id));
            if(ConfirmMultiplayer==null || !await ConfirmMultiplayer(UiText.Current["PlConfirm"],info)) {PluginNote="";return;}
            if(InMods || SelectedServer!=s || SelectedServerRunning)return;
            PluginNote=UiText.Current["PlDownloading"];
            await plugins.InstallAsync(s,build,Report(),ct);
            if(!InMods && SelectedServer==s){PluginTab=1;PluginNote=UiText.Current["PlInstalled"]+" · "+build.FileName;}
        });
        TogglePlugin=PluginCommand((s,_)=>{
            var file=RequirePluginFile();
            if(InMods)serverMods.Toggle(s,file);else plugins.Toggle(s,file);
            PluginNote=AddonText(file.Enabled?"Off":"On")+" · "+file.FileName;
            return Task.CompletedTask;
        });
        RemovePlugin=PluginCommand(async(s,ct)=>{
            var modsMode=InMods;
            var file=RequirePluginFile();
            if(ConfirmMultiplayer!=null && await ConfirmMultiplayer(AddonText("RemoveTitle"),
                s.Name+"\n"+file.FileName+"\n\n"+AddonText("RemoveNote")) && SelectedServer==s && modsMode==InMods && !SelectedServerRunning)
            {
                if(modsMode) await serverMods.RemoveAsync(s,file,ct);else plugins.Remove(s,file);
                if(SelectedServer==s && modsMode==InMods)PluginNote=AddonText("Removed")+" · "+file.FileName;
            }
        });
    }
    private LocalMod RequirePluginFile()=>InstalledPlugin??throw new InvalidOperationException(AddonText("Select"));
    private AsyncCommand PluginCommand(Func<LocalServer,CancellationToken,Task> run)=>Command("Modrinth",Work.Server,async ct=>{
        var s=SelectedServer;
        var mode=InMods;
        if(s==null || !SupportsCurrentAddon) {PluginNote=PluginTarget;return;}
        if(SelectedServerRunning) {PluginNote=AddonText("Stop");return;}
        PluginNote="";
        try {await run(s,ct);if(mode==InMods && SelectedServer==s)ScanPlugins();}
        catch(Exception e) {if(mode==InMods && SelectedServer==s)PluginNote=e is OperationCanceledException?"":e.Message;throw;}
    });
    private void ScanPlugins()
    {
        InstalledPlugin=null;InstalledPlugins.Clear();
        if(SelectedServer is not {} s || !SupportsCurrentAddon)return;
        try {foreach(var item in InMods?serverMods.Scan(s):plugins.Scan(s)) InstalledPlugins.Add(item);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) {PluginNote=e.Message;}
    }
    private void RefreshPlugins()
    {
        pluginSearch?.Cancel();
        if(InMods && !SupportsServerMods){ServerTab=0;return;}
        PluginResults.Clear();SelectedPlugin=null;InstalledPlugins.Clear();InstalledPlugin=null;
        PluginNote="";PluginSearchNote="";
        NotifyAddonLabels();
        this.RaisePropertyChanged(nameof(SupportsServerMods));
        this.RaisePropertyChanged(nameof(ShowPluginFilter));
        this.RaisePropertyChanged(nameof(PluginTarget));this.RaisePropertyChanged(nameof(SupportsCurrentAddon));
        if(plugins==null || !IsServers || ServerTab is not (PluginsIndex or ModsIndex) || disposed) return;
        if(PluginTab==1 && !SupportsCurrentAddon) {PluginTab=0;return;}
        if(PluginTab==1)ScanPlugins();
        else _=FindPluginsAsync(0);
    }
    private void NotifyPluginPages()
    {
        this.RaisePropertyChanged(nameof(PluginPrev));this.RaisePropertyChanged(nameof(PluginNext));
    }
    private async Task FindPluginsAsync(int pageIndex)
    {
        pluginSearch?.Cancel();
        using var source=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        pluginSearch=source;
        var query=PluginQuery??"";
        if(lastPluginQuery!=query)pageIndex=0;
        lastPluginQuery=query;
        PluginResults.Clear();SelectedPlugin=null;pluginLoading=true;pluginTotal=0;pluginPage=pageIndex;
        PluginNote="";PluginSearchNote=UiText.Current["ChatLoadingSearch"];NotifyPluginPages();
        try
        {
            var filter=CompatiblePlugins && SupportsCurrentAddon?SelectedServer:null;
            var page=InMods ? await serverMods.SearchAsync(query,SelectedServer!,pageIndex,source.Token) : await plugins.SearchAsync(query,filter,pageIndex,source.Token);
            if(source.IsCancellationRequested)return;
            foreach(var project in page.Projects) PluginResults.Add(project);
            pluginTotal=page.Total;
            var start=pageIndex*PluginCatalog.PageSize;
            PluginSearchNote=page.Projects.Count==0?AddonText("None"):$"{start+1}–{start+page.Projects.Count} / {page.Total:N0}";
        }
        catch(Exception e) {if(!source.IsCancellationRequested)PluginSearchNote=e is OperationCanceledException?UiText.Current["PlRetry"]:e.Message;}
        finally {if(pluginSearch==source){pluginSearch=null;pluginLoading=false;NotifyPluginPages();}}
    }
}
