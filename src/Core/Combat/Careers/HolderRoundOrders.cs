using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class HolderOrder
    {
        public string Id="",Window="",Signature="",Owner="",Seat="",Room="",Actor="",Target="",Required="",Input="",Output="",Pulse="";
        public int ActorBirth,TargetBirth,Batch;
        public long Members;
        public bool Source;
        internal string Identity()=>RankHash("holder-status-order",Window,Signature,Seat,Room,Members,Actor,ActorBirth,Target,TargetBirth,Owner,Source,Required,Input,Output,Pulse);
    }
    private sealed class HolderAnswer
    {
        public string Id="",Outcome="",Pulse="";
        public int Observed,Requested,Before,After;
    }
    private sealed class HolderOutbox
    {
        internal HolderAnswer Result=null!;internal NetworkTicket? Ticket;internal int Attempt;
    }
    private readonly Dictionary<(ScopeRef Scope,string Id),HolderOrder> holderHostOrders=new(),holderInbox=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),HolderAnswer> holderConfirmed=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),HolderOutbox> holderOutbox=new();
    private bool settlingHolders;
    private void RegisterHolderDelivery()
    {
        var named=commands.RegisterNetworkAction<HolderAnswer>(new NetworkActionSpec("CompleteHolderRoundStatus",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
            "HolderRound.Result.v1","HolderRound.OriginalOwner.v1","HolderRound.Receipt.v1"),CheckHolderAnswer,(stage,c)=>{
                var step=transactions.StageMemory(system,stage,"holder-round/"+c.Payload.Id,()=>CheckHolderAnswer(c),()=>CommitHolderAnswer(c.Scope,c.Payload));
                return step.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Id):Result<string>.Failure(step.Error);
            });
        if(!named.IsSuccess)throw new InvalidOperationException(named.Error.Message);
        holderProjection=network.RegisterMemberProjection("Combat.HolderRoundStatus.v1",PublishHolderOrders,ReceiveHolderOrders);
    }
    private Result<Unit> CheckHolderAnswer(NetworkActionContext<HolderAnswer> context)
    {
        var a=context.Payload;
        if(a==null||a.Id==null||a.Id.Length!=64||!holderHostOrders.TryGetValue((context.Scope,a.Id),out var order)||order.Owner!=context.Player.Id||
            !RankSeat(context.Scope,order.Seat,order.Room,order.Members)||a.Before<0||a.After<0||a.Observed<0||a.Requested<0)
            return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"未取得原战斗该成员的对应状态订单。");
        if(a.Outcome is not ("Held" or "Absent" or "Applied" or "NoLayers" or "OriginalUnavailable" or "SourceChanged" or "TurnExpired" or "NeedsReconciliation")||
            order.Source&&(a.Outcome=="Applied"||a.Outcome=="NoLayers")||!order.Source&&(a.Outcome=="Held"||a.Outcome=="Absent")||
            a.Outcome=="Held"&&(a.Observed!=1||!Guid.TryParseExact(a.Pulse,"N",out _))||a.Outcome!="Held"&&a.Pulse!=""||a.Outcome=="Absent"&&a.Observed!=0||
            a.Outcome is "Applied" or "NoLayers"&&(!holderFrames.TryGetValue((context.Scope,order.Window),out var frame)||
                !frame.Rules.TryGetValue(order.Signature,out var rule)||a.Requested!=a.Observed/rule.Spec.Divisor||(a.Outcome=="Applied")!=(a.Requested>0)))
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"原持有者的状态回执与所受理的步骤不符。");
        if(holderConfirmed.TryGetValue((context.Scope,a.Id),out var old)&&JsonConvert.SerializeObject(a)!=JsonConvert.SerializeObject(old))
            return Result<Unit>.Failure(CoreErrorCode.Conflict,"此原件已经得到另一份回执。");
        return Result<Unit>.Success(Unit.Value);
    }
    private IReadOnlyDictionary<string,string> PublishHolderOrders(ScopeRef scope,string member)
    {
        var result=new Dictionary<string,string>();
        if(!IsFieldAuthority||scope.Kind!=ScopeKind.Battle)return result;
        foreach(var p in holderHostOrders.Where(p=>p.Key.Scope.Equals(scope)&&p.Value.Owner==member&&!holderConfirmed.ContainsKey(p.Key)))
            if(RankSeat(scope,p.Value.Seat,p.Value.Room,p.Value.Members))result[p.Key.Id]=JsonConvert.SerializeObject(p.Value);
        return result;
    }
    private void ReceiveHolderOrders(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        if(IsFieldAuthority||scope.Kind!=ScopeKind.Battle)return;
        var m=network.CurrentMembership;
        foreach(var p in delta)
        {
            var k=(scope,p.Key);if(p.Value==null){holderInbox.Remove(k);holderOutbox.Remove(k);continue;}
            try
            {
                var o=JsonConvert.DeserializeObject<HolderOrder>(p.Value);
                if(o==null||o.Owner!=scopes.LocalPlayer.Id||o.Room!=m.RoomId||o.Members!=m.Generation||o.Id!=p.Key||
                    o.ActorBirth<1||o.TargetBirth<1||o.Signature.Length!=64||o.Id!=o.Identity())continue;
                holderInbox[k]=o;
            }
            catch(JsonException e){RankWarn(scope,"holder order "+e.GetType().Name);}
        }
    }
    private void RequestHolderStep(HolderFrame frame,string signature,OriginalOpponent? victim,string pulse="")
    {
        var scope=frame.Window.Scope;var room=network.CurrentMembership;var slot=FieldSlot(scope);
        if(!RankSeat(scope,slot.Nonce,room.RoomId,room.Generation)||!frame.Terms.TryGetValue(signature,out var terms))return;
        var o=new HolderOrder{Window=frame.Id,Actor=frame.Window.Actor.InstanceId,ActorBirth=frame.Birth,Batch=frame.Window.Batch,
            Signature=signature,Target=victim?.Body.InstanceId??frame.Window.Actor.InstanceId,TargetBirth=victim?.Birth??frame.Birth,Owner=victim?.Owner??frame.Owner,
            Room=room.RoomId,Members=room.Generation,Seat=slot.Nonce,Source=victim==null,Required=terms.Required,Input=terms.Input,Output=terms.Output,Pulse=pulse};
        o.Id=o.Identity();var key=(scope,o.Id);
        if(!holderHostOrders.TryAdd(key,o))return;
        if(o.Owner==scopes.LocalPlayer.Id)holderInbox[key]=o;
        else network.ProjectionsChanged();
    }
    private void CommitHolderAnswer(ScopeRef scope,HolderAnswer answer)
    {
        if(!holderConfirmed.TryAdd((scope,answer.Id),answer))return;
        var o=holderHostOrders[(scope,answer.Id)];
        Diag.For(log, "holder.round-status")?.Write(
            ("player", o.Owner), ("actor", o.Actor), ("target", o.Target),
            ("original", o.Id), ("result", answer.Outcome), ("stacks", answer.Observed),
            ("requested", answer.Requested), ("before", answer.Before), ("after", answer.After));
        network.ProjectionsChanged();
    }
    private HolderAnswer? PerformHolderOrder(ScopeRef scope,HolderOrder order)
    {
        if(!RankSeat(scope,order.Seat,order.Room,order.Members))return null;
        var reply=new HolderAnswer{Id=order.Id,Outcome="TurnExpired"};
        if(!holderFrames.TryGetValue((scope,order.Window),out var frame))
        {
            var fight=FightManager.Instance;
            if(fight!=null&&cards.Current.Equals(scope)&&(int)ConsumedBatch.GetValue(fight)<=order.Batch)return null;
            return reply;
        }
        if(frame.Retired||!HolderWindowLive(frame.Window))return reply;
        if(!frame.Scheduled)return null;
        reply.Outcome="OriginalUnavailable";
        if(frame.Birth!=order.ActorBirth||frame.Window.Actor.InstanceId!=order.Actor||!frame.Rules.TryGetValue(order.Signature,out var rule)||
            !frame.Terms.TryGetValue(order.Signature,out var terms))return reply;
        if(terms.Required!=order.Required||terms.Input!=order.Input||terms.Output!=order.Output){reply.Outcome="SourceChanged";return reply;}
        if(order.Source)
        {
            if(frame.Owner!=order.Owner)return reply;
            if(!frame.Source.TryGetValue(order.Signature,out var held))
            {
                if(!frame.Finished)return null;
                var item=frame.Window.Actor.GetBuff(rule.Spec.RequiredStatus);
                reply.Outcome=item?.buffConfig.Level>0?"OriginalUnavailable":"Absent";return reply;
            }
            if(held.Source!=order.Required){reply.Outcome="SourceChanged";return reply;}
            reply.Observed=1;reply.Pulse=held.Pulse;reply.Outcome="Held";return reply;
        }
        if(!holderPulses.TryGetValue((scope,order.Window,order.Signature,order.Pulse),out var pulse))return null;
        if(!ReferenceEquals(pulse.Fight,frame.Window.Fight)||!ReferenceEquals(pulse.Epoch,frame.Window.Epoch)||
            !ReferenceEquals(frame.Window.Actor,pulse.Actor)||pulse.Birth!=order.ActorBirth||
            !pulse.Targets.TryGetValue(order.Target,out var target)||target.Owner!=order.Owner||target.Birth!=order.TargetBirth||
            !IsLocalBuffOwner(target.Body)||!Living(frame.Window.Fight,target.Body)||OriginalBodyBirth(scope,target.Body)!=order.TargetBirth||
            !target.Stacks.TryGetValue(order.Signature,out var sample))return reply;
        reply.Observed=sample.Stacks;reply.Requested=sample.Stacks/rule.Spec.Divisor;
        if(sample.Input!=order.Input||sample.Output!=order.Output||HolderBuffSource(rule.Spec.GrantedStatus,target.Body)!=order.Output)
        {reply.Outcome="SourceChanged";return reply;}
        reply.Before=target.Body.GetBuff(rule.Spec.GrantedStatus)?.buffConfig.Level??0;reply.After=reply.Before;
        if(reply.Requested<=0){reply.Outcome="NoLayers";return reply;}
        try
        {
            target.Body.AddBuff(rule.Spec.GrantedStatus,reply.Requested);
            reply.After=target.Body.GetBuff(rule.Spec.GrantedStatus)?.buffConfig.Level??0;reply.Outcome="Applied";
        }
        catch(Exception e)
        {
            reply.Outcome="NeedsReconciliation";try{reply.After=target.Body.GetBuff(rule.Spec.GrantedStatus)?.buffConfig.Level??0;}catch{}
            RankWarn(scope,"holder grant "+order.Id+" "+e.GetType().Name);
        }
        return reply;
    }
    private void TickHolderOrders()
    {
        if(settlingHolders)return;settlingHolders=true;
        try
        {
            if(IsFieldAuthority)foreach(var e in holderFrames.Values.Where(f=>f.Authority&&!f.Retired&&HolderWindowLive(f.Window)).ToArray())
            {
                foreach(var rule in e.Rules.Keys)RequestHolderStep(e,rule,null);
                foreach(var request in holderHostOrders.Values.Where(o=>o.Window==e.Id&&o.Source).ToArray())
                {
                    if(!holderConfirmed.TryGetValue((e.Window.Scope,request.Id),out var confirmation)||confirmation.Outcome!="Held"||
                        !holderPulses.TryGetValue((e.Window.Scope,e.Id,request.Signature,confirmation.Pulse),out var pulse)||
                        !ReferenceEquals(e.Window.Actor,pulse.Actor)||pulse.Birth!=e.Birth)continue;
                    foreach(var target in pulse.Targets.Values)RequestHolderStep(e,request.Signature,target,confirmation.Pulse);
                }
            }
            foreach(var p in holderInbox.ToArray())
            {
                if(holderOutbox.ContainsKey(p.Key)||holderConfirmed.ContainsKey(p.Key))continue;
                var answer=PerformHolderOrder(p.Key.Scope,p.Value);
                if(answer==null)continue;
                holderOutbox[p.Key]=new HolderOutbox{Result=answer};
                if(IsFieldAuthority)CommitHolderAnswer(p.Key.Scope,answer);
            }
            if(IsFieldAuthority)return;
            foreach(var row in holderOutbox.ToArray())
            {
                var item=row.Value;var scope=row.Key.Scope;
                if(item.Ticket!=null)
                {
                    var prior=commands.GetNetworkResult(item.Ticket);
                    if(prior.IsSuccess&&(prior.Value.Status==OperationStatus.Accepted||prior.Value.Status==OperationStatus.Committed))continue;
                    item.Ticket=null;item.Attempt++;
                }
                var sent=commands.SubmitNetworkAction(new NetworkActionRequest<HolderAnswer>(system.Provider.Value+"/CompleteHolderRoundStatus",1,scope,
                    "holder/"+item.Result.Id+"/"+item.Attempt,item.Result));
                if(sent.IsSuccess)item.Ticket=sent.Value;
            }
        }
        catch(Exception error){Diag.For(log, "holder.round-unavailable")?.Write(("reason", error.GetBaseException().GetType().Name));}
        finally{settlingHolders=false;}
    }
    private void ReleaseHolderRound(ScopeRef scope)
    {
        foreach(var k in holderPulses.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())holderPulses.Remove(k);
        holderPeerSignals.RemoveWhere(k=>k.Scope.Equals(scope));
        foreach(var p in holderListeners.Where(p=>holderFrames.Values.Any(f=>f.Window.Scope.Equals(scope)&&ReferenceEquals(f.Window.Actor,p.Value.Body))||
            cards.Current.Equals(scope)).Select(p=>p.Key).ToArray())holderListeners.Remove(p);
        foreach(var pending in holderHostOrders.Where(p=>p.Key.Scope.Equals(scope)&&!holderConfirmed.ContainsKey(p.Key)))
            Diag.For(log, "holder.round-status")?.Write(("original", pending.Key.Id), ("result", "OriginalBattleClosed"));
        foreach(var k in holderFrames.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())holderFrames.Remove(k);
        foreach(var k in holderHostOrders.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())holderHostOrders.Remove(k);
        foreach(var k in holderInbox.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())holderInbox.Remove(k);
        foreach(var k in holderConfirmed.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())holderConfirmed.Remove(k);
        foreach(var k in holderOutbox.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())holderOutbox.Remove(k);
        foreach(var k in holderPersonalSequence.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())holderPersonalSequence.Remove(k);
    }
}
