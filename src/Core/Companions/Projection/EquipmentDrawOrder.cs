using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private static JObject DrawSection(JObject root,string key)
    {
        if(root[key]==null)root[key]=new JObject();
        return root[key] as JObject??throw new InvalidDataException("个人装备的原数据损坏："+key);
    }
    private static JObject DrawBook(CompanionCollectionFile.Development d)=>DrawSection((JObject)d.Body["development"]!,"equipmentDraws");
    private static JObject WishState(CompanionCollectionFile.Development d,string catalog)=>DrawSection(DrawSection(DrawBook(d),"catalogs"),catalog);
    private static JObject WishOrders(CompanionCollectionFile.Development d)=>DrawSection(DrawBook(d),"orders");
    private static string[] OriginSelection(DrawCatalog c,JObject state)
    {
        var pools=c.Registration.Pools;
        string poolId=(string?)state["pool"]??pools[0].Id;
        var pool=pools.FirstOrDefault(v=>v.Id==poolId)??throw new InvalidDataException("原选择的祈愿池来源缺失。");
        string target=(string?)state["target"]??pool.Sets.Keys.First();
        if(!pool.Sets.ContainsKey(target))throw new InvalidDataException("原选择的定轨套装来源缺失。");
        return new[]{poolId,target};
    }
    private static string DrawOrderId(string collection,string provider,string module,string player,string intent)=>Hash("equipment-draw",collection,provider,module,player,intent);
    private sealed class DrawRandom:IDisposable
    {
        private readonly RandomNumberGenerator rng=RandomNumberGenerator.Create();
        private readonly byte[] bytes=new byte[4];
        public void Dispose()=>rng.Dispose();
        internal int Next(int count)
        {
            if(count<=0)throw new InvalidDataException("未找到有效的随机候选。");
            uint n=(uint)count,limit=uint.MaxValue-uint.MaxValue%n,u;
            do{rng.GetBytes(bytes);u=BitConverter.ToUInt32(bytes,0);}while(u>=limit);
            return (int)(u%n);
        }
        internal T Weighted<T>(IEnumerable<KeyValuePair<T,int>> values)
        {
            var list=values.ToArray();int roll=Next(list.Sum(v=>v.Value));
            foreach(var choice in list){if(roll<choice.Value)return choice.Key;roll-=choice.Value;}
            throw new InvalidDataException("装备权重表无有效候选。");
        }
    }
    private sealed class DrawOrder
    {
        public int Schema=1,Cost,Capacity,StartPity,NextPity;
        public bool StartGuarantee,NextGuarantee;
        public long Revision;
        public string Id="",Collection="",Catalog="",Provider="",Module="",Person="",Player="",Intent="",Pool="",Target="",Material="",Source="",BeforeInventory="",State="Prepared",Proof="";
        public int? Before,After;
        public SortedDictionary<string,JObject> Items=new(StringComparer.Ordinal);
        internal string Terms()=>Hash(Id,Collection,Catalog,Provider,Module,Person,Player,Intent,Pool,Target,Material,Source,BeforeInventory,
            Invariant(Cost),Invariant(Capacity),Invariant(Revision),Invariant(StartPity),Invariant(NextPity),StartGuarantee.ToString(),NextGuarantee.ToString(),
            Aura.Core.State.Transactions.OperationJournal.Canonical(JObject.FromObject(Items)).ToString(Formatting.None));
        internal bool Valid()=>Schema==1&&Id==DrawOrderId(Collection,Provider,Module,Player,Intent)&&Named(Catalog)&&Named(Person)&&Named(Pool)&&Named(Target)&&
            Digest(Source)&&Digest(BeforeInventory)&&Cost>=0&&Capacity>=1&&Revision>=0&&StartPity>=0&&NextPity>=0&&Items!=null&&Items.Count>0&&Items.Count<=100&&
            Items.All(x=>Digest(x.Key)&&x.Value!=null&&x.Value["affixes"] is JArray rolls&&rolls.Count==1&&
                (string?)x.Value["catalog"]==Catalog&&(string?)x.Value["table"]==Source&&(string?)x.Value["material"]==Material&&
                x.Value["grade"]?.Type==JTokenType.Integer&&(int)x.Value["grade"]!>=1&&(int)x.Value["grade"]!<=3&&Named((string?)x.Value["rule"]))&&
            Proof==Terms()&&(State=="Prepared"||State=="Complete"&&Before.HasValue&&After.HasValue&&Before>=Cost&&Before-Cost==After||State=="Insufficient");
        internal EquipmentDrawReceipt View(string note)=>new EquipmentDrawReceipt(Intent,Person,Pool,Target,State,Cost,Before,After,State=="Complete"?Items.Keys:Array.Empty<string>(),note);
    }
    private static DrawOrder ReadOrder(JToken row)
    {
        var order=row.ToObject<DrawOrder>();
        if(order==null||!order.Valid())throw new InvalidDataException("祈愿原单与当时封存的来源、物品或钱包不相符。");
        return order;
    }
    private Result<Unit> ReserveDrawSpace(string collection,CompanionCollectionFile.Development d)
    {
        if(draws.Values.Any(c=>c.Registration.Definition.Collection==collection&&d.Items.Count>=c.Capacity))
            return Fail<Unit>(CoreErrorCode.Conflict,"装备仓库已满，请先腾出位置。");
        foreach(var row in WishOrders(d).Properties().Select(p=>p.Value).Where(p=>(string?)p["State"]=="Prepared"))
        {
            var held=ReadOrder(row);
            if(d.Items.Count+held.Items.Count>=held.Capacity)return Fail<Unit>(CoreErrorCode.Conflict,"这些仓位已经留给原祈愿。");
        }
        return Ok();
    }
    private static JObject RollStat(DrawCatalog c,string stat,int grade,bool main,DrawRandom random)
    {
        var range=c.Ranges[(stat,grade,main)];
        return new JObject{["stat"]=stat,["value"]=range.Min+random.Next(1+range.Max-range.Min)};
    }
    private DrawOrder PrepareDraw(SessionAccess actor,DrawCatalog c,CompanionCollectionFile.Development data,string intent,string person)
    {
        var reg=c.Registration;var spec=reg.Definition;
        if((string?)data.Body["initialRoster"]?["pendingWish"]?["catalog"]==reg.Id)throw new InvalidDataException("上一笔旧祈愿仍在核对本人付款凭据。");
        var state=WishState(data,reg.Id);var selected=OriginSelection(c,state);
        var orders=WishOrders(data);
        if(orders.Properties().Any(v=>v.Value is JObject val&&(string?)val["State"]=="Prepared"))
            throw new InvalidDataException("个人仓库仍有未收齐的祈愿，请先继续原单。");
        if(data.Items.Count>c.Capacity-c.Count)throw new InvalidDataException("个人仓库剩余位置不足。");
        var o=new DrawOrder{Collection=spec.Collection,Catalog=reg.Id,Provider=actor.Provider.Value,Module=actor.Module.Value,Player=actor.LocalPlayer.Id,Person=person,Intent=intent,
            Source=spec.Table.Sha256,Material=spec.Material,Capacity=c.Capacity,Cost=c.Cost,Revision=data.Revision,Pool=selected[0],Target=selected[1]};
        o.Id=DrawOrderId(o.Collection,o.Provider,o.Module,o.Player,intent);o.BeforeInventory=DrawBefore(data,o.Catalog);
        o.StartPity=state["pity"]==null?0:Number(state["pity"],0,c.HardPity-1);
        if(state["guarantee"]!=null&&state["guarantee"]!.Type!=JTokenType.Boolean)throw new InvalidDataException("祈愿定轨状态损坏。");
        o.StartGuarantee=(bool?)state["guarantee"]??false;o.NextPity=o.StartPity;o.NextGuarantee=o.StartGuarantee;
        var pool=reg.Pools.Single(p=>p.Id==o.Pool);var others=pool.Sets.Keys.Where(k=>k!=o.Target).ToArray();
        using var random=new DrawRandom();
        var grades=new int[c.Count];
        for(int index=0;index<grades.Length;index++)
        {
            int grade=o.NextPity+1>=c.HardPity?3:random.Weighted(c.Grades.OrderBy(p=>p.Key));
            grades[index]=grade;o.NextPity=grade==3?0:o.NextPity+1;
        }
        int missing=c.MinTwo-grades.Count(v=>v>=2);
        for(int i=grades.Length-1;i>=0&&missing>0;i--)if(grades[i]<2){grades[i]=2;missing--;}
        for(int index=0;index<grades.Length;index++)
        {
            int grade=grades[index];bool target=grade==3&&o.NextGuarantee&&c.Guarantee||others.Length==0||random.Next(100)<c.TargetPercent;
            string set=target?o.Target:others[random.Next(others.Length)];
            if(grade==3)o.NextGuarantee=c.Guarantee&&!target;
            var candidates=reg.Pieces.Where(p=>p.Set==set).ToArray();var piece=candidates[random.Next(candidates.Length)];
            string rule=actor.Provider.Value+"/"+piece.LocalId;var source=Rule(spec.Collection,rule,CompanionRuleKind.Equipment);
            if(!source.IsSuccess||source.Value.Rule.Slot!=piece.Slot||source.Value.Rule.Set!=actor.Provider.Value+"/"+piece.Set||
                !developmentRules[rule].Holders.Contains(actor))throw new InvalidDataException("原装备及其部位或所有者不可核对："+rule);
            string[] options=c.MainBySlot[piece.Slot];var roll=RollStat(c,options[random.Next(options.Length)],grade,true,random);
            string uid=Hash(o.Id,Invariant(index));
            var item=new JObject{["rule"]=rule,["origin"]=o.Id+"/"+index,["revision"]=1,["level"]=1,["catalog"]=o.Catalog,["table"]=o.Source,
                ["affixes"]=new JArray(roll),["draw"]=o.Id};
            Require(StampEquipment(rule,item,grade));o.Items.Add(uid,item);
        }
        o.Proof=o.Terms();if(!o.Valid())throw new InvalidDataException("生成的装备数据未能通过原单验证。");return o;
    }
}
