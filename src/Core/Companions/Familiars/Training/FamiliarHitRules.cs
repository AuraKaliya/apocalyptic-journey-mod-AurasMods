using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class HitRule
    {
        internal FamiliarHitRule Spec=null!;
        internal string Signature="";
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<(string Plan,string Kind),HitRule> hitRules=new();
    private long hitRevision;
    private Result<Revision> BindHitRule(SessionAccess owner,FamiliarHitRule spec,Revision? expected)
    {
        var permitted=owner.CheckContentControl();if(!permitted.IsSuccess)return Result<Revision>.Failure(permitted.Error);
        if(spec==null||!PlanId(spec.Plan)||!spec.Plan.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal)||!Key(spec.EffectKind)||
            !Key(spec.Version)||!Enum.IsDefined(typeof(FamiliarHitBenefit),spec.Benefit)||
            (spec.Benefit==FamiliarHitBenefit.FirstHitAddsStatus?spec.DamageType!="":!Key(spec.DamageType)))
            return TrainingFail<Revision>(CoreErrorCode.InvalidInput,"命中规则须属于原提供者，且具备有效处理种类和原伤害类型。");
        var key=(spec.Plan,spec.EffectKind);hitRules.TryGetValue(key,out var old);
        if(expected.HasValue&&old?.Revision!=expected.Value.Value)return TrainingFail<Revision>(CoreErrorCode.StaleRevision,"原命中规则已变更。");
        if(expected.HasValue&&!old!.Holders.Contains(owner))return TrainingFail<Revision>(CoreErrorCode.NotAuthorized,"本模块未持有该命中规则。");
        string signature=FamiliarTrainingStore.Key(spec.Plan,spec.EffectKind,spec.Version,spec.Benefit.ToString(),spec.DamageType);
        if(old!=null&&!expected.HasValue&&old.Signature!=signature)return TrainingFail<Revision>(CoreErrorCode.Conflict,"该效果已登记其他处理。");
        var rule=old?.Signature==signature?old:new HitRule{Spec=spec,Signature=signature,Revision=++hitRevision};
        if(old!=null&&!ReferenceEquals(old,rule))rule.Holders.UnionWith(old.Holders);
        hitRules[key]=rule;if(rule.Holders.Add(owner))owner.OnClose(()=>ReleaseHitRule(key,owner));
        return Result<Revision>.Success(new Revision(rule.Revision));
    }
    private void ReleaseHitRule((string,string) key,SessionAccess owner)
    {if(hitRules.TryGetValue(key,out var rule)&&rule.Holders.Remove(owner)&&rule.Holders.Count==0)hitRules.Remove(key);}
    private Result<Unit> DropHitRule(SessionAccess owner,string plan,string kind,Revision expected)
    {
        var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
        if(!PlanId(plan)||!hitRules.TryGetValue((plan,kind),out var r)||r.Revision!=expected.Value)
            return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"原命中声明不可用。");
        if(!r.Holders.Contains(owner))return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"本模块未持有该声明。");
        ReleaseHitRule((plan,kind),owner);return Trained();
    }
    private IEnumerable<string> SourceStatusNames()
    {
        foreach(var rule in hitRules.Values.Where(r=>r.Spec.Benefit==FamiliarHitBenefit.EchoByAttackerStatus))
            foreach(var catalog in sourceHistory.Values.Where(c=>rule.Spec.Plan.EndsWith("/"+c.Plan.Id,StringComparison.Ordinal)))
                foreach(var trait in catalog.Traits.Values)
                    foreach(var e in trait.Effects.Where(e=>(string?)e["kind"]==rule.Spec.EffectKind))
                        if((string?)e["value"] is string id&&Key(id))yield return id;
    }
    private Dictionary<string,HitLevel> ReadHitLevels(StatusManager original)
    {
        var levels=new Dictionary<string,HitLevel>(StringComparer.Ordinal);
        foreach(var id in SourceStatusNames().Distinct(StringComparer.Ordinal))
        {
            try
            {
                string source=benefits.OpeningBuffVersion(id);
                if(benefits.OpeningBuffMatches(original,id,source))
                    levels.Add(id,new HitLevel{Source=source,Level=Math.Max(0,original.GetBuff(id)?.buffConfig?.Level??0)});
            }
            catch(Exception e){Diag.For(log, "familiar.hit-source-unavailable")?.Write(("status", id), ("reason", e.GetBaseException()));}
        }
        return levels;
    }
}
