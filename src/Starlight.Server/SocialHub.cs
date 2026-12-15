using Microsoft.AspNetCore.SignalR;
using Starlight.Domain;

namespace Starlight.Server;

public sealed class SocialHub(SocialStore store, RelayRooms rooms, NatMediator nat, VoiceCalls calls, ChatStore chats) : Hub
{
    private string Id => Context.UserIdentifier ?? throw new HubException("Требуется авторизация.");
    public override async Task OnConnectedAsync()
    {
        await Groups.AddToGroupAsync(Context.ConnectionId, Id); calls.Connect(Id, Context.ConnectionId); await NotifyAsync(); await base.OnConnectedAsync();
    }
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (calls.Disconnect(Id, Context.ConnectionId)) rooms.RemoveOwner(Id);
        await calls.End(Id, Context.ConnectionId); await NotifyAsync(); await base.OnDisconnectedAsync(exception);
    }
    public Friend[] Friends()
    {
        var user = store.Get(Id);
        return user.Friends.Select(id => { var u = store.Get(id); var p = store.Online.GetValueOrDefault(id); return new Friend(id, u.Name, p?.Status ?? "Не в сети", p?.Room, Minecraft: p?.Minecraft); })
            .Concat(user.Requests.Where(id => !user.Friends.Contains(id)).Select(id => new Friend(id, store.Get(id).Name, "Входящая заявка · нажмите «Принять»", null, true)))
            .Concat(store.Outgoing(Id).Where(u => !user.Requests.Contains(u.Id)).Select(u => new Friend(u.Id, u.Name, "Заявка отправлена · ожидает ответа", null, false, true))).ToArray();
    }
    public async Task RequestFriend(string name) { var other = await store.RequestAsync(Id, name); await Clients.Groups(Id, other).SendAsync("FriendsChanged"); }
    public SocialUser[] SearchUsers(string prefix) => store.Search(Id, prefix);
    public async Task AcceptFriend(string other) { await store.AcceptAsync(Id, other); await Clients.Groups(Id, other).SendAsync("FriendsChanged"); }
    public async Task RemoveFriend(string other) { await store.RemoveAsync(Id, other); await calls.End(Id, null, removed: other); await Clients.Groups(Id, other).SendAsync("FriendsChanged"); }
    public async Task SetPresence(Presence presence)
    {
        if (presence.Minecraft != null && !System.Text.RegularExpressions.Regex.IsMatch(presence.Minecraft, @"^[0-9]+(\.[0-9]+){1,3}$") ) throw new HubException("Некорректная версия игры.");
        if (presence.Status.Length > 100) throw new HubException("Слишком длинный статус.");
        if (presence.Room != null && !rooms.IsOwner(presence.Room, Id)) throw new HubException("Комната не принадлежит вам.");
        store.Online[Id] = presence; await NotifyAsync();
    }
    public async Task SendMessage(string target, string text)
    {
        var (message, recipients) = await chats.AppendAsync(Id, target, text);
        await Clients.Groups(recipients).SendAsync("Message", message);
    }
    public Task<ChatMessage[]> History(string target, long before) => chats.HistoryAsync(Id,target,before);
    public Task<SocialUser[]> Members(string id) => chats.MembersAsync(Id,id);
    public Task<ChatSpace[]> Spaces() => chats.ListAsync(Id);
    private async Task<string> ChangeAsync(string? id,string title,bool clan,string[] friends,bool leave=false)
    {
        var (space, notify)=await chats.ChangeAsync(Id,id,title,clan,friends,leave);
        await Clients.Groups(notify).SendAsync("GroupCreated",space.Id);
        return space.Id;
    }
    public Task<string> CreateGroup(string[] friends) => ChangeAsync(null,"Группа",false,friends);
    public Task<string> CreateSpace(string title, bool clan) => ChangeAsync(null,title,clan,[]);
    public Task<string> AddMember(string id,string friend) => ChangeAsync(id,"",false,[friend]);
    public Task<string> LeaveSpace(string id) => ChangeAsync(id,"",false,[],true);
    public string HostRoom() => rooms.Create(Id);
    public void SetRoomPack(string room, SharedPack pack) => rooms.SetPack(room, Id, pack);
    public SharedPack? GetRoomPack(string room) => rooms.GetPack(room, Id, store);
    public string[] ExchangeCandidates(string room, string stream, string[] candidates) => rooms.ExchangeCandidates(room, stream, Id, candidates, store);
    public async Task OpenPackTunnel(string room, string stream, string secret)
    {
        if (rooms.GetPack(room, Id, store) == null) throw new HubException("Сборка не опубликована.");
        await OpenTunnelCore(room, stream, secret, "OpenPackTunnel");
    }
    public void CloseRoom(string room) { if (!rooms.IsOwner(room, Id)) throw new HubException("Нет доступа."); rooms.RemoveOwner(Id); }
    public async Task OpenTunnel(string room, string stream, string secret)
        => await OpenTunnelCore(room, stream, secret, "OpenTunnel");
    private async Task OpenTunnelCore(string room, string stream, string secret, string method)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(secret, "^[A-F0-9]{64}$")) throw new HubException("Неверный ключ соединения.");
        var owner = rooms.Authorize(room, Id, store);
        nat.Allow(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Convert.FromHexString(secret))));
        rooms.Reserve(room, stream, Id); await Clients.Group(owner).SendAsync(method, room, stream, secret);
    }
    public void EnableCalls() => calls.Connect(Id, Context.ConnectionId, true);
    public async Task StartCall(string target, string id, string secret)
    {
        if (secret is not { Length: 64 } || !secret.All(Uri.IsHexDigit)) throw new HubException("Неверный ключ вызова.");
        var call = calls.Begin(Id, Context.ConnectionId, target, id);
        await Clients.Client(call.To).SendAsync("IncomingCall", store.Get(Id).Name, id, secret);
    }
    public Task AnswerCall(string id) => Clients.Clients(calls.Accept(Id, Context.ConnectionId, id).Connections).SendAsync("CallAccepted", id);
    public Task EndCall(string id) => calls.End(Id, Context.ConnectionId, id);
    public Task SendVoice(string id, byte[] packet) =>
        packet is { Length: >= 29 and <= 1500 } && calls.Peer(Id, Context.ConnectionId, id) is { } peer
            ? Clients.Client(peer).SendAsync("VoiceFrame", id, packet) : Task.CompletedTask;
    public Task SendScreen(string id, byte[] packet)
    {
        if (packet is not { Length: 0 or (>= 29 and <= 115000) } || calls.Peer(Id, Context.ConnectionId, id) is not { } peer)
            return Task.CompletedTask;
        var now = Environment.TickCount64;
        if (packet.Length > 0 && Context.Items["lastFrame"] is long last && now - last < 180)
            return Task.CompletedTask;
        Context.Items["lastFrame"] = now;
        return Clients.Client(peer).SendAsync("ScreenFrame", id, packet);
    }
    public async Task VoiceOffer(string target, string endpoint, string secret)
    {
        if (!store.AreFriends(Id, target) || endpoint.Length > 128 || secret.Length > 128) throw new HubException("Недопустимый вызов.");
        if (!System.Text.RegularExpressions.Regex.IsMatch(secret, "^[A-F0-9]{64}$")) throw new HubException("Неверный ключ вызова.");
        nat.Allow(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Convert.FromHexString(secret))));
        await Clients.Group(target).SendAsync("VoiceOffer", Id, endpoint, secret);
    }
    private Task NotifyAsync() => Clients.Groups(store.Get(Id).Friends.ToArray()).SendAsync("FriendsChanged");
}
