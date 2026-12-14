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
    private readonly Dictionary<string,string> conversations = [];
    public bool Incoming => call is { Caller: false, Active: false };
    public bool HasCall => call != null;
    public bool SignedIn => social.Connected;
    public AsyncCommand LogoutSocial { get; private set; } = null!;
    private string? Conversation => SendToGroup ? SelectedGroup : SelectedFriend?.Id;
    public string ChatTitle => SendToGroup ? "Групповой чат" : SelectedFriend?.Name ?? "Личные сообщения";

    private void ShowConversation()
    {
        Chat = Conversation is { } id ? conversations.GetValueOrDefault(id, "История доступна до выхода из аккаунта.") : "Выберите друга или группу.";
        this.RaisePropertyChanged(nameof(ChatTitle));
    }
    private void ClearConversations()
    {
        CallHistory.Clear(); conversations.Clear(); Friends.Clear(); Groups.Clear();
        SelectedFriend = null; SelectedGroup = null; SendToGroup = false;
        FriendName = ""; MessageText = ""; this.RaisePropertyChanged(nameof(MessageText));
        FriendActionStatus = "";
        ShowConversation();
    }
    private void AccountChanged()
    {
        _ = RefreshWalletAsync();
        this.RaisePropertyChanged(nameof(SignedIn));
        this.RaisePropertyChanged(nameof(SocialIdentity));
        this.RaisePropertyChanged(nameof(SocialScope));
    }
    private void InitializeConversations()
    {
        LogoutSocial = SocialCommand(LogoutAsync);
        RetryLogin = SocialCommand(RestoreLoginAsync);
        ForgetLogin = SocialCommand(LogoutAsync);
        social.Message += message => {
            var session = social.Session;
            Dispatcher.UIThread.Post(() => {
                if (session == null || session != social.Session || disposed) return;
                var group = message.Target.StartsWith("group:", StringComparison.Ordinal);
                var id = group || message.From == session.Id ? message.Target : message.From;
                var log = conversations.GetValueOrDefault(id, "") + $"\n[{message.At.ToLocalTime():HH:mm}] {message.Name}: {message.Text}";
                conversations[id] = log.Length > 60000 ? log[^50000..] : log;
                if (group && !Groups.Contains(id)) Groups.Add(id);
                if (Conversation == id) ShowConversation();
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
            if (call != null) _ = FinishCallAsync("Связь потеряна", false);
            AccountChanged();
        });
    }
    private void SetCall(CallState? value, string status)
    {
        call = value; VoiceStatus = status;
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
