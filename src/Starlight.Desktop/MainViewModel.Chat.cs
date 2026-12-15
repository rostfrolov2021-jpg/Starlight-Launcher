using Microsoft.AspNetCore.SignalR.Client;
using ReactiveUI;
using Starlight.Domain;
using Starlight.Infrastructure;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    private readonly Stack<long> pageTrail = [];
    private long currentPage;
    private readonly SortedDictionary<long,ChatMessage> messages = [];
    private SocialSession? chatUser;
    private ChatSpace[] spaces = [], groups = [];
    private ChatSpace? selectedGroup;
    private Friend? invitee;
    private readonly Dictionary<string,string> drafts = [];
    private string? thread;
    private string memberNames = "";
    private int memberRevision;
    public string MemberNames { get=>memberNames; private set=>this.RaiseAndSetIfChanged(ref memberNames,value); }
    private async Task ShowMembersAsync(ChatSpace? space)
    {
        int rev=++memberRevision;
        var session=social.Session;
        MemberNames="";
        if (space==null || !SignedIn || disposed) return;
        try
        {
            var members=await social.RequireHub().InvokeAsync<SocialUser[]>("Members",space.Id,lifetime.Token);
            if (rev==memberRevision && session==social.Session && !disposed)
                MemberNames=string.Join(", ",members.Select(x => (x.Id==space.Owner ? "★ " : "")+x.Name));
        }
        catch (Exception e) { if (rev==memberRevision && session==social.Session && !disposed) FriendActionStatus=SocialClient.FriendlyError(e); }
    }
    private string spaceName = "";
    private int chatTab, chatRevision, spaceRevision;
    private bool changingFriends, browsingPast, earlier;
    private string? Conversation => SendToGroup ? SelectedGroup?.Id : SelectedFriend is {Pending:false, Outgoing:false} f ? f.Id : null;
    public string ChatTitle => SendToGroup ? SelectedGroup?.Title ?? UiText.Current[ChatTab==2 ? "Clans" : "GroupTab"] : SelectedFriend?.Name ?? UiText.Current["DirectTab"];
    public bool SendToGroup => ChatTab != 0;
    public bool IsDirect => ChatTab == 0;
    public bool OwnSpace => SelectedGroup != null && SelectedGroup.Owner == social.Session?.Id;
    public bool HasSpace => SelectedGroup != null;
    public string LimitText => UiText.Current[ChatTab==2 ? "ClanLimit" : "GroupLimit"];
    public string SpaceName { get => spaceName; set => this.RaiseAndSetIfChanged(ref spaceName,value); }
    public Friend[] ChatFriends => Friends.Where(f=>!f.Pending && !f.Outgoing).ToArray();
    public Friend? Invitee { get=>invitee; set=>this.RaiseAndSetIfChanged(ref invitee,value); }
    public ChatSpace[] Groups { get=>groups; private set=>this.RaiseAndSetIfChanged(ref groups,value); }
    public ChatSpace? SelectedGroup
    {
        get=>selectedGroup;
        set
        {
            var previous=selectedGroup;
            this.RaiseAndSetIfChanged(ref selectedGroup,value);
            if (previous?.Id!=value?.Id) Invitee=null;
            if (previous!=value) _=ShowMembersAsync(value);
            this.RaisePropertyChanged(nameof(OwnSpace)); this.RaisePropertyChanged(nameof(HasSpace));
            ShowConversation();
        }
    }
    public int ChatTab
    {
        get=>chatTab;
        set
        {
            if (value < 0 || value == chatTab) return;
            this.RaiseAndSetIfChanged(ref chatTab,value);
            this.RaisePropertyChanged(nameof(IsDirect)); this.RaisePropertyChanged(nameof(SendToGroup));
            this.RaisePropertyChanged(nameof(LimitText));
            FilterSpaces(null);
        }
    }
    public bool HasOlder { get=>earlier; private set=>this.RaiseAndSetIfChanged(ref earlier,value); }
    public bool ViewingOlder { get=>browsingPast; private set=>this.RaiseAndSetIfChanged(ref browsingPast,value); }
    public AsyncCommand EarlierMessages { get; private set; } = null!;
    public AsyncCommand LatestMessages { get; private set; } = null!;
    public AsyncCommand InviteToSpace { get; private set; } = null!;
    public AsyncCommand LeaveSpace { get; private set; } = null!;

    private void InitializeChat()
    {
        EarlierMessages = new(()=>LoadPageAsync(messages.Keys.FirstOrDefault()));
        LatestMessages = new(()=>LoadPageAsync(pageTrail.TryPeek(out var cursor) ? cursor : 0, true));
        InviteToSpace = SocialCommand(async ct => {
            if (!OwnSpace || Invitee == null) throw new InvalidOperationException(UiText.Current["ChooseMember"]);
            var id=SelectedGroup!.Id;
            await social.RequireHub().InvokeAsync("AddMember",id,Invitee.Id,ct);
            await LoadSpacesAsync(id); Invitee = null;
            FriendActionStatus = UiText.Current["MemberAdded"];
        });
        LeaveSpace = SocialCommand(async ct => {
            if (SelectedGroup is not { } space || ConfirmMultiplayer == null ||
                !await ConfirmMultiplayer(UiText.Current["LeaveChat"],space.Title + "\n" + UiText.Current["LeaveNote"])) return;
            await social.RequireHub().InvokeAsync("LeaveSpace",space.Id,ct);
            await LoadSpacesAsync();
        });
    }
    private async Task CreateSpaceAsync(CancellationToken ct)
    {
        var id=await social.RequireHub().InvokeAsync<string>("CreateSpace",SpaceName.Trim(),ChatTab==2,ct);
        SpaceName = "";
        await LoadSpacesAsync(id);
    }
    private void FilterSpaces(string? id)
    {
        var filtered = spaces.Where(g=>g.Clan==(ChatTab==2)).ToArray();
        if (!Groups.SequenceEqual(filtered)) Groups=filtered;
        SelectedGroup = SendToGroup ? Groups.FirstOrDefault(g=>g.Id==id) ?? Groups.FirstOrDefault() : null;
    }
    private async Task LoadSpacesAsync(string? choose=null)
    {
        if (!SignedIn || disposed) return;
        var session=social.Session; var rev=++spaceRevision;
        try
        {
            var list=await social.RequireHub().InvokeAsync<ChatSpace[]>("Spaces",lifetime.Token);
            if (rev!=spaceRevision || session!=social.Session || disposed) return;
            spaces=list;
            var previous=SelectedGroup;
            FilterSpaces(choose ?? previous?.Id);
            if (previous!=null && SelectedGroup==previous) _=ShowMembersAsync(previous);
        }
        catch (Exception e) { if (session==social.Session && !disposed) FriendActionStatus=SocialClient.FriendlyError(e); }
    }
    private void ShowConversation()
    {
        if (changingFriends) return;
        this.RaisePropertyChanged(nameof(ChatTitle));
        var target=Conversation;
        if (thread==target && target!=null) return;
        if (thread!=null && MessageText.Length>0) drafts[thread]=MessageText;
        MessageText=target!=null && drafts.Remove(target,out var text) ? text : "";
        thread=target; pageTrail.Clear(); currentPage=0; chatRevision++; messages.Clear(); HasOlder=ViewingOlder=false;
        Chat=target==null ? UiText.Current["ChooseChat"] : UiText.Current["ChatLoading"];
        if (target!=null && SignedIn) _=LoadPageAsync(0);
    }
    private async Task LoadPageAsync(long before, bool newer=false)
    {
        if (thread is not { } id || !SignedIn || disposed) return;
        var revision=++chatRevision; var session=social.Session;
        try
        {
            var page=await social.RequireHub().InvokeAsync<ChatMessage[]>("History",id,before,lifetime.Token);
            if (disposed || session!=social.Session || thread!=id || revision!=chatRevision) return;
            if (before!=0 && page.Length==0) { HasOlder=false; return; }
            if (newer && pageTrail.Count>0) pageTrail.Pop();
            else if (before!=0) pageTrail.Push(currentPage);
            if (before==0) pageTrail.Clear();
            currentPage=before;
            if (before!=0 || ViewingOlder) messages.Clear();
            ViewingOlder=before!=0; HasOlder=page.Length==40;
            foreach(var item in page) messages[item.Sequence]=item;
            RenderMessages();
        }
        catch (Exception e)
        {
            if (revision==chatRevision && session==social.Session && !disposed)
            {
                Chat=UiText.Current["HistoryError"]; ViewingOlder=true;
                FriendActionStatus=SocialClient.FriendlyError(e);
            }
        }
    }
    private void RenderMessages()
    {
        while (messages.Count>80) { messages.Remove(messages.Keys.First()); HasOlder=true; }
        Chat=messages.Count==0 ? UiText.Current["NoMessages"] :
            string.Join("\n",messages.Values.Select(m=>$"[{m.At.ToLocalTime():dd.MM.yy HH:mm}] {m.Name}: {m.Text}"));
    }
}
