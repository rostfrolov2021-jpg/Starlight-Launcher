using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using Microsoft.AspNetCore.SignalR;
using Starlight.Domain;

namespace Starlight.Server;

public sealed record Promotion(string Code, string Kind, int Amount, int Limit, DateTimeOffset Created,
    int Used=0, bool Deleted=false);
public sealed record NewPromotion(string Code, string Kind, int Amount, int Limit);

public sealed partial class SocialStore
{
    internal static WalletState State(User u) => new(u.Wallet?.Balance ?? "0",CanGrant(u),u.Wallet?.Benefits);
    private static string Normalize(string? code) => code?.Trim().ToUpperInvariant() ?? "";
    private static bool Valid(string code) => code.Length is >=3 and <=32 &&
        code.All(c=>char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
    private static IResult Error(string message) => Results.BadRequest(new { error=message });

    // Short-lived, single-use pairing. No credentials in URLs. Paired sessions manage the web panel, never a general launcher login.
    private readonly object panelGate = new();
    private (string Hash, string Parent, DateTimeOffset Until)? pairing;
    private (string Hash, string Parent, DateTimeOffset Until)? panel;
    internal IResult BeginPairing(string token)
    {
        if(Authenticate(token) is not {} user) return Results.Unauthorized();
        if(!CanGrant(user)) return Results.StatusCode(403);
        var code=Convert.ToHexString(RandomNumberGenerator.GetBytes(6));
        lock(panelGate) pairing=(Digest(code),token,DateTimeOffset.UtcNow.AddSeconds(90));
        return Results.Ok(new PanelCode(code));
    }
    internal IResult Pair(string? code)
    {
        lock(panelGate)
        {
            if(pairing is not {} pending || pending.Until<=DateTimeOffset.UtcNow ||
               Digest(Normalize(code))!=pending.Hash || Authenticate(pending.Parent) is not {} user || !CanGrant(user))
                return Results.Unauthorized();
            pairing=null;
            var key=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            panel=(Digest(key),pending.Parent,DateTimeOffset.UtcNow.AddMinutes(20));
            return Results.Ok(new { token=key, user.Name, user.Id });
        }
    }
    internal void ClosePanel(string token)
    {
        lock(panelGate) if(panel?.Hash==Digest(token)) panel=null;
    }
    private User? PanelUser(string token)
    {
        lock(panelGate)
        {
            if(panel is {} p && p.Hash==Digest(token))
                return p.Until>DateTimeOffset.UtcNow ? Authenticate(p.Parent) : null;
        }
        return Authenticate(token);
    }
    internal async Task<IResult> ManageAsync(string token,NewPromotion? add=null,string? remove=null)
    {
        await gate.WaitAsync();
        try
        {
            if(PanelUser(token) is not {} owner) return Results.Unauthorized();
            if(!CanGrant(owner)) return Results.StatusCode(403);
            var items=owner.Promotions ?? [];
            if(add!=null)
            {
                var code=Normalize(add.Code);
                if(!Valid(code)) return Error("Нужно от 3 до 32 латинских букв, цифр, дефисов или знаков подчёркивания.");
                if(items.Any(x=>x.Code==code)) return Error("Такой код уже использовался. Выберите другой.");
                if(add.Limit is <0 or >1000000 || !(add.Kind switch {
                    "rubies"=>add.Amount is >=1 and <=1000000,
                    "discount"=>add.Amount is >=1 and <=100,
                    "common" or "epic" or "legend"=>add.Amount==1,
                    _=>false
                })) return Error("Проверьте награду и лимит активаций.");
                items=[new(code,add.Kind,add.Amount,add.Limit,DateTimeOffset.UtcNow),..items];
            }
            if(remove!=null)
            {
                var code=Normalize(remove);
                if(!items.Any(x=>x.Code==code && !x.Deleted)) return Error("Код уже удалён.");
                items=items.Select(x=>x.Code==code ? x with { Deleted=true } : x).ToArray();
            }
            if(add!=null || remove!=null)
                await SaveAsync(new(users){[owner.Id]=owner with { Promotions=items }});
            return Results.Ok(items.Where(x=>!x.Deleted).ToArray());
        }
        finally { gate.Release(); }
    }
    internal async Task<IResult> RedeemAsync(string token,string? input,IHubContext<SocialHub> hub)
    {
        var code=Normalize(input);
        PromoReceipt receipt;
        string recipient;
        await gate.WaitAsync();
        try
        {
            if(Authenticate(token) is not {} player) return Results.Unauthorized();
            recipient=player.Id;
            var owner=users.Values.FirstOrDefault(CanGrant);
            if(!Valid(code) || owner?.Promotions is not {} list ||
                list.FirstOrDefault(x=>!x.Deleted && x.Code==code) is not {} promo)
                return Results.NotFound();
            var wallet=player.Wallet ?? new("0",[]);
            if(wallet.Redeemed?.Contains(code)==true) return Results.Conflict();
            if(promo.Limit!=0 && promo.Used>=promo.Limit) return Results.StatusCode(410);
            var benefits=wallet.Benefits ?? new();
            if(promo.Kind=="discount" && benefits.Discount>=promo.Amount) return Results.StatusCode(422);
            var balance=wallet.Balance;
            switch(promo.Kind)
            {
                case "rubies":
                    balance=(BigInteger.Parse(balance,CultureInfo.InvariantCulture)+promo.Amount).ToString(CultureInfo.InvariantCulture);
                    break;
                case "discount": benefits=benefits with { Discount=promo.Amount }; break;
                case "common": benefits=benefits with { Common=checked(benefits.Common+1) }; break;
                case "epic": benefits=benefits with { Epic=checked(benefits.Epic+1) }; break;
                case "legend": benefits=benefits with { Legend=checked(benefits.Legend+1) }; break;
                default: return Results.BadRequest();
            }
            var updated=new Dictionary<string,User>(users) {
                [owner.Id]=owner with { Promotions=list.Select(x=>x.Code==code ? x with { Used=checked(x.Used+1) } : x).ToArray() }
            };
            // When the owner also redeems, preserve the newly updated counter.
            var next=updated[recipient] with {
                Wallet=wallet with { Balance=balance, Benefits=benefits, Redeemed=[..wallet.Redeemed ?? [],code] }
            };
            updated[recipient]=next;
            await SaveAsync(updated);
            receipt=new(promo.Kind,promo.Amount,State(next));
        }
        finally { gate.Release(); }
        await hub.Clients.Group(recipient).SendAsync("WalletChanged");
        return Results.Ok(receipt);
    }
}

internal static class PromotionApi
{
    public static void MapPromotions(this WebApplication app)
    {
        static string Token(HttpContext c)
        {
            c.Response.Headers.CacheControl="no-store";
            var bearer=c.Request.Headers.Authorization.ToString();
            return bearer.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase) ? bearer[7..] : "";
        }
        var admin=app.MapGroup("/promos").RequireCors("website");
        admin.MapPost("/pair",(SocialStore s,PromoInput p,HttpContext c)=>{
            c.Response.Headers.CacheControl="no-store";
            return s.Pair(p.Code);
        }).RequireRateLimiting("auth");
        admin.MapPost("/close",(SocialStore s,HttpContext c)=>{s.ClosePanel(Token(c));return Results.NoContent();});
        admin.MapGet("/list",(SocialStore s,HttpContext c)=>s.ManageAsync(Token(c)));
        admin.MapPost("/create",(SocialStore s,HttpContext c,NewPromotion p)=>s.ManageAsync(Token(c),p));
        admin.MapPost("/remove",(SocialStore s,HttpContext c,PromoInput p)=>s.ManageAsync(Token(c),remove:p.Code ?? ""));
        app.MapPost("/wallet/panel",(SocialStore s,HttpContext c)=>s.BeginPairing(Token(c))).RequireRateLimiting("promo");
        app.MapPost("/wallet/redeem",(SocialStore s,HttpContext c,PromoInput p,IHubContext<SocialHub> hub)=>
            s.RedeemAsync(Token(c),p.Code,hub)).RequireRateLimiting("promo");
    }
}
