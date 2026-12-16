using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.SignalR;
using Starlight.Domain;

namespace Starlight.Server;

public sealed record ActionLog(Guid RequestId, string Actor, DateTimeOffset At, string Action, string Detail);
public sealed record PlayerControl(string? BanReason=null, DateTimeOffset? Until=null,
    string? ResetHash=null, DateTimeOffset? ResetUntil=null, ActionLog[]? History=null)
{
    public bool Blocked => BanReason!=null && (Until==null || Until>DateTimeOffset.UtcNow);
}
public sealed record PlayerAction(string Id,string Action,Guid RequestId,Guid Revision,string? Value=null,
    string? Reason=null,int Hours=0);
public sealed record ResetPassword(string Id,string Code,string Password);

public sealed partial class SocialStore
{
    // Track the actual open requests so a revoked token also closes existing sockets.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<HttpContext,string> streams = new();
    internal async Task ServeStreamAsync(HttpContext context,string id,string token,RequestDelegate next)
    {
        streams[context]=id;
        try
        {
            if(Authenticate(token)?.Id!=id) {context.Response.StatusCode=401;return;}
            await next(context);
        }
        finally { streams.TryRemove(context,out _); }
    }
    private void DisconnectPlayer(string id)
    {
        InvalidateCodes(id);
        var revoked=tokens.Where(x=>x.Value.Id==id).Select(x=>x.Key).ToHashSet();
        foreach(var token in revoked) tokens.TryRemove(token,out _);
        foreach(var entry in streams)
            if(entry.Value==id)
                try { entry.Key.Abort(); } catch(ObjectDisposedException) { }
    }
    private static object PlayerSummary(User player,bool online)
    {
        var control=player.Control ?? new();
        return new {
            player.Id,player.Name,online,
            balance=player.Wallet?.Balance??"0",benefits=player.Wallet?.Benefits??new ShopBenefits(),
            blocked=control.Blocked, reason=control.Blocked?control.BanReason:null,
            until=control.Blocked?control.Until:null,
            revision=control.History?.LastOrDefault()?.RequestId ?? Guid.Empty,
            history=(control.History??[]).Reverse().Take(30).Select(x=>new{x.At,x.Action,x.Detail})
        };
    }
    private IResult? Identify(string token,string? id,out User player)
    {
        player=null!;
        if(PanelUser(token) is not {} actor) return Results.Unauthorized();
        if(!CanGrant(actor) || !Paired(token)) return Results.StatusCode(403);
        if(!Guid.TryParse(id,out var key) || !Volatile.Read(ref users).TryGetValue(key.ToString("N"),out var match))
            return Results.NotFound(new {error="Игрок с таким ID не найден."});
        if(CanGrant(match)) return Error("Аккаунт владельца защищён от изменений.");
        player=match;
        return null;
    }
    private bool Paired(string token)
    {
        lock(panelGate) return panel is {} p && p.Until>DateTimeOffset.UtcNow && p.Hash==Digest(token);
    }
    internal IResult LookupPlayer(string token,string id)
    {
        if(Identify(token,id,out var player) is {} denied) return denied;
        return Results.Ok(PlayerSummary(player,Online.ContainsKey(player.Id)));
    }

