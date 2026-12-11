using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;
using Aura.Core.State.Random;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Effects
{
    internal sealed partial class CombatEffectsService
    {
        private readonly ScopeCatalog scopes;
        private readonly RegistrationRegistry registry;
        private readonly OperationCoordinator operations;
        private readonly RandomStreams random;
        private readonly SessionAccess core;
        private readonly IOperationApi coreOps;
        private readonly Action<string> log;
        private readonly ICombatEffectHost host;
        private NativeCombatEffects? native;
        private readonly Dictionary<ScopeRef,Battle> battles=new Dictionary<ScopeRef,Battle>();
        private readonly Dictionary<string,HashSet<SessionAccess>> publishedTypes=new Dictionary<string,HashSet<SessionAccess>>(StringComparer.Ordinal);
        private readonly Queue<Action> pending=new Queue<Action>();
        private bool draining,closed;
        private long nextUnit,nextPassive;
        internal event Action<CombatSettlement,CombatTeam,CombatHostUnit>? RecordInput;
        internal event Action<CombatSettlement,CombatHostUnit>? RecordOutcome;
        internal event Action<ScopeRef,CombatActionReceipt>? RecordAction;
        private sealed class UnitState
        {
            internal readonly object Identity;
            internal readonly CombatUnitRef Ref;
            internal readonly Dictionary<string,BuffAttribution> Buffs=new Dictionary<string,BuffAttribution>(StringComparer.Ordinal);
            internal UnitState(object identity,CombatUnitRef unit){Identity=identity;Ref=unit;}
        }
        private sealed class Battle
        {
            internal readonly ScopeRef Scope;
            internal readonly Dictionary<string,UnitState> Units=new Dictionary<string,UnitState>(StringComparer.Ordinal);
            internal readonly Dictionary<OperationId,List<CombatSettlement>> Results=new Dictionary<OperationId,List<CombatSettlement>>();
            internal readonly List<CombatSettlement> Timeline=new List<CombatSettlement>();
            internal readonly Dictionary<long,CombatSettlement> LastLethal=new Dictionary<long,CombatSettlement>();
            internal readonly HashSet<long> Retired=new HashSet<long>();
            internal readonly Dictionary<OperationId,List<Planned>> Drafts=new Dictionary<OperationId,List<Planned>>();
            internal readonly Dictionary<OperationId,CoreError> Rejected=new Dictionary<OperationId,CoreError>();
            internal readonly List<Subscription> Observers=new List<Subscription>();
            internal long Revision;internal string SnapshotIdentity="";
            internal Battle(ScopeRef scope){Scope=scope;}
        }
        private sealed class Planned
        {
            internal readonly CombatEffectRequest Request;
            internal readonly StepId Step;
            internal readonly StepId? Parent;
            internal readonly string[] Rules;
            internal Planned(CombatEffectRequest request,StepId step,StepId? parent,string[] rules){Request=request;Step=step;Parent=parent;Rules=rules;}
        }
        private sealed class Subscription:IDisposable
        {
            internal readonly SessionAccess Owner;
            internal readonly Action<CombatSettlement> Listener;
            private Action? release;
            internal Subscription(SessionAccess owner,Action<CombatSettlement> listener){Owner=owner;Listener=listener;}
            internal void OnRelease(Action action)=>release=action;
            public void Dispose(){var action=release;release=null;action?.Invoke();}
        }
        internal CombatEffectsService(ScopeCatalog scopes,OperationCoordinator operations,RegistrationRegistry registry,RandomStreams random,Action<string> log)
            :this(scopes,operations,registry,random,log,new NativeCombatHost()){}
        internal CombatEffectsService(ScopeCatalog scopes,OperationCoordinator operations,RegistrationRegistry registry,RandomStreams random,Action<string> log,ICombatEffectHost host)
        {
            this.scopes=scopes;this.operations=operations;this.registry=registry;this.random=random;this.log=log;this.host=host;
            core=new SessionAccess(scopes,"Core/CombatEffects","Native",log);coreOps=operations.Bind(core);scopes.Released+=CloseScope;
        }
        internal void AttachNative(){if(!closed&&native==null)native=NativeCombatEffects.Attach(this,log);}
        internal ICombatEffectsApi Bind(SessionAccess access)=>new Api(this,access,operations.Bind(access),random.Bind(access));
        internal void CloseScope(ScopeRef scope)
        {
            ReleaseOwnerStacks(scope);
            if(!battles.TryGetValue(scope,out var b))return;
            battles.Remove(scope);foreach(var id in b.Results.Keys)actionResults.Remove(id);foreach(var observer in b.Observers.ToArray())observer.Dispose();
        }
        internal void Close()
        {
            if(closed)return;closed=true;native?.Dispose();native=null;
            foreach(var scope in battles.Keys.ToArray())CloseScope(scope);scopes.Released-=CloseScope;pending.Clear();core.Close();
        }
        internal ScopeRef? CurrentBattle
        {get{var all=scopes.OfKind(ScopeKind.Battle);return !closed&&all.Count==1?all[0]:(ScopeRef?)null;}}
        internal bool CanObserve=>!closed&&core.CheckRead(core.Runtime).IsSuccess;
        internal long? KnownGeneration(ScopeRef scope,string id,object body)=>
            battles.TryGetValue(scope,out var current)&&current.Units.TryGetValue(id,out var unit)&&ReferenceEquals(unit.Identity,body)
                ?unit.Ref.Generation:null;
        private Battle State(ScopeRef scope)
        {if(!battles.TryGetValue(scope,out var b))battles.Add(scope,b=new Battle(scope));return b;}
        private static Result<T> Fail<T>(CoreErrorCode code,string message)=>Result<T>.Failure(code,message);
        private Result<Unit> Access(SessionAccess access,ScopeRef battle,bool write)
        {
            var check=write?access.CheckWrite(battle):access.CheckRead(battle);if(!check.IsSuccess)return check;
            if(battle.Kind!=ScopeKind.Battle||closed)return Fail<Unit>(CoreErrorCode.ScopeClosed,"The battle is unavailable.");
            return write&&!access.IsAuthority?Fail<Unit>(CoreErrorCode.NotAuthorized,"Shared combat effects require the authoritative executor."):Result<Unit>.Success(Unit.Value);
        }
        private UnitState Track(Battle b,CombatHostUnit unit)
        {
            if(!b.Units.TryGetValue(unit.Id,out var tracked)||!ReferenceEquals(tracked.Identity,unit.Identity))
                b.Units[unit.Id]=tracked=new UnitState(unit.Identity,new CombatUnitRef(b.Scope,unit.Id,++nextUnit));
            return tracked;
        }
        private static BuffAttribution Buff(UnitState owner,string id)
        {if(!owner.Buffs.TryGetValue(id,out var state))owner.Buffs.Add(id,state=new BuffAttribution());return state;}
        private static void SyncLevels(UnitState state,CombatHostUnit live)
        {
            foreach(var key in state.Buffs.Keys.Union(live.Buffs.Keys,StringComparer.Ordinal).ToArray())Buff(state,key).Reconcile(live.Level(key));
        }
        private CombatSnapshot Snapshot(ScopeRef scope)
        {
            var b=State(scope);var rows=host.Units().OrderBy(u=>u.Id,StringComparer.Ordinal).ToArray();
            var units=new List<CombatUnitSnapshot>();var fingerprint=new JArray();
            foreach(var row in rows)
            {
                NativeCombatEffects.FlushBuffForRead(row);
                var state=Track(b,row);SyncLevels(state,row);
                var buffs=row.Buffs.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>new BuffSnapshot(p.Key,p.Value,Buff(state,p.Key).Read())).ToArray();
                units.Add(new CombatUnitSnapshot(state.Ref,row.Name,row.Owner,row.Team,row.Hp,row.Max,row.Shield,row.Dead,buffs));
                fingerprint.Add(new JArray(row.Id,state.Ref.Generation,new JValue(row.Owner?.Id),row.Team.ToString(),row.Hp,row.Max,row.Shield,row.Dead,
                    new JArray(buffs.Select(x=>new JArray(x.Id,x.Level)))));
            }
            string identity=fingerprint.ToString(Formatting.None);if(identity!=b.SnapshotIdentity){b.SnapshotIdentity=identity;b.Revision++;}
            return new CombatSnapshot(scope,b.Revision,units);
        }
        private Result<Unit> Validate(Battle state,CombatEffectRequest? request)
        {
            if(request==null||request.Executor==null||request.Target==null||!request.Executor.Battle.Equals(state.Scope)||!request.Target.Battle.Equals(state.Scope)||
                (request.Kind!=CombatEffectKind.Damage&&request.Kind!=CombatEffectKind.Heal&&request.Kind!=CombatEffectKind.AddBuff&&request.Kind!=CombatEffectKind.RemoveBuff)||string.IsNullOrWhiteSpace(request.Source)||
                string.IsNullOrWhiteSpace(request.Type)||request.Amount<0||request.MaximumRuleReentries<0||request.MaximumRuleReentries>16)
                return Fail<Unit>(CoreErrorCode.InvalidInput,"A named effect, valid rule limit, nonnegative amount and original battle units are required.");
            var units=host.Units();var target=units.FirstOrDefault(u=>u.Id==request.Target.InstanceId);var source=units.FirstOrDefault(u=>u.Id==request.Executor.InstanceId);
            if(source==null||target==null||Track(state,target).Ref.Generation!=request.Target.Generation||Track(state,source).Ref.Generation!=request.Executor.Generation)
                return Fail<Unit>(CoreErrorCode.ScopeClosed,"The executor or target generation has left the battle.");
            if(request.Kind==CombatEffectKind.Damage||request.Kind==CombatEffectKind.Heal)
            {
                if(host.DamageType(request.Type)==null)return Fail<Unit>(CoreErrorCode.SourceUnavailable,"No native damage resource: "+request.Type);
                if(request.Kind==CombatEffectKind.Damage&&request.Type=="Heal")return Fail<Unit>(CoreErrorCode.InvalidInput,"Use the native heal entry point for Heal.");
            }
            else if(!host.HasBuff(request.Type))return Fail<Unit>(CoreErrorCode.SourceUnavailable,"No native buff definition: "+request.Type);
            return Result<Unit>.Success(Unit.Value);
        }
        private StepId? parent;
        private string[] rules=Array.Empty<string>();
        private string? activeRule;
        private Result<StepId> Stage(SessionAccess owner,IStagingContext write,CombatEffectRequest request,CombatEffectKind expected)
        {
            var validated=operations.ValidateStaging(owner,write);if(!validated.IsSuccess)return Result<StepId>.Failure(validated.Error);
            if(request==null||request.Kind!=expected||validated.Value.Kind!=ScopeKind.Battle||!owner.IsAuthority)
                return Fail<StepId>(CoreErrorCode.NotAuthorized,"The authoritative battle and matching effect kind are required.");
            var b=State(validated.Value);var check=Validate(b,request);if(!check.IsSuccess)return Result<StepId>.Failure(check.Error);
            if(activeRule!=null&&rules.Count(r=>r==activeRule)>request.MaximumRuleReentries)
                return Fail<StepId>(CoreErrorCode.Conflict,"The root effect already traversed this continuation rule: "+activeRule);
            if(!b.Drafts.TryGetValue(write.Operation,out var list))
            {
                list=new List<Planned>();b.Drafts.Add(write.Operation,list);
                var steps=list;
                var first=operations.StageNativeStep(owner,write,"Combat/Effects/"+b.Scope.InstanceId,()=>{
                    if(!scopes.IsLive(b.Scope)||!owner.IsAuthority)return Fail<Unit>(CoreErrorCode.ScopeClosed,"Battle or authority expired.");
                    foreach(var p in steps){var valid=Validate(b,p.Request);if(!valid.IsSuccess)return valid;}
                    return Result<Unit>.Success(Unit.Value);
                },()=>Enqueue(()=>Run(b,write.Operation,steps)),()=>FlushFacts(),()=>b.Drafts.Remove(write.Operation));
                if(!first.IsSuccess){b.Drafts.Remove(write.Operation);return first;}
            }
            var id=new StepId(write.Operation.Value+"/segment/"+list.Count);
            list.Add(new Planned(request,id,parent,activeRule==null?rules:rules.Concat(new[]{activeRule}).ToArray()));return Result<StepId>.Success(id);
        }
        private void Enqueue(Action action)
        {
            pending.Enqueue(action);if(draining)return;draining=true;
            try{while(pending.Count!=0)pending.Dequeue()();}finally{draining=false;}
        }
        private void Run(Battle b,OperationId op,IEnumerable<Planned> sequence)
        {
            if(waitingStacks.Keys.Any(key=>key.Scope.Equals(b.Scope)&&key.Op.Equals(op)))return;
            var group=sequence.ToArray();bool complete=true;
            int index=0;
            void Advance()
            {
            while(index<group.Length)
            {
                var step=group[index++];
                var valid=Validate(b,step.Request);if(!valid.IsSuccess){complete=false;Diag.For(log, "combat.segment-skipped")?.Write(("operation", op), ("step", step.Step), ("reason", valid.Error.Message));continue;}
                var units=host.Units();var req=step.Request;
                var actor=units.First(u=>u.Id==req.Executor.InstanceId);var target=units.First(u=>u.Id==req.Target.InstanceId);
                var capture=Start(b,op,step.Step,step.Parent,step.Rules,req.Kind,req.Source,req.OriginalTrigger,actor,target,req.Type,req.Amount);
                try{host.Execute(req,capture);}
                catch(Exception ex){capture.Failed=true;capture.Result.Evidence=ex.GetBaseException().Message;complete=false;}
                if(capture.OwnerStack!=null)
                {
                    WaitForOwner(capture,applied=>
                    {
                        complete&=applied;
                        if(!applied)index=group.Length;
                        Enqueue(Advance);
                    },complete&&index==group.Length);
                    return;
                }
                var after=capture.NativeAfter??host.Units().FirstOrDefault(u=>ReferenceEquals(u.Identity,target.Identity));
                if(after==null){capture.Failed=true;capture.Result.Evidence="Original target left the authoritative unit list.";complete=false;}
                Record(capture,after??target);
            }
            var expected=new HashSet<StepId>(group.Select(s=>s.Step));
            CompleteAction(b,op,complete&&b.Results.TryGetValue(op,out var recorded)&&expected.All(id=>recorded.Any(x=>x.Step.Equals(id))),expected);
            }
            Advance();
        }
        private CombatCapture Start(Battle b,OperationId op,StepId step,StepId? previous,string[] chain,CombatEffectKind kind,string source,
            string trigger,CombatHostUnit? actor,CombatHostUnit target,string type,int? amount)
        {
            var state=Track(b,target);SyncLevels(state,target);
            var origin=new CombatSource(source,actor==null?null:Track(b,actor).Ref,actor?.Owner,string.IsNullOrEmpty(trigger)?op.Value:trigger);
            var result=new CombatSettlement{Operation=op,Step=step,ParentStep=previous,Kind=kind,Source=origin,Target=state.Ref,RequestedType=type,ActualType=type,
                Requested=amount,HealthBefore=target.Hp,ShieldBefore=target.Shield,MaxHealthBefore=target.Max,BuffBefore=target.Level(type)};
            result.Confirmed=CombatEvidence.NativeUnit;
            if(!string.IsNullOrEmpty(source))result.Confirmed|=CombatEvidence.SourceDefinition;
            if(actor!=null)result.Confirmed|=CombatEvidence.Executor;
            if(actor?.Owner!=null)result.Confirmed|=CombatEvidence.Owner;
            if(kind==CombatEffectKind.AddBuff||kind==CombatEffectKind.RemoveBuff)result.Confirmed|=CombatEvidence.NativeBuffLevel;
            RecordInput?.Invoke(result,actor?.Team??CombatTeam.Unknown,target);
            var frame=registry.Capture(b.Scope,op,new Revision(b.Revision),string.IsNullOrEmpty(source)?"Native."+kind:source);
            return new CombatCapture(result,target,frame,chain,host,log);
        }
        internal (OperationId Operation,StepId Step) NextNative(string? root)
        {
            var sequence=++nextPassive;return(new OperationId(root??"native/"+core.Runtime.InstanceId+"/"+sequence),new StepId("native/segment/"+sequence));
        }
        internal CombatCapture? NativeStart(OperationId op,StepId step,StepId? parentStep,CombatEffectKind kind,string source,string trigger,
            CombatHostUnit? executor,CombatHostUnit target,string type,int? requested)
        {
            var battle=CurrentBattle;if(!battle.HasValue)return null;
            return Start(State(battle.Value),op,step,parentStep,Array.Empty<string>(),kind,source,trigger,executor,target,type,requested);
        }
        internal void Record(CombatCapture cap,CombatHostUnit after)
        {
            var fact=cap.Result;if(closed||!scopes.IsLive(fact.Target.Battle))return;var b=State(fact.Target.Battle);
            if(!b.Results.TryGetValue(fact.Operation,out var list))b.Results[fact.Operation]=list=new List<CombatSettlement>();
            if(list.Any(s=>s.Step.Equals(fact.Step)))return;
            cap.End(after);
            if((fact.Kind==CombatEffectKind.AddBuff||fact.Kind==CombatEffectKind.RemoveBuff)&&cap.StackReceipt?.Failure==null)BuffBoundary(cap,after);
            b.Revision++;list.Add(fact);b.Timeline.Add(fact);
            RecordOutcome?.Invoke(fact,after);
            if(fact.Kind!=CombatEffectKind.UnitRetired)
            {
                if(fact.HealthAfter>0)b.LastLethal.Remove(fact.Target.Generation);
                else if(fact.Kind==CombatEffectKind.Damage&&fact.HealthBefore>0&&fact.HealthLost>0&&!cap.Converted)
                    b.LastLethal[fact.Target.Generation]=fact;
                else if(fact.Kind==CombatEffectKind.StateChanged&&fact.HealthBefore>0)b.LastLethal.Remove(fact.Target.Generation);
            }
            Diag.For(log, "combat.segment")?.Write(
                ("operation", fact.Operation), ("step", fact.Step), ("parent", fact.ParentStep),
                ("kind", fact.Kind), ("source", fact.Source.DefinitionId), ("executor", fact.Source.Executor?.InstanceId),
                ("owner", fact.Source.Owner?.Id), ("target", fact.Target.InstanceId), ("type", fact.ActualType),
                ("outcome", fact.Outcome), ("shield", fact.ShieldAbsorbed), ("hp", fact.HealthLost),
                ("heal", fact.EffectiveHeal), ("buffDelta", fact.BuffDelta), ("evidence", fact.Evidence));
            deferred.Enqueue(()=>PublishSegment(b,cap));
        }
        internal void BuffBoundary(CombatCapture cap,CombatHostUnit current)
        {
            var fact=cap.Result;var b=State(fact.Target.Battle);int level=current.Level(fact.ActualType);
            fact.BuffDelta+=level-cap.LastBuffLevel;cap.LastBuffLevel=level;
            Buff(Track(b,current),fact.ActualType).Reconcile(level,fact.Kind==CombatEffectKind.AddBuff?fact.Source:null,fact.Operation);
        }
        internal void NativeComplete(ScopeRef battle,OperationId op,bool complete)
        {
            if(!scopes.IsLive(battle))return;
            if(waitingStacks.Keys.Any(k=>k.Scope.Equals(battle)&&k.Op.Equals(op)))
            {nativeReturns[(battle,op)]=complete&&(!nativeReturns.TryGetValue((battle,op),out var previous)||previous);return;}
            var state=State(battle);
            CompleteAction(state,op,complete&&(!state.Results.TryGetValue(op,out var rows)||rows.All(r=>r.Outcome!=CombatOutcome.Uncertain)));
        }
        internal void NativeRetired(CombatHostUnit before,CombatHostUnit after,bool checkedDeath,CombatSettlement? inFlight,Action<CombatSettlement>? confirmed=null)
        {
            var battle=CurrentBattle;if(!battle.HasValue)return;var b=State(battle.Value);var unit=Track(b,before);
            if(!b.Retired.Add(unit.Ref.Generation))return;
            CombatSettlement? lethal=null;
            if(checkedDeath&&before.Hp<=0)
            {
                if(inFlight!=null&&inFlight.Kind==CombatEffectKind.Damage&&inFlight.Target.Generation==unit.Ref.Generation&&inFlight.HealthLost>0)lethal=inFlight;
                else b.LastLethal.TryGetValue(unit.Ref.Generation,out lethal);
            }
            var ids=NextNative(null);
            var cap=Start(b,ids.Operation,ids.Step,lethal?.Step,Array.Empty<string>(),CombatEffectKind.UnitRetired,lethal?.Source.DefinitionId??"",
                lethal?.Source.OriginalTrigger??"Native.EnemyDead",null,before,"EnemyDead",null);
            if(lethal!=null){cap.Result.Source=lethal.Source;cap.Result.Confirmed|=lethal.Confirmed&(CombatEvidence.Executor|CombatEvidence.Owner|CombatEvidence.SourceDefinition);}
            cap.Result.FinalDefeat=checkedDeath&&before.Hp<=0;cap.Result.Confirmed|=CombatEvidence.FinalRemoval;
            cap.Result.Evidence=lethal!=null?"authoritative CheckDead removed a native enemy after its attributed lethal segment":
                "native enemy removal observed; no attributable lethal segment";
            Record(cap,after);CompleteAction(b,ids.Operation,true);b.LastLethal.Remove(unit.Ref.Generation);
            if(cap.Result.FinalDefeat==true)confirmed?.Invoke(cap.Result);
        }
        private void CompleteAction(Battle b,OperationId op,bool complete,HashSet<StepId>? expected=null)
        {
            if(!b.Results.TryGetValue(op,out var rows))b.Results[op]=rows=new List<CombatSettlement>();
            var action=new CombatActionReceipt(op,expected==null?rows:rows.Where(r=>expected.Contains(r.Step)),complete);actionResults[op]=action;
            RecordAction?.Invoke(b.Scope,action);
            deferred.Enqueue(()=>Emit(b,op,"action",CombatEffectPoints.ActionSettled,action,null,Array.Empty<string>()));
        }
        private readonly Dictionary<OperationId,CombatActionReceipt> actionResults=new Dictionary<OperationId,CombatActionReceipt>();
        private readonly Queue<Action> deferred=new Queue<Action>();
        private bool publishing;
        internal void FlushFacts()
        {
            if(closed||publishing||draining||!core.CheckControl().IsSuccess)return;publishing=true;
            try{PollOwnerStacks();while(deferred.Count>0)deferred.Dequeue()();}finally{publishing=false;}
        }
        private void PublishSegment(Battle b,CombatCapture cap)
        {
            if(!scopes.IsLive(b.Scope))return;
            var fact=cap.Result;
            foreach(var sub in b.Observers.ToArray())
            {
                if(!sub.Owner.IsActive)continue;
                try{using var pure=ExecutionGuard.Restrict(sub.Owner);sub.Listener(fact);}
                catch(Exception ex){Diag.For(log, "combat.observer-failed")?.Write(("reason", ex.GetBaseException()));}
            }
            var point=fact.Kind==CombatEffectKind.Damage?CombatEffectPoints.DamageSettled:fact.Kind==CombatEffectKind.Heal?CombatEffectPoints.HealSettled:
                fact.Kind==CombatEffectKind.AddBuff||fact.Kind==CombatEffectKind.RemoveBuff?CombatEffectPoints.BuffSettled:
                fact.Kind==CombatEffectKind.UnitRetired?CombatEffectPoints.UnitRetired:null;
            if(point!=null)Emit(b,fact.Operation,fact.Step.Value,point,fact,fact.Step,cap.Rules);
        }
        private void Emit<T>(Battle b,OperationId origin,string identity,AppendPoint<T> point,T fact,StepId? from,string[] chain)
        {
            if(!scopes.IsLive(b.Scope))return;
            var accepted=coreOps.BeginOperation(new OperationRequest(b.Scope,origin.Value+"/"+identity+"/"+point.Id,core.LocalPlayer,"Combat.Fact"));
            if(!accepted.IsSuccess||!accepted.Value.IsNew)return;
            var frame=registry.Capture(b.Scope,accepted.Value.Operation,new Revision(b.Revision),point.Id);
            var committed=coreOps.Commit(accepted.Value.Transaction!);if(!committed.IsSuccess)return;
            var result=frame.Append(point,()=>fact,committed.Value,(access,p,scope,key,payload,handler)=>{
                var oldParent=parent;var oldRules=rules;var oldRule=activeRule;
                try {parent=from;rules=chain;activeRule=access.Provider.Value+"/"+key;return operations.RunChild(access,p,scope,key,payload,handler);}
                finally{parent=oldParent;rules=oldRules;activeRule=oldRule;}
            });
            if(!result.IsSuccess)Diag.For(log, "combat.continuation-rejected")?.Write(("origin", origin), ("reason", result.Error.Message));
        }
    }
}
