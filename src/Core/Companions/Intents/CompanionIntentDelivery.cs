using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class IntentWrite
    {
        public string Id="",Action="",Plan="",Source="",Token="",Donor="",Card="",Target="",Stamp="",Recipient="",Room="",Method="",DamageType="",Buff="",BuffSource="";
        public long Members,Expires,ActionSlot;
        public int Step,TargetIndex,Hit,Amount;
        public bool Delayed;
        internal string Identity()=>Hash("companion-intent-write-v1",Action,Plan,Token,Source,Target,Stamp,Recipient,Room,Invariant(Members),
            Invariant(ActionSlot),Invariant(Step),Invariant(TargetIndex),Invariant(Hit),Delayed?"later":"now",Card,Donor,Method,DamageType,Buff,BuffSource,Invariant(Amount));
    }
    private sealed class WriteAnswer
    {
        public string Id="",State="",Reason="";
        public bool Observed;
        public int HpBefore,HpAfter,ShieldBefore,ShieldAfter,BuffBefore,BuffAfter;
    }
    private sealed class IntentGroup
    {
        internal Actor Actor=null!;internal FrozenIntent Plan=null!;internal CompanionActionFact Fact=null!;
        internal IntentWrite[] Writes=Array.Empty<IntentWrite>();internal int Next;internal long Until;
        internal bool Delayed;
    }
    private readonly Dictionary<(ScopeRef Scope,string Id),IntentGroup> receivingIntents=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),(Actor Actor,IntentCard Card,FrozenIntent Plan)> deliveryOrigins=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),IntentWrite> intentWriteOrders=new(),intentWriteInbox=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),WriteAnswer> intentWriteAnswers=new(),localIntentWriteAnswers=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),NetworkTicket> intentWriteTickets=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),int> intentWriteAttempts=new();
    private sealed class OriginalDispatch
    {
        internal CompanionProjectionService World=null!;internal Actor Actor=null!;internal ScriptExecutor Script=null!;internal StatusManager Target=null!;
        internal IntentPortion Effect=null!;internal IntentWrite Order=null!;
        internal List<IntentWrite> Writes=null!;internal bool Local,Called;
    }
    [ThreadStatic] private static OriginalDispatch? originalDispatch;
    private string NativeIntentOwner(StatusManager body)
    {
        if(body.fatherObject is Enemy)return network?.CurrentMembership.HostMember??"";
        if(body.fatherObject is FightPlayer or OtherPlayer)return body.InstanceId;
        if(body.fatherObject is not Partner||TempDataManager.Instance?.RoleStatusMap==null)return "";
        var m=network?.CurrentMembership;
        var seats=TempDataManager.Instance.RoleStatusMap.Where(r=>r.Value!=null&&r.Value.Contains(body.InstanceId)&&m?.Members.Contains(r.Key)==true)
            .Select(r=>r.Key).Distinct(StringComparer.Ordinal).Take(2).ToArray();return seats.Length==1?seats[0]:"";
    }
    private static string IntentMethod(string kind)=>kind.StartsWith("damage.",StringComparison.Ordinal)?"OnlineDamage":
        kind.StartsWith("heal.",StringComparison.Ordinal)?"ChangeHp":kind.StartsWith("block.",StringComparison.Ordinal)?"ChangeDefence":kind=="buff.apply"?"AddBuff":"";
    private void DispatchOriginal(Actor a,ScriptExecutor script,StatusManager target,IntentPortion effect,IntentWrite order,List<IntentWrite> writes)
    {
        string owner=NativeIntentOwner(target);
        if(owner.Length==0||network==null||!network.CurrentMembership.Members.Contains(owner)||OriginalTargetStamp(a,target)!=order.Stamp)
            throw new InvalidOperationException("受益者的原身体或实际写入席未就绪。");
        order.Recipient=owner;order.Method=IntentMethod(effect.Kind);if(order.Method.Length==0)throw new InvalidOperationException("原生交付方法不受支持。");
        var call=new OriginalDispatch{World=this,Actor=a,Script=script,Target=target,Effect=effect,Order=order,Writes=writes,Local=owner==network.CurrentMembership.LocalMember};
        if(call.Local&&!NativeCompanions.IsRoleWriter(target))throw new InvalidOperationException("本机未持有原生目标的可写身体。");
        var prior=originalDispatch;try{originalDispatch=call;ApplyIntentStep(script,target,effect);}finally{originalDispatch=prior;}
        if(!call.Called)throw new InvalidOperationException("原技能未实际抵达目标分派点。");
    }
    internal static bool CaptureIntentTransport(ScriptExecutor script,string method,string[] args,ref bool result)
    {
        if(CaptureElementQuote(script,method,args,ref result))return false;
        var c=originalDispatch;
        if(c==null||!ReferenceEquals(c.Script,script)||!ReferenceEquals(script.status,c.Target)||method!=c.Order.Method)return true;
        if(c.Called)throw new InvalidOperationException("同一原技能步骤重复请求写入。");
        if(c.Actor.Model is not Partner source||!ReferenceEquals(source.Status,script.Self)||!Alive((StatusManager)source.Status)||
            !ReferenceEquals(RoleBody(c.Order.Target),c.Target)||!Alive(c.Target)||c.World.OriginalTargetStamp(c.Actor,c.Target)!=c.Order.Stamp||
            c.World.NativeIntentOwner(c.Target)!=c.Order.Recipient||c.Local&&!NativeCompanions.IsRoleWriter(c.Target))
            throw new InvalidOperationException("原生处理期间原施法者、受益者或写入席已经改变。");
        int index=method=="AddBuff"?1:0;
        if(args==null||args.Length<=index||!int.TryParse(args[index],NumberStyles.Integer,CultureInfo.InvariantCulture,out int amount)||amount<0)
            throw new InvalidOperationException("原技能未产生可核实的非负作用量。");
        c.Order.Amount=amount;
        if(method=="OnlineDamage")
        {
            if(args.Length!=4||args[1]!=c.Order.Card||args[2]!=c.Actor.Unit.InstanceId||args[3] is not ("Normal" or "True" or "Dot"))
                throw new InvalidOperationException("原伤害数据、原出手者或类型已变。");
            c.Order.DamageType=args[3];
        }
        else if(amount!=(method=="AddBuff"?c.Effect.Layers:c.Effect.Value)||method=="AddBuff"&&(args.Length!=2||args[0]!=c.Effect.Buff))
            throw new InvalidOperationException("原技能产生的目标状态或金额与受理计划不同。");
        c.Called=true;result=!c.Local;
        if(!c.Local){c.Order.Id=c.Order.Identity();c.Writes.Add(c.Order);}
        return false;
    }
    private IntentWrite MakeIntentWrite(Actor a,FrozenIntent p,string action,int step,int target,int hit,bool delayed=false)
    {
        var e=p.Effects[step];
        var key=(a.Unit.Battle,action);
        if(!reports.TryGetValue(key,out var slot)&&!pendingReports.TryGetValue(key,out slot)&&!expectedReports.TryGetValue(key,out slot))
            throw new InvalidOperationException("未找到这次真实出手的原槽。");
        return new IntentWrite{Action=action,ActionSlot=slot.Slot,Plan=p.Key,Source=a.Unit.InstanceId,Token=a.Data.Token,Card=p.Card,Donor=p.Donor,
            Target=e.Targets[target],Stamp=e.Generations[target],Room=p.Room,Members=p.Members,Step=step,TargetIndex=target,Hit=hit,
            Buff=e.Buff,BuffSource=e.BuffSource,Delayed=delayed};
    }
    private bool ValidWrite(Actor original,FrozenIntent plan,string action,IntentWrite w,bool requireLive=true)
    {
        if(w==null||w.Id!=w.Identity()||w.Action!=action||w.ActionSlot<1||Hash(w.Token,Invariant(w.ActionSlot),w.Card)!=action||
            w.Plan!=plan.Key||w.Source!=original.Unit.InstanceId||w.Token!=plan.Token||
            w.Card!=plan.Card||w.Donor!=plan.Donor||w.Room!=room||w.Members!=roomGeneration||w.Step<0||w.Step>=plan.Effects.Length)return false;
        var e=plan.Effects[w.Step];
        if(w.TargetIndex<0||w.TargetIndex>=e.Targets.Length||w.Hit<0||w.Hit>=Math.Max(1,e.Hits)||w.Method!=IntentMethod(e.Kind)||
            w.Target!=e.Targets[w.TargetIndex]||w.Stamp!=e.Generations[w.TargetIndex]||w.Buff!=e.Buff||w.BuffSource!=e.BuffSource||
            w.Delayed!=(e.Kind=="heal.delayed")||w.Amount<0)return false;
        if(w.Method=="OnlineDamage"){if(w.DamageType is not ("Normal" or "True" or "Dot"))return false;}
        else if(w.Amount!=(w.Method=="AddBuff"?e.Layers:e.Value)||w.DamageType.Length!=0)return false;
        if(e.Owners.Length<=w.TargetIndex||e.Owners[w.TargetIndex]!=w.Recipient)return false;
        if(!requireLive)return true;
        return RoleBody(w.Target) is StatusManager target&&w.Recipient==NativeIntentOwner(target)&&IntentBodies(original,e).Contains(target);
    }
    private void RetainDeliveryOrigins(Actor actor)
    {
        if(actor.Model is not Partner p||!plannerDecks.TryGetValue(p,out var deck))return;
        foreach(var plan in actor.Data.PlannedIntents)
            if(plan.Token==actor.Data.Token&&plan.Room==room&&plan.Members==roomGeneration&&deck.ById.TryGetValue(plan.Id,out var card)&&
                plan.Donor==card.DonorSource&&plan.Adapter==card.AdapterSource&&plan.Source==card.Definition.Origin.Definition.Source.Sha256)
            {
                deliveryOrigins.TryAdd((actor.Unit.Battle,plan.Key),(actor,card,plan));
                if(plan.Element!=null)foreach(var target in plan.Element.Bodies)RememberElementBody(actor,plan.Key,target);
            }
    }
    internal bool WaitingOwnerWrites(Partner body)
    {
        if(body==null||!plannerDecks.TryGetValue(body,out var deck)||!NativeCompanions.IsRoleWriter(body.Status)||FightUI.IsReset||
            ActorFor(body) is not Actor actor)return false;
        return actor.Data.PlannedIntents.Any(p=>deck.Used.Contains(p.Key)&&!deck.Executed.ContainsKey(p.Key)&&!intentOutcomes.ContainsKey((actor.Unit.Battle,p.Key)));
    }
    private void FinishOrRoute(ScopeRef scope,Actor actor,CompanionActionFact fact,FrozenIntent plan,string result,IntentWrite[] writes)
    {
        if(result=="AwaitingElements"&&plan.Element!=null){BeginElements(scope,actor,plan,fact);return;}
        if(result=="AwaitingTargets"&&AcceptOriginalWrites(scope,actor,fact,plan,writes))return;
        ConfirmExecutedIntent(scope,fact,plan,result=="AwaitingTargets"?"NeedsReconciliation":result);
    }
    private bool ValidReportedWrites(Actor actor,FrozenIntent plan,ActionWire report)
    {
        var writes=report.TargetWrites;
        if(plan.Element!=null)return writes!=null&&writes.Length==0&&report.IntentResult is "AwaitingElements" or "NeedsReconciliation";
        if(report.IntentResult=="AwaitingElements")return false;
        if(writes==null||writes.Length>2048||writes.Any(w=>w==null||w.Delayed||w.Recipient==report.Executor||!ValidWrite(actor,plan,report.Id,w,false))||
            writes.Select(w=>(w.Step,w.TargetIndex,w.Hit)).Distinct().Count()!=writes.Length)return false;
        if(report.IntentResult=="NeedsReconciliation")return true;
        if((writes.Length>0)!=(report.IntentResult=="AwaitingTargets"))return false;
        for(int step=0;step<plan.Effects.Length;step++)
        {
            var e=plan.Effects[step];
            if(e.Kind is "magic.recover" or "numeric.prepare" or "heal.delayed")continue;
            for(int t=0;t<e.Targets.Length;t++)
            {
                if(e.Owners.Length<=t)return false;
                if(e.Owners[t]==report.Executor)continue;
                // A real source may stop a multihit after a received death. Every still-live remote target needs its initial exact write.
                if(!writes.Any(w=>w.Step==step&&w.TargetIndex==t&&w.Hit==0))return false;
            }
        }
        return true;
    }
    private bool AcceptOriginalWrites(ScopeRef scope,Actor actor,CompanionActionFact fact,FrozenIntent plan,IntentWrite[]? writes,bool delayed=false)
    {
        if(writes==null||writes.Length==0||writes.Length>2048||writes.Any(w=>!ValidWrite(actor,plan,fact.ActionId,w,false)||w.Delayed!=delayed)||
            writes.Select(w=>(w.Step,w.TargetIndex,w.Hit)).Distinct().Count()!=writes.Length)return false;
        string group=delayed?"late/"+writes[0].Id:plan.Key;
        if(receivingIntents.ContainsKey((scope,group))||writes.All(w=>intentWriteAnswers.ContainsKey((scope,w.Id))))return true;
        receivingIntents[(scope,group)]=new IntentGroup{Actor=actor,Plan=plan,Fact=fact,Writes=writes.OrderBy(w=>w.Step).ThenBy(w=>w.TargetIndex).ThenBy(w=>w.Hit).ToArray(),
            Until=DateTime.UtcNow.AddSeconds(18).Ticks,Delayed=delayed};
        ServeIntentWrites(scope);return true;
    }
    private void ServeIntentWrites(ScopeRef scope)
    {
        if(!scopes.IsAuthority)return;
        foreach(var pair in receivingIntents.Where(p=>p.Key.Scope.Equals(scope)).ToArray())
        {
            var g=pair.Value;bool ok=true;string reason="";
            if(!g.Delayed&&g.Plan.Requires.Any(k=>!intentOutcomes.ContainsKey((scope,k)))&&DateTime.UtcNow.Ticks<=g.Until)continue;
            if(!g.Delayed&&g.Plan.Requires.Any(k=>!intentOutcomes.TryGetValue((scope,k),out bool done)||!done))
            {ok=false;reason="前置原行动未得到完成回执。";}
            while(ok&&g.Next<g.Writes.Length)
            {
                var w=g.Writes[g.Next];var key=(scope,w.Id);
                if(intentWriteAnswers.TryGetValue(key,out var answer))
                {
                    if(answer.State is "Applied" or "AlreadyDead"){g.Next++;g.Until=DateTime.UtcNow.AddSeconds(18).Ticks;continue;}
                    ok=false;reason=answer.State+"/"+answer.Reason;break;
                }
                if(g.Writes.Take(g.Next).Any(prior=>prior.Target==w.Target&&prior.Stamp==w.Stamp&&
                    intentWriteAnswers.TryGetValue((scope,prior.Id),out var after)&&after.State=="Applied"&&after.HpBefore>0&&after.HpAfter<=0))
                {g.Next++;continue;}
                if(DateTime.UtcNow.Ticks>g.Until||!ValidWrite(g.Actor,g.Plan,g.Fact.ActionId,w))
                {ok=false;reason="原受益人未及时交回实值，或身体/房间已轮换。";break;}
                if(!intentWriteOrders.ContainsKey(key)){w.Expires=g.Until;intentWriteOrders.Add(key,w);if(w.Recipient==network?.CurrentMembership.LocalMember)intentWriteInbox[key]=w;dirty=true;network?.ProjectionsChanged();}
                break;
            }
            if(ok&&g.Next<g.Writes.Length)continue;
            receivingIntents.Remove(pair.Key);foreach(var w in g.Writes){intentWriteOrders.Remove((scope,w.Id));intentWriteInbox.Remove((scope,w.Id));}
            Diag.For(log, "companion.intent-delivery")?.Write(
                ("original", g.Fact.ActionId), ("plan", g.Plan.Key), ("delayed", g.Delayed),
                ("result", (ok?"Applied":"NeedsReconciliation")), ("reason", reason));
            dirty=true;network?.ProjectionsChanged();
            if(!g.Delayed)ConfirmExecutedIntent(scope,g.Fact,g.Plan,ok?"Applied":"NeedsReconciliation");
        }
    }
    private WriteAnswer ApplyOwnedIntent(ScopeRef scope,IntentWrite w)
    {
        var answer=new WriteAnswer{Id=w.Id,State="OriginalUnavailable"};
        if(!scopes.IsLive(scope)||network?.CurrentMembership.LocalMember!=w.Recipient||w.Room!=room||w.Members!=roomGeneration||DateTime.UtcNow.Ticks>w.Expires||
            !deliveryOrigins.TryGetValue((scope,w.Plan),out var original)||!actors.TryGetValue((scope,w.Source),out var a)||!ReferenceEquals(a,original.Actor)||
            a.Data.Token!=w.Token||a.Data.Retired||a.Model is not Partner p||!ValidWrite(a,original.Plan,w.Action,w)||
            RoleBody(w.Target) is not StatusManager body||
            !NativeCompanions.IsRoleWriter(body)||NativeIntentOwner(body)!=w.Recipient)return answer;
        if(!Alive(body)){answer.Reason="原目标已退场";return answer;}
        if(OriginalTargetStamp(a,body)!=w.Stamp||!Alive((StatusManager)p.Status))return answer;
        var selected=original.Card;var script=selected.Physical.dataConfig.scriptExecutor as ScriptExecutor;
        if(script==null||CarrySource(DataType.EnemyCard,w.Card,script.dataConfig.data)!=w.Donor||w.Buff.Length>0&&CarrySource(DataType.Buff,w.Buff)!=w.BuffSource)return answer;
        int Layers()=>w.Buff.Length==0?0:body.GetBuff(w.Buff)?.buffConfig.Level??0;
        var oldSelf=script.Self;var oldStatus=script.status;var oldTarget=script.Target;var oldObjects=script.Object;
        answer.HpBefore=body.CurHp;answer.ShieldBefore=body.Defend;answer.BuffBefore=Layers();
        try
        {
            script.Self=p.Status;script.status=body;script.Target=body;script.Object=new List<IStatusManager>{body};
            if(!ReferenceEquals(RoleBody(w.Target),body)||!ReferenceEquals(p.Status,script.Self)||OriginalTargetStamp(a,body)!=w.Stamp)return answer;
            string value=Invariant(w.Amount);
            switch(w.Method)
            {
                case "OnlineDamage":script.OnlineDamage(value,w.Card,w.Source,w.DamageType);break;
                case "ChangeHp":script.ChangeHp(value);break;
                case "ChangeDefence":script.ChangeDefence(value);break;
                case "AddBuff":script.AddBuff(w.Buff,value);break;
                default:return answer;
            }
            answer.State="Applied";
        }
        catch(Exception e){answer.State="NeedsReconciliation";answer.Reason=e.GetBaseException().Message;}
        finally
        {
            script.Self=oldSelf;script.status=oldStatus;script.Target=oldTarget;script.Object=oldObjects;
            try{answer.HpAfter=body.CurHp;answer.ShieldAfter=body.Defend;answer.BuffAfter=Layers();answer.Observed=true;}
            catch(Exception e){answer.State="NeedsReconciliation";answer.Reason=e.GetBaseException().Message;}
        }
        return answer;
    }
    private void TickIntentWrites(ScopeRef scope)
    {
        ServeIntentWrites(scope);
        foreach(var pair in intentWriteInbox.Where(p=>p.Key.Scope.Equals(scope)).ToArray())
        {
            var w=pair.Value;
            if(!localIntentWriteAnswers.TryGetValue(pair.Key,out var answer))
            {
                // Projection pages and body attestations can arrive in either order during the same authenticated round.
                if(w.Room==room&&w.Members==roomGeneration&&DateTime.UtcNow.Ticks<w.Expires&&
                    (!deliveryOrigins.TryGetValue((scope,w.Plan),out var original)||
                     RoleBody(w.Target) is StatusManager target&&OriginalTargetStamp(original.Actor,target).Length==0))continue;
                try{answer=ApplyOwnedIntent(scope,w);}catch(Exception e){answer=new WriteAnswer{Id=w.Id,State="NeedsReconciliation",Reason=e.GetBaseException().Message};}
                localIntentWriteAnswers[pair.Key]=answer;
                Diag.For(log, "companion.intent-owner-write")?.Write(
                    ("original", w.Action), ("target", w.Target), ("stamp", w.Stamp),
                    ("result", answer.State), ("hp", answer.HpBefore + "/" + answer.HpAfter), ("shield", answer.ShieldBefore + "/" + answer.ShieldAfter),
                    ("buff", answer.BuffBefore + "/" + answer.BuffAfter));
            }
            if(scopes.IsAuthority){intentWriteAnswers[pair.Key]=answer;continue;}
            if(sender==null)continue;
            if(intentWriteTickets.TryGetValue(pair.Key,out var ticket))
            {
                var receipt=sender.GetNetworkResult(ticket);if(receipt.IsSuccess&&receipt.Value.Status is OperationStatus.Committed or OperationStatus.Accepted)continue;
                intentWriteTickets.Remove(pair.Key);
            }
            intentWriteAttempts.TryGetValue(pair.Key,out int attempt);
            var sent=sender.SubmitNetworkAction(new NetworkActionRequest<WriteAnswer>(commandPrefix+"ConfirmIntentWrite",1,scope,"intent-write/"+w.Id+"/"+Invariant(attempt),answer));
            if(sent.IsSuccess){intentWriteTickets[pair.Key]=sent.Value;intentWriteAttempts[pair.Key]=attempt+1;}
        }
        ServeIntentWrites(scope);
    }
    private Result<Unit> CheckOwnedWrite(NetworkActionContext<WriteAnswer> c)
    {
        var a=c.Payload;if(a==null||!Digest(a.Id)||!intentWriteOrders.TryGetValue((c.Scope,a.Id),out var w)||w.Recipient!=c.Player.Id||w.Room!=room||w.Members!=roomGeneration||
            a.State is not ("Applied" or "OriginalUnavailable" or "NeedsReconciliation")||a.State=="Applied"&&!a.Observed||a.Reason==null||a.Reason.Length>4096)
            return Fail<Unit>(CoreErrorCode.NotAuthorized,"未取得该真实目标与待回报的原单。");
        if(intentWriteAnswers.TryGetValue((c.Scope,a.Id),out var old)&&JsonConvert.SerializeObject(old)!=JsonConvert.SerializeObject(a))
            return Fail<Unit>(CoreErrorCode.Conflict,"同一目标原单已收到不同结果。");
        return Ok();
    }
    private Result<string> StageOwnedWrite(IStagingContext stage,NetworkActionContext<WriteAnswer> c)
    {
        var a=c.Payload;var r=operations.StageMemory(authority!,stage,"intent-target/"+a.Id,()=>CheckOwnedWrite(c),()=>{intentWriteAnswers[(c.Scope,a.Id)]=a;dirty=true;});
        return r.IsSuccess?NetworkCommandWire.TextReceipt(a.Id):Result<string>.Failure(r.Error);
    }
    private void ReadOwnedWrite(ScopeRef scope,string id,string? json)
    {
        var key=(scope,id);if(json==null){intentWriteInbox.Remove(key);return;}
        var w=JsonConvert.DeserializeObject<IntentWrite>(json);
        if(w?.Id!=id||w.Recipient!=network?.CurrentMembership.LocalMember||w.Room!=room||w.Members!=roomGeneration||w.Id!=w.Identity())return;
        intentWriteInbox[key]=w;
    }
    private void CloseIntentWrites(ScopeRef s)
    {
        ReleaseElements(s);
        foreach(var k in receivingIntents.Keys.Where(k=>k.Scope.Equals(s)).ToArray()){Diag.For(log, "companion.intent-delivery")?.Write(("plan", k.Id), ("result", "OriginalBattleClosed"));receivingIntents.Remove(k);}
        foreach(var k in deliveryOrigins.Keys.Where(k=>k.Scope.Equals(s)).ToArray())deliveryOrigins.Remove(k);
        foreach(var k in intentWriteOrders.Keys.Where(k=>k.Scope.Equals(s)).ToArray())intentWriteOrders.Remove(k);
        foreach(var k in intentWriteInbox.Keys.Where(k=>k.Scope.Equals(s)).ToArray())intentWriteInbox.Remove(k);
        foreach(var k in intentWriteAnswers.Keys.Where(k=>k.Scope.Equals(s)).ToArray())intentWriteAnswers.Remove(k);
        foreach(var k in localIntentWriteAnswers.Keys.Where(k=>k.Scope.Equals(s)).ToArray())localIntentWriteAnswers.Remove(k);
        foreach(var k in intentWriteTickets.Keys.Where(k=>k.Scope.Equals(s)).ToArray())intentWriteTickets.Remove(k);
        foreach(var k in intentWriteAttempts.Keys.Where(k=>k.Scope.Equals(s)).ToArray())intentWriteAttempts.Remove(k);
    }
}