    internal async Task<IResult> ApplyPlayerActionAsync(string token,PlayerAction change,IHubContext<SocialHub> hub)
    {
        bool reward=false,disconnect=false;
        User target;
        string? resetCode=null;
        await gate.WaitAsync();
        try
        {
            if(Identify(token,change.Id,out var player) is {} denied) return denied;
            if(PanelUser(token) is not {} actor || !CanGrant(actor)) return Results.Unauthorized();
            var control=player.Control??new();
            var events=control.History??[];
            if(change.RequestId==Guid.Empty || events.Any(x=>x.RequestId==change.RequestId) ||
                change.Revision!=(events.LastOrDefault()?.RequestId??Guid.Empty))
                return Results.Conflict(new {error="Данные уже изменились. Найдите игрока снова и проверьте журнал."});
            string value=change.Value?.Trim()??"", reason=change.Reason?.Trim()??"", detail;
            var now=DateTimeOffset.UtcNow;
            if(change.Action is "ban" or "kick" && (reason.Length is <3 or >200 || reason.Any(char.IsControl)))
                return Error("Укажите причину от 3 до 200 символов.");
            target=player;
            switch(change.Action)
            {
                case "ban":
                    if(control.Blocked) return Error("Игрок уже заблокирован.");
                    if(change.Hours is not (0 or 1 or 24 or 168 or 720)) return Error("Проверьте срок блокировки.");
                    control=control with {BanReason=reason,Until=change.Hours==0?null:now.AddHours(change.Hours)};
                    detail=(change.Hours==0?"Бессрочно":change.Hours+" ч")+" · "+reason;
                    disconnect=true;
                    break;
                case "unban":
                    if(!control.Blocked) return Error("Активной блокировки нет.");
                    control=control with {BanReason=null,Until=null};
                    detail="Доступ восстановлен";
                    break;
                case "kick":
                    detail=reason;
                    disconnect=true;
                    break;
                case "rename":
                    if(!Regex.IsMatch(value,"^[A-Za-z0-9_]{3,24}\\z") || value==player.Name)
                        return Error("Укажите новый ник из 3–24 латинских букв, цифр или знаков подчёркивания.");
                    if(users.Values.Any(x=>x.Id!=player.Id && x.Name.Equals(value,StringComparison.OrdinalIgnoreCase)))
                        return Error("Этот ник уже занят.");
                    target=player with {Name=value};
                    detail=player.Name+" → "+value;
                    disconnect=true;
                    break;
                case "reset":
                    if(control.Blocked) return Error("Сначала снимите блокировку.");
                    resetCode=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                    control=control with {ResetHash=Digest(resetCode),ResetUntil=now.AddMinutes(15)};
                    detail="Выдан одноразовый код на 15 минут";
                    break;
                case "rubies":
                case "common":
                case "epic":
                case "legend":
                    if(value.Length is <1 or >128 || value[0]=='0' || !value.All(char.IsAsciiDigit))
                        return Error("Введите положительное целое число.");
                    var wallet=player.Wallet??new Wallet("0",[]);
                    if(change.Action=="rubies")
                    {
                        if(users.Values.Any(x=>x.Wallet?.Credits.Any(c=>c.RequestId==change.RequestId)==true))
                            return Results.Conflict();
                        var sum=BigInteger.Parse(wallet.Balance,CultureInfo.InvariantCulture)+BigInteger.Parse(value,CultureInfo.InvariantCulture);
                        wallet=wallet with {Balance=sum.ToString(CultureInfo.InvariantCulture),
                            Credits=[..wallet.Credits,new RubyCredit(change.RequestId,actor.Id,value,now)]};
                    }
                    else
                    {
                        if(!int.TryParse(value,out var n) || n>10000) return Error("Можно выдать от 1 до 10 000 сундуков за один раз.");
                        var b=wallet.Benefits??new();
                        try
                        {
                            b=change.Action switch {
                                "common"=>b with {Common=checked(b.Common+n)},
                                "epic"=>b with {Epic=checked(b.Epic+n)},
                                _=>b with {Legend=checked(b.Legend+n)}
                            };
                        }
                        catch(OverflowException) { return Error("Превышен предел счётчика подарков."); }
                        wallet=wallet with {Benefits=b};
                    }
                    target=player with {Wallet=wallet};
                    detail="+"+value;
                    reward=true;
                    break;
                default: return Error("Неизвестное действие.");
            }
            if(disconnect)
            {
                target=target with {Devices=[]};
                control=control with {ResetHash=null,ResetUntil=null};
            }
            control=control with {History=[..events,new ActionLog(change.RequestId,actor.Id,now,change.Action,detail)]};
            target=target with {Control=control};
            await SaveAsync(new(users){[player.Id]=target});
            if(disconnect) DisconnectPlayer(player.Id);
        }
        finally { gate.Release(); }
        if(reward) await hub.Clients.Group(target.Id).SendAsync("WalletChanged");
        if(disconnect) await hub.Clients.Groups(target.Friends.ToArray()).SendAsync("FriendsChanged");
        return Results.Ok(new { player=PlayerSummary(target,!disconnect && Online.ContainsKey(target.Id)), resetCode });
    }

    internal async Task<IResult> ChangePasswordAsync(ResetPassword input)
    {
        if(input.Password is not {Length:>=12 and <=256}) return Error("Пароль должен содержать от 12 до 256 символов.");
        await gate.WaitAsync();
        try
        {
            if(!Guid.TryParse(input.Id,out var key) || !users.TryGetValue(key.ToString("N"),out var user) ||
                CanGrant(user) || user.Control is not {Blocked:false,ResetHash:{} digest,ResetUntil:{} expires} control ||
                expires<=DateTimeOffset.UtcNow || Digest(Normalize(input.Code))!=digest)
                return Error("Проверьте ID и одноразовый код. Возможно, срок истёк.");
            return await ReplacePasswordAsync(user,input.Password);
        }
        finally {gate.Release();}
    }

    // Called under gate after validating a single-use administrator or email code.
    private async Task<IResult> ReplacePasswordAsync(User user, string password)
    {
        var control=user.Control??new();
        var salt=RandomNumberGenerator.GetBytes(32);
        var hash=await Task.Run(()=>Rfc2898DeriveBytes.Pbkdf2(password,salt,600_000,HashAlgorithmName.SHA256,32));
        var done=new ActionLog(Guid.NewGuid(),user.Id,DateTimeOffset.UtcNow,"password","Игрок сменил пароль");
        var next=user with {Devices=[],Salt=Convert.ToHexString(salt),Hash=Convert.ToHexString(hash),
            Control=control with {ResetHash=null,ResetUntil=null,History=[..control.History??[],done]}};
        await SaveAsync(new(users){[user.Id]=next});
        DisconnectPlayer(user.Id);
        return Results.NoContent();
    }
}

internal static class PlayerApi
{
    internal static void MapPlayers(this WebApplication app)
    {
        static string Token(HttpContext context)
        {
            context.Response.Headers.CacheControl="no-store";
            var value=context.Request.Headers.Authorization.ToString();
            return value.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase)?value[7..]:"";
        }
        var api=app.MapGroup("/admin").RequireCors("website");
        api.MapPost("/player",(HttpContext c,SocialStore s,RememberedLogin p)=>s.LookupPlayer(Token(c),p.Id));
        api.MapPost("/action",(HttpContext c,SocialStore s,PlayerAction p,IHubContext<SocialHub> h)=>s.ApplyPlayerActionAsync(Token(c),p,h));
        app.MapPost("/auth/reset",(SocialStore s,ResetPassword p)=>s.ChangePasswordAsync(p))
            .RequireCors("website").RequireRateLimiting("auth");
    }
}
