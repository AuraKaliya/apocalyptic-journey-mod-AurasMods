using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class RecoveryRule
    {
        internal FamiliarRecoveryRule Spec=null!;
        internal string Signature="";
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<(string Plan,string Kind),RecoveryRule> recoveryRules=new();
    private long recoveryRevision;
    private Result<Revision> SaveRecovery(SessionAccess owner,FamiliarRecoveryRule rule,Revision? expected)
    {
        var allowed=owner.CheckContentControl();if(!allowed.IsSuccess)return Result<Revision>.Failure(allowed.Error);
        if(rule==null||!PlanId(rule.Plan)||!rule.Plan.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal)||!Key(rule.EffectKind)||
            !Key(rule.Version)||!Enum.IsDefined(typeof(FamiliarRecoveryKind),rule.Kind)||rule.ProtectedStatuses.Count>512||rule.ProtectedStatuses.Any(s=>!Key(s))||
            (rule.Kind==FamiliarRecoveryKind.UnusedAtOpening?(!Key(rule.SourceStatus)||!Key(rule.ConsumedField)||!Key(rule.ConsumedValue)||!Key(rule.SourceBlessing)||
            !Key(rule.OriginalGrant)||rule.OriginalAmount<1||rule.OriginalGrant==rule.SourceStatus):
            (rule.SourceStatus!=""||rule.ConsumedField!=""||rule.ConsumedValue!=""||rule.SourceBlessing!=""||rule.OriginalGrant!=""||rule.OriginalAmount!=0)))
            return TrainingFail<Revision>(CoreErrorCode.InvalidInput,"请提供本人方案、触发以及原角色的消耗条件。");
        var key=(rule.Plan,rule.EffectKind);recoveryRules.TryGetValue(key,out var old);
        if(expected.HasValue&&expected.Value.Value!=old?.Revision)return TrainingFail<Revision>(CoreErrorCode.StaleRevision,"原声明已经变化。");
        if(expected.HasValue&&!old!.Holders.Contains(owner))return TrainingFail<Revision>(CoreErrorCode.NotAuthorized,"该模块未持有原声明。");
        string signature=FamiliarTrainingStore.Key(rule.Plan,rule.EffectKind,rule.Version,rule.Kind.ToString(),rule.SourceStatus,rule.ConsumedField,rule.ConsumedValue,rule.ProtectedStatuses,rule.SourceBlessing,rule.OriginalGrant,rule.OriginalAmount);
        if(old!=null&&old.Signature!=signature&&!expected.HasValue)return TrainingFail<Revision>(CoreErrorCode.Conflict,"同一效果已有另一份声明。");
        if(old==null||old.Signature!=signature)
        {
            var next=new RecoveryRule{Spec=rule,Signature=signature,Revision=++recoveryRevision};
            if(old!=null)next.Holders.UnionWith(old.Holders);
            recoveryRules[key]=old=next;
        }
        if(old.Holders.Add(owner))owner.OnClose(()=>RemoveRecovery(key,owner));
        return Result<Revision>.Success(new Revision(old.Revision));
    }
    private void RemoveRecovery((string,string) key,SessionAccess owner)
    {if(recoveryRules.TryGetValue(key,out var rule)&&rule.Holders.Remove(owner)&&rule.Holders.Count==0)recoveryRules.Remove(key);}
    private Result<Unit> DropRecovery(SessionAccess owner,string plan,string kind,Revision expected)
    {
        var allowed=owner.CheckControl();if(!allowed.IsSuccess)return allowed;
        if(!recoveryRules.TryGetValue((plan,kind),out var rule)||rule.Revision!=expected.Value)return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"原恢复声明已经变化。");
        if(!rule.Holders.Contains(owner))return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"该模块未持有原声明。");
        RemoveRecovery((plan,kind),owner);return Trained();
    }
}
