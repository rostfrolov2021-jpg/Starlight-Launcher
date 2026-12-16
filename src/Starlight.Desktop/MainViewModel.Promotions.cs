using System.Net;
using ReactiveUI;
using Starlight.Domain;
using Starlight.Infrastructure;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    private ShopBenefits benefits=new();
    private string promoText="", promoResult="", pairingCode="";
    public string PromoText { get=>promoText; set=>this.RaiseAndSetIfChanged(ref promoText,value??""); }
    public string PromoResult { get=>promoResult; private set=>this.RaiseAndSetIfChanged(ref promoResult,value); }
    public string PairingCode { get=>pairingCode; private set=>this.RaiseAndSetIfChanged(ref pairingCode,value); }
    public AsyncCommand ApplyPromo {get;private set;}=null!;
    public AsyncCommand OpenPanel {get;private set;}=null!;
    public string BenefitSummary
    {
        get
        {
            var labels=new List<string>();
            if(benefits.Discount>0) labels.Add(UiText.Current["ChestDiscount"]+" −"+benefits.Discount+"%");
            var counts=new[]{benefits.Common,benefits.Epic,benefits.Legend};
            for(int i=0;i<Offers.Length;i++)
                if(counts[i]>0) labels.Add(Offers[i].Name+" × "+counts[i]+" ("+Offers[i].Detail+")");
            return string.Join("   ·   ",labels);
        }
    }
    private void UpdateBenefits(ShopBenefits? value)
    {
        var next=value??new();
        if(benefits==next) return;
        benefits=next;
        RefreshStudio();
    }
    private async Task ShowPanelAsync()
    {
        if (!CanGrant || social.Session is not {} session) return;
        PairingCode="";
        try
        {
            var result=await WalletRequestAsync<PanelCode>(session,"wallet/panel",new {});
            if(session!=social.Session || !CanGrant || disposed) return;
            PairingCode=result.Code;
            _=ExpirePairAsync(result.Code);
            Shell.Open("https://rostfrolov2021-jpg.github.io/Starlight-Launcher/#panel");
        }
        catch(Exception) { if(session==social.Session) GrantStatus=UiText.Current["PanelError"]; }
    }
    private async Task ExpirePairAsync(string code)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(90),lifetime.Token); }
        catch(OperationCanceledException) { return; }
        if(PairingCode==code) PairingCode="";
    }
    private async Task ApplyPromoAsync()
    {
        if(!SignedIn || social.Session is not {} current) { PromoResult=UiText.Current["PromoLogin"]; return; }
        var code=PromoText.Trim();
        if(code.Length is <3 or >32) { PromoResult=UiText.Current["PromoInvalid"];return; }
        PromoResult=UiText.Current["PromoChecking"];
        try
        {
            var result=await WalletRequestAsync<PromoReceipt>(current,"wallet/redeem",new PromoInput(code));
            if(current!=social.Session || disposed || !SignedIn) return;
            walletRequest++;
            Rubies=result.Wallet.Balance;
            CanGrant=result.Wallet.CanGrant;
            UpdateBenefits(result.Wallet.Benefits);
            if(PromoText.Trim()==code) PromoText="";
            PromoResult=UiText.Current["PromoSuccess"]+"  ·  "+(result.Kind switch {
                "rubies"=>UiText.Current["PromoRubies"]+" +"+result.Amount,
                "discount"=>"−"+result.Amount+"%",
                "common"=>Offers[0].Name, "epic"=>Offers[1].Name, "legend"=>Offers[2].Name, _=>""
            });
            await RefreshWalletAsync();
        }
        catch(Exception e)
        {
            if(current!=social.Session || disposed) return;
            PromoResult=UiText.Current[(e as HttpRequestException)?.StatusCode switch {
                HttpStatusCode.Conflict=>"PromoUsed", HttpStatusCode.Gone=>"PromoGone",
                HttpStatusCode.NotFound=>"PromoInvalid", HttpStatusCode.TooManyRequests=>"PromoSlow",
                HttpStatusCode.UnprocessableEntity=>"PromoBetter", HttpStatusCode.Unauthorized=>"PromoLogin",
                _=>"PromoError"
            }];
            await RefreshWalletAsync();
        }
    }
}
