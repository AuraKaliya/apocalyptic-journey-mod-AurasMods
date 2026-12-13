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
    private sealed class ElementCommand
    {
        public string Id="",Plan="",Action="",Token="",Source="",Room="",Writer="",Target="",Stamp="",Job="",Method="",Buff="",Type="Normal";
        public long Members,Slot,Expires;
        public int Number,Amount,Expected,Limit;
        internal string Identity()=>Hash("element-write-v1",Plan,Action,Token,Source,Room,Invariant(Members),Invariant(Slot),Target,Stamp,Writer,
            Method,Buff,Type,Job,Invariant(Number),Invariant(Amount),Invariant(Expected),Invariant(Limit));
    }
    private sealed class ElementResult
    {
        public string Id="",State="",Reason="",Buff="",Type="";
        public bool Alive,Seen;
        public int Hp,Maximum,Shield,Power,Value,Before,After;
        public Dictionary<string,int> Levels=new(StringComparer.Ordinal);
    }
    private sealed class ElementMove
    {
        internal string Kind="",Buff="",Type="Normal",Writer="";
        internal ElementBody Target=null!;
        internal int Amount,Expected,Limit;
        internal ElementResult Result=null!;
    }
    private sealed class ElementRun
    {
        internal ScopeRef Scope; internal Actor Actor=null!;internal FrozenIntent Intent=null!;
        internal CompanionActionFact Fact=null!;internal ElementPlan Plan=null!;internal ElementRules Rules=null!;
        internal string Key="",Current="";internal int Number;internal long Until,Slot,Sequence;
        internal IEnumerator<ElementMove> Steps=null!;internal ElementMove? Pending;internal Action<bool,string>? Done;
        internal bool Complete,Crystal,WholeSide;
        internal string SourceBody=>Career?.Actor.InstanceId??Fact.Unit.InstanceId;
        internal string Executor=>Career!=null?"":Fact.Executor;
        internal Aura.Core.Api.Combat.Careers.ICareerAuthorityTurn? Career;
        internal Action<ElementBody,string,bool>? Reacted;
        internal Action<ElementBody,int,int,int>? Claim;
    }
    private readonly Dictionary<(ScopeRef Scope,string Id),ElementRun> elementRuns=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),ElementCommand> elementIssued=new(),elementInbox=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),ElementResult> elementReplies=new(),elementLocalReceipts=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),NetworkTicket> elementTickets=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),int> elementAttempts=new();
    private long elementOrder;
    private bool PendingElement(Actor actor)=>elementRuns.Values.Any(r=>r.Actor==actor&&!r.Complete&&!r.Crystal);
    private ElementMove Move(string kind,ElementBody target,int amount=0,string buff="",int expected=0,int limit=0,string type="Normal",string writer="")=>
        new(){Kind=kind,Target=target,Writer=writer,Amount=amount,Buff=buff,Expected=expected,Limit=limit,Type=type};
    private void BeginElements(ScopeRef scope,Actor actor,FrozenIntent plan,CompanionActionFact fact)
    {
        if(elementRuns.ContainsKey((scope,plan.Key))||intentOutcomes.ContainsKey((scope,plan.Key)))return;
        try
        {
            if(!reports.TryGetValue((scope,fact.ActionId),out var original)||original.Executor!=fact.Executor||original.Token!=plan.Token)
                throw new InvalidOperationException("未取得房主核定的原行动槽。");
            var job=new ElementRun{Scope=scope,Actor=actor,Intent=plan,Fact=fact,Plan=plan.Element!,Rules=OriginalElements(actor,plan.Element!),
                Key=plan.Key,Slot=original.Slot,Sequence=++elementOrder,Until=DateTime.UtcNow.AddSeconds(20).Ticks};
            job.Steps=ResolveElementAction(job).GetEnumerator();
            job.Done=(ok,reason)=>ConfirmExecutedIntent(scope,fact,plan,ok?"Applied":"NeedsReconciliation");
            elementRuns.Add((scope,plan.Key),job);dirty=true;
        }
        catch(Exception e)
        {
            Diag.For(log, "companion.element-unavailable")?.Write(("action", fact.ActionId), ("reason", e.GetBaseException()));
            ConfirmExecutedIntent(scope,fact,plan,"NeedsReconciliation");
        }
    }
    private void CloseElementRun(ElementRun run,bool ok,string reason)
    {
        if(run.Complete)return;run.Complete=true;
        elementRuns.Remove((run.Scope,run.Key));
        if(run.Current.Length!=0){elementIssued.Remove((run.Scope,run.Current));elementInbox.Remove((run.Scope,run.Current));}
        run.Steps.Dispose();dirty=true;
        Diag.For(log, "companion.element-result")?.Write(
            ("action", run.Fact.ActionId), ("plan", run.Key), ("steps", run.Number),
            ("success", ok), ("reason", reason));
        run.Done?.Invoke(ok,reason);network?.ProjectionsChanged();
    }
    private void ServeElements(ScopeRef scope)
    {
        if(!scopes.IsAuthority)return;
        // Once the first live original has begun, it retains shared state precedence until its last receipt.
        foreach(var pair in elementRuns.Where(s=>s.Key.Scope.Equals(scope)).OrderBy(s=>s.Value.Sequence).ToArray())
        {
            var r=pair.Value;
            try
            {
                if(!scopes.IsLive(scope)||r.Intent.Room!=room||r.Intent.Members!=roomGeneration||FightUI.IsReset||!r.Crystal&&r.Actor.Data.Retired||
                    DateTime.UtcNow.Ticks>=r.Until)throw new InvalidOperationException("原房间、战斗原件失效或原持有人回执逾期。");
                if(r.Intent.Requires.Any(key=>!intentOutcomes.ContainsKey((scope,key))))continue;
                if(r.Intent.Requires.Any(key=>!intentOutcomes[(scope,key)]))throw new InvalidOperationException("前置动作已中止。");
                if(r.Current.Length>0)
                {
                    var key=(scope,r.Current);if(!elementReplies.TryGetValue(key,out var result))return;
                    elementIssued.Remove(key);elementInbox.Remove(key);r.Current="";
                    if(result.State!="Applied")throw new InvalidOperationException(result.State+" "+result.Reason);
                    r.Pending!.Result=result;r.Pending=null;
                }
                if(!r.Steps.MoveNext()){CloseElementRun(r,true,"");continue;}
                var move=r.Steps.Current;
                if(++r.Number>8192)throw new InvalidOperationException("此原行动的效果数超过支持范围。");
                r.Until=DateTime.UtcNow.AddSeconds(20).Ticks;
                var w=new ElementCommand{Action=r.Fact.ActionId,Plan=r.Intent.Key,Job=r.Key,Slot=r.Slot,Source=r.Actor.Unit.InstanceId,Token=r.Intent.Token,
                    Room=room,Members=roomGeneration,Writer=move.Writer.Length==0?move.Target.Writer:move.Writer,Target=move.Target.Id,Stamp=move.Target.Stamp,
                    Method=move.Kind,Buff=move.Buff,Type=move.Type,Amount=move.Amount,Expected=move.Expected,Limit=move.Limit,Number=r.Number,Expires=r.Until};
                w.Id=w.Identity();r.Current=w.Id;r.Pending=move;elementIssued[(scope,w.Id)]=w;
                if(network?.CurrentMembership.LocalMember==w.Writer)elementInbox[(scope,w.Id)]=w;dirty=true;network?.ProjectionsChanged();
                return;
            }
            catch(Exception e){CloseElementRun(r,false,e.GetBaseException().Message);}
        }
    }
    private void ReceiveElement(ScopeRef scope,string id,string? json)
    {
        var key=(scope,id);if(json==null){elementInbox.Remove(key);return;}
        var w=JsonConvert.DeserializeObject<ElementCommand>(json);
        if(w!=null&&w.Id==id&&Digest(id)&&w.Id==w.Identity()&&w.Room==room&&w.Members==roomGeneration&&w.Writer==network?.CurrentMembership.LocalMember)
            elementInbox[key]=w;
    }
    private void TickElements(ScopeRef scope)
    {
        for(int i=0;i<48;i++)
        {
            bool local=ElementTick(scope);
            if(!local)break;
        }
    }
    private bool ElementTick(ScopeRef scope)
    {
        bool progressed=false;
        ServeElements(scope);
        foreach(var pair in elementInbox.Where(p=>p.Key.Scope.Equals(scope)).ToArray())
        {
            var w=pair.Value;if(w.Writer!=network?.CurrentMembership.LocalMember||w.Room!=room||w.Members!=roomGeneration)continue;
            if(!elementLocalReceipts.TryGetValue(pair.Key,out var answer))
            {
                if(DateTime.UtcNow.Ticks>=w.Expires||!deliveryOrigins.TryGetValue((scope,w.Plan),out var origin)||
                    RoleBody(w.Target) is StatusManager pictured&&Alive(pictured)&&OriginalTargetStamp(origin.Actor,pictured).Length==0)continue;
                answer=new ElementResult{Id=w.Id,State="NeedsReconciliation",Reason="已受理的原生步骤正在结算。"};elementLocalReceipts.Add(pair.Key,answer);
                try{ApplyElement(scope,w,answer);}catch(Exception e){answer.State="NeedsReconciliation";answer.Reason=e.GetBaseException().Message;}
                Diag.For(log, "companion.element-owner")?.Write(
                    ("action", w.Action), ("job", w.Job), ("step", w.Number),
                    ("method", w.Method), ("target", w.Target), ("writer", w.Writer),
                    ("result", answer.State), ("before", answer.Before), ("after", answer.After),
                    ("reason", answer.Reason));
            }
            if(scopes.IsAuthority){if(!elementReplies.ContainsKey(pair.Key)){elementReplies[pair.Key]=answer;progressed=true;}continue;}
            if(sender==null)continue;
            if(elementTickets.TryGetValue(pair.Key,out var ticket))
            {
                var prior=sender.GetNetworkResult(ticket);
                if(prior.IsSuccess&&prior.Value.Status is OperationStatus.Accepted or OperationStatus.Committed)continue;
                elementTickets.Remove(pair.Key);
            }
            elementAttempts.TryGetValue(pair.Key,out int attempt);
            var sent=sender.SubmitNetworkAction(new NetworkActionRequest<ElementResult>(commandPrefix+"ConfirmElement",1,scope,"element/"+w.Id+"/"+Invariant(attempt),answer));
            if(sent.IsSuccess){elementTickets[pair.Key]=sent.Value;elementAttempts[pair.Key]=attempt+1;}
        }
        ServeElements(scope);
        return progressed;
    }
    private Result<Unit> CheckElementReply(NetworkActionContext<ElementResult> c)
    {
        var a=c.Payload;if(a==null||!Digest(a.Id)||!elementIssued.TryGetValue((c.Scope,a.Id),out var original)||original.Writer!=c.Player.Id||
            original.Room!=room||original.Members!=roomGeneration||a.State is not ("Applied" or "OriginalUnavailable" or "NeedsReconciliation")||
            a.State=="Applied"&&!a.Seen||a.Levels==null||a.Levels.Count>64||a.Levels.Any(i=>!IntentName(i.Key)||i.Value<0)||
            a.Reason==null||a.Reason.Length>2048)return Fail<Unit>(CoreErrorCode.NotAuthorized,"元素步骤或实际持有人不符。");
        if(a.State=="Applied")
        {
            if(!elementRuns.TryGetValue((c.Scope,original.Job),out var run)||a.Hp>a.Maximum||a.Maximum<0||a.Shield<0||a.Power<0)
                return Fail<Unit>(CoreErrorCode.InvalidInput,"原受益者的实值超出有效范围。");
            if(original.Method=="Read"&&(a.Levels.Count!=run.Rules.Attachments.Length||run.Rules.Attachments.Any(t=>!a.Levels.ContainsKey(t.Id)))||
                original.Method!="Read"&&a.Levels.Count!=0||
                original.Method=="Quote"&&a.Alive&&(a.Type!=original.Type&&!(original.Type=="Normal"&&a.Type=="True")||a.Value<0)||
                original.Method=="Consume"&&(a.Before!=original.Expected||a.After!=0))
                return Fail<Unit>(CoreErrorCode.Conflict,"回执未对应本次读取、原生伤害或附着消耗。");
        }
        return elementReplies.TryGetValue((c.Scope,a.Id),out var old)&&JsonConvert.SerializeObject(old)!=JsonConvert.SerializeObject(a)?
            Fail<Unit>(CoreErrorCode.Conflict,"同一原步骤已经收到不同的实值。"):Ok();
    }
    private Result<string> StageElementReply(IStagingContext stage,NetworkActionContext<ElementResult> c)
    {
        var a=c.Payload;var saved=operations.StageMemory(authority!,stage,"element/"+a.Id,()=>CheckElementReply(c),()=>{elementReplies[(c.Scope,a.Id)]=a;dirty=true;});
        return saved.IsSuccess?NetworkCommandWire.TextReceipt(a.Id):Result<string>.Failure(saved.Error);
    }
    private void ReleaseElements(ScopeRef scope)
    {
        foreach(var k in elementCounters.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())elementCounters.Remove(k);
        foreach(var k in elementBodies.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())elementBodies.Remove(k);
        foreach(var r in elementRuns.Where(r=>r.Key.Scope.Equals(scope)).Select(r=>r.Value).ToArray())CloseElementRun(r,false,"原战斗已关闭。");
        foreach(var k in elementReplies.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())elementReplies.Remove(k);
        foreach(var k in elementLocalReceipts.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())elementLocalReceipts.Remove(k);
        foreach(var k in elementIssued.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())elementIssued.Remove(k);
        foreach(var k in elementInbox.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())elementInbox.Remove(k);
        foreach(var k in elementTickets.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())elementTickets.Remove(k);
        foreach(var k in elementAttempts.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())elementAttempts.Remove(k);
    }
}
