using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Starlight.Domain;
using Starlight.Infrastructure;

internal static class SocialFlowTests
{
    private static void Expect(bool ok, string check)
    {
        if (!ok) throw new InvalidOperationException(check);
        Console.WriteLine("PASS " + check);
    }
    private static TaskCompletionSource<T> Signal<T>() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    public static async Task RunAsync(SocialClient a, SocialClient b, SocialClient other, string password, CancellationToken ct)
    {
        var alice = a.Session!; var bob = b.Session!;
        using var web = new HttpClient { BaseAddress = a.BaseUri };
        if (a.BaseUri!.IsLoopback)
        {
            using var walletClient = new HttpClient { BaseAddress = a.BaseUri };
            walletClient.DefaultRequestHeaders.Authorization = new("Bearer", alice.Token);
            var wallet = await walletClient.GetFromJsonAsync<WalletState>("wallet", ct);
            Expect(wallet is { Balance: "0", CanGrant: false }, "new users have no rubies or admin privileges");
            using var refused = await walletClient.PostAsJsonAsync("wallet/grant", new RubyGrant(Guid.NewGuid(), bob.Id, "100"), ct);
            Expect(refused.StatusCode == HttpStatusCode.Forbidden, "ordinary user cannot issue rubies");
        }
        const string site = "https://rostfrolov2021-jpg.github.io";
        web.DefaultRequestHeaders.Add("Origin", site);
        using var options = new HttpRequestMessage(HttpMethod.Options, "auth/register");
        options.Headers.Add("Access-Control-Request-Method", "POST");
        options.Headers.Add("Access-Control-Request-Headers", "content-type");
        using var preflight = await web.SendAsync(options, ct);
        Expect(preflight.IsSuccessStatusCode && preflight.Headers.GetValues("Access-Control-Allow-Origin").Single() == site, "Pages registration preflight");
        var login = new SocialLogin("Web_" + Guid.NewGuid().ToString("N")[..10],password);
        using var created = await web.PostAsJsonAsync("auth/register", login, ct);
        var account = (await created.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SocialSession>(ct))!;
        Expect(created.Headers.CacheControl?.NoStore == true && created.Headers.GetValues("Access-Control-Allow-Origin").Single() == site, "website registration");
        using var duplicate = await web.PostAsJsonAsync("auth/register", login, ct);
        Expect(duplicate.StatusCode == HttpStatusCode.BadRequest, "duplicate nickname rejected");
        using var wrong = await web.PostAsJsonAsync("auth/login", new SocialLogin(login.Name, password + "x"), ct);
        Expect(wrong.StatusCode == HttpStatusCode.Unauthorized, "wrong password rejected");
        using var signed = await web.PostAsJsonAsync("auth/login", new SocialLogin(alice.Name.ToLowerInvariant(),password), ct);
        var session = (await signed.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SocialSession>(ct))!;
        web.DefaultRequestHeaders.Authorization = new("Bearer",session.Token);
        Expect((await web.GetFromJsonAsync<SocialUser>("auth/me", ct))?.Id == alice.Id, "launcher account on website");
        using var logout = await web.PostAsync("auth/logout",null,ct);
        using var denied = await web.GetAsync("auth/me",ct);
        Expect(logout.IsSuccessStatusCode && denied.StatusCode == HttpStatusCode.Unauthorized, "web session revoked");
        web.DefaultRequestHeaders.Authorization = new("Bearer",account.Token);
        using var revoke = await web.PostAsync("auth/logout",null,ct);
        using var network = new HttpClient();
        await using (var desktop = new SocialClient(network))
        {
            await desktop.ConnectAsync(a.BaseUri!.AbsoluteUri,login.Name,password,false,ct);
            Expect(desktop.Session!.Id == account.Id, "website account logs into launcher");
        }
        Expect((await a.SearchUsersAsync(account.Name.ToUpperInvariant(),ct)).First().Id == account.Id, "exact nickname finds website account");
        Expect((await a.SearchUsersAsync(Guid.Parse(bob.Id).ToString("D").ToUpperInvariant(),ct)).Single().Id == bob.Id, "full ID lookup");
        var left = a.RequireHub(); var right = b.RequireHub();
        var reply = Signal<ChatMessage>();
        using var receive = left.On<ChatMessage>("Message", m => { if (m.From == bob.Id) reply.TrySetResult(m); });
        await right.InvokeAsync("SendMessage",alice.Id,"ответ",ct);
        Expect((await reply.Task.WaitAsync(TimeSpan.FromSeconds(10),ct)).Text == "ответ", "reply received by first client");
        var ring = Signal<string>(); var accepted = Signal<string>(); var ended = Signal<string>();
        var audioA = Signal<byte[]>(); var audioB = Signal<byte[]>();
        var id = Guid.NewGuid().ToString("N"); var key = VoiceService.NewSecret();
        using var offer = right.On<string,string,string>("IncomingCall",(name,call,secret) => { if (call == id && name == alice.Name) ring.TrySetResult(secret); });
        using var answer = left.On<string>("CallAccepted",call => { accepted.TrySetResult(call); });
        using var hangup = left.On<string,string>("CallEnded",(call,_) => { ended.TrySetResult(call); });
        using var ax = left.On<string,byte[]>("VoiceFrame",(call,bytes) => { if(call == id) audioA.TrySetResult(bytes); });
        using var bx = right.On<string,byte[]>("VoiceFrame",(call,bytes) => { if(call == id) audioB.TrySetResult(bytes); });
        var picture=Signal<byte[]>();
        using var frames = right.On<string,byte[]>("ScreenFrame",(call,bytes)=>{ if(call==id) picture.TrySetResult(bytes); });
        await left.InvokeAsync("StartCall", bob.Id, id, key, ct);
        var wait = TimeSpan.FromSeconds(10);
        Expect(await ring.Task.WaitAsync(wait,ct) == key,"incoming call received");
        try { await other.RequireHub().InvokeAsync("AnswerCall",id,ct); throw new InvalidOperationException("stranger answered"); }
        catch (HubException) { Console.WriteLine("PASS third party cannot answer"); }
        await left.InvokeAsync("SendVoice",id,new byte[44],ct);
        await left.InvokeAsync("SendScreen",id,new byte[88],ct);
        await right.InvokeAsync("AnswerCall",id,ct);
        await other.RequireHub().InvokeAsync("SendScreen",id,new byte[88],ct);
        var frame=System.Security.Cryptography.RandomNumberGenerator.GetBytes(110000);
        await left.InvokeAsync("SendScreen",id,frame,ct);
        Expect((await picture.Task.WaitAsync(wait,ct)).SequenceEqual(frame),"screen data restricted to accepted call");
        Expect(await accepted.Task.WaitAsync(wait,ct) == id, "answer received");
        using var caller = new VoiceCodec(key,true); using var receiver = new VoiceCodec(key,false);
        var tone = Enumerable.Range(0,960).Select(i => (short)(12000 * Math.Sin(i * 2 * Math.PI * 440 / 48000))).ToArray();
        await other.RequireHub().InvokeAsync("SendVoice",id,new byte[44],ct);
        await left.SendAsync("SendVoice",id,caller.Encode(tone),ct);
        await right.SendAsync("SendVoice",id,receiver.Encode(tone),ct);
        var inbound = await audioA.Task.WaitAsync(wait,ct);
        var outbound = await audioB.Task.WaitAsync(wait,ct);
        Expect(caller.Decode(inbound)?.Any(x => Math.Abs((int)x)>100) == true && receiver.Decode(outbound)?.Any(x => Math.Abs((int)x)>100) == true,"two-way encrypted Opus audio decoded, early and alien packets excluded");
        Expect(caller.Decode(inbound) == null,"replay dropped");
        await right.InvokeAsync("EndCall",id,ct);
        Expect(await ended.Task.WaitAsync(wait,ct) == id,"remote hangup received");
        var decline = Signal<string>();
        // SignalR may still dispatch the previous call's hangup on the second client.
        var next = Guid.NewGuid().ToString("N");
        using var reject = right.On<string,string>("CallEnded",(call,reason) => { if (call == next) decline.TrySetResult(reason); });
        await right.InvokeAsync("StartCall",alice.Id,next,VoiceService.NewSecret(),ct);
        await left.InvokeAsync("EndCall",next,ct);
        Expect(await decline.Task.WaitAsync(wait,ct) == "Вызов отклонён","decline received");
        var cancelled = Signal<string>();
        var cancelledId = Guid.NewGuid().ToString("N");
        using var cancellation = right.On<string,string>("CallEnded",(call,reason) => { if (call == cancelledId) cancelled.TrySetResult(reason); });
        await left.InvokeAsync("StartCall",bob.Id,cancelledId,VoiceService.NewSecret(),ct);
        await left.InvokeAsync("EndCall",cancelledId,ct);
        Expect(await cancelled.Task.WaitAsync(wait,ct) == "Вызов отменён","cancel distinguished from decline");
    }
}
