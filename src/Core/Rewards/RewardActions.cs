#nullable enable
using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Rewards;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;

namespace Aura.Core.Rewards
{
    internal sealed partial class RewardService
    {
        private readonly Dictionary<OperationId,RewardLedger> readyDispatch = new Dictionary<OperationId,RewardLedger>();
        private Result<RewardLedger> Write(SessionAccess access,IStagingContext stage)
        {
            if (stage == null) return Result<RewardLedger>.Failure(CoreErrorCode.InvalidInput,"Missing reward operation.");
            var allowed = operations.ValidateStaging(access,stage);
            if (!allowed.IsSuccess) return Result<RewardLedger>.Failure(allowed.Error);
            if (!rewards.TryGetValue(stage.Scope,out var reward) || reward.Closing || !stage.Scope.Owner.Equals(access.LocalPlayer))
                return Result<RewardLedger>.Failure(CoreErrorCode.ScopeClosed,"Use the receiver's live reward interaction.");
            if (reward.Origin == RewardOrigin.Unattributed)
                return Result<RewardLedger>.Failure(CoreErrorCode.UnsupportedBoundary,"The provenance of this native reward could not be verified.");
            return Result<RewardLedger>.Success(reward);
        }
        private Result<StepId> StageAppend(SessionAccess access,IStagingContext stage,string localId,RewardEntrySpec item,bool nativeCard=false)
        {
            var match = Write(access,stage);
            if (!match.IsSuccess) return Result<StepId>.Failure(match.Error);
            var reward = match.Value;
            var frame = RegistrationFrame.Current;
            if (frame == null || !frame.Scope.Equals(reward.Scope) || !ReferenceEquals(RegistrationFrame.CurrentOwner,access) ||
                !readyDispatch.TryGetValue(frame.Operation,out var inProgress) || !ReferenceEquals(reward,inProgress))
                return Result<StepId>.Failure(CoreErrorCode.NotAuthorized,"Only the contributor's committed EntriesReady continuation can append a row.");
            if (!RewardRules.Id(localId)) return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Invalid local reward row ID.");
            var valid = RewardRules.Item(item);
            if (!valid.IsSuccess) return Result<StepId>.Failure(valid.Error);
            var pool = item.PoolId == null ? null : Pool(frame,access.Provider.Value,item.PoolId);
            if (item.PoolId != null && pool == null) return Result<StepId>.Failure(CoreErrorCode.SourceUnavailable,"Reward pool is unavailable in this reward.");
            var row = new RewardRow(access.Provider.Value + "/" + localId,access.Provider.Value,item,pool);
            if(nativeCard&&reward.Surface is not NativeRewardSurface)return Result<StepId>.Failure(CoreErrorCode.UnsupportedBoundary,"The native card reward window is unavailable.");
            Result<Unit> Check() => reward.Find(row.Id) != null || reward.Closing
                ? RewardRules.Reject(CoreErrorCode.Conflict,"The row is already present or the reward closed.") : reward.Surface.Verify(item);
            var check = Check();
            if (!check.IsSuccess) return Result<StepId>.Failure(check.Error);
            return operations.StageNativeStep(access,stage,"reward/" + reward.Scope.InstanceId + "/" + row.Id,Check,() =>
            {
                if(nativeCard){((NativeRewardSurface)reward.Surface).GenerateCardChoice(row);return;}
                var result = reward.Surface.Replace(new[] {new RowMutation(null,row)});
                if (!result.IsSuccess) throw new InvalidOperationException(result.Error.Message);
                reward.Rows.Add(row); reward.Version++;
                Diag.For(Log, "reward.appended")?.Write(
                    ("scope", reward.Scope.InstanceId), ("entry", row.Id), ("provider", row.Provider),
                    ("pool", item.PoolId), ("operation", stage.Operation));
            });
        }
        private Result<StepId> StageClaim(SessionAccess access,IStagingContext stage,RewardClaim claim)
        {
            var match = Write(access,stage);
            if (!match.IsSuccess) return Result<StepId>.Failure(match.Error);
            var reward = match.Value;
            var check = reward.Check(claim,out var selected);
            if (!check.IsSuccess) return Result<StepId>.Failure(check.Error);
            var row = selected!;
            Result<Unit> Validate()
            {
                var current = reward.Check(claim,out var exact);
                if (!current.IsSuccess) return current;
                if (!ReferenceEquals(exact,row)) return RewardRules.Reject(CoreErrorCode.StaleRevision,"Reward view has been rebound.");
                if (row.State == RewardEntryState.Choosing && (claim.Slot < 0 || claim.Slot >= row.Candidates.Length ||
                    row.Candidates[claim.Slot] != claim.NativeId) || row.State == RewardEntryState.Pending && (claim.Slot >= 0 || claim.NativeId != null))
                    return RewardRules.Reject(CoreErrorCode.StaleRevision,"This candidate did not belong to the observed revision.");
                return reward.Surface.CheckClaim(row,claim);
            }
            check = Validate();
            if (!check.IsSuccess) return Result<StepId>.Failure(check.Error);
            bool opening = row.State == RewardEntryState.Pending && row.Item.Kind == RewardEntryKind.CardChoice;
            bool blessing = row.Item.Kind == RewardEntryKind.Blessing;
            return operations.StageNativeStep(access,stage,"reward/" + reward.Scope.InstanceId + "/" + row.Id,Validate,() =>
            {
                reward.InFlight = row;
                try
                {
                    if (opening) { row.State = RewardEntryState.Choosing; reward.Changed(row); }
                    var plan=(reward.Surface as IRewardGrantSource)?.Describe(row,claim);
                    var evidence=BeginGrant(reward,row.Id,access.Provider.Value,access.Module.Value,stage.Operation,plan);
                    if (plan!=null) row.GrantOperation=stage.Operation;
                    var parent=JournalGrant;
                    using(var observation=evidence==null?null:JourneyWindow?.Invoke(evidence.Player,evidence.Operation,"Reward.Delivered"))
                    try{JournalGrant=evidence;reward.Surface.Claim(row,claim);}finally{JournalGrant=parent;}
                    CompleteGrant(reward,evidence);
                    if (!opening) { row.State = blessing ? RewardEntryState.Opened : RewardEntryState.Claimed; reward.Changed(row); }
                }
                catch { row.State = RewardEntryState.NeedsReconciliation; reward.Changed(row); ChoiceChanged?.Invoke(); throw; }
                finally { reward.InFlight = null; }
            },() => { if (row.State == RewardEntryState.Claimed) PublishClaim(reward,row,claim.NativeId ?? row.Item.NativeId); });
        }
        private Result<StepId> StageChoice(SessionAccess access,IStagingContext stage,RewardTarget target,bool refresh)
        {
            var match = Write(access,stage);
            if (!match.IsSuccess) return Result<StepId>.Failure(match.Error);
            var reward = match.Value;
            var check = reward.Check(target,out var selected);
            if (!check.IsSuccess) return Result<StepId>.Failure(check.Error);
            var row = selected!;
            Result<Unit> Validate()
            {
                var current = reward.Check(target,out var latest);
                if (!current.IsSuccess) return current;
                if (!ReferenceEquals(row,latest) || row.State != RewardEntryState.Choosing || row.Candidates.Length == 0)
                    return RewardRules.Reject(CoreErrorCode.Conflict,"No open card selection at this revision.");
                if(refresh&&row.ToolOffer&&(!ReferenceEquals(row.RefreshSource,refreshOption)||refreshOption!.Limit(reward.Adventure)==0))
                    return RewardRules.Reject(CoreErrorCode.SourceUnavailable,"刷新工具已停用。");
                return refresh && row.Refreshes == 0 ? RewardRules.Reject(CoreErrorCode.Conflict,"No refreshes remain.") : RewardRules.Ok();
            }
            check = Validate();
            if (!check.IsSuccess) return Result<StepId>.Failure(check.Error);
            return operations.StageNativeStep(access,stage,"reward/" + reward.Scope.InstanceId + "/" + row.Id,Validate,() =>
            {
                if (!refresh) { reward.Surface.Abandon(row); ChoiceClosed(reward,row); return; }
                // Pool quotas follow their owner's rules. A tool reroll spends its use only on replacement.
                if(!row.ToolOffer)row.Refreshes--;
                reward.Changed(row);
                var next = reward.Surface.Refresh(row);
                if (next.IsSuccess)
                {
                    if(row.ToolOffer&&row.Refreshes!=int.MaxValue)row.Refreshes--;
                    ChoiceBound(reward,row,next.Value);
                }
                else
                {
                    row.LastDrawFailure = next.Error.Message;
                    ChoiceChanged?.Invoke();
                    Failure(reward,"refresh",next.Error);
                    Diag.For(Log, row.ToolOffer?"reward.refresh-retained":"reward.refresh-consumed")?.Write(
                        ("scope", reward.Scope.InstanceId), ("entry", row.Id), ("remaining", row.Refreshes),
                        ("operation", stage.Operation));
                }
            });
        }
    }
}
