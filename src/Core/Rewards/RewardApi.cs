#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Rewards;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;

namespace Aura.Core.Rewards
{
    internal sealed partial class RewardService
    {
        private sealed class RefreshOption
        {
            internal readonly SessionAccess Access;
            internal readonly Func<ScopeRef,int> Read;
            internal RefreshOption(SessionAccess access,Func<ScopeRef,int> read){Access=access;Read=read;}
            internal int Limit(ScopeRef scope)
            {
                if(!Access.IsActive)return 0;
                try{using(ExecutionGuard.Restrict(Access))return Math.Max(0,Read(scope));}
                catch(Exception ex){Access.ReportCallback("rewards.refresh-policy",ex);return 0;}
            }
        }
        private RefreshOption? refreshOption;
        internal void OfferReroll(RewardLedger reward,RewardRow row)
        {
            if(row.RefreshSource!=null||row.Provider!="Game"||row.Pool!=null||row.FrozenPoolCards!=null||
                reward.Origin!=RewardOrigin.Victory||reward.Mode!="Normal"||refreshOption is not {} option)return;
            row.Refreshes=option.Limit(reward.Adventure);
            row.RefreshSource=option;
        }
        private sealed class Bound : IRewardApi,IRewardRefreshPolicy
        {
            private readonly RewardService world;
            private readonly SessionAccess access;
            private readonly IRegistrationApi registrations;
            internal Bound(RewardService world,SessionAccess access,IRegistrationApi registrations)
            { this.world = world; this.access = access; this.registrations = registrations; }
            public Result<IDisposable> RegisterRefreshLimit(Func<ScopeRef,int> limit)
            {
                var check=access.CheckControl();if(!check.IsSuccess)return Result<IDisposable>.Failure(check.Error);
                if(limit==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"缺少刷新策略。");
                if(world.refreshOption!=null)return Result<IDisposable>.Failure(CoreErrorCode.Conflict,"已有生效的刷新策略。");
                var policy=world.refreshOption=new RefreshOption(access,limit);
                void Release()
                {
                    if(ReferenceEquals(world.refreshOption,policy))world.refreshOption=null;
                    access.RemoveCleanup(Release);
                }
                access.OnClose(Release);
                return Result<IDisposable>.Success(new ReleaseAction(Release));
            }
            public Result<RegistrationHandle> RegisterRewardPool(ScopeRef scope,RewardPoolSpec pool) => SavePool(scope,pool,null,default);
            public Result<RegistrationHandle> UpdateRewardPool(RegistrationHandle handle,Revision expected,RewardPoolSpec pool) =>
                handle == null ? Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,"Missing pool handle.") : SavePool(handle.Scope,pool,handle,expected);
            private Result<RegistrationHandle> SavePool(ScopeRef scope,RewardPoolSpec pool,RegistrationHandle? handle,Revision revision)
            {
                var permission=access.CheckContentControl();
                if(!permission.IsSuccess)return Result<RegistrationHandle>.Failure(permission.Error);
                if (pool == null || !RewardRules.Id(pool.LocalId) || pool.Refreshes < 0 ||
                    handle != null && handle.LocalId != "RewardPool." + pool.LocalId)
                    return Result<RegistrationHandle>.Failure(CoreErrorCode.InvalidInput,"Invalid reward pool identity or refresh count.");
                var weights = RewardRules.Weights(pool.Cards,true);
                if (!weights.IsSuccess) return Result<RegistrationHandle>.Failure(weights.Error);
                var declaration = new ContributionSpec("RewardPool." + pool.LocalId,scope,"RewardPool","1");
                var value = new RewardPoolRegistration(access.Provider.Value,pool);
                return handle == null ? registrations.RegisterList(declaration,BattleRewardPoints.Pools,value) :
                    registrations.UpdateRegistration(handle,revision,RegistrationDefinition.List(declaration,BattleRewardPoints.Pools,value));
            }
            public Result<Unit> UnregisterRewardPool(RegistrationHandle handle,Revision expected) =>
                handle == null || !handle.LocalId.StartsWith("RewardPool.",StringComparison.Ordinal)
                    ? RewardRules.Reject(CoreErrorCode.InvalidInput,"Expected a reward pool.") : registrations.Unregister(handle,expected);
            public Result<RewardSnapshot> GetBattleRewardEntries(RewardQuery query)
            {
                if (query == null) return Result<RewardSnapshot>.Failure(CoreErrorCode.InvalidInput,"Missing reward query.");
                var match = world.Query(access,query.Scope);
                return match.IsSuccess ? Result<RewardSnapshot>.Success(match.Value.Snapshot()) : Result<RewardSnapshot>.Failure(match.Error);
            }
            public Result<RewardDraw> GetCardPool(RewardQuery query,string entryId)
            {
                if (query == null) return Result<RewardDraw>.Failure(CoreErrorCode.InvalidInput,"Missing reward query.");
                var match = world.Query(access,query.Scope);
                if (!match.IsSuccess) return Result<RewardDraw>.Failure(match.Error);
                var row = match.Value.Find(entryId);
                if (row == null || row.Item.Kind != RewardEntryKind.CardChoice || row.State != RewardEntryState.Pending && row.State != RewardEntryState.Choosing)
                    return Result<RewardDraw>.Failure(CoreErrorCode.SourceUnavailable,"The requested card opportunity is not available.");
                var frame = RegistrationFrame.Current;
                if (frame != null && frame.Scope.Equals(match.Value.Scope) && world.draws.TryGetValue(frame.Operation,out var actual) && actual.EntryId == entryId)
                    return Result<RewardDraw>.Success(actual);
                try
                {
                    var effective = Restricted(row,match.Value.Surface.ReadEligible(row));
                    return Result<RewardDraw>.Success(new RewardDraw(match.Value.Snapshot(),entryId,effective,row.LastApplied));
                }
                catch (Exception ex) { return Result<RewardDraw>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message); }
            }
            public Result<RewardGrantReceipt> GetGrantReceipt(ScopeRef adventure,OwnerRef receiver,OperationId operation)
            {
                var allowed=access.CheckRead(adventure);
                if(!allowed.IsSuccess)return Result<RewardGrantReceipt>.Failure(allowed.Error);
                if(adventure.Kind!=ScopeKind.Adventure)return Result<RewardGrantReceipt>.Failure(CoreErrorCode.InvalidInput,"A live adventure is required.");
                if(!receiver.Equals(access.LocalPlayer) || receiver.Kind!=OwnerKind.Player)
                    return Result<RewardGrantReceipt>.Failure(CoreErrorCode.NotAuthorized,"Reward receipts belong to their receiving player.");
                var account=world.CurrentAccount?.Invoke();
                if(account==null || world.grants==null)return Result<RewardGrantReceipt>.Failure(CoreErrorCode.SourceUnavailable,"Native save evidence is unavailable.");
                if(account.Player!=receiver.Id)return Result<RewardGrantReceipt>.Failure(CoreErrorCode.NotAuthorized,"The active native account belongs to another player.");
                return world.grants.Read(account,operation);
            }
            public Result<RewardEntryChanges> SetBattleRewardEntries(EditToken edit,Revision expected,RewardEntryChanges proposed)
            {
                var frame = RegistrationFrame.Current;
                if (frame == null || edit == null || proposed == null)
                    return Result<RewardEntryChanges>.Failure(CoreErrorCode.NotAuthorized,"Expected an active entries transform.");
                var permit = RegistrationFrame.CheckEdit(edit,access,frame.Scope,frame.Operation,BattleRewardPoints.EditEntries.Id);
                if (!permit.IsSuccess) return Result<RewardEntryChanges>.Failure(permit.Error);
                if (!frame.Revision.Equals(expected)) return Result<RewardEntryChanges>.Failure(CoreErrorCode.StaleRevision,"Reward table changed.");
                var match = world.Query(access,frame.Scope);
                if (!match.IsSuccess) return Result<RewardEntryChanges>.Failure(match.Error);
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var change in proposed.Edits)
                {
                    if (change == null || !ids.Add(change.EntryId) || match.Value.Find(change.EntryId)?.State != RewardEntryState.Pending)
                        return Result<RewardEntryChanges>.Failure(new CoreError(CoreErrorCode.InvalidInput,"Missing, repeated or inactive entry ID.",
                            "entry",expected.Value,new[]{change?.EntryId ?? "<missing>"}));
                    if (change.Replacement == null) continue;
                    var item = RewardRules.Item(change.Replacement);
                    if (!item.IsSuccess) return Result<RewardEntryChanges>.Failure(new CoreError(item.Error.Code,item.Error.Message,
                        "entry",expected.Value,new[]{change.EntryId}));
                }
                return Result<RewardEntryChanges>.Success(new RewardEntryChanges(proposed.Edits,frame,access.Provider.Value));
            }
            public Result<RewardWeights> SetCardWeights(EditToken edit,Revision expected,RewardWeights proposed)
            {
                var frame = RegistrationFrame.Current;
                if (frame == null || edit == null || proposed == null)
                    return Result<RewardWeights>.Failure(CoreErrorCode.NotAuthorized,"Expected an active card draw transform.");
                var allow = RegistrationFrame.CheckEdit(edit,access,frame.Scope,frame.Operation,BattleRewardPoints.BeforeCardDraw.Id);
                if (!allow.IsSuccess) return Result<RewardWeights>.Failure(allow.Error);
                if (!expected.Equals(frame.Revision) || !world.draws.TryGetValue(frame.Operation,out var draw))
                    return Result<RewardWeights>.Failure(CoreErrorCode.StaleRevision,"The draw revision changed.");
                var valid = RewardRules.Weights(proposed.Cards,false,draw.Eligible.Select(x => x.NativeId));
                return valid.IsSuccess ? Result<RewardWeights>.Success(new RewardWeights(proposed.Cards,frame)) : Result<RewardWeights>.Failure(valid.Error);
            }
            public Result<StepId> AppendReward(IStagingContext stage,string localId,RewardEntrySpec item) => world.StageAppend(access,stage,localId,item);
            public Result<StepId> AppendNativeCardChoice(IStagingContext stage,string localId)=>
                world.StageAppend(access,stage,localId,new RewardEntrySpec(RewardEntryKind.CardChoice),true);
            public Result<StepId> ClaimReward(IStagingContext stage,RewardClaim claim) => world.StageClaim(access,stage,claim);
            public Result<StepId> RefreshChoice(IStagingContext stage,ChoiceRefresh refresh) => world.StageChoice(access,stage,refresh,true);
            public Result<StepId> AbandonChoice(IStagingContext stage,RewardTarget target) => world.StageChoice(access,stage,target,false);
        }
    }
}
