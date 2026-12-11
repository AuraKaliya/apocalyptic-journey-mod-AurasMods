using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    internal sealed class DifficultySkill
    {
        internal Dictionary<string,int> OriginalTimes=null!;
        internal int Before;
        internal int Primary;
        internal long? Multiplier;
        internal DifficultyRule[] Rules=Array.Empty<DifficultyRule>();
        internal FightManager Fight=null!;
        internal object EpochOfFight=null!, NativeTurn=null!;
        internal long Sequence;
        internal string Room="";
        internal long Epoch;
        internal bool Consumed;
    }
    private readonly List<FormSkillUse> unresolvedHardSkills=new();
    private readonly Dictionary<(ScopeRef Scope,string Actor,string Career,string Skill),long> hardSkillSequences=new();
    private static bool RealSkillFight(FightManager? fight)=>fight!=null&&!fight.IsFake&&fight.TempVarsMap!=null&&
        fight.fightType!=FightType.None&&fight.fightType!=FightType.Win&&fight.fightType!=FightType.Loss&&fight.fightType!=FightType.Escape;
    private DifficultySkill? FreezeDifficultySkill(ScopeRef battle,RoleTable role,string skill)
    {
        var fight=FightManager.Instance;
        if(!RealSkillFight(fight)||!cards.Current.Equals(battle)||!ReferenceEquals(role,RoleTable.Instance)||role.SkillTime==null||
            role.Id!=scopes.LocalPlayer.Id||FightPlayer.Instance?.Status is not StatusManager body||!Living(fight,body)||
            body.InstanceId!=role.Id||NativeTurn.GetValue(fight) is not object nativeTurn)return null;
        string career=CareerId(role.Career);
        var key=(battle,role.Id,career,skill);
        if(hardRules.Count==0&&!hardSkillSequences.ContainsKey(key))return null;
        hardSkillSequences.TryGetValue(key,out long prior);long serial=checked(prior+1);hardSkillSequences[key]=serial;
        var rules=CooldownDifficulties();if(rules.Length==0)return null;
        var counts=CurrentDifficulties(battle);var room=network.CurrentMembership;
        return new DifficultySkill{OriginalTimes=role.SkillTime,Rules=rules,Room=room.RoomId,Epoch=room.Generation,
            Fight=fight,EpochOfFight=fight.TempVarsMap,NativeTurn=nativeTurn,Sequence=serial,
            Multiplier=counts==null?null:HardMultiplier(rules,counts),
            Before=role.SkillTime.TryGetValue(skill,out var cooldown)?cooldown:0};
    }
    private void ResolveDifficultySkill(FormSkillUse use)
    {
        var original=use.Difficulty;
        if(original==null||original.Consumed)return;
        original.Consumed=true;
        if(!CurrentHardSkill(use,original)){UnverifiedSkill(use,"original-execution-ended");return;}
        if(!original.OriginalTimes.TryGetValue(use.Skill,out var primary)||primary<=0||primary<=original.Before)return;
        original.Primary=primary;
        if(!original.Multiplier.HasValue){unresolvedHardSkills.Add(use);return;}
        ApplyDifficultySkill(use,original,original.Multiplier.Value);
    }
    private void SettleDifficultySkills()
    {
        var room=network.CurrentMembership;
        foreach(var use in unresolvedHardSkills.ToArray())
        {
            var original=use.Difficulty!;
            if(!CurrentHardSkill(use,original)||original.Room!=room.RoomId||original.Epoch!=room.Generation)
            {unresolvedHardSkills.Remove(use);UnverifiedSkill(use,"original-execution-ended");continue;}
            var selected=CurrentDifficulties(use.Battle);if(selected==null)continue;
            unresolvedHardSkills.Remove(use);
            ApplyDifficultySkill(use,original,HardMultiplier(original.Rules,selected));
        }
    }
    private bool CurrentHardSkill(FormSkillUse use,DifficultySkill held)
    {
        var live=FightManager.Instance;
        return scopes.IsLive(use.Battle)&&cards.Current.Equals(use.Battle)&&RealSkillFight(live)&&ReferenceEquals(live,held.Fight)&&
            ReferenceEquals(live.TempVarsMap,held.EpochOfFight)&&ReferenceEquals(NativeTurn.GetValue(live),held.NativeTurn)&&
            TurnNumber(use.Battle)==use.Round&&ReferenceEquals(use.Role,RoleTable.Instance)&&ReferenceEquals(use.Body,FightPlayer.Instance?.Status)&&
            Living(live,use.Body)&&use.RoleReset==formRoleReset&&use.Actor==scopes.LocalPlayer.Id&&
            hardSkillSequences.TryGetValue((use.Battle,use.Actor,use.Career,use.Skill),out var serial)&&serial==held.Sequence;
    }
    private void UnverifiedSkill(FormSkillUse use,string reason)=>Diag.For(log, "difficulty.skill-unverified")?.Write(
        ("battle", use.Battle.InstanceId), ("player", use.Actor), ("skill", use.Skill),
        ("action", use.Difficulty?.Sequence), ("reason", reason));
    private void ApplyDifficultySkill(FormSkillUse use,DifficultySkill original,long multiplier)
    {
        if(multiplier<=1)return;
        if(!ReferenceEquals(original.OriginalTimes,use.Role.SkillTime) && !(personalForm is FormSession form&&
            ReferenceEquals(form.Role,use.Role)&&ReferenceEquals(form.Body,use.Body)&&form.Faces.TryGetValue(use.Career,out var face)&&
            ReferenceEquals(face.Times,original.OriginalTimes)))return;
        if(!original.OriginalTimes.TryGetValue(use.Skill,out int actual)||actual!=original.Primary)
        {Diag.For(log, "difficulty.skill-unverified")?.Write(("skill", use.Skill), ("reason", "cooldown-changed-after-original"));return;}
        int after=(int)Math.Min(int.MaxValue,actual*multiplier);
        original.OriginalTimes[use.Skill]=after;
        if(ReferenceEquals(original.OriginalTimes,use.Role.SkillTime)&&use.Role.Career?.scriptExecutor is ScriptExecutor visible)
            visible.UpdateSkillTime();
        Diag.For(log, "difficulty.skill-cooldown")?.Write(
            ("player", use.Actor), ("battle", use.Battle.InstanceId), ("action", original.Sequence),
            ("skill", use.Skill), ("before", original.Before), ("original", actual),
            ("after", after));
    }
}
