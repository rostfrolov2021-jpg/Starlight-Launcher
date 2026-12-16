using Avalonia.Threading;
using ReactiveUI;
using Microsoft.AspNetCore.SignalR.Client;
using Starlight.Infrastructure;
using Starlight.Domain;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    private sealed record CallState(string Id, string Key, string Name, bool Caller, bool Active = false)
    {
        public DateTimeOffset Started { get; } = DateTimeOffset.UtcNow;
        public DateTimeOffset? Answered { get; init; }
    }
    private CallState? call;
    public bool Incoming => call is { Caller: false, Active: false };
    public bool HasCall => call != null;
    public bool SignedIn => social.Connected;
    public AsyncCommand LogoutSocial { get; private set; } = null!;
    private void ClearConversations()
    {
        thread = null; chatRevision++; spaceRevision++; memberRevision++;
        CallHistory.Clear(); Friends.Clear(); drafts.Clear(); MemberNames="";
        spaces = []; Groups = []; messages.Clear(); Chat = ""; chatUser = null;
        SelectedFriend = null; SelectedGroup = null; ChatTab = 0; Invitee = null; SpaceName = "";
        FriendName = ""; MessageText = ""; this.RaisePropertyChanged(nameof(MessageText));
        FriendActionStatus = "";
        ShowConversation();
    }
    private void AccountChanged()
    {
        if(mailAccount!=social.Session?.Id) { mailAccount=social.Session?.Id; ClearMail(); }
        _ = RefreshWalletAsync();
        if (SignedIn && social.Session != chatUser)
        {
            if (thread!=null && MessageText.Length>0) drafts[thread]=MessageText;
            chatUser = social.Session; thread = null;
            _ = LoadSpacesAsync(); ShowConversation();
        }
        this.RaisePropertyChanged(nameof(SignedIn));
        this.RaisePropertyChanged(nameof(SocialIdentity));
        this.RaisePropertyChanged(nameof(SocialScope));
    }
    private void InitializeConversations()
    {
        InitializeChat();
        LogoutSocial = SocialCommand(LogoutAsync);
        RetryLogin = SocialCommand(RestoreLoginAsync);
        ForgetLogin = SocialCommand(LogoutAsync);
        social.Message += message => {
            var session = social.Session;
            Dispatcher.UIThread.Post(() => {
                if (session == null || session != social.Session || disposed) return;
                var group = message.Target.StartsWith("group:", StringComparison.Ordinal);
                var id = group || message.From == session.Id ? message.Target : message.From;
                if (thread == id && !browsingPast)
                {
                    messages[message.Sequence == 0 ? DateTime.UtcNow.Ticks : message.Sequence] = message;
                    RenderMessages();
                }
                if (message.From != session.Id && (!IsSocial || Conversation != id))
                    Status = FriendActionStatus = "Новое сообщение от " + message.Name + (group ? " в группе" : "");
            });
        };
        social.IncomingCall += (name,id,key) => Dispatcher.UIThread.Post(() => {
            if (!SignedIn || disposed) return;
            if (call != null) RecordCall(call,"Вызов завершён");
            SetCall(new(id,key,name,false), "Входящий звонок · " + name);
        });
        social.CallAccepted += id => Dispatcher.UIThread.Post(() => {
            if (!SignedIn || disposed || call == null || call.Id != id || call.Active) return;
            SetCall(call with { Active = true, Answered = DateTimeOffset.UtcNow }, "Разговор · " + call.Name);
            voice.Start(social.RequireHub(), id, call!.Key, call.Caller);
        });
        social.CallEnded += (id,reason) => Dispatcher.UIThread.Post(() => { if (call?.Id == id) _ = FinishCallAsync(reason, false); });
        voice.Failed += (id,error) => Dispatcher.UIThread.Post(() => { if (call?.Id == id) _ = FinishCallAsync(error, true); });
        social.ConnectionLost += () => Dispatcher.UIThread.Post(() => {
            chatUser = null; chatRevision++;
            if (call != null) _ = FinishCallAsync("Связь потеряна", false);
            AccountChanged();
        });
    }
    internal event Action? CallChanged;
    internal string PeerName => call?.Name ?? "";
    internal DateTimeOffset? Answered => call?.Answered;
    internal bool Speaking => voice.LocalSpeaking;
    internal bool PeerSpeaking => voice.RemoteSpeaking;
    internal ScreenSession? Screen { get; private set; }
    private void SetCall(CallState? value, string status)
    {
        Screen?.Dispose();
        Screen = value is { Active:true } ? new ScreenSession(social.RequireHub(), value.Id, value.Key) : null;
        call = value; VoiceStatus = status;
        CallChanged?.Invoke();
        this.RaisePropertyChanged(nameof(Incoming)); this.RaisePropertyChanged(nameof(HasCall));
    }
    private async Task StartCallAsync(CancellationToken ct)
    {
        if (HasCall) return;
        var friend = RequireFriend();
        var outgoing = new CallState(Guid.NewGuid().ToString("N"), VoiceService.NewSecret(), friend.Name, true);
        SetCall(outgoing, "Вызываем · " + friend.Name);
        try { await social.RequireHub().InvokeAsync("StartCall", friend.Id, outgoing.Id, outgoing.Key, ct); }
        catch (Exception error)
        {
            if (call == outgoing)
            {
                var reason = SocialClient.FriendlyError(error);
                RecordCall(outgoing,reason);
                SetCall(null,reason);
            }
            throw;
        }
    }
    private async Task FinishCallAsync(string reason, bool notify)
    {
        var previous = call;
        if (previous != null)
        {
            if (reason == "Вызов завершён" && !previous.Active)
                reason = previous.Caller ? "Вызов отменён" : "Вызов отклонён";
            if (!previous.Active && !previous.Caller && reason is "Нет ответа" or "Вызов отменён" or "Связь потеряна" or "Связь прервана")
                reason = "Пропущенный вызов";
            RecordCall(previous,reason);
            if (!IsSocial) Status = reason + " · " + previous.Name;
        }
        SetCall(null, reason);
        await voice.DisposeAsync();
        if (notify && previous != null && social.Connected)
        {
            try { await social.RequireHub().InvokeAsync("EndCall", previous.Id, lifetime.Token); }
            catch (Exception e) { VoiceStatus = SocialClient.FriendlyError(e); }
        }
    }
}
