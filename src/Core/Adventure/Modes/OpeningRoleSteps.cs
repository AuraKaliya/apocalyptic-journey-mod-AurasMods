using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal static class OpeningNativeRole
    {
        internal const string Applied="Aura.Core.Opening.Applied";
        private const string Progress="Aura.Core.Opening.Progress";
        internal const string Sync="Aura.Core.Opening.RoleSync";
        internal static void Stamp(RoleTable role,OpeningOrder order)
        {
            if(!HasSeal(role,order))return;
            string actual=Actual(role,order);
            var previous=ReadStamp(role,order,out var prior);
            if(previous>0&&prior==actual)return;
            if(previous==0&&Read(role,order)!.Last!=actual)return;
            role.SpecialVarMap[Sync+order.OperationSuffix]=new JArray(order.Signature,checked(previous+1),actual).ToString(Formatting.None);
        }
        internal static long ReadStamp(RoleTable role,OpeningOrder order,out string actual)
        {
            actual="";if(!role.SpecialVarMap.TryGetValue(Sync+order.OperationSuffix,out var json))return 0;
            var row=JArray.Parse(json);
            if(row.Count!=3||(string?)row[0]!=order.Signature||row[1]?.Type!=JTokenType.Integer||(long)row[1]!<1||
                row[2]?.Type!=JTokenType.String||((string)row[2]!).Length!=64)throw new FormatException("开局角色同步修订损坏。");
            actual=(string)row[2]!;return (long)row[1]!;
        }
        internal static bool CurrentReceipt(RoleTable role,OpeningOrder order)=>HasSeal(role,order)&&
            ReadStamp(role,order,out var actual)>0&&actual==Actual(role,order,expected:actual);
        internal sealed class Steps
        {
            public string Signature="",Last="",Witness="";
            public string? OperationSuffix;
            public int Step,OriginStart;
            public bool Began,Issued;
            public string[] Known=Array.Empty<string>(),Waiting=Array.Empty<string>();
            public Dictionary<string,string> Children=new Dictionary<string,string>(StringComparer.Ordinal);
            public List<string> Receipts=new List<string>();
        }
        internal sealed class NativeBlessing
        {
            internal readonly RoleTable Role;internal readonly OpeningOrder Order;internal readonly Steps State;
            internal readonly string Definition,Instance;internal readonly string[] Markers;internal readonly bool Selected;
            internal NativeBlessing(RoleTable role,OpeningOrder order,Steps state,string definition,string instance,bool selected)
            {Role=role;Order=order;State=state;Definition=definition;Instance=instance;Selected=selected;Markers=role.ExtraordinaryBlessings.ToArray();}
        }
        private static Result<Unit> Gap(string text)=>AdventureModeService.No(CoreErrorCode.NeedsReconciliation,text);
        private static bool Match(OpeningAsset a,OpeningAsset b)=>a.Definition==b.Definition&&a.Instance==b.Instance&&
            (string.IsNullOrEmpty(b.Parameters)||a.Parameters==b.Parameters);
        private static bool Same(IReadOnlyList<OpeningAsset> current,IReadOnlyList<OpeningAsset> expected)=>
            current.Count==expected.Count&&current.Select((a,i)=>Match(a,expected[i])).All(v=>v);
        private static string Fingerprint(OpeningBaseline state,OpeningOrder order,string? skip=null)=>OpeningOrder.Hash(new object[]{
            order.Signature,order.Player,state.NativeState,state.Career,state.Chosen,state.Caps,state.OriginValues,state.Deck,state.Reserve,state.Enchantments,
            state.Blessings.Where(a=>a.Instance!=skip).ToArray(),state.Extraordinary});
        internal static string Actual(RoleTable role,OpeningOrder order,string? skip=null,string? expected=null)
        {
            var baseline=OpeningBaseline.Read(role,skip,order.OperationSuffix);
            string current=Fingerprint(baseline,order,skip);
            // A pre-upgrade final receipt must still identify the same proof on
            // the host and on the beneficiary before the order is committed.
            if(expected==null&&skip==null&&role.SpecialVarMap.TryGetValue(Applied+order.OperationSuffix,out var seal)&&seal==order.Signature)
                expected=Read(role,order)?.Last;
            if(expected!=null&&current!=expected)
                foreach(string legacy in OpeningBaseline.NativeDigests(role,skip,order.OperationSuffix).Skip(1))
                {
                    baseline.NativeState=legacy;
                    if(Fingerprint(baseline,order,skip)==expected)return expected;
                }
            return current;
        }
        internal static Steps? Read(RoleTable role,OpeningOrder order)
        {
            if(!role.SpecialVarMap.TryGetValue(Progress+order.OperationSuffix,out string raw))return null;
            var body=JObject.Parse(raw);
            if(body["steps"] is not JObject state||(string?)body["digest"]!=OpeningOrder.Hash(state))throw new FormatException("整备的逐步回执损坏。");
            var steps=state.ToObject<Steps>()??throw new FormatException("缺少整备进度。");
            if(steps.Signature!=order.Signature||steps.OperationSuffix!=order.OperationSuffix||steps.Step<0||steps.Step>5+order.Blessings.Length||steps.Receipts.Count!=steps.Step)
                throw new FormatException("整备步骤与原操作不符。");
            return steps;
        }
        internal static void Write(RoleTable role,Steps steps)
        {
            var body=JObject.FromObject(steps);
            role.SpecialVarMap[Progress+steps.OperationSuffix]=new JObject{["steps"]=body,["digest"]=OpeningOrder.Hash(body)}.ToString(Formatting.None);
        }
        internal static string StepKey(OpeningOrder order,int step)=>step==0?OpeningOrder.Hash(new object[]{order.Signature,"deck",order.ReplaceDeck,order.Cards}):
            step<=4?OpeningOrder.Hash(new object[]{order.Signature,OpeningBaseline.Names[step-1],order.OriginAdds[step-1]}):
            OpeningOrder.Hash(new object[]{order.Signature,"blessing",order.Blessings[step-5]});
        internal static bool HasSeal(RoleTable role,OpeningOrder order)
        {
            var steps=Read(role,order);
            return role.SpecialVarMap.TryGetValue(Applied+order.OperationSuffix,out var sig)&&sig==order.Signature&&steps!=null&&steps.Step==5+order.Blessings.Length&&
                steps.Receipts.Select((r,i)=>r==StepKey(order,i)).All(value=>value)&&steps.Last.Length==64&&(!order.Committed||steps.Last==order.Actual);
        }
        internal static Result<Unit> Verify(RoleTable role,OpeningOrder order)=>
            role.Id==order.Player&&HasSeal(role,order)&&Read(role,order)!.Last==Actual(role,order)?AdventureModeService.Ok():
            Gap("原生角色与本次逐步写入的最后见证不同。");

        private static bool ReachableDeck(OpeningAsset[] actual,OpeningAsset[] original,OpeningAsset[] desired)
        {
            int n=0;
            while(n<actual.Length&&n<desired.Length&&Match(actual[n],desired[n]))n++;
            int remaining=actual.Length-n;
            if(n<desired.Length&&remaining!=original.Length||remaining>original.Length)return false;
            for(int i=0;i<remaining;i++)if(!Match(actual[n+i],original[i]))return false;
            return true;
        }
        private static Result<Unit> ReplaceDeck(RoleTable role,OpeningOrder order)
        {
            if(!order.ReplaceDeck)return AdventureModeService.Ok();
            if(Inventory.NativeInventoryHost.HasWithdrawnOpeningCard(role))return Gap("开局牌组含尚未结算的保险箱卡，保留原件并暂停替换。");
            var old=order.Before;var desired=order.Cards;
            var deck=role.cardList.Select(OpeningAsset.Read).ToArray();var reserve=role.UnCardList.Select(OpeningAsset.Read).ToArray();
            bool settled=Same(deck,desired);
            if(!ReachableDeck(deck,old.Deck,desired)||!Same(reserve,old.Reserve)&&!(settled&&reserve.Length==0))
                return Gap("当前的原牌、备用牌或排列不是这笔原操作能够到达的中间状态。");
            var replaceable=new HashSet<string>(old.Deck.Concat(old.Reserve).Select(a=>a.Instance),StringComparer.Ordinal);
            var current=role.enchasedDict.ToDictionary(p=>p.Key,p=>OpeningAsset.Read(p.Value),StringComparer.Ordinal);
            if(current.Any(p=>!old.Enchantments.TryGetValue(p.Key,out var a)||!Match(p.Value,a))||
                old.Enchantments.Any(p=>!current.ContainsKey(p.Key)&&(!settled||reserve.Length!=0||!replaceable.Contains(p.Key))))
                return Gap("开局原件的镶嵌关系已被其他操作改变。");
            int prefix=0;while(prefix<desired.Length&&prefix<role.cardList.Count&&Match(OpeningAsset.Read(role.cardList[prefix]),desired[prefix]))prefix++;
            for(int i=prefix;i<desired.Length;i++)
            {
                var card=desired[i].Create(DataType.Card);
                NativeModes.MarkPreparedCard(role,order,card);
                role.cardList.Insert(i,card);
            }
            while(role.cardList.Count>desired.Length)role.cardList.RemoveAt(role.cardList.Count-1);
            if(role.UnCardList.Count!=0)role.UnCardList.Clear();
            foreach(var id in replaceable)NativeEnchantmentBindings.ForgetMapping(role,id);
            role.CardTopCount=Math.Max(role.CardTopCount,role.cardList.Count);role.CardBottomCount=Math.Min(role.CardBottomCount,role.cardList.Count);
            // The native limit may include UselessWis or another active modifier.
            // Replacing the contents of the reserve does not change its capacity.
            return Same(role.cardList.Select(OpeningAsset.Read).ToArray(),desired)?AdventureModeService.Ok():Gap("原生牌组没有收到预定的全部物理牌。");
        }
        private static readonly ConditionalWeakTable<RoleTable,HashSet<string>> Scheduled=new ConditionalWeakTable<RoleTable,HashSet<string>>();
        internal static void RetireCallbacks(RoleTable role,OpeningOrder order)
        {
            if(Scheduled.TryGetValue(role,out var waiting))
                waiting.RemoveWhere(key=>key.StartsWith(order.Signature+"/",StringComparison.Ordinal));
        }
        internal static bool AwaitingChild(Steps? state)=>state is {Began:true,Issued:true}&&
            state.Waiting.Any(id=>!state.Children.ContainsKey(id));
        private static string CallbackKey(OpeningOrder order,Steps state,string id)=>order.Signature+"/"+state.Step+"/"+id;
        internal static void ObserveThresholds(RoleTable role,OpeningOrder order,Steps state,string[] original)
        {
            var scheduled=Scheduled.GetOrCreateValue(role);
            foreach(var id in role.ExtraordinaryBlessings.Except(original,StringComparer.Ordinal))
            {
                if(!order.Sources.ContainsKey("Bless/"+id))throw new InvalidOperationException("原单缺少阈值祝福的来源　"+id);
                if(!state.Waiting.Contains(id))state.Waiting=state.Waiting.Concat(new[]{id}).ToArray();
                scheduled.Add(CallbackKey(order,state,id));
            }
        }
        private static Result<Unit> SettleChildren(RoleTable role,OpeningOrder order,OriginWriteJournal? journal=null)
        {
            var state=Read(role,order)!;
            if(!state.Issued||state.Witness!=Actual(role,order,expected:state.Witness))return Gap("原生步骤的执行回执与当前角色不同。");
            var scheduled=Scheduled.GetOrCreateValue(role);
            foreach(var id in state.Waiting)
            {
                if(!role.ExtraordinaryBlessings.Contains(id))return Gap("原生阈值标记已发生变化　"+id);
                var children=role.blessingConfigs.Where(b=>b.data["Id"]==id&&!state.Known.Contains(b.InstanceID)&&
                    !(state.Step>=5&&order.Blessings[state.Step-5].Instance==b.InstanceID)).ToArray();
                if(state.Children.TryGetValue(id,out var instance))
                {
                    if(children.Length!=1||children[0].InstanceID!=instance)return Gap("阈值祝福原件与正常执行回执不符　"+id);
                    continue;
                }
                if(children.Length!=0)return Gap("阈值祝福原件已存在，但缺少它的正常执行回执　"+id);
                string key=CallbackKey(order,state,id);
                if(scheduled.Contains(key))return AdventureModeService.No(CoreErrorCode.SourceUnavailable,"等待原生下一帧的阈值祝福　"+id);
                // A delayed native callback holds the old RoleTable. On reload only a proven missing physical grant can be resumed.
                if(journal!=null&&!journal.StartChild(id))return Gap("原阈值交付已经开始，等待实体及回执 "+id);
                scheduled.Add(key);
                var asset=new OpeningAsset{Definition=id,Instance=new Guid(OpeningOrder.Hash(new[]{key,"restored"}).Substring(0,32)).ToString()};
                role.blessingConfigs.Add(asset.Create(DataType.Bless));
                return AdventureModeService.No(CoreErrorCode.SourceUnavailable,"已补办原生阈值祝福，正在核对实体与脚本回执　"+id);
            }
            return AdventureModeService.Ok();
        }
        private static Result<Unit> Origin(RoleTable role,OpeningOrder order,Steps state,OriginWriteJournal? journal)
        {
            int i=state.Step-1;string name=OpeningBaseline.Names[i];int delta=order.OriginAdds[i];
            if(delta==0)return AdventureModeService.Ok();
            if(!state.Issued)
            {
                int after=checked(state.OriginStart+delta);
                if(role.VarsMap[name]!=state.OriginStart||Actual(role,order,expected:state.Last)!=state.Last)return Gap("本源施加前的角色已变更　"+name);
                int cap=role.GetVarUpperBound(name);
                if(after>cap)return Gap("当前原生上限不足以完成原分配　"+name);
                var markers=role.ExtraordinaryBlessings.ToArray();
                if(journal==null)role.UseVarsChanges(name,delta);
                else journal.Apply(role,order,state,name,delta);
                if(role.VarsMap[name]!=after)return Gap("原生本源未到达已批准的预期值　"+name);
                ObserveThresholds(role,order,state,markers);
                state.Issued=true;state.Witness=Actual(role,order);journal?.Returned(role,state);Write(role,state);
            }
            return SettleChildren(role,order,journal);
        }
        internal static NativeBlessing? BeginMilestone(RoleTable role,OpeningOrder order,ScriptExecutor executor,string script)
        {
            if(script!="OwnScript"||executor?.dataConfig==null)return null;
            return BeginBlessing(role,order,executor.dataConfig,executor.Id);
        }
        internal static NativeBlessing? BeginBlessing(RoleTable role,OpeningOrder order,IDataConfig item,string id)
        {
            var state=Read(role,order);
            if(state==null||!state.Began||state.Step<1||!role.blessingConfigs.Any(b=>ReferenceEquals(b,item)))return null;
            bool selected=state.Step>=5&&state.Step<5+order.Blessings.Length&&order.Blessings[state.Step-5].Instance==item.InstanceID&&
                order.Blessings[state.Step-5].Definition==id;
            if(selected?state.Issued:!state.Issued||!state.Waiting.Contains(id)||state.Children.ContainsKey(id)||
                state.Known.Contains(item.InstanceID)||!role.ExtraordinaryBlessings.Contains(id))return null;
            var expected=selected?state.Last:state.Witness;
            return Actual(role,order,item.InstanceID,expected)==expected?new NativeBlessing(role,order,state,id,item.InstanceID,selected):null;
        }
        internal static void EndMilestone(NativeBlessing receipt)=>FinishBlessing(receipt,RoleTable.Instance);
        internal static void FinishBlessing(NativeBlessing receipt,RoleTable? live)
        {
            var current=Read(receipt.Role,receipt.Order);
            if(current==null||!current.Began||current.Step!=receipt.State.Step||!ReferenceEquals(receipt.Role,live)||
                (receipt.Selected?current.Issued:current.Children.ContainsKey(receipt.Definition)))return;
            ObserveThresholds(receipt.Role,receipt.Order,current,receipt.Markers);
            if(receipt.Selected)current.Issued=true;
            else current.Children[receipt.Definition]=receipt.Instance;
            current.Witness=Actual(receipt.Role,receipt.Order);Write(receipt.Role,current);
        }
        private static Result<Unit> Grant(RoleTable role,OpeningOrder order,Steps state,OriginWriteJournal? journal)
        {
            var expected=order.Blessings[state.Step-5];
            var prior=role.blessingConfigs.Where(b=>b.InstanceID==expected.Instance).ToArray();
            if(prior.Length>1||prior.Any(b=>!Match(OpeningAsset.Read(b),expected)))return Gap("原生祝福物理身份发生冲突。");
            if(prior.Length==0&&!state.Issued)
            {
                if(Actual(role,order,expected:state.Last)!=state.Last)return Gap("祝福发放前状态已改变，保留现场核对原操作。");
                // The game's give(bless, id) writes to this same live collection. Its synchronous OwnScript can change other fields.
                if(journal!=null&&!OriginWriteJournal.Available)return Gap("阈值祝福观察器尚未就绪。");
                var item=expected.Create(DataType.Bless);
                journal?.EnterBlessing(role,state,expected.Instance);
                role.blessingConfigs.Add(item);
            }
            return SettleChildren(role,order,journal);
        }
        internal static Result<Unit> Apply(RoleTable role,OpeningOrder order,OriginWriteJournal? journal=null)
        {
            if(role.Id!=order.Player)return Gap("原单与原生角色的玩家身份不同。");
            if(role.SpecialVarMap.TryGetValue(Applied+order.OperationSuffix,out var stamp))return stamp==order.Signature?Verify(role,order):Gap("角色已有另一笔原操作回执。");
            if(journal!=null)
            {
                var recovery=journal.Restore(role,order);
                if(!recovery.IsSuccess)return recovery;
            }
            var state=Read(role,order);
            if(state==null)
            {
                string baseline=Fingerprint(order.Before,order);
                if(Actual(role,order,expected:baseline)!=baseline)return Gap("受理后原生角色已被另一操作修改，保留原件等待对账。");
                state=new Steps{Signature=order.Signature,Last=baseline,OperationSuffix=order.OperationSuffix};Write(role,state);
            }
            while(state.Step<5+order.Blessings.Length)
            {
                if(!state.Began)
                {
                    if(Actual(role,order,expected:state.Last)!=state.Last)return Gap("上一个原生步骤之后出现了独立的角色变更。");
                    state.Known=role.blessingConfigs.Select(b=>b.InstanceID).ToArray();
                    state.Began=true;state.OriginStart=state.Step>=1&&state.Step<=4?role.VarsMap[OpeningBaseline.Names[state.Step-1]]:0;
                    Write(role,state);
                }
                var result=state.Step==0?ReplaceDeck(role,order):state.Step<=4?Origin(role,order,state,journal):Grant(role,order,state,journal);
                if(!result.IsSuccess)return result;
                state=Read(role,order)!;
                state.Receipts.Add(StepKey(order,state.Step));state.Step++;state.Last=Actual(role,order);
                state.Began=false;state.Issued=false;state.Witness="";state.Waiting=Array.Empty<string>();state.Known=Array.Empty<string>();state.Children.Clear();Write(role,state);
            }
            role.SpecialVarMap[Applied+order.OperationSuffix]=order.Signature;
            return Verify(role,order);
        }
    }
}
