using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Starlight.Domain;
using Starlight.Server;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 32 * 1024);
builder.Services.AddSingleton<SocialStore>();
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<CodeMailer>();
builder.Services.AddSingleton<ICodeMailer>(sp=>sp.GetRequiredService<CodeMailer>());
builder.Services.AddHostedService(sp=>sp.GetRequiredService<CodeMailer>());
builder.Services.AddHttpClient("codes", c=>c.Timeout=TimeSpan.FromSeconds(25)).RemoveAllLoggers()
    .ConfigurePrimaryHttpMessageHandler(()=>new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false});
builder.Services.AddSingleton<VoiceCalls>();
builder.Services.AddHostedService(s => s.GetRequiredService<VoiceCalls>());
builder.Services.AddCors(o => o.AddPolicy("website", p => p
    .WithOrigins("https://rostfrolov2021-jpg.github.io")
    .WithMethods("GET", "POST").WithHeaders("Content-Type", "Authorization")));
builder.Services.AddSingleton<AccountStorage>();
builder.Services.AddSingleton<ChatStore>();
builder.Services.AddSingleton<RelayRooms>();
builder.Services.AddSingleton<NatMediator>();
builder.Services.AddHostedService(s => s.GetRequiredService<NatMediator>());
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient("catalog", client => { client.Timeout = TimeSpan.FromSeconds(30); client.DefaultRequestHeaders.UserAgent.ParseAdd("StarlightService/1.1"); });
builder.Services.AddSignalR(o => { o.MaximumReceiveMessageSize = 160 * 1024; o.MaximumParallelInvocationsPerClient = 1; });
builder.Services.AddRateLimiter(o => {
    o.RejectionStatusCode = 429;
    o.AddPolicy("catalog", context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 90, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("promo", context => RateLimitPartition.GetFixedWindowLimiter(
        context.RequestServices.GetRequiredService<SocialStore>().Authenticate(WebToken(context.Request))?.Id ?? "guest",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("mail", context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    o.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
var app = builder.Build();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
app.UseCors();
app.UseRateLimiter();
app.Use(async (context, next) => {
    if (context.Request.Path.StartsWithSegments("/auth")) context.Response.Headers.CacheControl = "no-store";
    if (context.Request.Path.StartsWithSegments("/hub") || context.Request.Path.StartsWithSegments("/relay"))
    {
        var token = context.Request.Headers.Authorization.ToString();
        if (token.StartsWith("Bearer ", StringComparison.Ordinal)) token = token[7..];
        var store = app.Services.GetRequiredService<SocialStore>();
        var user = store.Authenticate(token);
        if (user == null) { context.Response.StatusCode = 401; return; }
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id), new Claim(ClaimTypes.Name, user.Name)], "Starlight"));
        await store.ServeStreamAsync(context,user.Id,token,_=>next());
        return;
    }
    await next();
});
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "Starlight" }));
app.MapClientApi();
app.MapWallet();
app.MapPromotions();
app.MapPlayers();
app.MapEmail();
app.MapPost("/auth/register", async (SocialLogin login, SocialStore store) => {
    try { return Results.Ok(await store.RegisterAsync(login)); }
    catch (ArgumentException e) { return Results.BadRequest(new { error = e.Message }); }
}).RequireCors("website").RequireRateLimiting("auth");
app.MapPost("/auth/login", (SocialLogin login, SocialStore store) => store.LoginResultAsync(login)).RequireCors("website").RequireRateLimiting("auth");
static string WebToken(HttpRequest request)
{
    var value = request.Headers.Authorization.ToString();
    return value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? value[7..] : "";
}
app.MapGet("/auth/me", (HttpRequest request, SocialStore store) =>
    store.Authenticate(WebToken(request)) is { } user ? Results.Ok(new { user.Id, user.Name, emailLinked=user.EmailDigest!=null, canGrant=SocialStore.CanGrant(user) }) : Results.Unauthorized()
).RequireCors("website");
app.MapPost("/auth/logout", (HttpRequest request, SocialStore store) => {
    store.Revoke(WebToken(request));
    return Results.NoContent();
}).RequireCors("website");
app.MapPost("/auth/device", async (HttpRequest request, SocialStore store) =>
    await store.RememberAsync(WebToken(request)) is {} ticket ? Results.Ok(ticket) : Results.Unauthorized());
app.MapPost("/auth/resume", async (HttpRequest request, SocialStore store, RememberedLogin login) =>
    await store.ResumeAsync(login.Id, WebToken(request)) is { } session ? Results.Ok(session) : Results.Unauthorized()
).RequireRateLimiting("auth");
app.MapPost("/auth/forget", async (HttpRequest request, SocialStore store, RememberedLogin login) => {
    await store.ForgetAsync(login.Id, WebToken(request));
    return Results.NoContent();
});
app.MapHub<SocialHub>("/hub");
app.Map("/relay/{room}/{stream}/{role}", RelayRooms.HandleAsync);
await app.Services.GetRequiredService<SocialStore>().InitializeAsync();
await app.Services.GetRequiredService<ChatStore>().InitializeAsync();
app.Run();

