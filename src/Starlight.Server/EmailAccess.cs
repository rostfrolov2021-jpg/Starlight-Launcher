using System.Globalization;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;

namespace Starlight.Server;

public sealed record MailInput(string Purpose,string Email,string? Id=null,string? Password=null,string? Code=null);

public sealed partial class SocialStore
{
    private readonly TimeProvider clock;
    private readonly byte[] codeKey=RandomNumberGenerator.GetBytes(32);
    private sealed record Challenge(string Email,string? Session,byte[] Mac,DateTimeOffset Expires,int Attempts);
    private readonly Dictionary<(string Id,string Purpose),Challenge> challenges=new();
    private readonly Dictionary<string,DateTimeOffset> sent=new();
    private void InvalidateCodes(string id)
    {
        foreach(var purpose in new[]{"link","login","reset"}) challenges.Remove((id,purpose));
    }
    private byte[] CodeMac(string id,string purpose,string email,string code) =>
        HMACSHA256.HashData(codeKey, Encoding.UTF8.GetBytes(id+"|"+purpose+"|"+email+"|"+code));

    private User? EmailUser(MailInput input,string token,string digest)
    {
        User? user=input.Purpose switch {
            "link"=>Authenticate(token),
            "reset"=>users.Values.FirstOrDefault(u=>u.EmailDigest==digest),
            "login" when Guid.TryParse(input.Id,out var id)=>users.GetValueOrDefault(id.ToString("N")),
            _=>null
        };
        if(user==null || CanGrant(user) || user.Control?.Blocked==true) return null;
        if(input.Purpose=="link") return user.EmailDigest==null ? user : null;
        return user.EmailDigest==digest ? user : null;
    }

    public async Task<IResult> EmailAsync(MailInput input,string token,bool verify,ICodeMailer mailer)
    {
        if(input.Purpose is not ("link" or "login" or "reset")) return Error("Проверьте способ входа.");
        var address=input.Email?.Trim()??"";
        if(address.Length>254 || !MailAddress.TryCreate(address,out var mail) ||
           mail.Address!=address || !System.Text.RegularExpressions.Regex.IsMatch(address,@"^[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}\z"))
            return Error("Проверьте адрес электронной почты.");
        if(input.Purpose=="login" && !Guid.TryParse(input.Id,out _)) return Error("Введите ID из профиля Starlight.");
        if(!mailer.Enabled) return Results.Json(new {error="Отправка писем пока не подключена. Используйте вход по паролю или код администратора для сброса."},statusCode:503);
        var email=Digest(address.ToLowerInvariant());
        var link=input.Purpose=="link";
        if(link && !verify)
        {
            if(Authenticate(token) is not {} owner) return Results.Unauthorized();
            if(CanGrant(owner)) return Error("Для владельца используется отдельный вход.");
            if(owner.EmailDigest!=null) return Error("Почта уже привязана.");
            if(input.Password is not {Length:>=1 and <=256}) return Error("Введите текущий пароль Starlight.");
            var hash=await Task.Run(()=>Rfc2898DeriveBytes.Pbkdf2(input.Password,Convert.FromHexString(owner.Salt),
                600_000,HashAlgorithmName.SHA256,32));
            if(!CryptographicOperations.FixedTimeEquals(hash,Convert.FromHexString(owner.Hash))) return Error("Проверьте пароль Starlight.");
        }
        await gate.WaitAsync();
        try
        {
            var now=clock.GetUtcNow();
            var user=EmailUser(input,token,email);
            if(link && user==null) return Error("Войдите снова и проверьте, не привязана ли почта.");
            var key=(user?.Id??"",input.Purpose);
            var session=link?Digest(token):null;
            if(!verify)
            {
                // The same reply for an unknown address, a mismatched ID, a ban and a queued message.
                var accepted=Results.Accepted();
                if(user==null || (link && users.Values.Any(u=>u.EmailDigest==email))) return accepted;
                foreach(var k in sent.Where(s=>s.Value<=now).Select(s=>s.Key).ToArray()) sent.Remove(k);
                foreach(var k in challenges.Where(c=>c.Value.Expires<=now).Select(c=>c.Key).ToArray()) challenges.Remove(k);
                var limitKey=user.Id+input.Purpose;
                if(sent.ContainsKey(limitKey) || sent.ContainsKey(email+input.Purpose)) return accepted;
                var code=RandomNumberGenerator.GetInt32(1_000_000).ToString("D6",CultureInfo.InvariantCulture);
                if(!mailer.Enqueue(address,input.Purpose,code)) return accepted;
                sent[limitKey]=sent[email+input.Purpose]=now.AddMinutes(1);
                challenges[key]=new(email,session,CodeMac(user.Id,input.Purpose,email,code),now.AddMinutes(10),5);
                return accepted;
            }
            var invalid=Error("Неверный или просроченный код. Проверьте данные или запросите новый код.");
            if(user==null || !challenges.TryGetValue(key,out var challenge) || challenge.Email!=email ||
               challenge.Session!=session || challenge.Expires<=now) return invalid;
            var digits=input.Code?.Trim()??"";
            if(digits.Length!=6 || !CryptographicOperations.FixedTimeEquals(challenge.Mac,CodeMac(user.Id,input.Purpose,email,digits)))
            {
                if(challenge.Attempts<=1) challenges.Remove(key);
                else challenges[key]=challenge with {Attempts=challenge.Attempts-1};
                return invalid;
            }
            if(input.Purpose=="reset" && input.Password is not {Length:>=12 and <=256})
                return Error("Пароль должен содержать от 12 до 256 символов.");
            challenges.Remove(key);
            if(link)
            {
                if(users.Values.Any(u=>u.EmailDigest==email)) return invalid;
                await SaveAsync(new(users){[user.Id]=user with {EmailDigest=email}});
                return Results.NoContent();
            }
            if(input.Purpose=="login") return Results.Ok(Session(user));
            return await ReplacePasswordAsync(user,input.Password!);
        }
        finally {gate.Release();}
    }
}

internal static class MailApi
{
    internal static void MapEmail(this WebApplication app)
    {
        var group=app.MapGroup("/auth/mail").RequireCors("website");
        group.MapGet("/status",(ICodeMailer mailer)=>Results.Ok(new {enabled=mailer.Enabled}));
        foreach(var route in new[]{"request","verify"})
            group.MapPost("/"+route,(HttpContext c,SocialStore store,MailInput input,ICodeMailer mailer)=>{
                var auth=c.Request.Headers.Authorization.ToString();
                var token=auth.StartsWith("Bearer ",StringComparison.OrdinalIgnoreCase)?auth[7..]:"";
                return store.EmailAsync(input,token,route=="verify",mailer);
            }).RequireRateLimiting("mail");
    }
}
