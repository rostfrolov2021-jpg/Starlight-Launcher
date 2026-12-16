using System.Globalization;
using System.Numerics;
using Microsoft.AspNetCore.SignalR;
using Starlight.Domain;

namespace Starlight.Server;

public sealed record RubyCredit(Guid RequestId, string Actor, string Amount, DateTimeOffset Time);
public sealed record Wallet(string Balance, RubyCredit[] Credits, ShopBenefits? Benefits = null, string[]? Redeemed = null);

public sealed partial class SocialStore
{
    // The public ID identifies the owner, it is not a credential. No automatic promotion on registration.
    internal static bool CanGrant(User user) => user.Id == "3c065030aadb458a8e0d86911087d8fa" && user.Name == "admin";

    internal User? ExactPlayer(string? query)
    {
        query = query?.Trim();
        var snapshot = Volatile.Read(ref users);
        return Guid.TryParse(query, out var id)
            ? snapshot.GetValueOrDefault(id.ToString("N"))
            : snapshot.Values.FirstOrDefault(u => u.Name.Equals(query, StringComparison.OrdinalIgnoreCase));
    }

    internal async Task<IResult> GrantAsync(string token, RubyGrant request, IHubContext<SocialHub> hub)
    {
        if (Authenticate(token) is not { } user) return Results.Unauthorized();
        if (!CanGrant(user)) return Results.StatusCode(403);
        if (request.RequestId == Guid.Empty || !Guid.TryParseExact(request.Recipient, "N", out _) ||
            string.IsNullOrEmpty(request.Amount) || request.Amount[0] == '0' || !request.Amount.All(char.IsAsciiDigit))
            return Results.BadRequest();

        RubyReceipt result;
        await gate.WaitAsync();
        try
        {
            if (Authenticate(token) is not { } actor || !CanGrant(actor)) return Results.StatusCode(403);
            if (!users.TryGetValue(request.Recipient, out var recipient)) return Results.NotFound();
            // Check the operation ID across all recipients, even if a previous response was lost.
            foreach (var account in users.Values)
            {
                var prior = account.Wallet?.Credits.FirstOrDefault(c => c.RequestId == request.RequestId);
                if (prior == null) continue;
                if (account.Id != recipient.Id || prior.Amount != request.Amount || prior.Actor != actor.Id)
                    return Results.Conflict();
                return Results.Ok(new RubyReceipt(account.Name, account.Wallet!.Balance, true));
            }

            var previous = recipient.Wallet ?? new Wallet("0", []);
            var balance = (BigInteger.Parse(previous.Balance, CultureInfo.InvariantCulture) +
                BigInteger.Parse(request.Amount, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture);
            var credit = new RubyCredit(request.RequestId, actor.Id, request.Amount, DateTimeOffset.UtcNow);
            var next = recipient with { Wallet = previous with { Balance=balance, Credits=[..previous.Credits, credit] } };
            await SaveAsync(new(users) { [next.Id] = next });
            result = new(next.Name, balance, false);
        }
        finally { gate.Release(); }

        await hub.Clients.Group(request.Recipient).SendAsync("WalletChanged");
        return Results.Ok(result);
    }
}

public static class WalletApi
{
    public static void MapWallet(this WebApplication app)
    {
        static string Token(HttpContext context)
        {
            context.Response.Headers.CacheControl = "no-store";
            var header = context.Request.Headers.Authorization.ToString();
            return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..] : "";
        }
        var group = app.MapGroup("/wallet");
        group.MapGet("", (HttpContext context, SocialStore store) =>
            store.Authenticate(Token(context)) is { } user
                ? Results.Ok(SocialStore.State(user))
                : Results.Unauthorized());
        group.MapGet("/player", (HttpContext context, SocialStore store, string query) => {
            if (store.Authenticate(Token(context)) is not { } user) return Results.Unauthorized();
            if (!SocialStore.CanGrant(user)) return Results.StatusCode(403);
            return store.ExactPlayer(query) is { } player ? Results.Ok(new SocialUser(player.Id, player.Name)) : Results.NotFound();
        });
        group.MapPost("/grant", (HttpContext context, SocialStore store, RubyGrant request, IHubContext<SocialHub> hub) =>
            store.GrantAsync(Token(context), request, hub));
    }
}
