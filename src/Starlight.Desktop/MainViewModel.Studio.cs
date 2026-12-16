using Avalonia.Media;
using ReactiveUI;
using Starlight.Domain;
using Starlight.Infrastructure;

namespace Starlight.Desktop;

public sealed partial class MainViewModel
{
    private string newServerIcon="command-block";
    public string NewServerIcon {get=>newServerIcon; set=>this.RaiseAndSetIfChanged(ref newServerIcon,value);}
    public bool IsShop => Page == 9;
    public bool HasInstances => Instances.Count>0;
    public bool HasSelectedInstance => SelectedInstance != null;
    public bool HasSelectedServer => SelectedServer != null;
    public Func<bool,string?,Task<string?>>? ChooseArtwork {get;set;}
    public AsyncCommand PickNewIcon {get;private set;} = null!;
    public AsyncCommand PickServerIcon {get;private set;} = null!;
    public AsyncCommand EditInstanceIcon {get;private set;} = null!;
    public AsyncCommand EditServerIcon {get;private set;} = null!;
    public AsyncCommand PickEmoji {get;private set;} = null!;
    private void InitializeStudio()
    {
        Instances.CollectionChanged += (_,_)=> this.RaisePropertyChanged(nameof(HasInstances));
        PickNewIcon=Command("Иконка сборки",Work.None,async _=>{
            if (ChooseArtwork!=null && await ChooseArtwork(false,NewIcon) is { } key) NewIcon=key;
        });
        PickServerIcon=Command("Иконка сервера",Work.None,async _=>{
            if (ChooseArtwork!=null && await ChooseArtwork(false,NewServerIcon) is { } key) NewServerIcon=key;
        });
        EditInstanceIcon=Command("Иконка сборки",Work.Game,async ct=>{
            var item=RequireInstance();
            if (ChooseArtwork==null || await ChooseArtwork(false,item.Icon) is not { } key) return;
            var file=Path.Combine(paths.InstanceRoot(item.Id),"instance.json");
            var latest=await JsonStore.ReadAsync<Instance>(file,ct) ?? throw new IOException("Сборка не найдена.");
            var updated=latest with { Icon=key };
            await instances.SaveAsync(updated,ct);
            var select=SelectedInstance?.Id==item.Id;
            Instances[Instances.IndexOf(item)]=updated;
            if(select) SelectedInstance=updated;
        });
        EditServerIcon=Command("Иконка сервера",Work.Server,async ct=>{
            var item=SelectedServer ?? throw new InvalidOperationException(UiText.T("Выберите сервер."));
            if (ChooseArtwork==null || await ChooseArtwork(false,item.Icon) is not { } key) return;
            var file=Path.Combine(paths.Server(item.Id),"server.json");
            var server=await JsonStore.ReadAsync<LocalServer>(file,ct) ?? throw new IOException("Сервер не найден.");
            var updated=server with { Icon=key };
            await JsonStore.WriteAsync(file,updated,ct);
            var select=SelectedServer?.Id==item.Id;
            Servers[Servers.IndexOf(item)]=updated;
            if(select) SelectedServer=updated;
        });
        PickEmoji=new(async ()=>{
            if (ChooseArtwork==null || await ChooseArtwork(true,null) is not { } id) return;
            var value=MessageText+$":eltaller{id}:";
            if(value.Length<=4000) MessageText=value;
            else FriendActionStatus=UiText.T("Сообщение слишком длинное.");
        });
        InitializeWallet();
        RefreshStudio();
    }

    // The v1.5.0 wardrobe was a local demo, never an entitlement or a payment record.
    public const int RubiesPerRuble = 10;
    public sealed record ShopCard(string Name, string Detail, string Price, IImage Art,
        IImage? Preview = null, bool Animated = false, bool Support = false);
    public ShopCard[] RubyPacks { get; private set; } = [];
    public ShopCard[] Offers { get; private set; } = [];

    private void RefreshStudio()
    {
        bool ru = UiText.Current.ResolvedLanguage == "ru";
        string Units(int count) => ru ? $"{count} рубинов" : $"{count} rubies";
        string ChestPrice(int count) => benefits.Discount==0 ? Units(count) :
            Units((int)Math.Ceiling(count*(100-benefits.Discount)/100m))+"  ·  −"+benefits.Discount+"%";
        ShopCard Pack(string art, string russian, string english, int rubles) =>
            new(ru ? russian : english, Units(rubles * RubiesPerRuble), $"{rubles} ₽",
                StudioArt.Picture(art == "ruby" ? "ruby.png" : $"packs/{art}.png"));
        RubyPacks = [
            Pack("ruby", "Рубин", "Ruby", 1),
            Pack("starter", "Стартовый набор", "Starter pack", 2),
            Pack("handful", "Горсть", "Handful", 5),
            Pack("pouch", "Мешочек", "Pouch", 10),
            Pack("purse", "Кошель", "Purse", 12),
            Pack("treasury", "Россыпь", "Gem pile", 20),
            Pack("casket", "Ящик", "Crate", 24),
            Pack("trove", "Сокровищница", "Treasure chest", 36),
            Pack("chests", "Два сундука", "Twin chests", 50),
            Pack("hoard", "Гора рубинов", "Ruby hoard", 75),
            Pack("vault", "Сейф", "Vault", 100),
            new(ru ? "Есть вопрос?" : "Questions?", ru ? "Администрация" : "Contact us", "→",
                StudioArt.Picture("lobby/duo@2x.webp"), Support: true)
        ];
        Offers = [
            new(ru ? "Полярная ночь" : "Polar night", ru ? "Зимняя шапка" : "Winter hat",
                ChestPrice(120), StudioArt.Picture("chests/common.png"), StudioArt.Picture("hat.webp")),
            new(ru ? "Королевский" : "Royal sky", ru ? "Алый плащ" : "Scarlet cape",
                ChestPrice(240), StudioArt.Picture("chests/epic.png"), StudioArt.Picture("lobby/capes@2x.png")),
            new(ru ? "Звездопад" : "Starfall", ru ? "Анимация звезды" : "Star animation",
                ChestPrice(360), StudioArt.Picture("chests/legend.png"), StudioArt.Picture("build-icons/orb.png"), Animated: true)
        ];
        this.RaisePropertyChanged(nameof(RubyPacks));
        this.RaisePropertyChanged(nameof(Offers));
        this.RaisePropertyChanged(nameof(BenefitSummary));
    }
}
