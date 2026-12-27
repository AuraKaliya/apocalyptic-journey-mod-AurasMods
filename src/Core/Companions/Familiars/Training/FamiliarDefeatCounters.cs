using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Effects;
using Aura.Core.Hosting.Modules;
using Data.Save;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal string? OriginalFamiliarEncounter(ScopeRef scope,SaveInfo save)=>
        originalGrowthFields.TryGetValue(scope,out var physical)&&ReferenceEquals(save,physical.Save)&&ReferenceEquals(physical.Fight,FightManager.Instance)&&
        liveEncounters.TryGetValue(scope,out var encounter)&&encounter.State=="Open"&&!IsGrowthDamaged(encounter.Save,encounter.Id)?encounter.Id:null;
    internal bool OriginalCounterCandidate(ScopeRef scope,string encounter,string member,string choice)
    {
        if(!liveEncounters.TryGetValue(scope,out var e)||e.Id!=encounter||e.State!="Open"||
            !e.FamiliarCandidates.TryGetValue(member,out var admitted)||admitted!=choice)return false;
        ObserveEncounter(scope);
        return true;
    }
    internal bool? OriginalCounterSeat(SaveInfo save,JToken disk,string encounter,string member,string choice)
    {
        string slot=GrowthPrefix+encounter;
        if(!save.GameVars.TryGetValue(slot,out string raw)||(string?)disk["GameVars"]?[slot]!=raw)return null;
        var e=Newtonsoft.Json.JsonConvert.DeserializeObject<GrowthEncounter>(raw);
        if(e==null||!e.Valid()||e.Id!=encounter||e.Host!=authority?.LocalPlayer.Id||e.Save!=Hash(e.Host,save.Name,save.CreatedTime)||
            IsGrowthDamaged(e.Save,e.Id))return null;
        if(!e.FamiliarCandidates.TryGetValue(member,out var first)||first!=choice)return false;
        if(e.FamiliarSeats.TryGetValue(member,out var seat))return seat==choice&&e.Participants.Contains(member);
        return e.State=="Open"?null:false;
    }
}

