using Microsoft.AspNetCore.SignalR;
using System.Globalization;
using System.Text.Json;
using Starlight.Domain;

namespace Starlight.Server;

// Separate append-only history: saving an account never rewrites its messages.
public sealed class ChatStore(AccountStorage storage, SocialStore users)
{
    private sealed record Room(string Id, string Title, bool Clan, string Owner, string[] Members)
    {
        public ChatSpace Summary() => new(Id, Title, Clan, Owner, Members.Length);
    }
    private readonly SemaphoreSlim gate = new(1);
    private readonly Dictionary<string, Room> rooms = [];
    private string RoomFile(string id) => Path.Combine(storage.ChatDirectory, id[6..] + ".room");
    private static async Task SaveFileAsync(string path, string json)
    {
        await File.WriteAllTextAsync(path + ".tmp", json);
        File.Move(path + ".tmp", path, true);
    }

    public async Task InitializeAsync()
    {
        void Load(string json)
        {
            var room = JsonSerializer.Deserialize<Room>(json)!;
            rooms.Add(room.Id, room);
        }
        if (storage.ChatDatabase is { } db)
        {
            await using var create = db.CreateCommand("""
                CREATE TABLE IF NOT EXISTS starlight_spaces (id text PRIMARY KEY, body text NOT NULL);
                CREATE TABLE IF NOT EXISTS starlight_messages (seq bigserial PRIMARY KEY, channel text NOT NULL, body text NOT NULL);
                CREATE INDEX IF NOT EXISTS starlight_thread ON starlight_messages(channel, seq DESC);
                """);
            await create.ExecuteNonQueryAsync();
            await using var fetch = db.CreateCommand("SELECT body FROM starlight_spaces");
            await using var reader = await fetch.ExecuteReaderAsync();
            while (await reader.ReadAsync()) Load(reader.GetString(0));
        }
        else
        {
            Directory.CreateDirectory(storage.ChatDirectory);
            foreach (var file in Directory.EnumerateFiles(storage.ChatDirectory,"*.room")) Load(await File.ReadAllTextAsync(file));
        }
    }

    private async Task SaveRoomAsync(Room room)
    {
        var json = JsonSerializer.Serialize(room);
        if (storage.ChatDatabase is { } db)
        {
            await using var cmd = db.CreateCommand("INSERT INTO starlight_spaces(id,body) VALUES ($1,$2) ON CONFLICT(id) DO UPDATE SET body=excluded.body");
            cmd.Parameters.AddWithValue(room.Id);
            cmd.Parameters.AddWithValue(json);
            await cmd.ExecuteNonQueryAsync();
        }
        else await SaveFileAsync(RoomFile(room.Id), json);
        rooms[room.Id] = room;
    }

    public async Task<ChatSpace[]> ListAsync(string user)
    {
        await gate.WaitAsync();
        try { return rooms.Values.Where(r=>r.Members.Contains(user)).Select(r=>r.Summary()).OrderBy(r=>r.Title).ToArray(); }
        finally { gate.Release(); }
    }

    public async Task<SocialUser[]> MembersAsync(string user, string id)
    {
        await gate.WaitAsync();
        try
        {
            return Member(id,user).Members.Select(x=>new SocialUser(x,users.Get(x).Name)).ToArray();
        }
        finally { gate.Release(); }
    }

    private Room Member(string id, string user) =>
        rooms.TryGetValue(id, out var room) && room.Members.Contains(user) ? room : throw new HubException("Нет доступа к чату.");

