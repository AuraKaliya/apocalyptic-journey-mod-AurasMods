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

// Native auto-equip is deferred. Replacing a role (e.g. on reconnect)
// must restart the wait even if the pending order number hasn't changed.
internal sealed class MarketArrival
{
    private string order="";
    private object? holder;
    private int frame;

    internal bool Same(string id)=>order==id;
    internal void Reset(){order="";holder=null;}

    internal bool Ready(string id,object owner,int current,bool inserted)
    {
        if(inserted||order!=id||!ReferenceEquals(holder,owner))
        {
            order=id;holder=owner;frame=current;
            return false;
        }
        return unchecked(current-frame)>=2;
    }
}

internal sealed class MarketOrder
{
    public int Schema=1,Slot=-1,Price,TruthBefore,TruthAfter;
    public long ShelfRevision;
    public string Id="",Player="",Save="",Market="",Profile="",Node="",Kind="",Definition="",Instance="",Source="",Intent="";
    public string State="AwaitingTruth",Proof="",Reason="";
    [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)]
    public bool ReservedForOwner;
    public MarketShelf Result=null!;
    public SortedDictionary<string,string> ItemVars=new SortedDictionary<string,string>(StringComparer.Ordinal);
    internal string Terms()=>AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{Save,Player,Market,Profile,Node,Kind,Slot,
        ShelfRevision,Definition,Instance,Source,Price,Intent,ItemVars,Result}));
    internal string Field=>"Aura.Market.Receipt/1/"+Id;
    internal static string Active(string player)=>"Aura.Market.Active/1/"+AtomicFileStore.Key(player);
    internal bool HasAsset=>Kind=="card" || Kind=="relic";
    // A delayed host projection can outlive a local sale or transfer to the safe.
    // An existing receipt never authorizes manufacturing another copy.
    internal bool MayRestore(bool ownsAsset,bool stamped)=>
        HasAsset&&ownsAsset&&!stamped&&State is "Delivered" or "Observed";
    internal DataType Type=>Kind=="card"?DataType.Card:DataType.Relic;
    internal static string DefinitionSource(DataType type,string id,Func<DataType,string,string> resolve)
    {
        var manager=GameConfigManager.Instance;
        var row=manager?.AllowedRow(type,id);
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
        if(State=="Delivered"&&Kind=="relic")
        {
            // A scene save can upload the owner's initialized copy before the
            // deferred auto-equip and order acknowledgement have completed.
            if(Acquired(incoming))
            {
                DeliverySlot(incoming);
                if(!incoming.SpecialVarMap.ContainsKey(Field))incoming.SpecialVarMap[Field]=Id;
            }
            else if(Acquired(saved))throw new InvalidDataException("等待本人同步已获取的遗物。");
        }
        if(incoming.SpecialVarMap.TryGetValue(Field,out var mark))
        {
            if(mark!=Id)throw new InvalidDataException("角色上传包含另一笔商店原单。");
            // A receipt cannot replace a pending physical delivery. Only a completed
            // purchase may legitimately have been consumed, sold or moved elsewhere.
            if(State=="Delivered"&&HasAsset)DeliverySlot(incoming);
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
    internal bool Acquired(RoleTable role)=>Kind!="relic"||
        role.relicOwnSc.TryGetValue(Instance,out var ran)&&ran&&role.relicGets.ContainsKey(Definition);
    internal bool AcquiredOnDisk(JToken role)=>Kind!="relic"||
        (bool?)role["relicOwnSc"]?[Instance]==true&&role["relicGets"]?[Definition]!=null;

    // relicGets records a definition forever, even after a sale. Only guard
    // this order's own callback. An interrupted OwnScript can have side effects
    // before the native instance flag is set, so never run it a second time.
    internal void AcquireOnce(IDictionary<string,string> marks,Func<bool> acquired,Action insert)
    {
        if(acquired()){insert();return;}
        string key=Field+"/Acquiring";
        if(marks.ContainsKey(key))throw new UncertainMarketDelivery();
        marks.Add(key,Instance);
        try{insert();}
        finally
        {
            if(acquired())
            {
                marks.Remove(key);
                if(State=="Delivered")marks[Field]=Id;
            }
        }
    }

    // A remote host copy has no acquisition listeners. On loading a save taken
    // before the owner saw the delivery, restore only that unprocessed reserve entry.
    internal bool CompleteReservation(RoleTable role,Func<DataType,string,string> resolve)
    {
        if(Acquired(role))return false;
        var item=Find(role);
        int index=item==null?-1:role.WithoutArmedRelicList.IndexOf(item);
        if(State!="Delivered"||!ReservedForOwner||role.Id!=Player||!ReferenceEquals(role,RoleTable.Instance)||
            index<0||item==null||!ReferenceEquals(role.WithoutArmedRelicList[index],item)||
            !role.SpecialVarMap.TryGetValue(Field,out var stamp)||stamp!=Id||
            role.relicOwnSc.ContainsKey(Instance)||
            DefinitionSource(Type,Definition,resolve)!=Source||
            ItemVars.Any(pair=>!item.Vars.TryGetValue(pair.Key,out var value)||pair.Value!=value))
            throw new InvalidDataException("正在核对遗物的原生获取记录，未重复发放。");
        role.Listen();
        AcquireOnce(role.SpecialVarMap,()=>Acquired(role),()=>{
            try{role.WithoutArmedRelicList.RemoveAt(index);}
            finally
            {
                if(!Holds(role,true))role.WithoutArmedRelicList.Insert(Math.Min(index,role.WithoutArmedRelicList.Count),item);
            }
        });
        if(!Acquired(role))throw new InvalidDataException("等待本人遗物入库凭据。");
        return true;
    }
    internal string DeliverySlot(RoleTable role)
    {
        if(!HasAsset)return "";
        var item=Find(role,true);
        if(item!=null)
        {
            if(Kind=="relic"&&role.relicList.Any(entry=>ReferenceEquals(entry,item)))return "relicList";
            if(MarketSale.Collection(role,Reserve).Any(entry=>ReferenceEquals(entry,item)))return Reserve;
        }
        throw new InvalidDataException("等待收货实物与本人背包一致。");
    }
    // A failed first write can leave the reserved GUID in the owner's equipment by the
    // next frame. This exception applies only to that delivery, never to a fresh quote.
    internal bool RetriedEquipment(RoleTable role,Func<DataType,string,string> resolve)
    {
        if(State!="Delivering"||Kind!="relic"||role.Id!=Player)return false;
        var item=Find(role);
        if(item==null||!role.relicList.Any(entry=>ReferenceEquals(entry,item)))return false;
        // OwnScript legitimately changes instance counters on acquisition. Check the
        // original definition and the unique physical ID, never rerun that script.
        var current=GameConfigManager.Instance.AllowedRow(Type,Definition);
        if(current==null||DefinitionSource(Type,Definition,resolve)!=Source||
            MarketSale.Contents(current)!=MarketSale.Contents(item.data))
            throw new InvalidDataException("等待已付款遗物与原始交货记录一致。");
        return true;
    }
    internal void Observe(Action readBack)
    {
        if(State!="Delivered")throw new InvalidDataException("等待本单实物到达。");
        readBack();
        State="Observed";
    }
    internal bool OnDisk(JToken role,string? slot=null,bool recoveringEquipment=false)
    {
        if(!HasAsset)return false;
        bool found=false;
        foreach(string field in new[]{"cardList","UnCardList","relicList","WithoutArmedRelicList"})
        {
            if(role[field] is not JArray rows)throw new InvalidDataException("原角色缺少物理库存。");
            foreach(var row in rows.Where(r=>(string?)r["Vars"]?["InstanceID"]==Instance))
            {
                bool worn=Kind=="relic"&&field=="relicList"&&
                    (State is "Delivered" or "Observed"||recoveringEquipment&&State=="Delivering");
                if(found || field!=Reserve&&!worn || slot!=null&&field!=slot || (string?)row["Vars"]?["Id"]!=Definition)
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
        try
        {
            if(Kind=="relic"&&ReferenceEquals(role,RoleTable.Instance))
                AcquireOnce(role.SpecialVarMap,()=>Acquired(role),()=>reserve.Add(item));
            else reserve.Add(item);
        }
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
