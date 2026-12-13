using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Shop;

internal sealed class UncertainMarketDelivery : IOException
{
    internal UncertainMarketDelivery(Exception? cause=null):base("原入库回调已改变目标仓库，需按原单核对。",cause){}
}

internal sealed class MarketOrder
{
    public int Schema=1,Slot=-1,Price,TruthBefore,TruthAfter;
    public long ShelfRevision;
    public string Id="",Player="",Save="",Market="",Profile="",Node="",Kind="",Definition="",Instance="",Source="",Intent="";
    public string State="AwaitingTruth",Proof="",Reason="";
    public MarketShelf Result=null!;
    public SortedDictionary<string,string> ItemVars=new SortedDictionary<string,string>(StringComparer.Ordinal);
    internal string Terms()=>AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{Save,Player,Market,Profile,Node,Kind,Slot,
        ShelfRevision,Definition,Instance,Source,Price,Intent,ItemVars,Result}));
    internal string Field=>"Aura.Market.Receipt/1/"+Id;
    internal static string Active(string player)=>"Aura.Market.Active/1/"+AtomicFileStore.Key(player);
    internal bool HasAsset=>Kind=="card" || Kind=="relic";
    internal DataType Type=>Kind=="card"?DataType.Card:DataType.Relic;
    internal static string DefinitionSource(DataType type,string id,Func<DataType,string,string> resolve)
    {
        var manager=GameConfigManager.Instance;
        var row=manager?.GetTable(type)?.GetOneById(id);
        if(row==null || !manager!.DataConfigCache.TryGetValue(id,out var cached) || cached?.data==null || cached.Type!=type || cached.isCompiling ||
            JsonConvert.SerializeObject(row.OrderBy(x=>x.Key,StringComparer.Ordinal))!=JsonConvert.SerializeObject(cached.data.OrderBy(x=>x.Key,StringComparer.Ordinal)))
            throw new InvalidDataException("原商品已缺失、缓存仍在装载或已有另一版本。");
        return resolve(type,id);
    }
    internal void FreezeItem(Func<DataType,string,string> resolve)
    {
        Source=DefinitionSource(Type,Definition,resolve);
        var item=new DataConfig(Definition,Type);Instance=item.InstanceID;
        ItemVars=new SortedDictionary<string,string>(item.Vars,StringComparer.Ordinal);
    }
    internal bool Holds(RoleTable role,bool ownershipOnly=false)=>Find(role,ownershipOnly)!=null;
    internal void PreserveDelivery(RoleTable saved,RoleTable incoming)
    {
        if(saved.SpecialVarMap==null || !saved.SpecialVarMap.TryGetValue(Field,out var receipt) || receipt!=Id)
            throw new InvalidDataException("等待房主恢复本单的原角色收据。");
        if(incoming.SpecialVarMap.TryGetValue(Field,out var mark))
        {
            if(mark!=Id)throw new InvalidDataException("角色上传包含另一笔商店原单。");
            return;
        }
        if(HasAsset)
        {
            var expected=Find(saved);var stale=Find(incoming);
            if(stale!=null)
            {
                incoming.cardList.Remove(stale);incoming.UnCardList.Remove(stale);
                incoming.relicList.Remove(stale);incoming.WithoutArmedRelicList.Remove(stale);
                if(incoming.enchasedDict!=null)NativeEnchantmentBindings.ForgetMapping(incoming,Instance);
            }
            if(expected!=null)
            {
                if(saved.cardList.Contains(expected))incoming.cardList.Add(expected);
                else if(saved.UnCardList.Contains(expected))incoming.UnCardList.Add(expected);
                else if(saved.relicList.Contains(expected))incoming.relicList.Add(expected);
                else incoming.WithoutArmedRelicList.Add(expected);
                if(saved.enchasedDict?.TryGetValue(Instance,out var enchant)==true)
                {
                    if(incoming.enchasedDict==null)throw new InvalidDataException("上传角色缺少原装备附魔表。");
                    NativeEnchantmentBindings.RestoreMapping(incoming,Instance,enchant);
                }
            }
        }
        incoming.SpecialVarMap[Field]=Id;
    }
    // An already delivered item can outlive the active definition. The saved
    // identity can establish possession for the view, never a source for delivery.
    internal bool MatchesInventory(bool sameType,IDictionary<string,string>? vars,IDictionary<string,string>? data,bool ownershipOnly)
    {
        if(!sameType||Instance.Length==0||Definition.Length==0||MarketCatalog.Read(vars,"InstanceID")!=Instance)return false;
        string saved=MarketCatalog.Read(vars,"Id"),live=MarketCatalog.Read(data,"Id");
        if(saved.Length>0&&saved!=Definition)return false;
        if(live.Length>0)return live==Definition;
        return ownershipOnly&&saved==Definition;
    }
    private DataConfig? Find(RoleTable role,bool ownershipOnly=false)
    {
        var matches=role.cardList.Concat(role.UnCardList).Concat(role.relicList).Concat(role.WithoutArmedRelicList)
            .Where(item=>item?.Vars!=null&&item.InstanceID==Instance).ToArray();
        if(matches.Length>1 || matches.Length==1 && !MatchesInventory(matches[0].Type==Type,matches[0].Vars,matches[0].data,ownershipOnly))
            throw new InvalidDataException("原商品实例身份已冲突。");
        return matches.SingleOrDefault();
    }
    internal string Reserve=>Kind=="card"?"UnCardList":"WithoutArmedRelicList";
    internal bool InReserve(RoleTable role)
    {
        var item=Find(role);return item!=null && (Kind=="card"?role.UnCardList:role.WithoutArmedRelicList).Contains(item);
    }
    internal bool OnDisk(JToken role)
    {
        if(!HasAsset)return false;
        bool found=false;
        foreach(string field in new[]{"cardList","UnCardList","relicList","WithoutArmedRelicList"})
        {
            if(role[field] is not JArray rows)throw new InvalidDataException("原角色缺少物理库存。");
            foreach(var row in rows.Where(r=>(string?)r["Vars"]?["InstanceID"]==Instance))
            {
                if(found || field!=Reserve || (string?)row["Vars"]?["Id"]!=Definition)
                    throw new InvalidDataException("原商品已在其他位置或有另一来源。");
                found=true;
            }
        }
        return found;
    }
    internal void CheckSpace(RoleTable role)
    {
        if(Kind=="card" && role.UnCardList.Count>=role.MaxAlCardCount)throw new InvalidDataException("卡牌仓库已满。");
        if(Kind=="relic" && MarketShelf.HasRelic(role,Definition))throw new InvalidDataException("该玩家已经持有这件遗物。");
    }
    internal DataConfig? Grant(RoleTable role,bool restoring,Func<DataType,string,string> resolve)
    {
        if(!HasAsset || Holds(role))return null;
        if(!restoring)CheckSpace(role);
        if(DefinitionSource(Type,Definition,resolve)!=Source)throw new InvalidDataException("等待该商品封存时的原版本。");
        var item=new DataConfig(Definition,Type);item.Vars.Clear();
        foreach(var pair in ItemVars)item.Vars[pair.Key]=pair.Value;
        if(item.InstanceID!=Instance)throw new InvalidDataException("原商品编号无法恢复。");
        var reserve=Kind=="card"?role.UnCardList:role.WithoutArmedRelicList;
        try{reserve.Add(item);}
        catch(Exception error)
        {
            // ObservableCollection inserts first and then invokes external listeners.
            if(!reserve.Any(value=>ReferenceEquals(value,item)) || !InReserve(role))throw new UncertainMarketDelivery(error);
        }
        if(!reserve.Any(value=>ReferenceEquals(value,item)) || !InReserve(role))throw new UncertainMarketDelivery();
        return item;
    }
    private ProfileTruthDebit Payment()=>new ProfileTruthDebit(Id,Profile,Field,Price);
    internal string Debit(GameRuntimeData profile,Func<bool> canStart)
    {
        string receipt=Payment().Apply(profile,out var before,out var after,canStart:canStart);
        if(receipt.Length!=0){TruthBefore=before;TruthAfter=after;}
        return receipt;
    }
    internal bool ReadStamp(string stamp,out int before,out int after)=>Payment().ReadStamp(stamp,out before,out after);
}