namespace Starlight.Server
{
    public sealed record User(string Id, string Name, string Salt, string Hash, HashSet<string> Friends, HashSet<string> Requests, DeviceHash[]? Devices = null, Wallet? Wallet = null, Promotion[]? Promotions = null, PlayerControl? Control = null, string? EmailDigest = null);
    public sealed record DeviceHash(string Hash, DateTimeOffset Expires);
    public sealed partial class SocialStore
    {
        private readonly AccountStorage storage;
        private readonly SemaphoreSlim gate = new(1);
        private Dictionary<string, User> users = [];
        private readonly ConcurrentDictionary<string, (string Id, DateTimeOffset Expires)> tokens = new();
        public ConcurrentDictionary<string, Presence> Online { get; } = new();
        public SocialStore(AccountStorage storage, TimeProvider clock) { this.storage = storage; this.clock=clock; }
        public async Task InitializeAsync() => users = await storage.LoadAsync();
        public void Revoke(string token) => tokens.TryRemove(token, out _);
        public User? Authenticate(string token)
        {
            if (!tokens.TryGetValue(token, out var value)) return null;
            if (value.Expires < DateTimeOffset.UtcNow) { tokens.TryRemove(token, out _); return null; }
            var user=Volatile.Read(ref users).GetValueOrDefault(value.Id);
            return user?.Control?.Blocked==true ? null : user;
        }
        public User Get(string id) => Volatile.Read(ref users).GetValueOrDefault(id) ?? throw new HubException("Пользователь не найден.");
        private static string Digest(string key) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
        public async Task<DeviceTicket?> RememberAsync(string token)
        {
            await gate.WaitAsync();
            try
            {
                if (Authenticate(token) is not {} user) return null;
                var id=user.Id;
                var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                var expiry = DateTimeOffset.UtcNow.AddDays(90);
                var devices = (user.Devices ?? []).Where(d => d.Expires > DateTimeOffset.UtcNow)
                    .TakeLast(7).Append(new DeviceHash(Digest(secret), expiry)).ToArray();
                await SaveAsync(new(users) { [id] = user with { Devices = devices } });
                return new(id, secret, expiry);
            }
            finally { gate.Release(); }
        }
        public async Task<SocialSession?> ResumeAsync(string id, string key)
        {
            await gate.WaitAsync();
            try
            {
                if (key.Length != 64 || id is not { Length: 32 } || !users.TryGetValue(id, out var user) || user.Control?.Blocked==true) return null;
                var digest = Digest(key);
                return user.Devices?.Any(d => d.Expires > DateTimeOffset.UtcNow && d.Hash == digest) == true ? Session(user) : null;
            }
            finally { gate.Release(); }
        }
        public async Task ForgetAsync(string id, string key)
        {
            if (id is not { Length: 32 } || key.Length != 64) return;
            var digest = Digest(key);
            await gate.WaitAsync();
            try
            {
                if (!users.TryGetValue(id, out var user) || user.Devices == null || !user.Devices.Any(d => d.Hash == digest)) return;
                await SaveAsync(new(users) { [id] = user with { Devices = user.Devices.Where(d => d.Hash != digest).ToArray() } });
            }
            finally { gate.Release(); }
        }
        private SocialSession Session(User user)
        {
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)); tokens[token] = (user.Id, DateTimeOffset.UtcNow.AddHours(12));
            return new(user.Id, user.Name, token);
        }
        public async Task<SocialSession> RegisterAsync(SocialLogin login)
        {
            if (!Regex.IsMatch(login.Name ?? "", "^[A-Za-z0-9_]{3,24}$") || login.Password == null || login.Password.Length is < 12 or > 256) throw new ArgumentException("Имя: 3–24 латинских символа; пароль: 12–256 символов.");
            await gate.WaitAsync();
            try
            {
                if (users.Values.Any(u => u.Name.Equals(login.Name, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("Это имя уже занято.");
                var salt = RandomNumberGenerator.GetBytes(32);
                var hash = await Task.Run(() => Rfc2898DeriveBytes.Pbkdf2(login.Password, salt, 600_000, HashAlgorithmName.SHA256, 32));
                var user = new User(Guid.NewGuid().ToString("N"), login.Name!, Convert.ToHexString(salt), Convert.ToHexString(hash), [], []);
                var updated = new Dictionary<string, User>(users) { [user.Id] = user }; await SaveAsync(updated); return Session(user);
            }
            finally { gate.Release(); }
        }
        public async Task<IResult> LoginResultAsync(SocialLogin login)
        {
            if (login.Password == null || login.Password.Length > 256) return Results.Unauthorized();
            var user = Volatile.Read(ref users).Values.FirstOrDefault(u => u.Name.Equals(login.Name, StringComparison.OrdinalIgnoreCase));
            var salt = user == null ? new byte[32] : Convert.FromHexString(user.Salt);
            var hash = await Task.Run(() => Rfc2898DeriveBytes.Pbkdf2(login.Password, salt, 600_000, HashAlgorithmName.SHA256, 32));
            if(user==null || !CryptographicOperations.FixedTimeEquals(hash,Convert.FromHexString(user.Hash))) return Results.Unauthorized();
            await gate.WaitAsync();
            try
            {
                var current=Get(user.Id);
                if(current.Hash!=user.Hash || current.Name!=user.Name) return Results.Unauthorized();
                if(current.Control is {Blocked:true} control)
                {
                    var until=control.Until is {} time ? "до "+time.UtcDateTime.ToString("dd.MM.yyyy HH:mm")+" UTC" : "до ручной разблокировки";
                    return Results.Json(new {error=$"Вход в Starlight заблокирован {until}. Причина — {control.BanReason}"},statusCode:403);
                }
                return Results.Ok(Session(current));
            }
            finally {gate.Release();}
        }
        public User[] Outgoing(string id) => Volatile.Read(ref users).Values.Where(u => u.Requests.Contains(id) && !u.Friends.Contains(id)).ToArray();
        public SocialUser[] Search(string from, string prefix)
        {
            prefix = (prefix ?? "").Trim();
            var snapshot = Volatile.Read(ref users);
            if (Guid.TryParse(prefix, out var guid))
                return snapshot.TryGetValue(guid.ToString("N"), out var exact) && exact.Id != from
                    ? [new SocialUser(exact.Id, exact.Name)] : [];
            if (!Regex.IsMatch(prefix, "^[A-Za-z0-9_]{3,24}$")) return [];
            return snapshot.Values.Where(u => u.Id != from && u.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(u => u.Name.Equals(prefix, StringComparison.OrdinalIgnoreCase))
                .ThenBy(u => u.Name, StringComparer.OrdinalIgnoreCase).Take(20).Select(u => new SocialUser(u.Id, u.Name)).ToArray();
        }
        public async Task<string> RequestAsync(string from, string name)
        {
            try { name = FriendLookup.Normalize(name); } catch (ArgumentException e) { throw new HubException(e.Message); }
            await gate.WaitAsync();
            try
            {
                var target = users.Values.FirstOrDefault(u => u.Id == name || u.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new HubException("Аккаунт Starlight не найден на этом сервисе. Проверьте имя или ID и убедитесь, что вы с другом подключены к одному сервису друзей.");
                if (target.Id == from) throw new HubException("Нельзя добавить самого себя.");
                if (target.Friends.Contains(from)) throw new HubException("Этот пользователь уже в друзьях.");
                if (target.Requests.Contains(from)) return target.Id;
                var updated = new Dictionary<string, User>(users) { [target.Id] = target with { Requests = new(target.Requests) { from } } }; await SaveAsync(updated);
                return target.Id;
            }
            finally { gate.Release(); }
        }
        public async Task AcceptAsync(string id, string other)
        {
            await gate.WaitAsync();
            try
            {
                var user = Get(id); var friend = Get(other);
                if (!user.Requests.Contains(other)) throw new HubException("Нет входящей заявки.");
                var requests = new HashSet<string>(user.Requests); requests.Remove(other);
                var reverseRequests = new HashSet<string>(friend.Requests); reverseRequests.Remove(id);
                var updated = new Dictionary<string, User>(users) { [id] = user with { Friends = new(user.Friends) { other }, Requests = requests }, [other] = friend with { Friends = new(friend.Friends) { id }, Requests = reverseRequests } };
                await SaveAsync(updated);
            }
            finally { gate.Release(); }
        }
        public async Task RemoveAsync(string id, string other)
        {
            await gate.WaitAsync();
            try
            {
                var a = Get(id); var b = Get(other); var af = new HashSet<string>(a.Friends); var bf = new HashSet<string>(b.Friends); var ar = new HashSet<string>(a.Requests);
                var br = new HashSet<string>(b.Requests);
                af.Remove(other); bf.Remove(id); ar.Remove(other); br.Remove(id);
                await SaveAsync(new(users) { [id] = a with { Friends = af, Requests = ar }, [other] = b with { Friends = bf, Requests = br } });
            }
            finally { gate.Release(); }
        }
        private async Task SaveAsync(Dictionary<string, User> updated)
        {
            try { await storage.SaveAsync(updated); }
            catch (AccountStorageConflictException) { Volatile.Write(ref users, await storage.LoadAsync()); throw new HubException("Сервис обновляется. Повторите действие."); }
            Volatile.Write(ref users, updated);
        }
        public bool AreFriends(string a, string b) => Get(a).Friends.Contains(b);
    }
}
