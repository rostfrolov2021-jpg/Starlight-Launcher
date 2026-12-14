using Microsoft.AspNetCore.SignalR;
using Starlight.Domain;

namespace Starlight.Server;

// Pin both legs to the actual devices. A second login must not receive another device's audio.
public sealed class VoiceCalls(IHubContext<SocialHub> hub, SocialStore store) : BackgroundService
{
    private readonly object gate = new();
    private readonly Dictionary<string, Dictionary<string, bool>> devices = [];
    private readonly Dictionary<string, Call> active = [];
    public sealed record Call(string Id, string Caller, string From, string Friend, string To)
    {
        public DateTimeOffset Expires { get; } = DateTimeOffset.UtcNow.AddSeconds(45);
        public bool Accepted { get; set; }
        public string[] Connections => [From, To];
    }
    public void Connect(string user, string connection, bool ready = false)
    {
        lock (gate)
        {
            if (!devices.TryGetValue(user, out var list))
            {
                devices[user] = list = [];
                store.Online[user] = new Presence("В сети");
            }
            list[connection] = ready;
        }
    }
    public bool Disconnect(string user, string connection)
    {
        lock (gate)
        {
            if (!devices.TryGetValue(user, out var list) || !list.Remove(connection) || list.Count != 0) return false;
            devices.Remove(user);
            store.Online.TryRemove(user, out _);
            return true;
        }
    }
    public Call Begin(string user, string from, string target, string id)
    {
        lock (gate)
        {
            if (user == target || !store.AreFriends(user, target) || !Guid.TryParseExact(id, "N", out _))
                throw new HubException("Звонить можно только друзьям.");
            if (!devices.TryGetValue(target, out var list)) throw new HubException("Друг сейчас не в сети.");
            var to = list.LastOrDefault(x => x.Value).Key ?? throw new HubException("Другу нужно обновить лаунчер для звонков.");
            if (active.ContainsKey(user) || active.ContainsKey(target)) throw new HubException("Линия занята.");
            return active[user] = active[target] = new Call(id, user, from, target, to);
        }
    }
    public Call Accept(string user, string connection, string id)
    {
        lock (gate)
        {
            if (!active.TryGetValue(user, out var call) || call.To != connection || call.Id != id || call.Accepted || call.Expires <= DateTimeOffset.UtcNow)
                throw new HubException("Вызов уже недоступен.");
            call.Accepted = true;
            return call;
        }
    }
    public string? Peer(string user, string connection, string id)
    {
        lock (gate)
        {
            if (!active.TryGetValue(user, out var call) || call.Id != id || !call.Accepted) return null;
            return connection == call.From ? call.To : connection == call.To ? call.From : null;
        }
    }
    public Task End(string user, string? connection, string? id = null, string? removed = null, bool expired = false)
    {
        Call? call;
        lock (gate)
        {
            if (!active.TryGetValue(user, out call) || (id != null && call.Id != id)
                || (connection != null && connection != call.From && connection != call.To)
                || (removed != null && removed != call.Caller && removed != call.Friend)
                || (expired && (call.Accepted || call.Expires > DateTimeOffset.UtcNow))) return Task.CompletedTask;
            active.Remove(call.Caller);
            active.Remove(call.Friend);
        }
        var reason = removed != null ? "Вызов завершён" : call.Accepted
            ? (id == null ? "Связь прервана" : "Разговор завершён")
            : expired ? "Нет ответа"
            : id == null ? "Связь прервана"
            : user == call.Caller ? "Вызов отменён" : "Вызов отклонён";
        return hub.Clients.Clients(call.Connections).SendAsync("CallEnded", call.Id, reason);
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            Call[] pending;
            lock (gate) pending = active.Values.Where(c => !c.Accepted && c.Expires <= DateTimeOffset.UtcNow).Distinct().ToArray();
            foreach (var c in pending) await End(c.Caller, null, c.Id, expired: true);
        }
    }
}
