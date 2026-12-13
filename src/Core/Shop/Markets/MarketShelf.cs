using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Aura.Core.Api.Shop;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Shop;

internal sealed class MarketCatalog
{
    public int Schema=1,Slots,CardPrice,RelicPrice,RefreshPrice;
    public string Save="",Key="",Map="",Destination="",Seed="",Legacy="";
    public string[] Cards=Array.Empty<string>(),Relics=Array.Empty<string>();
    internal string Storage => "Aura.Market.Catalog/1/"+Key;
    internal static string Read(IDictionary<string,string> map,string key)=>map.TryGetValue(key,out var value)?value:"";
    internal static string[] Split(string raw)=>raw.Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries);

    internal static MarketCatalog Freeze(PersonalMarket rule,string key,SaveInfo save,string identity)
    {
        var table=GameConfigManager.Instance;
        if(table?.GetTable(DataType.Card)?.dataDic?.Count is not >0 || table.GetTable(DataType.Relic)?.dataDic?.Count is not >0)
            throw new InvalidDataException("等待原卡和遗物目录。");
        var legacy=rule.LegacyPrefix;
        bool saved=false;
        if(legacy!=null)
        {
            string initialized=Read(save.GameVars,legacy+"RunInitialized"),version=Read(save.GameVars,legacy+"RunVersion");
            bool hasPool=new[]{"RunInitialized","RunVersion","CardPool","RelicPool","RunSeed"}.Any(k=>save.GameVars.ContainsKey(legacy+k));
            if(hasPool)
            {
                if(initialized!="1" || version!="1" && version!="2" && version!="")
                    throw new InvalidDataException("旧商店目录版本或初始化状态不可解析。");
                saved=true;
            }
        }
        string[] Pool(DataType type) => table.GetTable(type).Getlines()
            .Where(row=>type==DataType.Card ? rule.CardPacks.Contains(Read(row,"PackBelong")) :
                int.TryParse(Read(row,"Rarity"),out var rarity) && rule.RelicRarities.Contains(rarity))
            .Select(row=>Read(row,"Id")).Where(id=>id.Length>0 && id[0]!='*')
            .Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
        if(saved && (!save.GameVars.ContainsKey(legacy+"CardPool") || !save.GameVars.ContainsKey(legacy+"RelicPool") ||
            string.IsNullOrEmpty(Read(save.GameVars,legacy+"RunSeed"))))throw new InvalidDataException("旧商店原奖池或随机种子缺失。");
        return new MarketCatalog { Save=identity,Key=key,Map=rule.MapRow,Destination=rule.Destination,
            Seed=saved?Read(save.GameVars,legacy+"RunSeed"):(!string.IsNullOrWhiteSpace(save.Seed)?save.Seed:GameSaveManager.GetSeed().ToString()),
            Slots=rule.Slots,CardPrice=rule.CardPrice,RelicPrice=rule.RelicPrice,RefreshPrice=rule.RefreshPrice,Legacy=legacy??"",
            Cards=saved?Split(Read(save.GameVars,legacy+"CardPool")):Pool(DataType.Card),
            Relics=saved?Split(Read(save.GameVars,legacy+"RelicPool")):Pool(DataType.Relic) };
    }
}

