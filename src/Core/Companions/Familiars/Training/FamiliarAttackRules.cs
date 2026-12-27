using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class AttackRule
    {
        internal FamiliarAttackRule Spec=null!;
        internal string Signature="";
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<(string Plan,string Kind),AttackRule> attackRules=new();
    private readonly Dictionary<ScopeRef,AttackRule[]> attackSources=new();
    private long attackRevision;
    private Result<Revision> SaveAttackRule(SessionAccess owner,FamiliarAttackRule spec,Revision? expected)
    {
        var allowed=owner.CheckContentControl();if(!allowed.IsSuccess)return Result<Revision>.Failure(allowed.Error);
        if(spec==null||!PlanId(spec.Plan)||!spec.Plan.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal)||!Key(spec.EffectKind)||!Key(spec.Version)||
            !Enum.IsDefined(typeof(FamiliarAttackProgram),spec.Program)||spec.DamageType is not ("True" or "Dot")||spec.PerSettlement<0||
            spec.Program==FamiliarAttackProgram.AdditionalSettlements&&spec.PerSettlement==0)return TrainingFail<Revision>(CoreErrorCode.InvalidInput,"攻击结算的原程序、伤害或来源无效。");
        var k=(spec.Plan,spec.EffectKind);attackRules.TryGetValue(k,out var before);string digest=FamiliarTrainingStore.Key(spec);
        if(expected.HasValue&&before?.Revision!=expected.Value.Value)return TrainingFail<Revision>(CoreErrorCode.StaleRevision,"攻击结算声明已经变化。");
        if(expected.HasValue&&!before!.Holders.Contains(owner))return TrainingFail<Revision>(CoreErrorCode.NotAuthorized,"本模块不持有该声明。");
        if(!expected.HasValue&&before!=null&&before.Signature!=digest)return TrainingFail<Revision>(CoreErrorCode.Conflict,"同一身份已有不同攻击结算。");
        var row=before?.Signature==digest?before:new AttackRule{Spec=spec,Signature=digest,Revision=++attackRevision};
        if(before!=null&&before!=row)row.Holders.UnionWith(before.Holders);attackRules[k]=row;
        if(row.Holders.Add(owner))owner.OnClose(()=>ReleaseAttack(k,owner));return Result<Revision>.Success(new Revision(row.Revision));
    }
    private void ReleaseAttack((string,string) k,SessionAccess who)
    {if(attackRules.TryGetValue(k,out var row)&&row.Holders.Remove(who)&&row.Holders.Count==0)attackRules.Remove(k);}
    private sealed partial class TrainingApi:IFamiliarAttackProgramApi
    {
        public Result<Revision> RegisterAttackRule(FamiliarAttackRule rule,Revision? expected=null)=>service.SaveAttackRule(owner,rule,expected);
        public Result<Unit> WithdrawAttackRule(string plan,string kind,Revision expected)
        {
            var check=owner.CheckControl();if(!check.IsSuccess)return check;
            if(!service.attackRules.TryGetValue((plan,kind),out var rule)||!rule.Holders.Contains(owner))return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"本模块不持有原声明。");
            if(rule.Revision!=expected.Value)return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"原攻击结算已更新。");
            service.ReleaseAttack((plan,kind),owner);return Trained();
        }
    }
    private void FreezeAttacks(ScopeChange change)
    {
        if(change.Kind==ScopeChangeKind.Opened&&change.Scope.Kind==ScopeKind.Battle&&change.Source=="Fight_Start.Init"&&FightManager.Instance?.IsFake==false)
            attackSources.TryAdd(change.Scope,attackRules.Values.OrderBy(s=>s.Signature,StringComparer.Ordinal).ToArray());
    }
}
