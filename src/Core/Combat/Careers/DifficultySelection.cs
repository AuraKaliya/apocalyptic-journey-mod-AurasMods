using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class HardSelection
    {
        public string Save="",Room="";
        public long Epoch;
        public Dictionary<string,int> Counts=new(StringComparer.Ordinal);
    }
    private readonly Dictionary<ScopeRef,HardSelection> hardSelections=new();
    private IDisposable? hardSelectionWire;
    private Dictionary<string,int>? AuthorityDifficulties()
    {
        var selected=GameSaveManager.GetNowSave()?.HardTags;
        if(selected==null)return null;
        var counts=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var copy in selected)
        {
            if(copy?.data==null||!copy.data.TryGetValue("Id",out var id)||!ValidId(id))continue;
            counts.TryGetValue(id,out var n);counts[id]=n+1;
        }
        return counts;
    }
    private void AttachDifficultySelection()
    {
        hardSelectionWire=network.RegisterMemberProjection("Combat.OriginalDifficulties.v1",(scope,member)=>{
            var room=network.CurrentMembership;var result=new Dictionary<string,string>();
            if(!room.Connected||!room.IsHost||!room.Members.Contains(member)||scope.Kind!=ScopeKind.Adventure&&scope.Kind!=ScopeKind.Battle)return result;
            var save=GameSaveManager.GetNowSave();string id=RecordAdventureId(save);
            var counts=AuthorityDifficulties();if(string.IsNullOrEmpty(id)||counts==null)return result;
            result["native"]=JsonConvert.SerializeObject(new HardSelection{Room=room.RoomId,Epoch=room.Generation,Save=id,Counts=counts});
            return result;
        },(scope,delta)=>{
            var room=network.CurrentMembership;
            if(!room.Connected||room.IsHost||!scopes.IsLive(scope)||!delta.TryGetValue("native",out var raw))return;
            if(raw==null){hardSelections.Remove(scope);RefreshHardPlayerRules();return;}
            try
            {
                var value=JsonConvert.DeserializeObject<HardSelection>(raw);
                if(value==null||value.Room!=room.RoomId||value.Epoch!=room.Generation||string.IsNullOrEmpty(value.Save)||
                    value.Counts==null||value.Counts.Any(k=>!ValidId(k.Key)||k.Value<1))return;
                hardSelections[scope]=value;RefreshHardPlayerRules();SettleDifficultySkills();
            }
            catch(JsonException e){Diag.For(log, "difficulty.selection-invalid")?.Write(("reason", e.GetType().Name));}
        });
    }
    private Dictionary<string,int>? CurrentDifficulties(ScopeRef battle)
    {
        var room=network.CurrentMembership;
        if(room.Connected?room.IsHost:PlayerManager.Instance?.isServer==true)return AuthorityDifficulties();
        if(!room.Connected)return null;
        foreach(var scope in new[]{battle}.Concat(scopes.OfKind(ScopeKind.Adventure).Where(a=>scopes.Contains(a,battle))))
            if(hardSelections.TryGetValue(scope,out var original)&&original.Room==room.RoomId&&original.Epoch==room.Generation)return original.Counts;
        return null;
    }
    private static long HardMultiplier(IReadOnlyList<DifficultyRule> rules,Dictionary<string,int> selected)
    {
        long multiplier=1;
        foreach(var rule in rules)
        {
            if(!selected.TryGetValue(rule.NativeDifficulty,out int copies)||copies<1)continue;
            var row=GameConfigManager.Instance?.GetOne(DataType.Hard,rule.NativeDifficulty);
            if(row==null||!row.TryGetValue("MaxCount",out var cap)||!int.TryParse(cap,out int maximum)||copies>maximum)continue;
            if(rule.Amount<=1)continue;
            for(int i=0;i<copies&&multiplier<int.MaxValue;i++)multiplier=Math.Min(int.MaxValue,multiplier*rule.Amount);
        }
        return multiplier;
    }
    private DifficultyRule[] CooldownDifficulties()=>hardRules.Values.Where(x=>x.Rule.Moment==DifficultyMoment.SkillCooldownMultiplier)
        .OrderBy(x=>x.Provider,StringComparer.Ordinal).ThenBy(x=>x.Rule.LocalId,StringComparer.Ordinal).Select(x=>x.Rule).ToArray();
    private int DifficultyNextSkill(ScopeRef scope,int round,int duration)
    {
        var counts=AuthorityDifficulties();
        long multiplier=counts==null?1:HardMultiplier(CooldownDifficulties(),counts);
        return (int)Math.Min(int.MaxValue,round+(long)duration*multiplier);
    }
    private void DropDifficultyScope(ScopeRef scope)
    {
        hardSelections.Remove(scope);
        foreach(var key in hardSkillSequences.Keys.Where(x=>x.Scope.Equals(scope)).ToArray())hardSkillSequences.Remove(key);
        foreach(var item in unresolvedHardSkills.Where(x=>x.Battle.Equals(scope)).ToArray())
        {unresolvedHardSkills.Remove(item);Diag.For(log, "difficulty.skill-unverified")?.Write(("skill", item.Skill), ("reason", "original-battle-ended"));}
    }
}
