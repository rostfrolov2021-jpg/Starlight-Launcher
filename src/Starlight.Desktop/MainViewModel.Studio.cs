using Avalonia.Media;
using ReactiveUI;
using Starlight.Domain;
using Starlight.Infrastructure;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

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
        LoadShop();
    }

    // Only fixed demo bundles. No checkout or real-money value.
    private sealed record Bundle(string Id,string Ru,string En,string ContentsRu,string ContentsEn,string Preview,int Price);
    private static readonly Bundle[] Catalog = [
        new("common","Полярная ночь","Polar night","Зимняя шапка","Winter hat","hat.webp",120),
        new("epic","Королевский","Royal sky","Алый плащ","Scarlet cape","lobby/capes@2x.png",240),
        new("legend","Звездопад","Starfall","Анимация звезды","Star animation","build-icons/orb.png",360)
    ];
    public sealed record ShopCard(string Id,string Name,string Description,int Price,IImage Chest,IImage Preview,string Action,bool Available,AsyncCommand Buy);
    public ShopCard[] Offers {get;private set;} = [];
    private sealed record Wardrobe(string[] Owned, string? Equipped);
    private Wardrobe wardrobe = new([],null);
    private string? shopFile;
    private bool shopping;
    private string shopNotice="";
    public string ShopNotice {get=>shopNotice;set=>this.RaiseAndSetIfChanged(ref shopNotice,value);}
    public int Rubies => 1000-Catalog.Where(item=>wardrobe.Owned.Contains(item.Id)).Sum(item=>item.Price);
    public string ShopBalance => Rubies.ToString("N0");
    public IImage? EquippedPreview => Catalog.FirstOrDefault(x=>x.Id==wardrobe.Equipped) is { } item ? StudioArt.Picture(item.Preview) : null;
    public bool Equipped => EquippedPreview!=null;
    public bool StarEffect => wardrobe.Equipped=="legend";
    public bool StaticEffect => Equipped && !StarEffect;
    public string EquippedName => Offers.FirstOrDefault(x=>x.Id==wardrobe.Equipped)?.Description ?? "";
    public string ShopProfile => social.Session?.Name ?? UiText.T("Локальный профиль");
    private void LoadShop()
    {
        var key=social.Session is { } u ? Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(social.BaseUri+"|"+u.Id))) : "guest";
        var file=Path.Combine(paths.Config,"studio",key+".json");
        if(shopFile==file) return;
        shopFile=file; wardrobe=new([],null); ShopNotice="";
        try
        {
            if(File.Exists(file) && JsonSerializer.Deserialize<Wardrobe>(File.ReadAllText(file),JsonStore.Options) is { Owned: not null } saved)
                wardrobe=new(saved.Owned,saved.Equipped!=null && saved.Owned.Contains(saved.Equipped) ? saved.Equipped : null);
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { ShopNotice=UiText.T("Не удалось открыть коллекцию."); }
        RefreshStudio();
    }
    private void RefreshStudio()
    {
        var ru=UiText.Current.ResolvedLanguage=="ru";
        Offers=Catalog.Select(item=>{
            var owned=wardrobe.Owned.Contains(item.Id);
            var equipped=wardrobe.Equipped==item.Id;
            return new ShopCard(item.Id,ru?item.Ru:item.En,ru?item.ContentsRu:item.ContentsEn,item.Price,
                StudioArt.Picture("chests/"+item.Id+".png"),StudioArt.Picture(item.Preview),
                equipped?UiText.T("Снять"):owned?UiText.T("Надеть"):UiText.T("Купить"),
                owned || Rubies>=item.Price, new AsyncCommand(()=>ShopActionAsync(item,owned)));
        }).ToArray();
        foreach(var property in new[]{nameof(Offers),nameof(ShopBalance),nameof(EquippedPreview),nameof(Equipped),nameof(StarEffect),nameof(StaticEffect),nameof(EquippedName),nameof(ShopProfile)})
            this.RaisePropertyChanged(property);
    }
    private async Task ShopActionAsync(Bundle item,bool owned)
    {
        if(shopping || shopFile==null || owned!=wardrobe.Owned.Contains(item.Id) || (!owned && Rubies<item.Price)) return;
        shopping=true; var file=shopFile;
        try
        {
            var next=new Wardrobe(owned ? wardrobe.Owned : [..wardrobe.Owned,item.Id],wardrobe.Equipped==item.Id ? null : item.Id);
            await JsonStore.WriteAsync(file,next);
            if(file!=shopFile) return;
            wardrobe=next; RefreshStudio();
            ShopNotice=!owned?UiText.T("Предмет добавлен в коллекцию и надет."):UiText.T("Образ обновлён.");
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { ShopNotice=UiText.T("Не удалось сохранить покупку."); }
        finally {shopping=false;}
    }
}
