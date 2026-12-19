using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Shop;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Shop;

internal sealed class MarketSale
{
    public int Schema=1,BaseGold,QuotedGain,QuotedMultiplier,PriceBefore,Multiplier,Primary=-1,Final=-1;
    public string Id="",Previous="",Market="",Save="",Player="",Profile="",Visit="",Intent="",Action="",Physical="",Definition="",Location="",ItemProof="",EnchantProof="";
    public string ItemDataProof="",EnchantDataProof="";
    public long Shelf,PriceVersion;
    public string State="Authorized",GoldProof="";
    internal const string OrderPrefix="Aura.Market.Sale/1/";
    internal static string Pointer(string member)=>"Aura.Market.CurrentSale/1/"+AtomicFileStore.Key(member);
    internal string MovedField=>"Aura.Market.Moved/1/"+Id;
    internal string PaidField=>"Aura.Market.Credited/1/"+Id;
    internal bool Unequip=>Action=="unequip";
    internal DataType Type=>Action=="sell-card"?DataType.Card:DataType.Relic;
    internal static string Hash(params object[] parts)=>AtomicFileStore.Key(JsonConvert.SerializeObject(parts));
    internal string Terms()=>Hash(Schema,Previous,Market,Save,Player,Profile,Visit,Shelf,Intent,Action,Physical,Definition,Location,ItemProof,ItemDataProof,EnchantProof,EnchantDataProof,BaseGold,QuotedMultiplier,QuotedGain);
    internal string Credit(int primary,int final)=>Hash(Id,PriceVersion,PriceBefore,Multiplier,primary,final);
    internal bool OwnerSettled(IDictionary<string,string> marks)=>State=="Cancelled"||
        State=="Completed"&&marks.TryGetValue(MovedField,out var moved)&&moved==Id&&
        (Unequip||GoldProof.Length>0&&marks.TryGetValue(PaidField,out var paid)&&paid==GoldProof);
    internal static string Contents(IDictionary<string,string> vars)=>Hash(vars.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>new[]{p.Key,p.Value}).ToArray());
    private static Dictionary<string,string> Variables(JToken? item)
    {
        if(item?["Vars"] is not JObject vars||vars.Properties().Any(p=>p.Value.Type!=JTokenType.String))throw new InvalidDataException("物品原变量不可核实。");
        return vars.Properties().ToDictionary(p=>p.Name,p=>(string)p.Value!,StringComparer.Ordinal);
    }
    internal static string Contents(JToken? item)=>Contents(Variables(item));

    // ICard.SetCardMsg runs InitScript again when an original card is restored.
    // Only literal assignments can prove defaults. The optional managed preparation
    // hook is terminal, and every additional field it produces stays in the digest.
    private static readonly Regex InitializationField=new(
        @"^self\.Vars:set_Item\(\s*""(BaseScript|CanSelf|NeedRemove)""\s*,\s*""([a-zA-Z0-9_]+)""\s*\)$",
        RegexOptions.CultureInvariant);

    internal string ItemContents(IDictionary<string,string> vars,IDictionary<string,string>? data=null)
    {
        string exact=Contents(vars);
        if (Type!=DataType.Card) return exact;
        if (data==null)
        {
            if(exact==ItemProof)return exact;
            var manager=GameConfigManager.Instance;
            if(manager==null || !manager.DataConfigCache.TryGetValue(Definition,out var cached)) return exact;
            data=cached?.data;
        }
        return data!=null && Contents(data)==ItemDataProof ? CardContents(vars,data) : exact;
    }

    internal static string CardContents(IDictionary<string,string> vars,IDictionary<string,string> data)
    {
        string exact=Contents(vars);
        if (!data.TryGetValue("InitScript",out string script) || string.IsNullOrEmpty(script)) return exact;
        var defaults=new Dictionary<string,string>(StringComparer.Ordinal);
        bool prepared=false;
        foreach(var line in script.Split(';'))
        {
            var statement=line.Trim();
            if(statement.Length==0)continue;
            if(prepared)return exact;
            if(statement=="CS.Aura.Core.Combat.Careers.CareerScriptBridge.Prepare(self)")
            {
                prepared=true;
                continue;
            }
            var match=InitializationField.Match(statement);
            if(!match.Success)return exact;
            string key=match.Groups[1].Value;
            string value=match.Groups[2].Value;
            if(!defaults.TryAdd(key,value) || vars.TryGetValue(key,out var actual) && actual!=value)return exact;
        }
        if(defaults.Count==0 || prepared && !defaults.ContainsKey("BaseScript"))return exact;
        // A warehouse preview may have initialized only this player's copy. New
        // quotes use the same canonical fields on both sides of that preview.
        var original=new Dictionary<string,string>(vars,StringComparer.Ordinal);
        foreach(string key in defaults.Keys)original.Remove(key);
        return Contents(original);
    }
    internal static readonly string[] Collections={"cardList","UnCardList","relicList","WithoutArmedRelicList"};
    internal static ObservableCollection<DataConfig> Collection(RoleTable r,string name)=>name switch
    {"cardList"=>r.cardList,"UnCardList"=>r.UnCardList,"relicList"=>r.relicList,"WithoutArmedRelicList"=>r.WithoutArmedRelicList,
        _=>throw new InvalidDataException("未知的永久仓位。")};
    private (string Location,DataConfig Item)[] Inventory(RoleTable r)=>Collections.SelectMany(name=>Collection(r,name)
        .Where(c=>c?.Vars!=null&&c.InstanceID==Physical).Select(c=>(name,c))).ToArray();
    internal static string? SourceIssue(IDictionary<string,string>? data,bool enchanted,IDictionary<string,string>? enchantData)
    {
        if(string.IsNullOrWhiteSpace(MarketCatalog.Read(data,"Id")))return "物品来源暂不可用，已保留原物。";
        if(enchanted&&string.IsNullOrWhiteSpace(MarketCatalog.Read(enchantData,"Id")))return "附魔来源暂不可用，已保留原物和附魔。";
        return null;
    }
    internal static string? SourceIssue(RoleTable role,DataConfig item)
    {
        var physical=MarketCatalog.Read(item.Vars,"InstanceID");
        if(physical.Length==0)return "无法核实物品身份，已保留原物。";
        if(role.enchasedDict==null)return "无法核实附魔记录，已保留原物。";
        bool enchanted=role.enchasedDict.TryGetValue(physical,out var attachment);
        var game=GameConfigManager.Instance;
        var dlc=game?.Dlc;
        if((RoleTable.Instance==null||role.Id==RoleTable.Instance.Id)&&
            (dlc==null||dlc.IsBlockedItem(item)||enchanted&&dlc.IsBlockedItem(attachment)))
            return "物品或附魔暂不可用，已保留原物。";
        var issue=SourceIssue(item.data,enchanted,attachment?.Vars==null?null:attachment.data);
        if(issue==null&&role.Id==RoleTable.Instance?.Id&&
            (game.AllowedRow(item.Type,MarketCatalog.Read(item.data,"Id"))==null||
             enchanted&&game.AllowedRow(DataType.EnchTag,MarketCatalog.Read(attachment!.data,"Id"))==null))
            return "物品或附魔已下架，已保留原物。";
        return issue;
    }
    private static string Attachment(RoleTable r,string physical)=>r.enchasedDict.TryGetValue(physical,out var a)?
        Contents(a?.Vars??throw new InvalidDataException("等待原附魔资料。")):"";
    private static string AttachmentData(RoleTable r,string physical)=>r.enchasedDict.TryGetValue(physical,out var a)?
        Contents(a?.data??throw new InvalidDataException("等待原附魔来源。")):"";
    internal bool IsOriginal(DataConfig item)=>item.data!=null&&item.Vars!=null&&item.Type==Type&&item.InstanceID==Physical&&
        Contents(item.data)==ItemDataProof&&ItemContents(item.Vars,item.data)==ItemProof;
    internal bool HasOriginalAttachment(RoleTable role)=>role.enchasedDict!=null&&
        (!role.enchasedDict.TryGetValue(Physical,out var a)||a?.data!=null&&a.Vars!=null)&&
        Attachment(role,Physical)==EnchantProof&&AttachmentData(role,Physical)==EnchantDataProof;
    internal string CurrentShape(RoleTable r)=>Hash(Inventory(r).Select(x=>Hash(x.Location,ItemContents(x.Item.Vars,x.Item.data))).ToArray(),Attachment(r,Physical));
    internal string CurrentShape(JToken r)
    {
        var entries=Collections.SelectMany(n=>r[n] is JArray list?list.Where(x=>(string?)x["Vars"]?["InstanceID"]==Physical)
            .Select(x=>Hash(n,ItemContents(Variables(x)))):throw new InvalidDataException("原库存没有本人栏目。")).ToArray();
        var attach=r["enchasedDict"]?[Physical];return Hash(entries,attach==null?"":Contents(attach));
    }
    internal static MarketSale Quote(RoleTable role,DataConfig item,string where,string action,MarketBuyback policy,bool indexedPreview=false)
    {
        if(SourceIssue(role,item) is string issue)throw new InvalidDataException(issue);
        string def=MarketCatalog.Read(item.data,"Id");
        if(string.IsNullOrEmpty(item.InstanceID)||string.IsNullOrEmpty(def)||!Collections.Contains(where))throw new InvalidDataException("缺少永久物品编号。");
        if(!int.TryParse(MarketCatalog.Read(item.data,"Rarity"),NumberStyles.Integer,CultureInfo.InvariantCulture,out int rank))rank=1;
        bool card=action=="sell-card",unequip=action=="unequip";
        if(!card&&!unequip&&action!="sell-relic"||card!=(item.Type==DataType.Card)||!card&&item.Type!=DataType.Relic||
            unequip&&(!policy.AllowUnequip||where!="relicList"))throw new InvalidDataException("该物品不支持所选交易。");
        var order=new MarketSale{Action=action,Player=role.Id,Physical=item.InstanceID,Definition=def,Location=where,
            ItemProof=card?CardContents(item.Vars,item.data):Contents(item.Vars),
            ItemDataProof=Contents(item.data),EnchantProof=Attachment(role,item.InstanceID),EnchantDataProof=AttachmentData(role,item.InstanceID),
            BaseGold=unequip?0:checked((card?policy.CardGold:policy.RelicGold)*Math.Max(1,rank)),
            QuotedMultiplier=role.MoneyMultiplier};
        order.QuotedGain=WalletNative.MoneyAfter(role.Money,order.BaseGold,role.MoneyMultiplier)-(int)role.Money;
        if(order.QuotedGain<0)throw new InvalidDataException("当前书面收购价会造成金币损失。");
        // The local display indexed the four collections once. The host always locates and
        // proves the physical copy again, including the persisted shape, before any mutation.
        if(indexedPreview)order.CheckLimits(role,item);
        else order.Before(role);
        return order;
    }
    internal string QuoteSignature()=>Hash(Action,Player,Physical,Definition,Location,ItemProof,ItemDataProof,EnchantProof,EnchantDataProof,BaseGold,QuotedMultiplier,QuotedGain);
    internal DataConfig Before(RoleTable role)
    {
        var found=Inventory(role);
        // The owner cancels a changed quote on InvalidDataException. A temporarily
        // unavailable source must leave the authorized sale pending instead.
        if(found.Length==1&&SourceIssue(role,found[0].Item) is string issue)throw new InvalidOperationException(issue);
        if(role.Id!=Player||found.Length!=1||found[0].Location!=Location||found[0].Item.Type!=Type||
            MarketCatalog.Read(found[0].Item.data,"Id")!=Definition||!IsOriginal(found[0].Item)||!HasOriginalAttachment(role))
            throw new InvalidDataException("原物、所在栏位或其附魔已经改变。");
        var item=found[0].Item;
        CheckLimits(role,item);
        return item;
    }
    private void CheckLimits(RoleTable role,DataConfig item)
    {
        if(Type==DataType.Card)
        {
            var tags=item.Vars.TryGetValue("Tag",out var v)?v:MarketCatalog.Read(item.data,"Tag");
            string enchantTags=role.enchasedDict.TryGetValue(Physical,out var attached)?
                (attached.Vars.TryGetValue("Tag",out var selected)?selected:MarketCatalog.Read(attached.data,"Tag")):"";
            if(tags.IndexOf("Eternal",StringComparison.OrdinalIgnoreCase)>=0||enchantTags.IndexOf("Eternal",StringComparison.OrdinalIgnoreCase)>=0)
                throw new InvalidDataException("永恒牌不能出售。");
            if(Data.Save.GameSaveManager.GetSaveType()=="Slot"&&(MarketCatalog.Read(item.data,"Type")=="诅咒"||tags.Contains("Curse")))
                throw new InvalidDataException("当前模式下不能出售诅咒牌。");
            if(Location=="cardList"&&role.cardList.Count<=role.CardBottomCount)throw new InvalidDataException("主牌组已达原生下限。");
        }
    }
    internal bool After(RoleTable role)
    {
        var held=Inventory(role);
        return role.Id==Player&&(Unequip?held.Length==1&&held[0].Location=="WithoutArmedRelicList"&&held[0].Item.Type==Type&&
            IsOriginal(held[0].Item)&&HasOriginalAttachment(role):held.Length==0&&Attachment(role,Physical)=="");
    }
    internal void DiskShape(JToken role,bool moved)=>CheckDisk(role,moved,false);
    internal bool NeedsHostLevelSync(JToken role,bool localHost)=>CheckDisk(role,false,localHost);

    // CmdNextMap increments the host's equipped relics after the map save. Only the
    // initial quote may request a synchronized write. All readbacks remain exact.
    private bool CheckDisk(JToken role,bool moved,bool allowHostLevelStep)
    {
        if((string?)role["Id"]!=Player||role["enchasedDict"] is not JObject enchants)throw new InvalidDataException("保存的原玩家或附魔表不存在。");
        var found=new List<(string Name,JToken Item)>();
        foreach(string name in Collections)
        {
            if(role[name] is not JArray rows)throw new InvalidDataException("缺少永久库存。");
            foreach(var row in rows.Where(r=>(string?)r["Vars"]?["InstanceID"]==Physical))found.Add((name,row));
        }
        var attach=enchants[Physical];string actual=attach==null?"":Contents(attach);
        if(moved&&!Unequip){if(found.Count==0&&actual=="")return false;}
        else if(found.Count==1&&found[0].Name==(moved?"WithoutArmedRelicList":Location)&&
            (string?)found[0].Item["Vars"]?["Id"]==Definition&&actual==EnchantProof)
        {
            var vars=Variables(found[0].Item);
            if(ItemContents(vars)==ItemProof)return false;
            if(allowHostLevelStep&&State=="Authorized"&&Location=="relicList"&&Type==DataType.Relic&&
                vars.TryGetValue("layersExperienced",out var value)&&
                int.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out int layers)&&layers<int.MaxValue)
            {
                vars["layersExperienced"]=(layers+1).ToString(CultureInfo.InvariantCulture);
                if(Contents(vars)==ItemProof)return true;
            }
        }
        throw new InvalidDataException("原冒险保存的实物、位置或附魔尚未匹配。");
    }
    internal int ExpectedCredit(int before)
    {
        if(QuotedGain<0||before<0||(long)before+QuotedGain>2147483646)throw new InvalidDataException("金币已接近原生上限，原出售报价仍保留，等待足够的入账空间。");
        return before+QuotedGain;
    }
    internal void AddCredit(RoleTable role,Action<int> capture)
    {
        int before=role.Money,expected=ExpectedCredit(before),liveRate=role.MoneyMultiplier;
        bool originalRateWorks=BaseGold>0&&WalletNative.MoneyAfter(before,BaseGold,QuotedMultiplier)==expected;
        int request=originalRateWorks?BaseGold:QuotedGain;
        bool restored=false;
        try
        {
            role.MoneyMultiplier=originalRateWorks?QuotedMultiplier:100;
            WalletGoldCapture.Add(role,request,actual=>{
                role.MoneyMultiplier=liveRate;restored=true;capture(actual);
            });
        }
        finally{if(!restored)role.MoneyMultiplier=liveRate;}
    }
    internal bool RemovedFromOwner(RoleTable role)=>role.Id==Player&&Inventory(role).Length==0;
    internal DataConfig? DetachMirroredOriginal(RoleTable role)
    {
        if(RemovedFromOwner(role))return null;
        var item=Before(role);
        if(!Stored(role,Location).Remove(item))throw new InvalidDataException("无法还原已确认的原移出。");
        return item;
    }
    internal DataConfig RebuildOriginal(SortedDictionary<string,string> vars,SortedDictionary<string,string> data)
    {
        if(ItemContents(vars,data)!=ItemProof||Contents(data)!=ItemDataProof||!vars.TryGetValue("InstanceID",out var physical)||physical!=Physical||
            !data.TryGetValue("Id",out var definition)||definition!=Definition)throw new InvalidDataException("原实物的私人原件损坏。");
        var item=new DataConfig(Definition,Type);
        item.data=new Dictionary<string,string>(data,StringComparer.Ordinal);item.Vars.Clear();
        foreach(var value in vars)item.Vars.Add(value.Key,value.Value);
        return item;
    }
    // Restore an already-observed native collection change without replaying its acquisition/removal listeners.
    private static readonly System.Reflection.PropertyInfo StoredItems=typeof(Collection<DataConfig>).GetProperty("Items",
        System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
    private static IList<DataConfig> Stored(RoleTable r,string name)=>(IList<DataConfig>)StoredItems.GetValue(Collection(r,name))!;
    internal void RestoreMoved(RoleTable role)
    {
        if(After(role))return;
        var item=Before(role);
        if(!Stored(role,Location).Remove(item))throw new InvalidDataException("原实物无法按已核准的移出回执恢复。");
        if(Unequip)Stored(role,"WithoutArmedRelicList").Add(item);else NativeEnchantmentBindings.ForgetMapping(role,Physical);
        if(!After(role))throw new InvalidDataException("原装卸位置仍需核对。");
    }
    internal static int Money(JToken r)=>r["money"]?.Type==JTokenType.Integer?(int)r["money"]!:throw new InvalidDataException("保存的金币字段无法读取。");
}
