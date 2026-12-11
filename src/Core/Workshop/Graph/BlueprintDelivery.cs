using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Companions;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using HarmonyLib;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Workshop.Graph;

internal sealed partial class BlueprintRuntime
{
    private sealed class Message
    {
        [JsonProperty("protocol")] public int Version=1;
        public string Kind="",Id="",Challenge="";
        public BlueprintOrder? Order;
        public BlueprintReport? Reply;
    }
    private sealed class SourceOrder
    {
        internal BlueprintExecution Execution=null!;
        internal BlueprintOrder Order=null!;
        internal StatusManager Target=null!;
        internal Action<BlueprintReport> Complete=null!;
        internal long Until;
    }
    private sealed class HostOrder
    {
        internal BlueprintOrder Order=null!;
        internal string Challenge="",Hash="",State="Requested";
        internal FightUnit Phase=null!;
        internal BlueprintReport? Result;
        internal long Until;
    }
    private readonly Dictionary<string,SourceOrder> calls=new(StringComparer.Ordinal);
    private readonly Dictionary<string,HostOrder> hostOrders=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(string Hash,FightUnit Phase)> writerWindows=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(string Hash,BlueprintReport Reply)> applied=new(StringComparer.Ordinal);
    private string currentWire="";
    private static long Deadline()=>DateTime.UtcNow.AddSeconds(20).Ticks;
    private static string Signature(BlueprintOrder o)=>AtomicFileStore.Key(JsonConvert.SerializeObject(o));
    private static BlueprintReport Incomplete(string reason)=>new(){Reason=reason};
    private void ConfigureDelivery()
    {
        var send=AccessTools.Method(typeof(ScriptExecutor),nameof(ScriptExecutor.TrySendOnlineEvent),new[]{typeof(string),typeof(string[])}) ??
            throw new MissingMethodException(nameof(ScriptExecutor),nameof(ScriptExecutor.TrySendOnlineEvent));
        hooks.Patch(send,prefix:new HarmonyMethod(typeof(BlueprintRuntime),nameof(CaptureQuote)));
        foreach(var method in new[]{"Damage","ChangeHp","ChangeMaxHp","ChangeDefence","AddBuff","RemoveBuff"})
        {
            var signature=method is "Damage" or "AddBuff"?new[]{typeof(string),typeof(string)}:new[]{typeof(string)};
            var original=AccessTools.Method(typeof(ScriptExecutor),method,signature)??throw new MissingMethodException(nameof(ScriptExecutor),method);
            hooks.Patch(original,new HarmonyMethod(typeof(BlueprintRuntime),nameof(OriginalEnter)),finalizer:new HarmonyMethod(typeof(BlueprintRuntime),nameof(OriginalLeave)));
        }
        Network.WorkshopReceived+=ReceiveDelivery;
    }
    private void CloseDelivery()
    { Network.WorkshopReceived-=ReceiveDelivery;Companions.NeedsWorkshopBodies=null;calls.Clear();hostOrders.Clear();writerWindows.Clear();applied.Clear(); }
    private bool Send(string to,Message msg)
    {
        var result=Network.SendWorkshop(to,JsonConvert.SerializeObject(msg,Formatting.None,new JsonSerializerSettings{NullValueHandling=NullValueHandling.Ignore}));
        if(!result.IsSuccess)Diag.For(Log, "work.delivery-send")?.Write(("id", msg.Id), ("reason", result.Error.Message));
        return result.IsSuccess;
    }
    internal void Deliver(BlueprintExecution execution,BlueprintOrder order,StatusManager target,Action<BlueprintReport> done)
    {
        var room=Network.CurrentMembership;
        if(!execution.Active||!room.Connected||order.Source!=room.LocalMember||!ExactBodies(execution.Bound,order)||
            calls.ContainsKey(order.Id)||calls.Count>=4096){done(Incomplete("原房间、身体、写入者或承办容量失效。"));return;}
        RefreshWire(execution.Bound);
        calls.Add(order.Id,new SourceOrder{Execution=execution,Order=order,Target=target,Complete=done,Until=Deadline()});
        if(!Send(room.HostMember,new Message{Kind="ask",Id=order.Id,Order=order}))FinishSource(order.Id,Incomplete("未能把原节点送交房主。"));
    }
    private void FinishSource(string id,BlueprintReport reply)
    {
        if(!calls.TryGetValue(id,out var waiting))return;
        calls.Remove(id);
        Diag.For(Log, "work.blueprint-effect")?.Write(
            ("operation", id), ("node", waiting.Order.Node), ("target", waiting.Order.Target),
            ("result", reply.State), ("hp", reply.HpBefore + "/" + reply.HpAfter), ("shield", reply.ShieldBefore + "/" + reply.ShieldAfter),
            ("buff", reply.BuffBefore + "/" + reply.BuffAfter), ("reason", reply.Reason));
        if(waiting.Execution.Active)waiting.Complete(reply);
        else waiting.Execution.Finish();
    }
    private void RefreshWire(ScopeRef scope)
    {
        var m=Network.CurrentMembership;
        string key=m.Connected?m.RoomId+"/"+m.Generation+"/"+Network.WorkshopBattleToken(scope):"";
        if(key==currentWire)return;
        currentWire=key;hostOrders.Clear();writerWindows.Clear();applied.Clear();
        foreach(string id in calls.Keys.ToArray())FinishSource(id,Incomplete("原房间或战斗已关闭。"));
    }
    private void PollDelivery()
    {
        if(Cards.Current is not ScopeRef scope)
        {
            currentWire="";hostOrders.Clear();writerWindows.Clear();applied.Clear();
            foreach(string id in calls.Keys.ToArray())FinishSource(id,Incomplete("原战斗已关闭。"));
            return;
        }
        RefreshWire(scope);
        long now=DateTime.UtcNow.Ticks;
        foreach(var p in calls.ToArray())
            if(!p.Value.Execution.Active||p.Value.Until<now)FinishSource(p.Key,Incomplete("原阶段已经结束或真实持有者尚未交回原凭据。"));
        if(!Network.CurrentMembership.IsHost)return;
        foreach(var row in hostOrders.Values.Where(r=>r.State!="Done").ToArray())
        {
            if(now>row.Until){FinishHost(row,Incomplete("原持有者未在该战斗窗口内交回完整凭据。"));continue;}
            if(row.State!="Requested")continue;
            if(!HostWindow(scope,row)){FinishHost(row,Incomplete("房主所见原回合、身体或写入席已更换。"));continue;}
            if(row.Order.Trigger=="Use"&&!HasPayment(scope,row.Order))continue;
            row.State="Challenged";
            Send(row.Order.Source,new Message{Kind="challenge",Id=row.Order.Id,Challenge=row.Challenge});
        }
    }
    private void FinishHost(HostOrder row,BlueprintReport report)
    {
        row.State="Done";row.Result=report;
        Send(row.Order.Source,new Message{Kind="done",Id=row.Order.Id,Challenge=row.Challenge,Reply=report});
    }
    private void ReceiveDelivery(NetworkPeerMessage packet)
    {
        // Mirror may deliver loopback immediately. Process the authenticated message on the next main-thread tick.
        Later(()=>Receive(packet));
    }
    private void Receive(NetworkPeerMessage received)
    {
        var room=Network.CurrentMembership;
        if(!room.Connected||room.RoomId!=received.RoomId||room.Generation!=received.Generation||Cards.Current is not ScopeRef scope)return;
        RefreshWire(scope);
        var msg=NetworkCommandWire.Parse(received.Payload).ToObject<Message>();
        if(msg==null||!NetworkCommandWire.Digest(msg.Id))return;
        switch(msg.Kind)
        {
            case "ask" when room.IsHost && msg.Order is BlueprintOrder order && order.Id==msg.Id && order.Source==received.PlayerId:
                if(!Admissible(scope,order))return;
                string hash=Signature(order);
                if(hostOrders.TryGetValue(order.Id,out var prior))
                {
                    if(prior.Hash==hash&&prior.State=="Done")FinishHost(prior,prior.Result!);
                    return;
                }
                if(hostOrders.Count>=16384)return;
                if(FightManager.Instance==null||OriginalPhase(FightManager.Instance) is not FightUnit incomingPhase)return;
                hostOrders.Add(order.Id,new HostOrder{Order=order,Phase=incomingPhase,Hash=hash,Challenge=Guid.NewGuid().ToString("N"),Until=Deadline()});
                break;
            case "challenge" when received.IsFromHost && NetworkCommandWire.Nonce(msg.Challenge):
                if(calls.TryGetValue(msg.Id,out var source)&&source.Execution.Active&&source.Execution.Contains(source.Target)&&
                    ExactBodies(source.Execution.Bound,source.Order))
                    Send(room.HostMember,new Message{Kind="permit",Id=msg.Id,Challenge=msg.Challenge});
                break;
            case "permit" when room.IsHost:
                if(hostOrders.TryGetValue(msg.Id,out var host)&&host.State=="Challenged"&&host.Order.Source==received.PlayerId&&
                    host.Challenge==msg.Challenge&&host.Until>=DateTime.UtcNow.Ticks)
                {
                    if(!HostWindow(scope,host)){FinishHost(host,Incomplete("许可前原阶段或原物已结束。"));return;}
                    host.State="Preparing";
                    Send(host.Order.Writer,new Message{Kind="prepare",Id=msg.Id,Challenge=msg.Challenge,Order=host.Order});
                }
                break;
            case "prepare" when received.IsFromHost && msg.Order is BlueprintOrder proposed && proposed.Id==msg.Id &&
                proposed.Writer==room.LocalMember && NetworkCommandWire.Nonce(msg.Challenge):
                if(!Admissible(scope,proposed))return;
                if(!ExactBodies(scope,proposed)||OriginalPhase(FightManager.Instance) is not FightUnit actual)
                {
                    Send(room.HostMember,new Message{Kind="decline",Id=msg.Id,Challenge=msg.Challenge});return;
                }
                string bound=Signature(proposed)+"/"+msg.Challenge;
                if(!writerWindows.TryGetValue(msg.Id,out var remembered))
                {
                    if(writerWindows.Count>=16384)return;
                    writerWindows.Add(msg.Id,(bound,actual));
                }
                else if(remembered.Hash!=bound||!ReferenceEquals(remembered.Phase,actual))return;
                Send(room.HostMember,new Message{Kind="ready",Id=msg.Id,Challenge=msg.Challenge});
                break;
            case "ready" or "decline" when room.IsHost:
                if(!hostOrders.TryGetValue(msg.Id,out var ready)||ready.State!="Preparing"||ready.Order.Writer!=received.PlayerId||
                    ready.Challenge!=msg.Challenge)return;
                if(msg.Kind=="decline"||ready.Until<DateTime.UtcNow.Ticks||!HostWindow(scope,ready))
                {FinishHost(ready,Incomplete("受益人或房主已离开原生行动阶段。"));return;}
                ready.State="Issued";
                Send(ready.Order.Writer,new Message{Kind="apply",Id=msg.Id,Challenge=msg.Challenge,Order=ready.Order});
                break;
            case "apply" when received.IsFromHost && msg.Order is BlueprintOrder write && write.Id==msg.Id && write.Writer==room.LocalMember &&
                NetworkCommandWire.Nonce(msg.Challenge):
                if(!Admissible(scope,write))return;
                string identity=Signature(write)+"/"+msg.Challenge;
                if(!applied.TryGetValue(msg.Id,out var existing))
                {
                    if(applied.Count>=16384)return;
                    var answer=Incomplete("原生处理器已进入，等待核对。");
                    applied.Add(msg.Id,(identity,answer));
                    if(writerWindows.TryGetValue(msg.Id,out var held)&&held.Hash==identity)
                        Apply(scope,write,answer,held.Phase);
                    else answer.Reason="本机未收到该原生阶段的授权。";
                    existing=(identity,answer);
                }
                if(existing.Hash==identity)Send(room.HostMember,new Message{Kind="ack",Id=msg.Id,Challenge=msg.Challenge,Reply=existing.Reply});
                break;
            case "ack" when room.IsHost && msg.Reply is BlueprintReport ack:
                if(hostOrders.TryGetValue(msg.Id,out var active)&&active.State=="Issued"&&active.Order.Writer==received.PlayerId&&
                    active.Challenge==msg.Challenge&&ack.State is "Applied" or "NeedsReconciliation"&&double.IsFinite(ack.Value))
                    FinishHost(active,ack);
                break;
            case "done" when received.IsFromHost && msg.Reply is BlueprintReport report:
                FinishSource(msg.Id,report);break;
        }
    }
    private bool HasPayment(ScopeRef scope,BlueprintOrder o)
    {
        string prefix=o.Play+"/";
        return o.Play.Length>0&&o.Step.StartsWith(prefix,StringComparison.Ordinal)&&int.TryParse(o.Step.Substring(prefix.Length),
            NumberStyles.None,CultureInfo.InvariantCulture,out int step)&&step>0&&Cards.AcceptedBlueprintStep(scope,o.Source,o.Card,o.Play,step);
    }
    private bool Admissible(ScopeRef scope,BlueprintOrder o)
    {
        var room=Network.CurrentMembership;
        if(!NetworkCommandWire.Nonce(o.Activation)||!NetworkCommandWire.Digest(o.SourceStamp)||!NetworkCommandWire.Digest(o.TargetStamp)||
            !NetworkCommandWire.Local(o.Node)||!NetworkCommandWire.Part(o.Card,256)||!NetworkCommandWire.Part(o.Target)||
            !room.Members.Contains(o.Source)||!room.Members.Contains(o.Writer)||o.Generation!=room.Generation||o.Room!=room.RoomId||
            o.Battle!=Network.WorkshopBattleToken(scope)||o.Serial is <=0 or >131072||o.Id!=o.Key()||!o.Parameters()||
            !Enum.TryParse<CardRuleTrigger>(o.Trigger,out var trigger)||trigger.ToString()!=o.Trigger||
            !Published.TryGetValue(o.Card,out var work)||work.Program.Blueprint is not CustomCardCompilation program)return false;
        var block=program.Program.Where(r=>r.Trigger==trigger).SelectMany(r=>Walk(r.Blocks)).FirstOrDefault(b=>b.Id==o.Node);
        if(block==null)return false;
        if(o.Method=="Read")
        {
            var reads=Values(block.Value).Concat(Values(block.Condition));
            return reads.Any(v=>v.Kind==CardValueKind.Read&&v.Field.ToString()==o.Field&&v.ResourceId==o.Buff);
        }
        return block.Kind==CardBlockKind.Effect&&block.Effect is CardEffectKind.Damage or CardEffectKind.TrueDamage or CardEffectKind.Heal or
            CardEffectKind.Shield or CardEffectKind.MaxHealth or CardEffectKind.AddBuff or CardEffectKind.RemoveBuff&&
            BlueprintOrder.MethodName(block.Effect)==o.Method&&block.ResourceId==o.Buff&&
            (!CustomCardNames.HasAmount(block.Effect)||block.Value.Kind!=CardValueKind.Number|| (int)Math.Floor(block.Value.Number)==o.Input);
    }
    private static IEnumerable<CardRuleBlock> Walk(IEnumerable<CardRuleBlock> blocks)
    {foreach(var b in blocks){yield return b;foreach(var child in Walk(b.Then.Concat(b.Else)))yield return child;}}
    private static IEnumerable<CardValue> Values(CardValue v)
    {yield return v;foreach(var child in v.Inputs)foreach(var item in Values(child))yield return item;}
    private bool ExactBodies(ScopeRef scope,BlueprintOrder o)
    {
        var fight=FightManager.Instance;
        return Scopes.IsLive(scope)&&fight!=null&&!fight.IsFake&&!FightUI.IsReset&&fight.statuses!=null&&
            fight.fightType is not (FightType.None or FightType.Win or FightType.Loss or FightType.Escape) && fight.fightType.ToString()==o.Phase &&
            (fight.NowActionRole??"")==o.ActionRole && PhaseBatch(fight)==o.Batch &&
            fight.statuses.TryGetValue(o.Source,out var actor)&&actor!=null&&fight.statuses.TryGetValue(o.Target,out var target)&&target!=null&&
            Companions.WorkshopBody(scope,actor)==o.SourceStamp&&Companions.WorkshopBody(scope,target)==o.TargetStamp&&Companions.WorkshopWriter(target)==o.Writer;
    }
    private bool HostWindow(ScopeRef scope,HostOrder host)=>ExactBodies(scope,host.Order)&&ReferenceEquals(OriginalPhase(FightManager.Instance),host.Phase)&&
        Careers.ObservedPlayerRound(scope,host.Order.Source,true)==host.Order.SourceRound;
    private void Apply(ScopeRef scope,BlueprintOrder o,BlueprintReport report,FightUnit originalPhase)
    {
        bool OriginalWindow()=>ExactBodies(scope,o)&&ReferenceEquals(OriginalPhase(FightManager.Instance),originalPhase);
        if(!OriginalWindow()) {report.Reason="原生阶段、施加人、目标或实际写入席已更换。";return;}
        var fight=FightManager.Instance;var actor=fight.statuses[o.Source];var target=fight.statuses[o.Target];
        if(!NativeCompanions.IsRoleWriter(target)){report.Reason="本机只有展示对象。";return;}
        int Layers()=>o.Buff.Length==0?0:target.GetBuff(o.Buff)?.buffConfig.Level??0;
        try
        {
            if(o.Buff.Length>0&&(!Published[o.Card].Program.Blueprint!.BuffReferences.TryGetValue(o.Buff,out var stamp)||
                !Careers.OpeningBuffMatches(target,o.Buff,stamp))){report.Reason="原状态的实际来源已变化。";return;}
            report.HpBefore=target.CurHp;report.MaxBefore=target.MaxHp;report.ShieldBefore=target.Defend;report.BuffBefore=Layers();
            if(o.Method=="Read")
            {
                report.Value=o.Field switch{"Health"=>target.CurHp,"MaxHealth"=>target.MaxHp,"MissingHealth"=>Math.Max(0,target.MaxHp-target.CurHp),
                    "HealthPercent"=>target.MaxHp<=0?0:(double)target.CurHp/target.MaxHp,"Shield"=>target.Defend,"BuffStacks"=>Layers(),
                    _=>throw new InvalidOperationException("该数据不是公开的目标身体字段。")};
            }
            else
            {
                var item=new DataConfig(o.Card,DataType.Card);
                if(item.data.GetValueOrDefault("Id","")!=o.Card||item.scriptExecutor is not ScriptExecutor original)
                    throw new InvalidOperationException("该发布的原生卡数据不可用。");
                original.Self=actor;original.status=target;original.Target=target;original.Object=new List<IStatusManager>{target};
                if(!OriginalWindow()||!NativeCompanions.IsRoleWriter(target))throw new InvalidOperationException("写前原生阶段或身体已经换手。");
                switch(o.Method)
                {
                    case "OnlineDamage":original.OnlineDamage(o.Args[0],o.Card,o.Source,o.Args[3]);break;
                    case "AddBuff":original.AddBuff(o.Buff,o.Args[1]);break;
                    case "RemoveBuff":original.RemoveBuff(o.Buff);break;
                    case "ChangeHp":original.ChangeHp(o.Args[0]);break;
                    case "ChangeDefence":original.ChangeDefence(o.Args[0]);break;
                    case "ChangeMaxHp":original.ChangeMaxHp(o.Args[0]);break;
                    default:throw new InvalidOperationException("未知工坊受益步骤。");
                }
            }
            report.State="Applied";report.Reason="";
        }
        catch(Exception e){report.State="NeedsReconciliation";report.Reason="原生步骤未完整返回。";Diag.For(Log, "work.writer-incomplete")?.Write(("operation", o.Id), ("reason", e.GetBaseException()));}
        finally
        {
            try{report.HpAfter=target.CurHp;report.MaxAfter=target.MaxHp;report.ShieldAfter=target.Defend;report.BuffAfter=Layers();}
            catch{report.State="NeedsReconciliation";report.Reason="原生调用后无法回读原身体。";}
        }
    }
}
