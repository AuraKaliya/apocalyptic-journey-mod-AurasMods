using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private readonly Dictionary<(ScopeRef Scope,string Action),FrozenIntent> intentWitnesses=new();
    private readonly HashSet<(ScopeRef Scope,string Key)> intentReceipts=new();
    private readonly Dictionary<(ScopeRef Scope,string Key),bool> intentOutcomes=new();
    private readonly Dictionary<(ScopeRef Scope,string Key),(CompanionActionFact Fact,FrozenIntent Plan,string State)> pendingIntentConfirmations=new();
    private void BindDeclaredSlot(Actor actor,ActionSlot slot,ObjectCard card)
    {
        if(actor.Model is not Partner p||!plannerDecks.TryGetValue(p,out var deck)||!PlannerOwns(p,p.FightAction)||
            !deck.Physical.TryGetValue(card,out var actual)||FightManager.Instance is not FightManager fight||fight.IsFake||FightUI.IsReset)return;
        int batch=BatchOf(fight);
        var plan=actor.Data.PlannedIntents.FirstOrDefault(x=>x.Batch==batch&&x.Id==actual.Definition.Id&&
            x.Token==deck.Token&&x.Source==actual.Definition.Origin.Definition.Source.Sha256&&x.Room==room&&x.Members==roomGeneration&&!deck.Claimed.Contains(x.Key));
        if(plan==null)return;
        deck.Claimed.Add(plan.Key);slot.IntentKey=plan.Key;
        string action=Hash(actor.Data.Token,Invariant(slot.Number),card.dataConfig.data["Id"]);intentWitnesses[(slot.Unit.Battle,action)]=plan;
    }
    private StatusManager? IntentFirst(Actor a,FrozenIntent p)=>p.Effects.SelectMany(phase=>IntentBodies(a,phase)).FirstOrDefault();
    private IEnumerable<StatusManager> IntentBodies(Actor a,IntentPortion e)
    {
        for(int i=0;i<e.Targets.Length&&i<e.Generations.Length;i++)
            if(RoleBody(e.Targets[i]) is StatusManager unit&&Alive(unit)&&OriginalTargetStamp(a,unit)==e.Generations[i]&&
                (e.Policy=="self"?ReferenceEquals(unit,a.Model?.Status):e.Policy.StartsWith("friendly.",StringComparison.Ordinal)?EffectiveSide(unit)==a.Data.Side:EffectiveSide(unit)!=a.Data.Side))
                yield return unit;
    }
    internal void RunIntentScript(ScriptExecutor script,int phase)
    {
        try{RunVerifiedIntent(script,phase);}
        catch(Exception error){Diag.For(log, "companion.intent-unavailable")?.Write(("phase", phase), ("reason", error.GetBaseException()));}
    }
    private void RunVerifiedIntent(ScriptExecutor script,int phase)
    {
        if(script?.dataConfig is not DataConfig data||!plannerCards.TryGetValue(data,out var physical)||
            script.Self?.fatherObject is not Partner p||!ReferenceEquals(script.Self,p.Status)||!plannerDecks.TryGetValue(p,out var deck)||
            !ReferenceEquals(physical.Physical.dataConfig.scriptExecutor,script)||ActorFor(p) is not Actor actor||actor.Data.Retired||actor.Data.Token!=deck.Token)return;
        if(phase!=2)
        {
            var shown=actor.Data.PlannedIntents.FirstOrDefault(x=>x.Id==physical.Definition.Id&&x.Token==deck.Token&&!deck.Used.Contains(x.Key));
            if(shown==null)return;
            if(phase==0)
            {
                foreach(var part in shown.Effects)
                {
                    string kind=part.Kind.StartsWith("block",StringComparison.Ordinal)?"Defence":part.Kind.StartsWith("heal",StringComparison.Ordinal)?"Heal":
                        part.Kind.StartsWith("damage",StringComparison.Ordinal)?"Damage":part.Kind=="buff.apply"?"Buff":"None";
                    var amount=part.Kind=="buff.apply"?part.Layers:part.Value;
                    if(kind=="None")script.Vars["DesVal"+part.Display]=Invariant(amount);else script.AddDescription(Invariant(part.Display),kind,Invariant(amount));
                }
            }
            else {var selected=shown.Effects.SelectMany(v=>IntentBodies(actor,v)).Distinct().Cast<IStatusManager>().ToList();
                script.Object=selected;script.Target=selected.FirstOrDefault();}
            return;
        }
        var fact=currentAction;var slot=activeSlot;
        if(fact==null||slot==null||slot.IntentKey.Length==0||!ReferenceEquals(activeCall?.Card,physical.Physical)||
            !ReferenceEquals(slot.Card,physical.Physical)||!Same(slot.Unit,actor.Unit)||fact.Skipped||
            !intentWitnesses.TryGetValue((actor.Unit.Battle,fact.ActionId),out var plan)||plan.Key!=slot.IntentKey||
            plan.Room!=room||plan.Members!=roomGeneration||!Alive((StatusManager)p.Status)||!NativeCompanions.IsRoleWriter(p.Status)||
            RoleTable.Instance?.Id!=fact.Executor||FightUI.IsReset||FightManager.Instance==null||FightManager.Instance.IsFake||!deck.Used.Add(plan.Key))return;
        string state="Applied";var peerWrites=new List<IntentWrite>();
        try
        {
            if(plan.Requires.Any(key=>!deck.Executed.TryGetValue(key,out var done)||!done))
                throw new InvalidOperationException("前一原行动提供的能量或准备状态尚未确认。");
            if(CarrySource(DataType.EnemyCard,physical.Definition.Card,data.data)!=plan.Donor||CarrySource(DataType.EnemyCard,physical.Definition.Adapter)!=plan.Adapter)
                throw new InvalidOperationException("原受理意图的发布实现或原生行发生变更。");
            if(plan.Element!=null){OriginalElements(actor,plan.Element);state="AwaitingElements";}
            for(int step=0;state!="AwaitingElements"&&step<plan.Effects.Length;step++)
            {
                var portion=plan.Effects[step];
                if(portion.Kind is "numeric.prepare" or "magic.recover" or "heal.delayed")continue;
                if(portion.Kind=="buff.apply"&&CarrySource(DataType.Buff,portion.Buff)!=portion.BuffSource)
                    throw new InvalidOperationException("意图的原状态实现已经变更。");
                var targets=IntentBodies(actor,portion).ToArray();
                if(targets.Length!=portion.Targets.Length)throw new InvalidOperationException("原意图锁定的身体失效或阵营已变更。");
                for(int targetIndex=0;targetIndex<targets.Length;targetIndex++)
                {
                    var body=targets[targetIndex];
                    for(int n=0;n<Math.Max(1,portion.Hits)&&Alive(body);n++)
                    {
                        if(!ReferenceEquals(activeCall?.Card,physical.Physical)||!Alive((StatusManager)p.Status)||
                            !ReferenceEquals(script.Self,p.Status)||!IntentBodies(actor,portion).Contains(body))
                            throw new InvalidOperationException("原行动、施加者或受益者已结束。");
                        DispatchOriginal(actor,script,body,portion,MakeIntentWrite(actor,plan,fact.ActionId,step,targetIndex,n),peerWrites);
                    }
                }
            }
        }
        catch(Exception e){state="NeedsReconciliation";Diag.For(log, "companion.intent-result")?.Write(
            ("original", fact.ActionId), ("plan", plan.Key), ("result", state),
            ("reason", e.GetBaseException()));}
        if(state=="Applied"&&peerWrites.Count>0)state="AwaitingTargets";
        if(state is not ("AwaitingTargets" or "AwaitingElements"))deck.Executed[plan.Key]=state=="Applied";
        if(!scopes.IsAuthority)deck.AwaitingKey=plan.Key;
        var reportsForOwner=scopes.IsAuthority?reports:pendingReports;
        if(reportsForOwner.TryGetValue((actor.Unit.Battle,fact.ActionId),out var report))
        {report.IntentKey=plan.Key;report.IntentResult=state;report.TargetWrites=peerWrites.ToArray();}
        if(scopes.IsAuthority)FinishOrRoute(actor.Unit.Battle,actor,fact,plan,state,peerWrites.ToArray());
    }
    private static void ApplyIntentStep(ScriptExecutor script,StatusManager target,IntentPortion effect)
    {
        var oldObject=script.Object;var oldStatus=script.status;var oldTarget=script.Target;
        try
        {
            script.Object=new List<IStatusManager>{target};script.Target=target;script.status=null;
            string val=effect.Value.ToString(CultureInfo.InvariantCulture);
            if(effect.Kind.StartsWith("damage.",StringComparison.Ordinal))script.Damage(val,"Normal");
            else if(effect.Kind.StartsWith("block.",StringComparison.Ordinal))script.ChangeDefence(val);
            else if(effect.Kind.StartsWith("heal.",StringComparison.Ordinal))script.ChangeHp(val);
            else if(effect.Kind=="buff.apply")script.AddBuff(effect.Buff,Invariant(effect.Layers));
        }
        finally{script.Object=oldObject;script.status=oldStatus;script.Target=oldTarget;}
    }
    private void ConfirmExecutedIntent(ScopeRef scope,CompanionActionFact fact,FrozenIntent plan,string result)
    {
        if(result!="Applied"&&result!="NeedsReconciliation"||!scope.Equals(fact.Unit.Battle)||intentReceipts.Contains((scope,plan.Key)))return;
        pendingIntentConfirmations[(scope,plan.Key)]=(fact,plan,result);
        bool progressed;
        do
        {
            progressed=false;
            foreach(var accepted in pendingIntentConfirmations.Where(e=>e.Key.Scope.Equals(scope)).OrderBy(e=>e.Value.Plan.Batch).ThenBy(e=>e.Value.Plan.Slot).ToArray())
            {
                var current=accepted.Value;
                if(current.Plan.Previous.Length>0&&!intentOutcomes.ContainsKey((scope,current.Plan.Previous))||
                    current.Plan.Requires.Any(key=>!intentOutcomes.ContainsKey((scope,key))))continue;
                pendingIntentConfirmations.Remove(accepted.Key);if(!intentReceipts.Add(accepted.Key))continue;
                bool ok=current.State=="Applied"&&current.Plan.Requires.All(key=>intentOutcomes[(scope,key)])&&
                    actors.TryGetValue((scope,current.Fact.Unit.InstanceId),out var a)&&Same(a.Unit,current.Fact.Unit)&&!a.Data.Retired&&a.Data.Token==current.Plan.Token&&
                    a.Model is Partner p&&plannerDecks.TryGetValue(p,out var d)&&d.Token==current.Plan.Token&&d.Magic>=current.Plan.Cost;
                intentOutcomes[accepted.Key]=ok;progressed=true;
                if(actors.TryGetValue((scope,current.Fact.Unit.InstanceId),out var executor)&&executor.Model is Partner source&&plannerDecks.TryGetValue(source,out var localDeck))
                    localDeck.Executed[accepted.Key.Key]=ok;
                if(ok)
                {
                    var actor=actors[(scope,current.Fact.Unit.InstanceId)];
                    if(current.Plan.Wait)CompleteIntentWait(actor,current.Plan,current.Fact);else CommitIntentUse(actor,current.Plan,current.Fact);
                }
                else
                {
                    if(actors.TryGetValue((scope,current.Fact.Unit.InstanceId),out var actor)&&actor.Data.Token==current.Plan.Token&&
                        actor.Model is Partner original&&plannerDecks.TryGetValue(original,out var deck))
                    {deck.ConfirmedKey=current.Plan.Key;actor.Data.IntentState=CurrentIntentState(actor);actor.Data.Sequence++;dirty=true;network?.ProjectionsChanged();}
                    Diag.For(log, "companion.intent-partial")?.Write(
                        ("original", current.Fact.ActionId), ("plan", current.Plan.Key), ("result", "NeedsReconciliation"),
                        ("input", current.State));
                }
            }
        }while(progressed);
    }
    private void CommitIntentUse(Actor actor,FrozenIntent plan,CompanionActionFact fact)
    {
        if(actor.Model is not Partner p||!plannerDecks.TryGetValue(p,out var deck))return;
        if(deck.Magic<plan.Cost){Diag.For(log, "companion.intent-pending")?.Write(("original", fact.ActionId), ("reason", "OriginalReservedMagic"));return;}
        int before=deck.Magic;deck.Magic-=plan.Cost;deck.Ready[plan.Id]=plan.ReadyTurn;
        deck.Magic=(int)Math.Min(deck.Maximum,(long)deck.Magic+AdvanceSchool(deck,plan));
        if(deck.PreparedCharges>0&&plan.Effects.Any(e=>DirectIntent(e.Kind))&&--deck.PreparedCharges==0)deck.PreparedPercent=0;
        foreach(var e in plan.Effects)
        {
            if(e.Kind=="magic.recover")deck.Magic=(int)Math.Min(deck.Maximum,(long)deck.Magic+e.Value);
            else if(e.Kind=="numeric.prepare"){deck.PreparedPercent=Math.Max(deck.PreparedPercent,Math.Min(75,e.Value));deck.PreparedCharges=Math.Max(deck.PreparedCharges,e.Layers);}
            else if(e.Kind=="heal.delayed")for(int i=0;i<e.Targets.Length;i++)deck.Later.Add(new DelayedIntentHealing{Actor=actor.Data.Token,Target=e.Targets[i],TargetStamp=e.Generations[i],
                Value=e.Value,Source=plan.Key,Plan=plan,Fact=fact,Step=Array.IndexOf(plan.Effects,e),TargetIndex=i});
        }
        deck.Magic=(int)Math.Min(deck.Maximum,(long)deck.Magic+SetExecuted(actor.Data,deck.ById[plan.Id].Definition.Type,plan.SetSpend));
        deck.Threat=Math.Min(120,deck.Threat+plan.Threat);deck.Decay=plan.Decay;UpdateIntentFacts(actor,deck,plan,before,fact);
    }
    private void CompleteIntentWait(Actor actor,FrozenIntent plan,CompanionActionFact fact)
    {
        if(actor.Model is not Partner p||!plannerDecks.TryGetValue(p,out var deck))return;
        int before=deck.Magic;deck.Magic=(int)Math.Min(deck.Maximum,(long)deck.Magic+1+SetWait(actor.Data)+AdvanceSchool(deck,plan));UpdateIntentFacts(actor,deck,plan,before,fact);
    }
    private void UpdateIntentFacts(Actor a,IntentDeck deck,FrozenIntent plan,int before,CompanionActionFact fact)
    {
        a.Data.IntentRemaining=deck.Magic;deck.ConfirmedKey=plan.Key;deck.PreviewThreat=0;
        a.Data.IntentState=CurrentIntentState(a);a.Data.Sequence++;
        SetIntentCooldowns(deck);
        dirty=true;network?.ProjectionsChanged();Diag.For(log, "companion.intent-paid")?.Write(
            ("original", fact.ActionId), ("plan", plan.Key), ("ability", plan.Id),
            ("owner", fact.OriginalOwner?.Id), ("controller", fact.Controller?.Id), ("before", before),
            ("after", deck.Magic), ("cost", plan.Cost), ("ready", plan.ReadyTurn));
    }
    internal void CompleteDelayedIntent(FightObject holder)
    {
        if(!scopes.IsAuthority||holder?.Status is not StatusManager target||!Alive(target)||FightUI.IsReset)return;
        foreach(var entry in plannerDecks.ToArray())
        {
            if(ActorFor(entry.Key) is not Actor actor||!ReferenceEquals(actor.Model,entry.Key)||actor.Data.Token!=entry.Value.Token)continue;
            foreach(var healing in entry.Value.Later.Where(h=>h.Target==target.InstanceId).ToArray())
            {
                entry.Value.Later.Remove(healing);
                if(!Alive((StatusManager)entry.Key.Status)||healing.TargetStamp!=OriginalTargetStamp(actor,target)||
                    !entry.Value.ById.TryGetValue(healing.Plan.Id,out var original)||original.DonorSource!=healing.Plan.Donor||
                    original.Physical.dataConfig.scriptExecutor is not ScriptExecutor script||!ReferenceEquals(script.Self,entry.Key.Status))
                {Diag.For(log, "companion.delayed-heal-unverified")?.Write(("original", healing.Source), ("reason", "OriginalTargetUnavailable"));continue;}
                try
                {
                    var routed=new List<IntentWrite>();var write=MakeIntentWrite(actor,healing.Plan,healing.Fact.ActionId,healing.Step,healing.TargetIndex,0,true);
                    int before=target.CurHp;DispatchOriginal(actor,script,target,healing.Plan.Effects[healing.Step],write,routed);
                    if(routed.Count!=0)
                    {if(!AcceptOriginalWrites(actor.Unit.Battle,actor,healing.Fact,healing.Plan,routed.ToArray(),true))throw new InvalidOperationException("原延时目标订单失效。");}
                    else Diag.For(log, "companion.delayed-heal-complete")?.Write(("original", healing.Source), ("before", before), ("after", target.CurHp));
                }
                catch(Exception e){Diag.For(log, "companion.delayed-heal-unverified")?.Write(("original", healing.Source), ("reason", e.GetBaseException()));}
            }
        }
    }
}
