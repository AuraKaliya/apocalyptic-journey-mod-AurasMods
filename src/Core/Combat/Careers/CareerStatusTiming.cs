using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Companions;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class OpeningFacts
    {
        public int Round;
        public bool Frozen;
        public Dictionary<string,int> Totals=new(StringComparer.Ordinal);
        public Dictionary<string,long> Increased=new(StringComparer.Ordinal);
    }
    private sealed class RoundWindow
    {
        internal ScopeRef Scope;
        internal FightManager Fight=null!;
        internal Fight_PlayerTurn Turn=null!;
        internal int Number;
        internal double Since,FeedbackUntil;
        internal bool Issued,Ready,Started,Bound;
        internal Action? Resume;
        internal OpeningFacts? Snapshot;
        internal readonly List<string> Orders=new();
        internal readonly Dictionary<string,long> Delivered=new(StringComparer.Ordinal);
        internal readonly Dictionary<RoundBuff,int> Before=new();
    }
    private RoundWindow? opening;
    internal bool OpeningPending=>opening is {Started:false} w&&cards.Current.Equals(w.Scope)&&
        ReferenceEquals(w.Fight,FightManager.Instance)&&ReferenceEquals(w.Turn,NativeTurn.GetValue(w.Fight));

    private void ArmOpening(ScopeRef scope,FightManager fight,Fight_PlayerTurn turn)
    {
        if(ReferenceEquals(opening?.Turn,turn))return;
        var w=new RoundWindow{Scope=scope,Fight=fight,Turn=turn,Since=UnityEngine.Time.realtimeSinceStartupAsDouble,
            Number=opening!=null&&opening.Scope.Equals(scope)?opening.Number+1:1};
        opening=w;
        if(IsFieldAuthority)FieldSlot(scope).Opening=new OpeningFacts{Round=w.Number};
        if(fight.statuses==null)return;
        ReadExistingRoundBuffs(fight);
        // 先固定原实例和层数。场地或聚集步骤新产生的下回合状态不能在本轮被消费。
        foreach(var b in roundBuffs.Values)
            if(b.Battle.Equals(scope)&&b.Rule.Grants.Length==0&&b.Unit.fatherObject is FightPlayer or OtherPlayer)
                w.Before[b]=b.Unit.GetBuff(b.Rule.Buff)?.buffConfig?.Level??0;
        if(RoleTable.Instance?.Career?.scriptExecutor is ScriptExecutor career&&ReferenceEquals(career.Self,FightPlayer.Instance?.Status))
            BindBattleCareers(scope,career);
        companionOrigins?.RefillSeats();
        OpeningPhase(CareerMoment.RoundOpening);
    }
    private void OpeningPhase(CareerMoment phase)
    {
        if(phase==CareerMoment.RoundOpening||FightPlayer.Instance?.Status is {CurHp:>0,state:IStatusManager.State.Default})
            foreach(var actor in active.Values.ToArray())Send(actor,phase,actor.Rule.Spec.Career);
        NativeCompanions.RoundStatus(phase,"");
    }
    // 等待原生“你的回合”提示的回调。原生抽牌、技能和状态监听器都从同一处继续。
    internal Action AwaitOpening(Fight_PlayerTurn turn,Action resume)
    {
        if(opening is not {} w||!ReferenceEquals(w.Turn,turn))return resume;
        w.Bound=true;
        return ()=>
        {
            if(!ReferenceEquals(w,opening)||w.Resume!=null||!ReferenceEquals(NativeTurn.GetValue(w.Fight),turn))return;
            if(w.Started){resume();return;}
            w.Resume=resume;
            TickOpening();
        };
    }
    private void TickOpening(bool nativeAlreadyRunning=false)
    {
        if(opening is not {} w)return;
        if(!scopes.IsLive(w.Scope)||!cards.Current.Equals(w.Scope)||!ReferenceEquals(w.Fight,FightManager.Instance))
        {opening=null;return;}
        if(!ReferenceEquals(NativeTurn.GetValue(w.Fight),w.Turn))
        {
            ReceiveIncreases(w);
            return;
        }
        var room=network.CurrentMembership;
        if(!w.Ready)
        {
            bool expired=nativeAlreadyRunning||UnityEngine.Time.realtimeSinceStartupAsDouble-w.Since>12;
            if(expired&&w.Resume==null)w.Resume=()=>{};
            if(IsFieldAuthority)
            {
                if(!w.Issued)
                {
                    if(w.Resume==null&&!expired)return;
                    w.Issued=true;
                    BeginFieldRoundSignal("StartRound",false,true)?.Invoke();
                }
                if(!expired&&w.Orders.Any(id=>!fieldCompletions.ContainsKey((w.Scope,id))))return;
                var slot=FieldSlot(w.Scope);
                var result=slot.Opening??=new OpeningFacts{Round=w.Number};
                FreezeOpening(w,result);
                w.FeedbackUntil=UnityEngine.Time.realtimeSinceStartupAsDouble+1.5;
                ConfirmOpening(slot,w);
                network.ProjectionsChanged();
            }
            if(fieldSlots.TryGetValue(w.Scope,out var known)&&known.Room==room.RoomId&&known.Membership==room.Generation&&
                known.Opening is {Frozen:true} frozen&&frozen.Round==w.Number)w.Snapshot=frozen;
            if(w.Snapshot==null&&!expired)return;
            // 缺失主机证据时不以本机的即时层数代替。仅跳过依赖共同快照的收益。
            w.Snapshot??=new OpeningFacts{Round=w.Number};
            if(expired)
                Diag.For(log,"career.round-incomplete")?.Write(("round",w.Number),("reason","missing host snapshot or owner receipt"));
            w.Ready=true;
        }
        if(!w.Started&&w.Resume==null&&UnityEngine.Time.realtimeSinceStartupAsDouble-w.Since>12)w.Resume=()=>{};
        if(!w.Started&&w.Resume!=null)
        {
            var resume=w.Resume;
            w.Resume=null;
            w.Started=true;
            OpeningPhase(CareerMoment.RoundAfterField);
            OpeningPhase(CareerMoment.RoundSnapshot);
            OpeningPhase(CareerMoment.RoundResources);
            resume();
        }
        ReceiveIncreases(w);
    }
    private void ReceiveIncreases(RoundWindow w)
    {
        var room=network.CurrentMembership;
        if(!IsFieldAuthority&&fieldSlots.TryGetValue(w.Scope,out var slotNow)&&slotNow.Room==room.RoomId&&
            slotNow.Membership==room.Generation&&slotNow.Opening is {} observed&&observed.Round==w.Number)
            foreach(var change in observed.Increased.ToArray())DeliverIncrease(w,change.Key,change.Value);
    }
    private void FreezeOpening(RoundWindow window,OpeningFacts facts)
    {
        foreach(var rule in declarations.Values)
        {
            if(rule.Spec.OffsetStatus is not string id)continue;
            long total=0;
            foreach(var body in window.Fight.statuses.Values.Distinct().Where(u=>Living(window.Fight,u)))
            {
                if(rule.Spec.OpeningWard is string ward&&body.GetBuff(ward)?.buffConfig?.Level>0)continue;
                int value=body.GetBuff(id)?.buffConfig?.Level??0;
                foreach(var order in window.Orders)
                {
                    var key=(window.Scope,order);
                    if(!fieldOrders.TryGetValue(key,out var issued)||issued.Permit.Target!=body.InstanceId||issued.Permit.Buff!=id||
                        !fieldCompletions.TryGetValue(key,out var receipt)||!MatchesFieldBody(window.Scope,issued.Permit,body))continue;
                    if(receipt.Outcome=="Protected")value=0;
                    else if(receipt.Outcome=="NativeReturned"&&receipt.After>=0)value=receipt.After;
                }
                total+=Math.Max(0,value);
            }
            facts.Totals[id]=(int)Math.Min(int.MaxValue,total);
        }
        facts.Frozen=true;
    }
    internal void OpenRound(string signal,bool remote)
    {
        if(!signal.StartsWith("StartRound",StringComparison.Ordinal)||signal.StartsWith("StartRoundEnd",StringComparison.Ordinal))return;
        try
        {
            if(!remote&&opening is {Started:false,Bound:false} w&&signal=="StartRound"+FightPlayer.Instance?.Status?.InstanceId)
            {
                w.Resume=()=>{};
                TickOpening(nativeAlreadyRunning:true);
            }
            BeginFieldRoundSignal(signal,remote)?.Invoke();
        }
        catch(Exception error){Diag.For(log,"career.round-opening-failed")?.Write(("signal",signal),("reason",error.GetBaseException()));}
    }
    internal int VisibleRound(ScopeRef battle)=>TurnNumber(battle);

    // 生命先扣，死亡稍后才由主机裁定。此时原生灼烧读到负生命会把伤害算成治疗。
    // 只拦截已登记的灼烧，其他状态（包括治疗和重生）仍按各自的规则处理。
    internal static bool AllowRoundStatus(string status,int health,bool dead)=>
        status!=DataId.buff_burn||health>0&&!dead;

    // 定向触发和普通回合最终都进入同一原生执行器。逐个持有者判断，不结束整个行动。
    internal bool BeforeStatus(string signal,ScriptExecutor script)
    {
        if(script.Self is not StatusManager body||signal!="StartRound"+body.InstanceId||
            FightManager.Instance is not {} fight||fight.IsFake||
            script.dataConfig?.Vars?.TryGetValue("Id",out var id)!=true||string.IsNullOrEmpty(id))return true;
        var rule=declarations.Values.FirstOrDefault(d=>d.Spec.OffsetStatus==id);
        if(rule?.Spec.OffsetResource is not string resource)return true;
        if(!AllowRoundStatus(id,body.CurHp,body.state==IStatusManager.State.Dead))return false;
        if(!Living(fight,body)||!IsLocalBuffOwner(body))return true;
        var status=body.GetBuff(id);
        if(status==null||!ReferenceEquals(status.scriptExecutor,script)||body.GetBuff(resource)?.buffConfig is not {} counter)return true;
        var original=status.buffConfig;
        int level=original.Level,prior=counter.Level,offset=Math.Min(level,prior);
        if(offset<=0)return true;
        original.Level=level-offset;
        int removed=Math.Clamp(level-original.Level,0,offset);
        if(removed>0&&ReferenceEquals(body.GetBuff(resource)?.buffConfig,counter))
        {
            counter.Level=Math.Max(0,counter.Level-removed);
            int spent=Math.Clamp(prior-counter.Level,0,removed);
            if(spent>0)
            {
                if(active.TryGetValue(rule.Spec.Career,out var owner)&&ReferenceEquals(owner.Unit,body))
                    Send(owner,CareerMoment.EquipmentOffsetConsumed,resource,debit:spent);
                else NativeCompanions.RoundStatus(CareerMoment.EquipmentOffsetConsumed,resource,body,spent);
            }
        }
        // 减层和消耗通知可以同步触发其他效果，继续原段前复核原持有者和原状态。
        return original.Level>0&&ReferenceEquals(fight,FightManager.Instance)&&Living(fight,body)&&
            ReferenceEquals(body.GetBuff(id)?.scriptExecutor,script);
    }

    private (StatusManager Body,string Status,int Initial,int Amount)? statusTransfer;
    internal void TransferStatus(StatusManager target,string id,int amount,int transferred)
    {
        var prior=statusTransfer;
        statusTransfer=(target,id,target.GetBuff(id)?.buffConfig?.Level??0,transferred);
        try{target.AddBuff(id,amount);}
        finally{statusTransfer=prior;}
    }
    internal void EnemyIncrease(StatusManager body,string status,int before)
    {
        if(!IsFieldAuthority||opening is not {} w||FightManager.Instance is not {} fight||!ReferenceEquals(w.Fight,fight)||
            fight.IsFake||FightUI.IsReset||!Living(fight,body)||NativeCareerStatusImage.Restoring(body,status)||
            !declarations.Values.Any(d=>d.Spec.OffsetStatus==status))return;
        if(statusTransfer is {} moved&&ReferenceEquals(body,moved.Body)&&status==moved.Status)
            before=Math.Max(before,(int)Math.Min(int.MaxValue,(long)moved.Initial+moved.Amount));
        if((body.GetBuff(status)?.buffConfig?.Level??0)<=before)return;
        var facts=FieldSlot(w.Scope).Opening;
        if(facts==null)return;
        long sequence=facts.Increased.TryGetValue(status,out var prior)?prior+1:1;
        facts.Increased[status]=sequence;
        DeliverIncrease(w,status,sequence);
        if(network.CurrentMembership.Connected)network.ProjectionsChanged();
    }
    private void DeliverIncrease(RoundWindow window,string status,long sequence)
    {
        if(window.Delivered.TryGetValue(status,out long prior)&&prior>=sequence)return;
        window.Delivered[status]=sequence;
        foreach(var actor in active.Values.ToArray())
            if(actor.Rule.Spec.OffsetStatus==status)Send(actor,CareerMoment.EnemyStatusIncreased,status,debit:1);
        NativeCompanions.RoundStatus(CareerMoment.EnemyStatusIncreased,status,debit:1);
    }
}
