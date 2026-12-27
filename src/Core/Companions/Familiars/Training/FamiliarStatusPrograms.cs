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
    private sealed class ProgramRule
    {
        internal FamiliarStatusProgramRule Spec=null!;
        internal string Release="";
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<(string Plan,string Kind),ProgramRule> programRules=new();
    private readonly Dictionary<ScopeRef,ProgramRule[]> frozenPrograms=new();
    private long programRevision;
    private Result<Revision> RegisterProgram(SessionAccess owner,FamiliarStatusProgramRule spec,Revision? expected)
    {
        var permitted=owner.CheckContentControl();if(!permitted.IsSuccess)return Result<Revision>.Failure(permitted.Error);
        if(spec==null||!PlanId(spec.Plan)||!spec.Plan.StartsWith(owner.Provider.Value+"/",StringComparison.Ordinal)||!Key(spec.EffectKind)||!Key(spec.Version)||
            !Enum.IsDefined(typeof(FamiliarStatusProgram),spec.Program)||spec.OriginalBlessing==null||
            spec.Program!=FamiliarStatusProgram.OwnerRoundCountsEnemyDebuffs&&!Key(spec.OriginalBlessing)||spec.ExcludedStatuses.Any(x=>!Key(x)))
            return TrainingFail<Revision>(CoreErrorCode.InvalidInput,"请声明原祝福、原开轮或受管状态规则。");
        var key=(spec.Plan,spec.EffectKind);programRules.TryGetValue(key,out var old);
        if(expected.HasValue&&old?.Revision!=expected.Value.Value)return TrainingFail<Revision>(CoreErrorCode.StaleRevision,"该状态程序已有新版本。");
        if(expected.HasValue&&!old!.Holders.Contains(owner))return TrainingFail<Revision>(CoreErrorCode.NotAuthorized,"本模块未持有该声明。");
        string signature=FamiliarTrainingStore.Key(spec);
        if(!expected.HasValue&&old!=null&&old.Release!=signature)return TrainingFail<Revision>(CoreErrorCode.Conflict,"已有同名的不同状态程序。");
        var next=old?.Release==signature?old:new ProgramRule{Spec=spec,Release=signature,Revision=++programRevision};
        if(old!=null&&old!=next)next.Holders.UnionWith(old.Holders);
        programRules[key]=next;if(next.Holders.Add(owner))owner.OnClose(()=>RemoveProgram(key,owner));
        return Result<Revision>.Success(new Revision(next.Revision));
    }
    private void RemoveProgram((string,string) key,SessionAccess owner)
    {if(programRules.TryGetValue(key,out var rule)&&rule.Holders.Remove(owner)&&rule.Holders.Count==0)programRules.Remove(key);}
    private sealed partial class TrainingApi:IFamiliarStatusProgramApi
    {
        public Result<Revision> RegisterStatusProgram(FamiliarStatusProgramRule rule,Revision? expected=null)=>service.RegisterProgram(owner,rule,expected);
        public Result<Unit> WithdrawStatusProgram(string plan,string kind,Revision expected)
        {
            var check=owner.CheckControl();if(!check.IsSuccess)return check;
            if(!service.programRules.TryGetValue((plan,kind),out var p)||!p.Holders.Contains(owner))return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"当前模块未持有原声明。");
            if(p.Revision!=expected.Value)return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"原状态程序已改变。");
            service.RemoveProgram((plan,kind),owner);return Trained();
        }
    }
    private void FreezePrograms(ScopeChange change)
    {
        if(change.Kind==ScopeChangeKind.Opened&&change.Scope.Kind==ScopeKind.Battle&&change.Source=="Fight_Start.Init"&&FightManager.Instance?.IsFake==false)
            frozenPrograms.TryAdd(change.Scope,programRules.Values.OrderBy(k=>k.Release,StringComparer.Ordinal).ToArray());
    }
}
