using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Rewards;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private const string DeckSeal="Aura.Expedition.IntentAsset/1/";
    private sealed class DeckOrder
    {
        public string Id="",Save="",Player="",Run="",Mode="",Intent="",Card="",Source="";
        public string[] Result=Array.Empty<string>();
        internal string Physical(int index)=>new Guid(OpeningOrder.Hash(new object[]{Id,index}).Substring(0,32)).ToString();
        internal string Seal(int index)=>NativePrizeAsset.Stamp(Id,Player,Save,DataType.Card,Card,Physical(index));
        internal bool Complete=>Result.All(r=>r!="");
    }
    private readonly Dictionary<string,DeckOrder> openDeckOrders=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(FightManager Fight,object Epoch)> deckPiles=new(StringComparer.Ordinal);
    private readonly HashSet<string> drawingCopies=new(StringComparer.Ordinal);
    private string deckArchive="";
    private TimeSpan pollDeckOrders;
    private string DeckDirectory(string save,string player)=>AtomicFileStore.Resolve(World.FinaleRoot,
        "exp/intents/"+AtomicFileStore.Key(save+"\n"+player).Substring(0,20));
    private static string DeckFile(string dir,string id)=>Path.Combine(dir,id.Substring(0,32)+".json");
    private static void SaveDeckOrder(string path,DeckOrder order)
    {
        var body=JObject.FromObject(order);
        AtomicFileStore.Write(path,AtomicFileStore.Utf8(new JObject{["version"]=1,["body"]=body,["digest"]=OpeningOrder.Hash(body)}.ToString(Formatting.None)));
    }
    private static DeckOrder LoadDeckOrder(string path,string save,string player)
    {
        var file=JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)));
        if((int?)file["version"]!=1||file["body"] is not JObject body||(string?)file["digest"]!=OpeningOrder.Hash(body))
            throw new InvalidDataException("敌方塞牌原单内容或校验失败。");
        var d=body.ToObject<DeckOrder>();
        if(d==null||!WalletNative.Digest(d.Id)||d.Player!=player||d.Save!=save||string.IsNullOrWhiteSpace(d.Intent)||
            string.IsNullOrWhiteSpace(d.Card)||string.IsNullOrEmpty(d.Run)||string.IsNullOrEmpty(d.Mode)||!WalletNative.Digest(d.Source)||d.Result==null||
            d.Result.Length<1||d.Result.Length>16||d.Result.Any(r=>r!=""&&r!="Received"&&r!="Full")||
            Path.GetFileName(path)!=d.Id.Substring(0,32)+".json")throw new InvalidDataException("敌方塞牌原单与玩家、原存档或原文件不符。");
        return d;
    }
    private void ReadDeckOrders(string dir,string save,string player)
    {
        if(deckArchive==dir)return;
        openDeckOrders.Clear();deckPiles.Clear();drawingCopies.Clear();
        if(Directory.Exists(dir))foreach(var file in Directory.EnumerateFiles(dir,"*.json"))
        {
            try{var order=LoadDeckOrder(file,save,player);if(!order.Complete)openDeckOrders.Add(order.Id,order);}
            catch(Exception e){Diag.For(World.Log, "expedition.intent-file-unavailable")?.Write(("file", Path.GetFileName(file)), ("reason", e.GetBaseException()));}
        }
        deckArchive=dir;
    }
    private void StartDeckOrder(string id,DeckIntent intent,RoleTable role)
    {
        string save=World.CurrentSave,dir=DeckDirectory(save,role.Id),path=DeckFile(dir,id);
        ReadDeckOrders(dir,save,role.Id);
        DeckOrder order;
        if(File.Exists(path))order=LoadDeckOrder(path,save,role.Id);
        else
        {
            order=new DeckOrder{Id=id,Save=save,Player=role.Id,Run=intent.Rule.Expedition!.Run,Mode=intent.Rule.Plan.ModeId,Intent=intent.Terms.Intent.Id,
                Card=intent.Terms.Card.Id,Source=intent.Terms.Card.Source,Result=Enumerable.Repeat("",intent.Terms.Card.Amount).ToArray()};
            openDeckOrders[id]=order;deckPiles[id]=(intent.Rule.Fight,intent.Epoch);
            SaveDeckOrder(path,order);
        }
        if(order.Complete)return;
        openDeckOrders[id]=order;
        ApplyDeckOrder(path,order,role);
    }
    internal void TickDeckOrders()
    {
        if(World.IsRemote||RuntimeClock.Elapsed<pollDeckOrders||!World.HostAccess.HasLocalPlayer||
            RoleTable.Instance is not RoleTable role||!role.IsStarted||World.CurrentSave.Length==0||WalletNative.CurrentSave()==null)return;
        pollDeckOrders=RuntimeClock.AfterSeconds(1);
        try
        {
            string dir=DeckDirectory(World.CurrentSave,role.Id);ReadDeckOrders(dir,World.CurrentSave,role.Id);
            foreach(var order in openDeckOrders.Values.ToArray())
                try{ApplyDeckOrder(DeckFile(dir,order.Id),order,role);}
                catch(Exception e){ExpeditionProblem(e);}
        }
        catch(Exception e){ExpeditionProblem(e);}
    }
    private void ApplyDeckOrder(string path,DeckOrder order,RoleTable role)
    {
        var save=WalletNative.CurrentSave();
        if(save?.roleTable==null||World.IsRemote||World.CurrentSave!=order.Save||role.Id!=order.Player||
            !ReferenceEquals(role,RoleTable.Instance)||!role.IsStarted||!save.roleTable.ContainsKey(role.Id))return;
        if(!File.Exists(path))SaveDeckOrder(path,order);
        if(order.Source!=ObservedEnemySource(DataType.Card,order.Card))throw new InvalidDataException("等待恢复原版塞牌定义　"+order.Card);
        var disk=WalletNative.ReadAdventure(save).Data;
        for(int i=0;i<order.Result.Length;i++)
        {
            if(order.Result[i]!="")continue;
            string physical=order.Physical(i),stamp=order.Seal(i),key=DeckSeal+physical;
            var before=disk["roleTable"]?[role.Id]??throw new IOException("原存档缺少受益人。");
            string? archived=(string?)before["SpecialVarMap"]?[key];
            string? inFile=NativePrizeAsset.Locate(before,DataType.Card,physical,order.Card);
            string? live=NativePrizeAsset.Locate(role,DataType.Card,physical,order.Card);
            if(archived!=null&&archived!=stamp+"/Received"&&archived!=stamp+"/Full")throw new IOException("原存档包含另一笔塞牌操作。");
            if(archived==null)
            {
                if(inFile!=null&&live==null)throw new IOException("角色仍未恢复已入库的原诅咒牌。");
                bool has=role.SpecialVarMap.TryGetValue(key,out var marker);
                if(has&&marker!=stamp+"/Received"&&marker!=stamp+"/Full")throw new IOException("当前原角色含有相互冲突的塞牌记录。");
                if(!has&&live==null)
                {
                    if(role.cardList.Count<role.CardTopCount||role.UnCardList.Count<role.MaxAlCardCount)
                    {
                        var data=NativePrizeAsset.New(DataType.Card,order.Card,physical);data.Vars[DeckSeal]=stamp;
                        if(role.cardList.Count<role.CardTopCount)role.cardList.Add(data);else role.UnCardList.Add(data);
                        live=NativePrizeAsset.Locate(role,DataType.Card,physical,order.Card)??throw new IOException("原角色尚未取得新增的卡牌。");
                    }
                }
                string state=has?marker!:(live==null?stamp+"/Full":stamp+"/Received");
                if(state.EndsWith("/Received",StringComparison.Ordinal))
                {
                    var data=role.cardList.Concat(role.UnCardList).SingleOrDefault(x=>x.InstanceID==physical);
                    if(data==null||!data.Vars.TryGetValue(DeckSeal,out string proof)||proof!=stamp)throw new IOException("已处理的实牌缺少原取得凭据。");
                    AddToOriginalDrawPile(order.Id,data);
                }
                else if(live!=null)throw new IOException("库存已满的回执与当前物件冲突。");
                role.SpecialVarMap[key]=state;
                save.roleTable[role.Id]=role;
                NativeAdventureSave.Write(save);
                disk=WalletNative.ReadAdventure(save).Data;
                var original=disk["roleTable"]?[role.Id]??throw new IOException("无法回读原角色。");
                archived=(string?)original["SpecialVarMap"]?[key];
                if(archived!=state||(NativePrizeAsset.Locate(original,DataType.Card,physical,order.Card)!=null)!=(live!=null))
                    throw new IOException("本次塞牌尚未在原存档核实。");
            }
            var signedRole=disk["roleTable"]?[role.Id]??throw new IOException("原存档缺少受益人。");
            var where=NativePrizeAsset.Locate(signedRole,DataType.Card,physical,order.Card);
            if(archived==stamp+"/Full")
            {
                if(where!=null||NativePrizeAsset.Locate(role,DataType.Card,physical,order.Card)!=null)
                    throw new IOException("库存已满的原单与实际库存不一致。");
            }
            else if(where!=null)
            {
                var data=signedRole[where]!.Single(x=>(string?)x["Vars"]?["InstanceID"]==physical);
                if((string?)data["Vars"]?[DeckSeal]!=stamp)throw new IOException("原存档中的卡缺少该笔取得凭据。");
            }
            else
            {
                var raw=(string?)signedRole["SpecialVarMap"]?[LifeKey(AtomicFileStore.Key(order.Save+"\n"+order.Mode+"\n"+role.Id),physical)];
                var exit=raw==null?null:JsonConvert.DeserializeObject<CardMark>(raw);
                if(exit==null||exit.Id!=physical||exit.Definition!=order.Card||!exit.Absent||exit.Life<1||!Guid.TryParseExact(exit.Move,"N",out _))
                    throw new IOException("本人已签收，原件和后来移出的凭据尚不可核实。");
            }
            order.Result[i]=archived==stamp+"/Full"?"Full":"Received";
            try{SaveDeckOrder(path,order);}catch{order.Result[i]="";throw;}
            Diag.For(World.Log, "expedition.intent-asset")?.Write(
                ("order", order.Id), ("player", role.Id), ("physical", physical),
                ("state", order.Result[i]));
        }
        if(order.Complete){openDeckOrders.Remove(order.Id);deckPiles.Remove(order.Id);}
    }
    private void AddToOriginalDrawPile(string id,DataConfig data)
    {
        if(!deckPiles.TryGetValue(id,out var source)||source.Fight==null||!ReferenceEquals(source.Fight,FightManager.Instance)||
            !ReferenceEquals(source.Fight.TempVarsMap,source.Epoch)||source.Fight.IsFake||
            source.Fight.fightType==FightType.None||source.Fight.fightType==FightType.Win||source.Fight.fightType==FightType.Loss||
            source.Fight.fightType==FightType.Escape)return;
        var pile=FightCardManager.Instance;
        if(!pile.CardTags.ContainsKey(data))
            pile.CardTags.Add(data,new HashSet<string>(ExpeditionGrant.Tags(data),StringComparer.Ordinal));
        if(drawingCopies.Add(data.InstanceID))pile.cardList.Add(data);
    }
}
