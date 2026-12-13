using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Aura.Core.Api.Shop;
using Data.Save;

namespace Aura.Core.Shop;

internal sealed class MarketCatalog
{
    public int Schema=1,Slots,CardPrice,RelicPrice,RefreshPrice;
    public string Save="",Key="",Map="",Destination="",Seed="";
    public string[] Cards=Array.Empty<string>(),Relics=Array.Empty<string>();
    internal string Storage => "Aura.Market.Catalog/1/"+Key;
    internal static string Read(IDictionary<string,string>? map,string key)=>map!=null&&map.TryGetValue(key,out var value)?value??"":"";

    internal static MarketCatalog Freeze(PersonalMarket rule,string key,SaveInfo save,string identity)
    {
        var table=GameConfigManager.Instance;
        if(table?.GetTable(DataType.Card)?.dataDic?.Count is not >0 || table.GetTable(DataType.Relic)?.dataDic?.Count is not >0)
            throw new InvalidDataException("等待原卡和遗物目录。");
        var seed=string.IsNullOrWhiteSpace(save.Seed)?GameSaveManager.GetSeed().ToString():save.Seed;
        return Freeze(rule,key,identity,seed,table.GetTable(DataType.Card).Getlines(),table.GetTable(DataType.Relic).Getlines());
    }

    // A market owns its sources. Preparation choices only affect ordinary card offers.
    internal static MarketCatalog Freeze(PersonalMarket rule,string key,string identity,string seed,
        IEnumerable<Dictionary<string,string>> cards,IEnumerable<Dictionary<string,string>> relics)
    {
        static string[] Ids(IEnumerable<Dictionary<string,string>> eligible) => eligible
            .Select(row=>Read(row,"Id")).Where(id=>id.Length>0 && id[0]!='*')
            .Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal).ToArray();
        return new MarketCatalog { Save=identity,Key=key,Map=rule.MapRow,Destination=rule.Destination,
            Seed=seed,Slots=rule.Slots,CardPrice=rule.CardPrice,RelicPrice=rule.RelicPrice,RefreshPrice=rule.RefreshPrice,
            Cards=Ids(cards.Where(row=>rule.CardPacks.Contains(Read(row,"PackBelong")))),
            Relics=Ids(relics.Where(row=>int.TryParse(Read(row,"Rarity"),out var rarity)&&rule.RelicRarities.Contains(rarity))) };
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
        .Any(r=>r!=null && HeldRelicId(r.data,r.Vars)==id);

    // Exclude existing items even when a catalog reload leaves their cached definition empty.
    // Saved identity alone never authorizes a sale or grant.
    internal static string HeldRelicId(IDictionary<string,string>? definition,IDictionary<string,string>? saved)
    {
        string id=MarketCatalog.Read(definition,"Id");
        return string.IsNullOrWhiteSpace(id)?MarketCatalog.Read(saved,"Id"):id;
    }
    internal static MarketShelf First(MarketCatalog catalog,RoleTable role)
    {
        var shelf=new MarketShelf{Save=catalog.Save,Key=catalog.Key,Player=role.Id};
        shelf.Draw(catalog,role,false);
        return shelf;
    }
    internal void Draw(MarketCatalog catalog,RoleTable role,bool refresh)
    {
        if(refresh)Refreshes=checked(Refreshes+1);
        var seed=catalog.Seed+"|"+role.Id;string stream=refresh?"refresh.":"initial.";
        string[] Available(string[] pool,DataType type)=>pool.Where(id=>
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
