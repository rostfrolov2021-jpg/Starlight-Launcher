using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Starlight.Server;
using Starlight.Domain;

var path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"accounts.json");
await using var storage=new AccountStorage(new ConfigurationBuilder().AddInMemoryCollection(
    new Dictionary<string,string?> {["STARLIGHT_DATA"]=path}).Build());
var time=new TestClock();
var store=new SocialStore(storage,time);
var mail=new Inbox();
var pw=Guid.NewGuid().ToString("N");
var user=await store.RegisterAsync(new("Player",pw));
var email="test@example.org";
var link=new MailInput("link",email,Password:pw);
var login=new MailInput("login",email,user.Id);
var reset=new MailInput("reset",email);
async Task Check(MailInput input,int expected,string token="")
{
    var result=await store.EmailAsync(input,token,input.Code!=null,mail);
    if((result as IStatusCodeHttpResult)?.StatusCode!=expected) throw new Exception(input.Purpose+" expected "+expected);
}
await Check(link,401);
await Check(link with {Password="wrong"},400,user.Token);
await Check(login,202);
await Check(reset,202);
if(mail.Count!=0) throw new Exception("Unlinked account");
await Check(link,202,user.Token);
var code=mail.Code;
await Check(link with {Code=code},204,user.Token);
if((await File.ReadAllTextAsync(path)).Contains(email)) throw new Exception("Unexpected raw address");
store=new SocialStore(storage,time);
await store.InitializeAsync();
user=await store.RegisterAsync(new("Other",pw));
await Check(link,202,user.Token);
await Check(login with {Id=user.Id},202);
await Check(login with {Email="other@example.org"},202);
if(mail.Count!=1) throw new Exception("Address reused or ID mismatch");
await Check(login,202);
await Check(login,202);
if(mail.Count!=2) throw new Exception("Throttle");
code=mail.Code;
await Check(reset with {Code=code,Password=pw},400);
await Check(login with {Code=code},200);
await Check(login with {Code=code},400);
time.Advance(2);
await Check(login,202);
code=mail.Code;
for(int i=0;i<5;i++) await Check(login with {Code=code=="123123"?"222222":"123123"},400);
await Check(login with {Code=code},400);
time.Advance(2);
await Check(login,202);
time.Advance(11);
await Check(login with {Code=mail.Code},400);
var old=(SocialSession)((IValueHttpResult)await store.LoginResultAsync(new("Player",pw))).Value!;
var ticket=await store.RememberAsync(old.Token);
await Check(login,202);
code=mail.Code;
await Check(reset,202);
var replacement=Guid.NewGuid().ToString("N");
var change=reset with {Password=replacement,Code=mail.Code};
await Check(change,204);
await Check(change,400);
await Check(login with {Code=code},400);
if(store.Authenticate(old.Token)!=null || await store.ResumeAsync(old.Id,ticket!.Secret)!=null ||
    ((IStatusCodeHttpResult)await store.LoginResultAsync(new("Player",pw))).StatusCode!=401 ||
    ((IStatusCodeHttpResult)await store.LoginResultAsync(new("Player",replacement))).StatusCode!=200)
    throw new Exception("Password reset or device revocation failed");
Console.WriteLine("PASS email binding, persistence, login, expiry, attempts, throttling, reset and revocation");

sealed class TestClock:TimeProvider
{
    private DateTimeOffset now=DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow()=>now;
    public void Advance(int mins)=>now=now.AddMinutes(mins);
}
sealed class Inbox:ICodeMailer
{
    public bool Enabled=>true;
    public int Count;
    public string Code="";
    public bool Enqueue(string address,string purpose,string code)
    {
        if(address!="test@example.org" || code.Length!=6 || !code.All(char.IsAsciiDigit)) throw new Exception("Bad mail");
        Code=code; Count++; return true;
    }
}
