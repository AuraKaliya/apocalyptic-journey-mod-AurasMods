using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Combat.Effects
{
    internal sealed partial class CombatEffectsService
    {
        private sealed class Api : ICombatEffectsApi
        {
            private readonly CombatEffectsService world;private readonly SessionAccess access;private readonly IOperationApi ops;private readonly IRandomApi random;
            internal Api(CombatEffectsService world,SessionAccess access,IOperationApi ops,IRandomApi random)
            {this.world=world;this.access=access;this.ops=ops;this.random=random;}
            public Result<CombatSnapshot> GetCombatSnapshot(ScopeRef battle)
            {
                var check=world.Access(access,battle,false);if(!check.IsSuccess)return Result<CombatSnapshot>.Failure(check.Error);
                return Result<CombatSnapshot>.Success(world.Snapshot(battle));
            }
            public Result<IReadOnlyList<CombatDamageType>> GetDamageTypes(ScopeRef battle)
            {
                var check=world.Access(access,battle,false);if(!check.IsSuccess)return Result<IReadOnlyList<CombatDamageType>>.Failure(check.Error);
                return Result<IReadOnlyList<CombatDamageType>>.Success(Array.AsReadOnly(new[]{"Normal","Magic","True","Dot","Heal"}.Concat(world.publishedTypes.Keys)
                    .Distinct(StringComparer.Ordinal).Select(id=>world.host.DamageType(id)).
                    Where(t=>t!=null).Cast<CombatDamageType>().ToArray()));
            }
            public Result<CombatDamageType> RegisterDamageType(string nativeResourceId)
            {
                var permission=access.CheckContentControl();if(!permission.IsSuccess)return Result<CombatDamageType>.Failure(permission.Error);
                if(string.IsNullOrWhiteSpace(nativeResourceId))return Fail<CombatDamageType>(CoreErrorCode.InvalidInput,"A native damage type identity is required.");
                var type=world.host.DamageType(nativeResourceId);if(type==null)return Fail<CombatDamageType>(CoreErrorCode.SourceUnavailable,"No matching native damage type asset.");
                if(!world.publishedTypes.TryGetValue(nativeResourceId,out var holders))world.publishedTypes[nativeResourceId]=holders=new HashSet<SessionAccess>();
                if(holders.Add(access))access.OnClose(()=>Withdraw(nativeResourceId));return Result<CombatDamageType>.Success(type);
            }
            private void Withdraw(string id)
            {if(world.publishedTypes.TryGetValue(id,out var owners)&&owners.Remove(access)&&owners.Count==0)world.publishedTypes.Remove(id);}
            public Result<Unit> UnregisterDamageType(string nativeResourceId)
            {
                var permission=access.CheckControl();if(!permission.IsSuccess)return permission;
                if(string.IsNullOrWhiteSpace(nativeResourceId))return Fail<Unit>(CoreErrorCode.InvalidInput,"A native damage type identity is required.");
                Withdraw(nativeResourceId);return Result<Unit>.Success(Unit.Value);
            }
            public Result<StepId> DealDamage(IStagingContext write,CombatEffectRequest request)=>world.Stage(access,write,request,CombatEffectKind.Damage);
            public Result<StepId> Heal(IStagingContext write,CombatEffectRequest request)=>world.Stage(access,write,request,CombatEffectKind.Heal);
            public Result<StepId> AddBuff(IStagingContext write,CombatEffectRequest request)=>world.Stage(access,write,request,CombatEffectKind.AddBuff);
            public Result<StepId> RemoveBuff(IStagingContext write,CombatEffectRequest request)=>world.Stage(access,write,request,CombatEffectKind.RemoveBuff);
            public Result<CombatActionReceipt> Submit(ScopeRef battle,string intentId,IReadOnlyList<CombatEffectRequest> segments)
            {
                var check=world.Access(access,battle,true);if(!check.IsSuccess)return Result<CombatActionReceipt>.Failure(check.Error);
                if(segments==null||segments.Count==0||segments.Count>512||string.IsNullOrWhiteSpace(intentId)||segments.Any(s=>s==null||s.Executor==null||s.Target==null))
                    return Fail<CombatActionReceipt>(CoreErrorCode.InvalidInput,"The action requires an intent and from one to 512 target segments.");
                var payload=new JArray(segments.Select(s=>new JArray((int)s.Kind,s.Executor.InstanceId,s.Executor.Generation,s.Target.InstanceId,s.Target.Generation,
                    s.Source,s.Type,s.Amount,s.All,s.OriginalTrigger,s.MaximumRuleReentries)));
                var begin=ops.BeginOperation(new OperationRequest(battle,intentId,access.LocalPlayer,"Combat.Effects",payload.ToString(Formatting.None)));
                if(!begin.IsSuccess)return Result<CombatActionReceipt>.Failure(begin.Error);
                var id=begin.Value.Operation;
                if(begin.Value.IsNew)
                {
                    var tx=begin.Value.Transaction!;
                    foreach(var s in segments)
                    {
                        var staged=world.Stage(access,tx,s,s.Kind);
                        if(!staged.IsSuccess){ops.Cancel(tx,CancelReason.PrerequisiteLost);world.State(battle).Rejected[id]=staged.Error;return Result<CombatActionReceipt>.Failure(staged.Error);}
                    }
                    var done=ops.Commit(tx);if(!done.IsSuccess)return Result<CombatActionReceipt>.Failure(done.Error);
                    if(done.Value.Status!=OperationStatus.Committed)return Fail<CombatActionReceipt>(CoreErrorCode.NeedsReconciliation,done.Value.Reason);
                }
                if(world.State(battle).Rejected.TryGetValue(id,out var rejected))return Result<CombatActionReceipt>.Failure(rejected);
                if(world.actionResults.TryGetValue(id,out var receipt))return Result<CombatActionReceipt>.Success(receipt);
                return Result<CombatActionReceipt>.Success(new CombatActionReceipt(id,Array.Empty<CombatSettlement>(),false));
            }
            public Result<CombatSettlement> GetSettlement(ScopeRef battle,OperationId operation,StepId step)
            {
                var check=world.Access(access,battle,false);if(!check.IsSuccess)return Result<CombatSettlement>.Failure(check.Error);
                if(world.State(battle).Results.TryGetValue(operation,out var list))
                {var entry=list.FirstOrDefault(s=>s.Step.Equals(step));if(entry!=null)return Result<CombatSettlement>.Success(entry);}
                if(world.waitingStacks.ContainsKey((battle,operation,step)))return Fail<CombatSettlement>(CoreErrorCode.SourceUnavailable,"Awaiting the original beneficiary's stack receipt.");
                return Fail<CombatSettlement>(CoreErrorCode.SourceUnavailable,"No confirmed segment under this battle and operation.");
            }
            public Result<CombatActionReceipt> GetActionReceipt(ScopeRef battle,OperationId operation)
            {
                var check=world.Access(access,battle,false);if(!check.IsSuccess)return Result<CombatActionReceipt>.Failure(check.Error);
                if(world.waitingStacks.Keys.Any(k=>k.Scope.Equals(battle)&&k.Op.Equals(operation)))
                {
                    var state=world.State(battle);
                    return Result<CombatActionReceipt>.Success(new CombatActionReceipt(operation,state.Results.TryGetValue(operation,out var partial)?partial:Array.Empty<CombatSettlement>(),false));
                }
                return world.State(battle).Results.ContainsKey(operation)&&world.actionResults.TryGetValue(operation,out var row)?
                    Result<CombatActionReceipt>.Success(row):Fail<CombatActionReceipt>(CoreErrorCode.SourceUnavailable,"No completed observation of that action in this battle.");
            }
            public Result<IReadOnlyList<CombatSettlement>> GetSettlements(ScopeRef battle)
            {
                var check=world.Access(access,battle,false);return check.IsSuccess?
                    Result<IReadOnlyList<CombatSettlement>>.Success(Array.AsReadOnly(world.State(battle).Timeline.ToArray())):
                    Result<IReadOnlyList<CombatSettlement>>.Failure(check.Error);
            }
            public Result<IDisposable> SubscribeEvents(ScopeRef battle,Action<CombatSettlement> listener)
            {
                var check=world.Access(access,battle,false);if(!check.IsSuccess)return Result<IDisposable>.Failure(check.Error);
                var write=access.CheckControl();if(!write.IsSuccess)return Result<IDisposable>.Failure(write.Error);
                if(listener==null)return Fail<IDisposable>(CoreErrorCode.InvalidInput,"A read-only observer is required.");
                var state=world.State(battle);var sub=new Subscription(access,listener);
                sub.OnRelease(()=>{state.Observers.Remove(sub);access.RemoveCleanup(sub.Dispose);});access.OnClose(sub.Dispose);
                state.Observers.Add(sub);return Result<IDisposable>.Success(sub);
            }
            public Result<DrawReceipt> DrawCounted(RandomDrawRequest request,string intentId)
            {
                if(request==null||string.IsNullOrWhiteSpace(intentId)||request.Stream.Scope.Kind!=ScopeKind.Battle)
                    return Fail<DrawReceipt>(CoreErrorCode.InvalidInput,"A counted battle stream and named intent are required.");
                var allowed=world.Access(access,request.Stream.Scope,true);if(!allowed.IsSuccess)return Result<DrawReceipt>.Failure(allowed.Error);
                var payload=new JArray(request.Stream.Provider.Value,request.Stream.Id,request.PoolRevision.Value,request.Count,request.WithReplacement);
                var begin=ops.BeginOperation(new OperationRequest(request.Stream.Scope,intentId,request.Stream.Owner,"Combat.CountedDraw",payload.ToString(Formatting.None)));
                if(!begin.IsSuccess)return Result<DrawReceipt>.Failure(begin.Error);
                if(begin.Value.IsNew)
                {
                    var tx=begin.Value.Transaction!;var draw=random.Draw(tx,request);
                    if(!draw.IsSuccess){ops.Cancel(tx,CancelReason.PrerequisiteLost);return draw;}
                    var done=ops.Commit(tx);if(!done.IsSuccess)return Result<DrawReceipt>.Failure(done.Error);
                    if(draw.Value.Failure!=null&&!ReferenceEquals(world.native,null))world.native!.NotifyDrawFailure(draw.Value.Failure.Message);
                }
                return random.GetReceipt(request.Stream,begin.Value.Operation);
            }
        }
    }
}