internal sealed partial class FamiliarSelectionService
{
    private sealed class CounterRule
    {
        internal FamiliarDefeatCounter Spec=null!;
        internal string Release="";internal long Revision;
        internal readonly HashSet<SessionAccess> Holders=new();
    }
    private readonly Dictionary<(string,string),CounterRule> counterRules=new();
    private readonly Dictionary<ScopeRef,CounterRule[]> battleCounters=new();
    private readonly HashSet<(ScopeRef Scope,string Release)> counterOpenings=new();
    private long counterRevision;
    private sealed partial class TrainingApi:IFamiliarDefeatCounterApi
    {
        public Result<Revision> RegisterDefeatCounter(FamiliarDefeatCounter rule,Revision? expected=null)=>service.RegisterCounter(owner,rule,expected);
        public Result<Unit> WithdrawDefeatCounter(string plan,string kind,Revision expected)
        {
            var access=owner.CheckControl();if(!access.IsSuccess)return access;
            if(!service.counterRules.TryGetValue((plan,kind),out var old)||!old.Holders.Contains(owner))return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"本模块不持有该计数规则。");
            if(old.Revision!=expected.Value)return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"计数规则已变化。");
            service.ReleaseCounter((plan,kind),owner);return Trained();
        }
    }
    private Result<Revision> RegisterCounter(SessionAccess held,FamiliarDefeatCounter spec,Revision? expected)
    {
        var access=held.CheckContentControl();if(!access.IsSuccess)return Result<Revision>.Failure(access.Error);
        if(spec==null||!PlanId(spec.Plan)||!spec.Plan.StartsWith(held.Provider.Value+"/",StringComparison.Ordinal)||!Key(spec.EffectKind)||!Key(spec.Version)||
            !Key(spec.RoleField)||spec.RoleField.StartsWith("Aura.",StringComparison.OrdinalIgnoreCase)||!Key(spec.Status))
            return TrainingFail<Revision>(CoreErrorCode.InvalidInput,"原计数规则缺少本提供者的方案、角色字段或实名状态。");
        string digest=FamiliarTrainingStore.Key(spec);var key=(spec.Plan,spec.EffectKind);counterRules.TryGetValue(key,out var old);
        if(expected.HasValue&&old?.Revision!=expected.Value.Value)return TrainingFail<Revision>(CoreErrorCode.StaleRevision,"计数规则已变化。");
        if(expected.HasValue&&!old!.Holders.Contains(held))return TrainingFail<Revision>(CoreErrorCode.NotAuthorized,"本模块不持有原规则。");
        if(!expected.HasValue&&old!=null&&old.Release!=digest)return TrainingFail<Revision>(CoreErrorCode.Conflict,"已有同名的不同计数规则。");
        var next=old?.Release==digest?old:new CounterRule{Spec=spec,Release=digest,Revision=++counterRevision};
        if(old!=null&&old!=next)next.Holders.UnionWith(old.Holders);
        counterRules[key]=next;if(next.Holders.Add(held))held.OnClose(()=>ReleaseCounter(key,held));return Result<Revision>.Success(new Revision(next.Revision));
    }
    private void ReleaseCounter((string,string) key,SessionAccess held)
    {if(counterRules.TryGetValue(key,out var item)&&item.Holders.Remove(held)&&item.Holders.Count==0)counterRules.Remove(key);}
    private void OpenCounters(ScopeChange c)
    {
        if(c.Kind==ScopeChangeKind.Opened&&c.Scope.Kind==ScopeKind.Battle&&c.Source=="Fight_Start.Init"&&FightManager.Instance?.IsFake==false)
            battleCounters.TryAdd(c.Scope,counterRules.Values.OrderBy(r=>r.Release,StringComparer.Ordinal).ToArray());
    }
    private void CloseCounters(ScopeRef scope)
    {battleCounters.Remove(scope);counterOpenings.RemoveWhere(k=>k.Scope.Equals(scope));ForgetCounterRoom(scope);}
    private Action<CombatSettlement>? NoteCounterEnemy(CombatHostUnit before)
    {
        if(!scopes.IsAuthority||battleCards.Current is not ScopeRef b||!battleCounters.TryGetValue(b,out var rules)||rules.Length==0||
            !familiarFights.TryGetValue(b,out var fight)||!CurrentBattle(fight)||before.Identity is not StatusManager enemy||enemy.fatherObject is not Enemy nativeEnemy)return null;
        var snapshot=battleEffects.Bind(host).GetCombatSnapshot(b);
        var original=snapshot.IsSuccess?snapshot.Value.Units.FirstOrDefault(x=>x.InstanceId==enemy.InstanceId):null;
        if(original==null||controllers.RecordTargetSide(original.Unit,original.Team)!=CombatTeam.Enemies)return null;
        benefits.ObserveFieldBody(enemy);
        int birth=benefits.OriginalBodyBirth(b,enemy);
        string? definition=nativeEnemy.dataConfig?.data.GetValueOrDefault("Id","");
        if(birth<1||!Key(definition))return null;
        string variant=nativeEnemy.dataConfig!.data.GetValueOrDefault("VariantId",definition!);
        var encounter=controllers.OriginalFamiliarEncounter(b,fight.Save);
        if(encounter==null){Diag.For(log, "familiar.counter-unavailable")?.Write(("enemy", before.Id), ("reason", "OriginalEncounterUnavailable"));return null;}
        var permissions=new List<CounterOrder>();
        foreach(var owner in fight.Party)
        {
            var choice=StatusChoice(fight,owner);
            if(choice?.Training==null||!controllers.OriginalCounterCandidate(b,encounter,owner.Member,choice.Operation))continue;
            foreach(var rule in rules)
            {
                if(!choice.Training.TryGetValue(rule.Spec.Plan,out string version)||!sourceHistory.TryGetValue(version,out var catalog))continue;
                var terms=new SortedDictionary<string,int>(StringComparer.Ordinal);
                foreach(var trait in catalog.Traits.Values)
                {
                    int amount=trait.Effects.Where(t=>(string?)t["kind"]==rule.Spec.EffectKind).Sum(t=>Math.Max(0,(int?)t["amount"]??0));
                    if(amount>0)terms.Add(trait.Id,amount);
                }
                if(terms.Count==0)continue;
                permissions.Add(new CounterOrder{Save=WalletNative.SaveId(fight.Save),Run=choice.Run,Choice=choice.Operation,Plan=rule.Spec.Plan,
                    Source=version,Release=rule.Release,Field=rule.Spec.RoleField,Status=rule.Spec.Status,Player=owner.Member,Partner=choice.Partner,
                    Encounter=encounter,Enemy=original.Unit.InstanceId,Definition=definition!,Variant=variant,Birth=birth,Terms=terms,StatusSource=benefits.OpeningBuffVersion(rule.Spec.Status)});
            }
        }
        return fact=>
        {
            if(fact.FinalDefeat!=true||!fact.Target.Equals(original.Unit)||!scopes.IsAuthority||!ReferenceEquals(WalletNative.CurrentSave(),fight.Save))return;
            foreach(var row in permissions)
            {
                row.Original=fact.Operation.Value;row.Step=fact.Step.Value;row.Id=row.Identity();
                if(fight.Original.statuses.TryGetValue(row.Player,out var body)&&body!=null&&body.fatherObject!=null)
                    originalCounterBodies.TryAdd((b,row.Id),(body,body.fatherObject));
                CaptureCounter(fight.Save,row);
            }
        };
    }
}