    public async Task<(ChatSpace Space, string[] Notify)> ChangeAsync(string user, string? id, string title, bool clan, string[] friends, bool leave = false)
    {
        await gate.WaitAsync();
        try
        {
            Room room;
            if (id == null)
            {
                if (string.IsNullOrWhiteSpace(title) || title.Length > 48 || title.Any(char.IsControl))
                    throw new HubException("Укажите название до 48 символов.");
                room = new("group:" + Guid.NewGuid().ToString("N"), title.Trim(), clan, user, [user]);
            }
            else room = Member(id,user);
            var notify = room.Members;
            if (leave)
            {
                var members = room.Members.Where(x=>x!=user).ToArray();
                room = room with { Members = members, Owner = room.Owner == user ? members.FirstOrDefault() ?? "" : room.Owner };
            }
            else
            {
                if (room.Owner != user) throw new HubException("Добавлять друзей может только владелец.");
                if (friends == null || friends.Any(x=>string.IsNullOrEmpty(x) || !users.AreFriends(user,x)))
                    throw new HubException("Можно добавлять только друзей.");
                var members = room.Members.Union(friends).ToArray();
                if (!room.Clan && members.Length > 4) throw new HubException("В группе до четырёх человек вместе с владельцем.");
                if (id != null && members.Length == room.Members.Length) throw new HubException("Этот друг уже в чате.");
                room = room with { Members = members };
                notify = members;
            }
            await SaveRoomAsync(room);
            return (room.Summary(), notify);
        }
        finally { gate.Release(); }
    }

    private (string Channel,string[] Targets) Resolve(string user, string target)
    {
        if (string.IsNullOrEmpty(target)) throw new HubException("Выберите чат.");
        if (target.StartsWith("group:",StringComparison.Ordinal)) return (target[6..], Member(target,user).Members);
        if (!Guid.TryParseExact(target,"N",out _) || !users.AreFriends(user,target)) throw new HubException("Сначала добавьте пользователя в друзья.");
        return (string.CompareOrdinal(user,target)<0 ? user+"-"+target : target+"-"+user, [user, target]);
    }

    public async Task<(ChatMessage Message, string[] Recipients)> AppendAsync(string user, string target, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4000) throw new HubException("Сообщение должно содержать от 1 до 4000 символов.");
        await gate.WaitAsync();
        try
        {
            var (channel, recipients) = Resolve(user,target);
            var message = new ChatMessage(user,users.Get(user).Name,target,text.Trim(),DateTimeOffset.UtcNow);
            long seq;
            if (storage.ChatDatabase is { } db)
            {
                await using var insert = db.CreateCommand("INSERT INTO starlight_messages(channel,body) VALUES ($1,$2) RETURNING seq");
                insert.Parameters.AddWithValue(channel);
                insert.Parameters.AddWithValue(JsonSerializer.Serialize(message));
                seq = (long)(await insert.ExecuteScalarAsync())!;
            }
            else
            {
                var dir = Directory.CreateDirectory(Path.Combine(storage.ChatDirectory,channel)).FullName;
                seq = Directory.EnumerateFiles(dir,"*.msg").Select(f => long.Parse(Path.GetFileNameWithoutExtension(f),CultureInfo.InvariantCulture)).DefaultIfEmpty().Max()+1;
                await SaveFileAsync(Path.Combine(dir,$"{seq:D19}.msg"),JsonSerializer.Serialize(message with {Sequence=seq}));
            }
            return (message with { Sequence=seq }, recipients);
        }
        finally { gate.Release(); }
    }

    public async Task<ChatMessage[]> HistoryAsync(string user, string target, long before)
    {
        await gate.WaitAsync();
        try
        {
            var (channel, _) = Resolve(user,target);
            var result = new List<ChatMessage>();
            if (before <= 0) before = long.MaxValue;
            if (storage.ChatDatabase is { } db)
            {
                await using var get = db.CreateCommand("SELECT seq, body FROM starlight_messages WHERE channel=$1 AND seq<$2 ORDER BY seq DESC LIMIT 40");
                get.Parameters.AddWithValue(channel);
                get.Parameters.AddWithValue(before);
                await using var reader = await get.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    result.Add(JsonSerializer.Deserialize<ChatMessage>(reader.GetString(1))! with {Sequence=reader.GetInt64(0)});
            }
            else
            {
                var dir=Path.Combine(storage.ChatDirectory,channel);
                if (Directory.Exists(dir))
                    foreach (var file in Directory.EnumerateFiles(dir,"*.msg").Where(f => long.Parse(Path.GetFileNameWithoutExtension(f),CultureInfo.InvariantCulture)<before).OrderDescending().Take(40))
                        result.Add(JsonSerializer.Deserialize<ChatMessage>(await File.ReadAllTextAsync(file))!);
            }
            result.Reverse();
            return result.ToArray();
        }
        finally { gate.Release(); }
    }
}
