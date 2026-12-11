using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Data.Save;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class HardEntry
    {
        internal DifficultyRule Rule = null!;
        internal string Provider = "";
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders = new();
    }
    private sealed class HardUse
    {
        internal HardEntry Entry = null!;
        internal int Count;
        internal Dictionary<string,string>? Buff;
        internal string BuffSource="";
    }
    private readonly Dictionary<(string Provider, string LocalId),HardEntry> hardRules = new();
    private long hardVersion;
    private const string DifficultyPatch = "Aura.Core.NativeDifficulties";
    private Harmony? hardHooks;
    internal IDifficultyApi BindDifficulties(SessionAccess owner) => new Difficulties(this,owner);

    private sealed partial class Difficulties : IDifficultyApi,IBoundaryDifficultyApi
    {
        private readonly CareerRuleService service;
        private readonly SessionAccess owner;
        internal Difficulties(CareerRuleService service,SessionAccess owner){this.service=service;this.owner=owner;}
        public Result<Revision> Register(DifficultyRule rule)=>service.SetDifficulty(owner,rule,null);
        public Result<Revision> Update(DifficultyRule rule,Revision expected)=>service.SetDifficulty(owner,rule,expected);
        public Result<Unit> Withdraw(string localId,Revision expected)
        {
            var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
            if(!service.hardRules.TryGetValue((owner.Provider.Value,localId),out var old)||!old.Holders.Contains(owner))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"This module does not hold the difficulty declaration.");
            if(old.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The difficulty declaration changed.");
            old.Holders.Remove(owner);
            if(old.Holders.Count==0){service.hardRules.Remove((owner.Provider.Value,localId));service.RefreshHardPlayerRules();}
            return Result<Unit>.Success(Unit.Value);
        }
    }
    private Result<Revision> SetDifficulty(SessionAccess owner,DifficultyRule rule,Revision? expected)
    {
        var ok=owner.CheckControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
        if(rule==null||!ValidId(rule.LocalId)||!ValidId(rule.NativeDifficulty)||rule.Amount<1||rule.Amount>10000||
            !Enum.IsDefined(typeof(DifficultyMoment),rule.Moment)||
            (rule.Moment==DifficultyMoment.PriorBattlesHealthLoss?
                rule.PercentageLimit<1||rule.PercentageLimit>100||rule.LegacyCounter!=null&&(!ValidId(rule.LegacyCounter)||!rule.LegacyCounter.StartsWith(owner.Provider.Value+"_",StringComparison.Ordinal)):
                rule.PercentageLimit!=0||rule.LegacyCounter!=null)||
            (rule.Moment==DifficultyMoment.EnemySpawnBuff||rule.Moment==DifficultyMoment.EnemyActionBuff||rule.Moment==DifficultyMoment.BattleOpeningField?!ValidId(rule.Buff):rule.Buff!=null))
            return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"Invalid native difficulty, effect or amount.");
        var key=(owner.Provider.Value,rule.LocalId);
        hardRules.TryGetValue(key,out var old);
        if(expected.HasValue&&(old==null||!old.Holders.Contains(owner)||expected.Value.Value!=old.Revision))
            return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"The native difficulty registration changed.");
        bool same=old!=null&&old.Rule.NativeDifficulty==rule.NativeDifficulty&&old.Rule.Buff==rule.Buff&&old.Rule.PercentageLimit==rule.PercentageLimit&&old.Rule.LegacyCounter==rule.LegacyCounter&&
            old.Rule.Amount==rule.Amount&&old.Rule.Moment==rule.Moment;
        if(old!=null&&!same&&!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"The difficulty already has a different declaration.");
        if(!same)
        {
            var replacement=new HardEntry{Rule=rule,Provider=owner.Provider.Value,Revision=++hardVersion};
            if(old!=null)replacement.Holders.UnionWith(old.Holders);
            hardRules[key]=replacement;old=replacement;
        }
        if(old!.Holders.Add(owner))owner.OnClose(()=>{
            if(hardRules.TryGetValue(key,out var live)&&live.Holders.Remove(owner)&&live.Holders.Count==0)
            {hardRules.Remove(key);RefreshHardPlayerRules();}
        });
        if(!same)RefreshHardPlayerRules();
        return Result<Revision>.Success(new Revision(old.Revision));
    }

    private HardUse[] CaptureDifficulties(DifficultyMoment moment)
    {
        var saved=AuthorityDifficulties();
        if(saved==null||saved.Count==0)return Array.Empty<HardUse>();
        var result=new List<HardUse>();
        foreach(var entry in hardRules.Values.Where(e=>e.Rule.Moment==moment).OrderBy(e=>e.Provider,StringComparer.Ordinal).ThenBy(e=>e.Rule.LocalId,StringComparer.Ordinal))
        {
            string id=entry.Rule.NativeDifficulty;
            if(!saved.TryGetValue(id,out int count)||count<1)continue;
            var row=GameConfigManager.Instance?.GetOne(DataType.Hard,id);
            if(row==null||!row.TryGetValue("MaxCount",out var cap)||!int.TryParse(cap,out int maximum)||count>maximum)
            {Diag.For(log, "difficulty.selection-unavailable")?.Write(("hard", id));continue;}
            var buff=entry.Rule.Buff==null?null:GameConfigManager.Instance?.GetOne(DataType.Buff,entry.Rule.Buff);
            if(entry.Rule.Buff!=null&&(buff==null||!buff.TryGetValue("Id",out var actual)||actual!=entry.Rule.Buff))
            {Diag.For(log, "difficulty.buff-unavailable")?.Write(("hard", id), ("buff", entry.Rule.Buff));continue;}
            result.Add(new HardUse{Entry=entry,Count=count,Buff=buff,BuffSource=buff==null?"":HardRowSignature(buff)});
        }
        return result.ToArray();
    }
    private static string HardRowSignature(IEnumerable<KeyValuePair<string,string>> row)=>Aura.Foundation.Storage.AtomicFileStore.Key(
        Newtonsoft.Json.JsonConvert.SerializeObject(row.OrderBy(pair=>pair.Key,StringComparer.Ordinal).Select(pair=>new[]{pair.Key,pair.Value})));

    private void AttachDifficulties()
    {
        AttachDifficultySelection();
        AttachOpeningLoss();
        scopes.Changed+=OpenDifficultyField;
        hardHooks=new Harmony(DifficultyPatch);
        AttachBoundaryDifficulties(hardHooks);
        AttachGaze(hardHooks);
        hardHooks.Patch(AccessTools.Method(typeof(RoleTable),"OnPropertyChanged"),prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(ObserveOriginalLoss)));
        AttachPersonalDifficulties(hardHooks);
        hardHooks.Patch(AccessTools.Method(typeof(EnemyManager),nameof(EnemyManager.AddEnemy)),
            prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(OpeningHardEnemy)),postfix:new HarmonyMethod(typeof(CareerRuleService),nameof(OpenedHardEnemy)));
        hardHooks.Patch(AccessTools.Method(typeof(OtherObj),nameof(OtherObj.DoOneAction)),
            prefix:new HarmonyMethod(typeof(CareerRuleService),nameof(StartingHardAction)),postfix:new HarmonyMethod(typeof(CareerRuleService),nameof(FinishedHardAction)));
    }
    private void CloseDifficulties()
    {
        cards.OriginalPricesAvailable=null;
        CloseGaze();
        CloseBoundaryDifficulties();
        CloseOpeningLoss();
        scopes.Changed-=OpenDifficultyField;originalDifficultyFields.Clear();
        foreach(var scope in personalDifficulties.Keys.ToArray())DropPersonalDifficulties(scope);
        hardHooks?.UnpatchAll(DifficultyPatch);hardSelectionWire?.Dispose();hardSelections.Clear();unresolvedHardSkills.Clear();hardRules.Clear();
    }
    private sealed class EnemyDecision
    {
        internal CareerRuleService Service=null!;
        internal FightManager Fight=null!;
        internal EnemyManager Enemies=null!;
        internal object Epoch=null!;
        internal HardUse[] Uses=Array.Empty<HardUse>();
        internal Enemy? Actor;
        internal StatusManager? Status;
    }
    private static EnemyDecision? HardEnemies(DifficultyMoment moment,EnemyManager? manager)
    {
        var service=CareerScriptBridge.Current;var fight=FightManager.Instance;
        if(service==null||service.hardRules.Count==0||fight==null||fight.IsFake||fight.TempVarsMap==null||
            manager==null||!ReferenceEquals(fight.enemyManager,manager)||PlayerManager.Instance==null||!PlayerManager.Instance.isServer||
            fight.fightType==FightType.Win||fight.fightType==FightType.Loss||fight.fightType==FightType.Escape)return null;
        var uses=service.CaptureDifficulties(moment);
        return uses.Length==0?null:new EnemyDecision{Service=service,Fight=fight,Enemies=manager,Epoch=fight.TempVarsMap,Uses=uses};
    }
    private static void OpeningHardEnemy(EnemyManager __instance,out EnemyDecision? __state)
    {__state=null;try{__state=HardEnemies(DifficultyMoment.EnemySpawnBuff,__instance);}catch(Exception e){Diag.For(CareerScriptBridge.Current?.log, "difficulty.spawn-unavailable")?.Write(("reason", e.GetType().Name));}}
    private static void OpenedHardEnemy(EnemyManager __instance,string __result,EnemyDecision? __state)
    {
        if(__state==null||string.IsNullOrEmpty(__result))return;
        try
        {
            var all=__instance.enemyList.Where(e=>e!=null&&e.Status?.InstanceId==__result).ToArray();
            if(all.Length==1)WriteHardBuffs(__state,all[0],all[0].Status as StatusManager);
        }
        catch(Exception e){Diag.For(__state.Service.log, "difficulty.spawn-unavailable")?.Write(("reason", e.GetType().Name));}
    }
    private static void StartingHardAction(OtherObj __instance,out EnemyDecision? __state)
    {
        __state=null;
        try
        {
            if(__instance is not Enemy enemy||enemy.Status is not StatusManager status)return;
            var state=HardEnemies(DifficultyMoment.EnemyActionBuff,EnemyManager.Instance);
            if(state==null||!state.Service.cards.Current.HasValue||!state.Enemies.enemyList.Contains(enemy)||state.Fight.fightType==FightType.None)return;
            state.Actor=enemy;state.Status=status;__state=state;
        }
        catch(Exception e){Diag.For(CareerScriptBridge.Current?.log, "difficulty.action-unavailable")?.Write(("reason", e.GetType().Name));}
    }
    private static void FinishedHardAction(bool __result,EnemyDecision? __state)
    {if(__result&&__state?.Actor!=null&&__state.Status?.state==IStatusManager.State.Default)WriteHardBuffs(__state,__state.Actor,__state.Status);}
    private static void WriteHardBuffs(EnemyDecision action,Enemy enemy,StatusManager? status)
    {
        foreach(var use in action.Uses)
        {
            try
            {
                var fight=action.Fight;string buff=use.Entry.Rule.Buff!;
                if(!ReferenceEquals(fight,FightManager.Instance)||fight.IsFake||!ReferenceEquals(action.Epoch,fight.TempVarsMap)||
                    fight.fightType==FightType.Win||fight.fightType==FightType.Escape||fight.fightType==FightType.Loss||
                    !ReferenceEquals(fight.enemyManager,action.Enemies)||!action.Enemies.enemyList.Contains(enemy)||
                    status==null||!ReferenceEquals(enemy.Status,status)||!Living(fight,status)||!action.Service.IsLocalBuffOwner(status))return;
                var source=GameConfigManager.Instance?.GetOne(DataType.Buff,buff);
                if(source==null||!ReferenceEquals(use.Buff,source)||use.BuffSource!=HardRowSignature(source))
                {Diag.For(action.Service.log, "difficulty.enemy-buff-unavailable")?.Write(("hard", use.Entry.Rule.NativeDifficulty), ("reason", "source-changed"));continue;}
                int before=status.GetBuff(buff)?.buffConfig.Level??0;
                int input=(int)Math.Min(int.MaxValue,(long)use.Entry.Rule.Amount*use.Count);
                status.AddBuff(buff,input);
                int after=status.GetBuff(buff)?.buffConfig.Level??0;
                Diag.For(action.Service.log, "difficulty.enemy-buff")?.Write(
                    ("hard", use.Entry.Rule.NativeDifficulty), ("unit", status.InstanceId), ("buff", buff),
                    ("requested", input), ("before", before), ("after", after));
            }
            catch(Exception error){Diag.For(action.Service.log, "difficulty.enemy-buff-unavailable")?.Write(
                ("hard", use.Entry.Rule.NativeDifficulty), ("reason", error.GetType().Name));}
        }
    }
}
