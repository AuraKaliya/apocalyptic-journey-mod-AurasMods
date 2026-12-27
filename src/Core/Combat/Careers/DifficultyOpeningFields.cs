using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private readonly HashSet<ScopeRef> originalDifficultyFields=new();
    private sealed partial class WorldReader : IAmbientFieldApi
    {
        public Result<Revision> RegisterAmbientField(string field,string version,int maximum,CareerFieldEffects effects)=>
            world.SetAmbientField(owner,field,version,maximum,effects,null);
        public Result<Revision> UpdateAmbientField(string field,string version,int maximum,CareerFieldEffects effects,Revision expected)=>
            world.SetAmbientField(owner,field,version,maximum,effects,expected);
        public Result<Unit> WithdrawAmbientField(string id,Revision expected)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
            if(!world.fieldRules.TryGetValue(id,out var rule)||rule.Spec.Career!=""||rule.Provider!=owner.Provider.Value||!rule.Holders.Contains(owner))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"This module does not hold the ambient field.");
            if(rule.Version!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The original field declaration changed.");
            rule.Holders.Remove(owner);if(rule.Holders.Count==0)world.RemoveField(rule);return Result<Unit>.Success(Unit.Value);
        }
    }
    private Result<Revision> SetAmbientField(SessionAccess owner,string field,string version,int maximum,CareerFieldEffects effects,Revision? expected)
    {
        var ok=owner.CheckContentControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
        if(!ValidId(field)||!ValidId(version)||maximum<1||maximum>100000||effects==null||!ValidFieldEffects(effects))
            return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"Invalid ambient field identity, maximum or native round procedure.");
        fieldRules.TryGetValue(field,out var old);
        if(old!=null&&(old.Provider!=owner.Provider.Value||old.Spec.Career!=""))return Result<Revision>.Failure(CoreErrorCode.Conflict,"The field already belongs to another declaration.");
        if(expected.HasValue&&(old==null||!old.Holders.Contains(owner)||old.Version!=expected.Value.Value))
            return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"The original ambient field registration changed.");
        var spec=new CareerFieldDefinition(field,"",version,maximum,Array.Empty<CareerFieldTrigger>(),Array.Empty<CareerFieldTrigger>()).WithEffects(effects);
        string signature=FieldSignature(RankHash(owner.Provider.Value,field,version,maximum.ToString(System.Globalization.CultureInfo.InvariantCulture)),spec);
        if(old!=null&&signature!=old.Signature&&!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"The ambient field already has a different rule.");
        if(old==null||signature!=old.Signature)
        {
            var entry=new FieldRule{Provider=owner.Provider.Value,Spec=spec,Signature=signature,Version=++fieldRegistration};
            if(old!=null)entry.Holders.UnionWith(old.Holders);
            fieldRules[field]=entry;old=entry;
            if(expected.HasValue&&IsFieldAuthority)sendFieldFeedback=true;
        }
        if(old.Holders.Add(owner))owner.OnClose(()=>{
            if(fieldRules.TryGetValue(field,out var active)&&active.Holders.Remove(owner)&&active.Holders.Count==0)RemoveField(active);
        });
        return Result<Revision>.Success(new Revision(old.Version));
    }
    private void OpenDifficultyField(ScopeChange change)
    {
        if(change.Scope.Kind!=ScopeKind.Battle)return;
        if(change.Kind==ScopeChangeKind.Closed){originalDifficultyFields.Remove(change.Scope);return;}
        if(change.Source!="Fight_Start.Init")return;
        if(!IsFieldAuthority||PlayerManager.Instance?.isServer!=true||FightManager.Instance is not FightManager fight||fight.IsFake||
            !scopes.IsLive(change.Scope)||!originalDifficultyFields.Add(change.Scope))return;
        try
        {
            var selected=AuthorityDifficulties();if(selected==null){Diag.For(log, "difficulty.opening-field-skipped")?.Write(("reason", "no-original-save"));return;}
            var candidates=new SortedDictionary<string,(FieldRule Rule,int Count,List<string> Sources)>(StringComparer.Ordinal);
            foreach(var entry in hardRules.Values.Where(e=>e.Rule.Moment==DifficultyMoment.BattleOpeningField)
                .OrderBy(e=>e.Provider,StringComparer.Ordinal).ThenBy(e=>e.Rule.LocalId,StringComparer.Ordinal))
            {
                int copies=HardCopies(entry.Rule,selected);if(copies==0)continue;
                string field=entry.Rule.Buff!;
                if(!fieldRules.TryGetValue(field,out var rule)||!NativeBuffExists(field))
                {Diag.For(log, "difficulty.opening-field-skipped")?.Write(("field", field), ("reason", "missing-original-field"));continue;}
                if(!candidates.TryGetValue(field,out var candidate))candidate=(rule,0,new List<string>());
                candidate.Count=(int)Math.Min(rule.Spec.Maximum,(long)candidate.Count+(long)copies*entry.Rule.Amount);
                candidate.Sources.Add(entry.Rule.NativeDifficulty);candidates[field]=candidate;
            }
            if(candidates.Count==0)return;
            var chosen=candidates.Values.ElementAt(UnityEngine.Random.Range(0,candidates.Count));
            var slot=FieldSlot(change.Scope);
            FieldChange(slot.State,chosen.Rule,new CareerFieldTrigger(chosen.Sources[0],chosen.Count),out var next);
            slot.Change(next);fieldDirty.Add(change.Scope);network.ProjectionsChanged();
            Diag.For(log, "difficulty.opening-field")?.Write(
                ("battle", change.Scope.InstanceId), ("candidates", candidates.Count), ("sources", string.Join(",",chosen.Sources)),
                ("field", next.Field), ("stacks", next.Stacks));
        }
        catch(Exception e){Diag.For(log, "difficulty.opening-field-unavailable")?.Write(("battle", change.Scope.InstanceId), ("reason", e.GetType().Name));}
    }
}
