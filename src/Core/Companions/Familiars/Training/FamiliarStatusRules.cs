using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class StatusRule
    {
        internal FamiliarStatusReaction Spec=null!;
        internal string Signature="";
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<(string Plan,string Kind),StatusRule> statusRules=new();
    private long statusRevision;
    private Result<Revision> SaveReaction(SessionAccess owner,FamiliarStatusReaction spec,Revision? expected)
    {
        var ok=owner.CheckContentControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
        if(spec==null||!PlanId(spec.Plan)||!spec.Plan.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal)||!Key(spec.EffectKind)||!Key(spec.Version)||
            !Enum.IsDefined(typeof(FamiliarStatusReactionKind),spec.Rule)||!Key(spec.ObservedStatus)||!Key(spec.GrantedStatus)||spec.OriginalGrant==null||
            spec.OriginalGrant.Length!=0&&(!PlanId(spec.OriginalGrant)||!spec.OriginalGrant.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal))||
            spec.Rule==FamiliarStatusReactionKind.MultiplyOriginalGrant&&spec.OriginalGrant.Length==0)
            return TrainingFail<Revision>(CoreErrorCode.InvalidInput,"需要本提供者的培养方案及完整原状态定义。");
        var key=(spec.Plan,spec.EffectKind);statusRules.TryGetValue(key,out var old);
        if(expected.HasValue&&old?.Revision!=expected.Value.Value)return TrainingFail<Revision>(CoreErrorCode.StaleRevision,"原声明已变化。");
        if(expected.HasValue&&!old!.Holders.Contains(owner))return TrainingFail<Revision>(CoreErrorCode.NotAuthorized,"本模块未持有该声明。");
        string signature=FamiliarTrainingStore.Key(spec.Plan,spec.EffectKind,spec.Version,spec.Rule.ToString(),spec.ObservedStatus,spec.GrantedStatus,spec.OriginalGrant);
        if(old!=null&&!expected.HasValue&&old.Signature!=signature)return TrainingFail<Revision>(CoreErrorCode.Conflict,"同一状态反应已登记不同内容。");
        if(old==null||old.Signature!=signature)
        {
            var next=new StatusRule{Spec=spec,Signature=signature,Revision=++statusRevision};
            if(old!=null)next.Holders.UnionWith(old.Holders);statusRules[key]=old=next;
        }
        if(old.Holders.Add(owner))owner.OnClose(()=>RemoveReaction(key,owner));
        return Result<Revision>.Success(new Revision(old.Revision));
    }
    private void RemoveReaction((string Plan,string Kind) key,SessionAccess owner)
    {if(statusRules.TryGetValue(key,out var r)&&r.Holders.Remove(owner)&&r.Holders.Count==0)statusRules.Remove(key);}
    private Result<Unit> DropReaction(SessionAccess owner,string plan,string kind,Revision revision)
    {
        var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
        var key=(plan,kind);
        if(!statusRules.TryGetValue(key,out var rule)||rule.Revision!=revision.Value)return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"原声明已变化。");
        if(!rule.Holders.Contains(owner))return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"本模块未持有该声明。");
        RemoveReaction(key,owner);return Trained();
    }
}
