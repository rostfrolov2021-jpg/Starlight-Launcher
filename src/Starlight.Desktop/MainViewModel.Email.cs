using ReactiveUI;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    public AsyncCommand RequestMail { get; }
    public AsyncCommand VerifyMail { get; }
    private string? mailAccount;
    private string mailId="",mailAddress="",mailPassword="",mailDigits="";
    private bool mailRequested;
    public string MailId {get=>mailId;set {if(mailId!=value) MailRequested=false;this.RaiseAndSetIfChanged(ref mailId,value);}}
    public string MailAddress {get=>mailAddress;set {if(mailAddress!=value) MailRequested=false;this.RaiseAndSetIfChanged(ref mailAddress,value);}}
    public string MailPassword {get=>mailPassword;set=>this.RaiseAndSetIfChanged(ref mailPassword,value);}
    public string MailDigits {get=>mailDigits;set=>this.RaiseAndSetIfChanged(ref mailDigits,value);}
    public bool MailRequested {get=>mailRequested;private set {if(!value) MailDigits=""; this.RaiseAndSetIfChanged(ref mailRequested,value);}}
    private void ClearMail() { MailRequested=false; MailId=MailAddress=MailPassword=""; }

    private async Task MailStepAsync(bool verify,CancellationToken ct)
    {
        bool link=SignedIn;
        if(verify&&!MailRequested) return;
        var session=social.Session;
        var id=MailId; var address=MailAddress; var url=SocialUrl;
        var password=MailPassword;
        MailPassword="";
        FriendActionStatus="";
        SocialStatus=UiText.Current[verify?"MailChecking":"MailSending"];
        try
        {
            if(!link) {await EnsureSocialServiceAsync(ct); url=SocialUrl; social.NatPort=(int)NatPort;}
            if(session!=social.Session) return;
            if(!link && verify) {await writingCalls; ClearConversations();}
            await social.MailAsync(url,link?"link":"login",id,address,password,verify?MailDigits:null,ct);
            if(!verify)
            {
                if(session!=social.Session || address!=MailAddress || id!=MailId) return;
                MailDigits=""; MailRequested=true;
                SocialStatus=UiText.Current[link?"MailSentLink":"MailSent"];
            }
            else if(link) {ClearMail(); SocialStatus=UiText.Current["MailLinked"];}
            else await FinishSignInAsync(ct);
        }
        catch(Exception e) { SocialStatus=e is OperationCanceledException?"Подключение отменено":e.Message; }
    }
}
