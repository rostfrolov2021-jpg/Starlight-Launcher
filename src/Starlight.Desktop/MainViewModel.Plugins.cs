using System.Collections.ObjectModel;
using ReactiveUI;
using Starlight.Domain;
using Starlight.Infrastructure;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    private PluginCatalog plugins=null!;
    private CancellationTokenSource? pluginSearch;
    private int pluginPage,pluginTotal,serverTab,pluginTab;
    private bool filterPlugins=true,pluginLoading;
    private string pluginQuery="",pluginNote="",pluginSearchNote="";
    private ModProject? selectedPlugin;
    private LocalMod? installedPlugin;
    public ObservableCollection<ModProject> PluginResults { get; }=[];
    public ObservableCollection<LocalMod> InstalledPlugins { get; }=[];
    public int ServerTab {get=>serverTab;set{this.RaiseAndSetIfChanged(ref serverTab,value);RefreshPlugins();}}
    public int PluginTab {get=>pluginTab;set{this.RaiseAndSetIfChanged(ref pluginTab,value);RefreshPlugins();}}
    public bool SupportsPlugins=>SelectedServer is {} s && PluginCatalog.Loaders(s.Kind).Length!=0;
    public string PluginTarget=>SelectedServer is {} s ? $"{s.Kind} · {s.Version}  /  "+(SupportsPlugins ?
        string.Join(", ",PluginCatalog.Loaders(s.Kind)) : UiText.Current["PlUnsupported"]) : UiText.Current["PlChoose"];
    public bool CompatiblePlugins {get=>filterPlugins;set{this.RaiseAndSetIfChanged(ref filterPlugins,value); RefreshPlugins();}}
    public string PluginQuery {get=>pluginQuery;set=>this.RaiseAndSetIfChanged(ref pluginQuery,value);}
    public ModProject? SelectedPlugin {get=>selectedPlugin;set{this.RaiseAndSetIfChanged(ref selectedPlugin,value);this.RaisePropertyChanged(nameof(HasPluginSelection));this.RaisePropertyChanged(nameof(CanInstallPlugin));}}
    public LocalMod? InstalledPlugin {get=>installedPlugin;set {this.RaiseAndSetIfChanged(ref installedPlugin,value);this.RaisePropertyChanged(nameof(PluginToggleText));this.RaisePropertyChanged(nameof(CanChangePlugin));}}
    public bool HasPluginSelection=>SelectedPlugin!=null;
    public bool CanInstallPlugin=>HasPluginSelection && SupportsPlugins && !SelectedServerRunning;
    public bool CanChangePlugin=>InstalledPlugin!=null && SupportsPlugins && !SelectedServerRunning;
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
            if(SelectedPlugin is {} item) Shell.Open("https://modrinth.com/plugin/"+Uri.EscapeDataString(item.Id));
            return Task.CompletedTask;
        });
        OpenPluginsFolder=Command("plugins",Work.None,_=>{
            if(SelectedServer is {} s && SupportsPlugins) {var folder=plugins.Folder(s);Directory.CreateDirectory(folder);Shell.Open(folder);}
            return Task.CompletedTask;
        });
        InstallPlugin=PluginCommand(async (s,ct)=>{
            var project=SelectedPlugin??throw new InvalidOperationException(UiText.Current["PlSelect"]);
            PluginNote=UiText.Current["PlChecking"];
            var build=await plugins.ResolveAsync(s,project,ct);
            if(SelectedServer!=s)return;
            if(build==null) throw new InvalidOperationException(UiText.Current["PlUnavailable"]);
            var info=$"{project.Name} · {build.Version}\n{build.FileName}\n\n{s.Name} · {s.Kind} {s.Version}\n"+UiText.Current["PlNotice"];
            if(build.Required.Length>0) info+="\n\n"+UiText.Current["PlRequires"]+"\n"+
                string.Join("\n",build.Required.Select(id=>"https://modrinth.com/project/"+id));
            if(ConfirmMultiplayer==null || !await ConfirmMultiplayer(UiText.Current["PlConfirm"],info)) {PluginNote="";return;}
            if(SelectedServer!=s || SelectedServerRunning)return;
            PluginNote=UiText.Current["PlDownloading"];
            await plugins.InstallAsync(s,build,Report(),ct);
            if(SelectedServer==s){PluginTab=1;PluginNote=UiText.Current["PlInstalled"]+" · "+build.FileName;}
        });
        TogglePlugin=PluginCommand((s,_)=>{
            var file=RequirePluginFile();plugins.Toggle(s,file);
            PluginNote=UiText.Current[file.Enabled?"PlOff":"PlOn"]+" · "+file.FileName;
            return Task.CompletedTask;
        });
        RemovePlugin=PluginCommand(async(s,_)=>{
            var file=RequirePluginFile();
            if(ConfirmMultiplayer!=null && await ConfirmMultiplayer(UiText.Current["PlRemoveTitle"],
                s.Name+"\n"+file.FileName+"\n\n"+UiText.Current["PlRemoveNote"]) && SelectedServer==s && !SelectedServerRunning)
            { plugins.Remove(s,file);PluginNote=UiText.Current["PlRemoved"]+" · "+file.FileName; }
        });
    }
    private LocalMod RequirePluginFile()=>InstalledPlugin??throw new InvalidOperationException(UiText.Current["PlSelect"]);
    private AsyncCommand PluginCommand(Func<LocalServer,CancellationToken,Task> run)=>Command("Plugins",Work.Server,async ct=>{
        var s=SelectedServer;
        if(s==null || !SupportsPlugins) {PluginNote=PluginTarget;return;}
        if(SelectedServerRunning) {PluginNote=UiText.Current["PlStop"];return;}
        PluginNote="";
        try {await run(s,ct);if(SelectedServer==s)ScanPlugins();}
        catch(Exception e) {if(SelectedServer==s)PluginNote=e is OperationCanceledException?"":e.Message;throw;}
    });
    private void ScanPlugins()
    {
        InstalledPlugin=null;InstalledPlugins.Clear();
        if(SelectedServer is not {} s || !SupportsPlugins)return;
        try {foreach(var item in plugins.Scan(s)) InstalledPlugins.Add(item);}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) {PluginNote=e.Message;}
    }
    private void RefreshPlugins()
    {
        pluginSearch?.Cancel();
        PluginNote="";PluginSearchNote="";
        this.RaisePropertyChanged(nameof(PluginTarget));this.RaisePropertyChanged(nameof(SupportsPlugins));
        if(plugins==null || !IsServers || ServerTab!=3 || disposed) return;
        if(PluginTab==1 && !SupportsPlugins) {PluginTab=0;return;}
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
            var filter=CompatiblePlugins && SupportsPlugins?SelectedServer:null;
            var page=await plugins.SearchAsync(query,filter,pageIndex,source.Token);
            if(source.IsCancellationRequested)return;
            foreach(var project in page.Projects) PluginResults.Add(project);
            pluginTotal=page.Total;
            var start=pageIndex*PluginCatalog.PageSize;
            PluginSearchNote=page.Projects.Count==0?UiText.Current["PlNone"]:$"{start+1}–{start+page.Projects.Count} / {page.Total:N0}";
        }
        catch(Exception e) {if(!source.IsCancellationRequested)PluginSearchNote=e is OperationCanceledException?UiText.Current["PlRetry"]:e.Message;}
        finally {if(pluginSearch==source){pluginSearch=null;pluginLoading=false;NotifyPluginPages();}}
    }
}
