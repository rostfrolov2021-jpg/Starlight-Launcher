using System.Threading.Channels;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Starlight.Server;

public interface ICodeMailer
{
    bool Enabled { get; }
    bool Enqueue(string address,string purpose,string code);
}

// Only the server handles delivery credentials. The queue is bounded and never written to disk.
internal sealed class CodeMailer(IConfiguration config,IHttpClientFactory clients,ILogger<CodeMailer> logger)
    : BackgroundService, ICodeMailer
{
    private readonly string key=config["STARLIGHT_MAIL_KEY"]?.Trim()??"";
    private readonly string endpoint=config["STARLIGHT_MAIL_URL"]?.Trim()??"";
    private readonly Channel<(string Address,string Purpose,string Code,DateTimeOffset Created)> queue=
        Channel.CreateBounded<(string,string,string,DateTimeOffset)>(32);
    public bool Enabled => key.Length>=32 &&
        Regex.IsMatch(endpoint,@"^https://script\.google\.com/macros/s/[a-zA-Z0-9_-]+/exec\z");
    public bool Enqueue(string address,string purpose,string code) =>
        Enabled && queue.Writer.TryWrite((address,purpose,code,DateTimeOffset.UtcNow));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach(var job in queue.Reader.ReadAllAsync(stoppingToken))
        {
            if(job.Created.AddMinutes(2)<DateTimeOffset.UtcNow) continue;
            var ts=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var nonce=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var signed=FormattableString.Invariant($"{ts}|{nonce}|{job.Address}|{job.Purpose}|{job.Code}");
            var mac=Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(key),Encoding.UTF8.GetBytes(signed)));
            try
            {
                using var client=clients.CreateClient("codes");
                using var response=await client.PostAsJsonAsync(endpoint,new {
                    ts,nonce,email=job.Address,purpose=job.Purpose,code=job.Code,mac
                },stoppingToken);
                // ContentService returns a single-use GET URL. Never re-post the message on redirects.
                if(response.StatusCode!=System.Net.HttpStatusCode.Found ||
                   response.Headers.Location is not {IsAbsoluteUri:true,Scheme:"https",Host:"script.googleusercontent.com"} redirect)
                {
                    logger.LogWarning("Mail script unavailable: HTTP {Status}",(int)response.StatusCode);
                    continue;
                }
                using var result=await client.GetAsync(redirect,stoppingToken);
                if(!result.IsSuccessStatusCode || (await result.Content.ReadAsStringAsync(stoppingToken)).Trim()!="ok")
                    logger.LogWarning("Mail script did not confirm delivery.");
            }
            catch(Exception) when(!stoppingToken.IsCancellationRequested) { logger.LogWarning("Code delivery unavailable."); }
        }
    }
}
