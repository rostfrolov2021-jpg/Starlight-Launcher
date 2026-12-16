using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.Layout;

namespace Starlight.Desktop;

internal sealed class CallWindow : Window
{
    private readonly MainViewModel model;
    private readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private readonly TextBlock status = new() { FontSize=17, FontWeight=FontWeight.SemiBold };
    private readonly TextBlock note = new() { TextWrapping=TextWrapping.Wrap, FontSize=13 };
    private readonly TextBlock me = new(), peer = new();
    private readonly Button mic = new(), speaker = new(), share = new(), watch = new(), confirm = new(), cancel = new();
    private readonly Button accept = new() { Background=Brush.Parse("#267354") };
    private readonly Image viewer = new() { Stretch=Stretch.Uniform };
    private readonly Border selfCard, otherCard;
    private readonly IBrush accent = Brush.Parse("#68EABE"), idle = Brush.Parse("#453758");
    private byte[]? last;
    private Bitmap? bitmap;
    private bool watching, asked, picking;
    private string? pickerError;
    private CaptureSource? selected;
    private readonly Button choose = new();
    private static string L(string key) => UiText.Current[key];
    public CallWindow(MainViewModel model)
    {
        this.model = model;
        Title = "Starlight  ·  " + model.PeerName;
        Width=700; Height=365; MinWidth=500; MinHeight=320;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=Brush.Parse("#181326");
        Foreground=Brushes.White;
        var end = new Button { Background=Brush.Parse("#BA385C"), Command=model.EndCall, Content=L("CallHang") };
        accept.Content=L("CallTake"); accept.Command=model.AcceptCall;
        mic.Click += (_,_) => model.Muted=!model.Muted;
        speaker.Click += (_,_) => model.Deafened=!model.Deafened;
        share.Click += (_,_) => {
            if (model.Screen is not {} screen) return;
            pickerError=null;
            selected=null;
            if (screen.Sharing) screen.Stop(); else asked=true;
            Refresh();
        };
        choose.Content=L("ChooseWindow"); cancel.Content=UiText.T("Отмена");
        choose.Click += async (_,_) => {
            if (model.Screen is not {} screen || picking) return;
            picking=true; selected=null; pickerError=null;
            try
            {
                var source=await CaptureSource.PickAsync(TryGetPlatformHandle()!.Handle);
                if (screen==model.Screen && asked && IsVisible) selected=source;
            }
            catch (Exception) { pickerError=L("PickerFailed"); }
            finally { picking=false; Refresh(); }
        };
        confirm.Click += (_,_) => {
            if (picking || !asked) return;
            if (selected==null) { selected=CaptureSource.Monitor(); pickerError=null; }
            else { model.Screen?.Start(selected); selected=null; asked=false; }
            Refresh();
        };
        cancel.Click += (_,_) => { asked=false; selected=null; pickerError=null; Refresh(); };
        watch.Click += (_,_) => { watching=!watching; Refresh(); };
        selfCard=Participant(me); otherCard=Participant(peer);
        Grid.SetColumn(otherCard,2);
        var cards = new Grid { ColumnDefinitions=new ColumnDefinitions("*,10,*"), Children={selfCard,otherCard} };
        var actions = new WrapPanel();
        foreach (var action in new[]{accept,mic,speaker,share,choose,confirm,cancel,watch,end})
        {
            action.Margin=new Thickness(0,4,7,4);
            action.Padding=new Thickness(12,9);
            actions.Children.Add(action);
        }
        var header = new StackPanel { Spacing=12, Children={status,cards} };
        var footer = new StackPanel { Spacing=6, Children={note,actions} };
        DockPanel.SetDock(header,Dock.Top);
        DockPanel.SetDock(footer,Dock.Bottom);
        viewer.Margin=new Thickness(0,10);
        Content=new DockPanel { Margin=new Thickness(20), Children={header,footer,viewer} };
        pulse.Tick += (_,_) => Refresh();
        Closed += (_,_) => {
            pulse.Stop(); viewer.Source=null; bitmap?.Dispose();
            if (model.HasCall) model.EndCall.Execute(null);
        };
        Refresh();
        pulse.Start();
    }
    private static Border Participant(TextBlock name)
    {
        name.FontSize=17;
        name.TextTrimming=TextTrimming.CharacterEllipsis;
        name.HorizontalAlignment=HorizontalAlignment.Center;
        return new Border { CornerRadius=new CornerRadius(14), BorderThickness=new Thickness(2),
            Background=Brush.Parse("#29203E"), Padding=new Thickness(8,20), Child=name };
    }
    private void Refresh()
    {
        var screen=model.Screen;
        var active=screen!=null;
        status.Text=model.Answered is {} start ? L("CallLive")+"   ·   "+(DateTimeOffset.UtcNow-start).ToString(@"hh\:mm\:ss") :
            L(model.Incoming?"CallIncoming":"CallWaiting")+new string('.',1+(int)((Environment.TickCount64/430)%3));
        me.Text="●  "+L("CallMe"); peer.Text="●  "+model.PeerName;
        selfCard.BorderBrush=me.Foreground=active && model.Speaking?accent:Brushes.LightGray;
        otherCard.BorderBrush=peer.Foreground=active && model.PeerSpeaking?accent:Brushes.LightGray;
        if (me.Foreground!=accent) selfCard.BorderBrush=idle;
        if (peer.Foreground!=accent) otherCard.BorderBrush=idle;
        accept.IsVisible=model.Incoming;
        mic.IsVisible=speaker.IsVisible=active;
        mic.Content=L(model.Muted?"CallUnmute":"CallMute");
        speaker.Content=L(model.Deafened?"CallHear":"CallQuiet");
        share.IsVisible=active && OperatingSystem.IsWindows() && !asked;
        bool sharing=screen?.Sharing==true;
        share.Content=L(sharing?"CallStop":"CallShare");
        share.Background=sharing?Brushes.Crimson:idle;
        choose.IsVisible=confirm.IsVisible=cancel.IsVisible=asked && active;
        if(asked && Height<450) Height=450;
        choose.IsEnabled=confirm.IsEnabled=!picking;
        confirm.Content=L(selected==null?"PrimaryMonitor":"StartShowing");
        var frame=screen?.Latest;
        watch.IsVisible=frame!=null;
        if (frame==null) watching=false;
        watch.Content=L(watching?"CallHide":"CallWatch");
        note.MaxLines=3;
        note.TextTrimming=TextTrimming.CharacterEllipsis;
        note.Text=asked ? pickerError ?? (selected==null ? L("ChooseSource") : L("ShareSelected")+"  ·  "+selected.Name)
            : sharing ? L("SharingNow")+"  ·  "+screen!.SourceName : screen?.Failure ?? (frame!=null ? L("CallShared") : "");
        note.Foreground=sharing || asked ? Brushes.LightSalmon : Brushes.LightGray;
        viewer.IsVisible=watching;
        if (!watching) frame=null;
        if (last==frame) return;
        if (last==null && frame!=null) Height=Math.Min(670,(Screens.ScreenFromWindow(this)?.WorkingArea.Height ?? 800)/RenderScaling-80);
        if (frame==null) Height=365;
        last=frame;
        viewer.Source=null;
        bitmap?.Dispose(); bitmap=null;
        if (frame==null) return;
        try { using var input=new MemoryStream(frame); viewer.Source=bitmap=new Bitmap(input); }
        catch (Exception) { watching=false; }
    }
}