internal sealed class MarketShelf
{
    public int Schema=1,Refreshes;
    public long Revision=1;
    public string Save="",Key="",Player="";
    public string[] Cards=Array.Empty<string>(),Relics=Array.Empty<string>();
    public bool[] Sold=Array.Empty<bool>();
    public bool RelicUsed;
    internal string Storage => "Aura.Market.Shelf/1/"+Key+"/"+Aura.Foundation.Storage.AtomicFileStore.Key(Player);
    internal static bool HasRelic(RoleTable role,string id)=>role.relicList.Concat(role.WithoutArmedRelicList)
        .Any(r=>r?.data!=null && MarketCatalog.Read(r.data,"Id")==id);
    internal static MarketShelf First(MarketCatalog catalog,RoleTable role,Func<string,bool> retired)
    {
        var shelf=new MarketShelf{Save=catalog.Save,Key=catalog.Key,Player=role.Id};
        string Field(string name)=>MarketCatalog.Read(role.SpecialVarMap,catalog.Legacy+name);
        string[] Slots(string name)
        {
            var raw=Field(name).Split('|');
            if(raw.Length!=catalog.Slots)throw new InvalidDataException("旧货架槽数不符合原声明。");
            return raw;
        }
        var values=role.SpecialVarMap;
        bool hasLegacy=catalog.Legacy.Length>0 && values.Keys.Any(key=>key.StartsWith(catalog.Legacy,StringComparison.Ordinal));
        string header=Field("PlayerVersion"),initialized=Field("PlayerInitialized");
        if(hasLegacy && (initialized!="" && initialized!="1" || header!="" && header!="1" && header!="2" ||
            header=="2" && initialized!="1" || (header=="" || header=="1") &&
            (values.ContainsKey(catalog.Legacy+"CurrentCards") || values.ContainsKey(catalog.Legacy+"CardBoughtSlots") ||
             !values.ContainsKey(catalog.Legacy+"CurrentCard") && !values.ContainsKey(catalog.Legacy+"CurrentRelic") &&
             !values.ContainsKey(catalog.Legacy+"BoughtRelics"))))
            throw new InvalidDataException("旧玩家货架版本或字段结构无法识别。");
        if(hasLegacy && header=="2")
        {
            shelf.Cards=Slots("CurrentCards"); shelf.Relics=Slots("CurrentRelics");
            var bought=Slots("CardBoughtSlots");
            if(bought.Any(value=>value!="0" && value!="1") || Field("RelicPurchaseUsed")!="0" && Field("RelicPurchaseUsed")!="1" ||
                !int.TryParse(Field("RefreshCount"),out shelf.Refreshes) ||
                shelf.Refreshes<0)throw new InvalidDataException("旧货架的已购或刷新记录不可解析。");
            shelf.Sold=bought.Select(value=>value=="1").ToArray();shelf.RelicUsed=Field("RelicPurchaseUsed")=="1";
            return shelf;
        }
        shelf.Draw(catalog,role,false,retired);
        if(hasLegacy)
        {
            void FirstSlot(string[] slots,string prior,string[] pool)
            {
                if(prior.Length==0 || !pool.Contains(prior))return;
                var ordered=new[]{prior}.Concat(slots.Where(id=>id!=prior && id.Length>0)).ToArray();
                for(int i=0;i<slots.Length;i++)slots[i]=i<ordered.Length?ordered[i]:"";
            }
            FirstSlot(shelf.Cards,Field("CurrentCard"),catalog.Cards);
            FirstSlot(shelf.Relics,Field("CurrentRelic"),catalog.Relics.Where(id=>!HasRelic(role,id)).ToArray());
            shelf.Sold[0]=Field("CardBought")=="1" && Field("CurrentCard")==shelf.Cards[0] && shelf.Cards[0].Length>0;
            var used=Field("RelicPurchaseUsed");var cardBought=Field("CardBought");
            if(used!="" && used!="0" && used!="1" || cardBought!="" && cardBought!="0" && cardBought!="1")
                throw new InvalidDataException("旧玩家的购买机会无法核对。");
            shelf.RelicUsed=used=="1" || MarketCatalog.Split(Field("BoughtRelics")).Length>0;
            if(Field("RefreshCount")!="" && (!int.TryParse(Field("RefreshCount"),out shelf.Refreshes) || shelf.Refreshes<0))
                throw new InvalidDataException("旧玩家的刷新次数无法核对。");
        }
        return shelf;
    }
    internal void Draw(MarketCatalog catalog,RoleTable role,bool refresh,Func<string,bool> retired)
    {
        if(refresh)Refreshes=checked(Refreshes+1);
        var seed=catalog.Seed+"|"+role.Id;string stream=refresh?"refresh.":"initial.";
        string[] Available(string[] pool,DataType type)=>pool.Where(id=>
            (type!=DataType.Card || !retired(id)) &&
            GameConfigManager.Instance.GetTable(type).GetOneById(id)!=null &&
            (type!=DataType.Relic || !HasRelic(role,id))).ToArray();
        Cards=Sample(Available(catalog.Cards,DataType.Card),seed,stream+"cards",Refreshes,catalog.Slots);
        Relics=Sample(Available(catalog.Relics,DataType.Relic),seed,stream+"relics",Refreshes,catalog.Slots);
        Sold=new bool[catalog.Slots];
    }
    private static string[] Sample(string[] source,string seed,string stream,int count,int slots)
    {
        var pool=source.ToList();var output=Enumerable.Repeat("",slots).ToArray();
        using var sha=SHA256.Create();
        for(int i=0;i<slots && pool.Count>0;i++)
        {
            var bytes=sha.ComputeHash(Encoding.UTF8.GetBytes(seed+"|"+stream+"."+i.ToString(CultureInfo.InvariantCulture)+"|"+count.ToString(CultureInfo.InvariantCulture)));
            uint value=((uint)bytes[0]<<24)|((uint)bytes[1]<<16)|((uint)bytes[2]<<8)|bytes[3];
            int at=(int)(value%(uint)pool.Count);output[i]=pool[at];pool.RemoveAt(at);
        }
        return output;
    }
}
