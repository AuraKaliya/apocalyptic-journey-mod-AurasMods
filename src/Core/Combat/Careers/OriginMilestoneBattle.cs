using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Data.Save;
using Aura.Core.Hosting.Modules;
using HarmonyLib;
using System.Runtime.CompilerServices;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private readonly Dictionary<ScopeRef,List<(RoleTable Role, string Card, DataConfig Seal)>> issuedSeals = new();

    private sealed class RollSource
    {
        internal FightManager Fight = null!;
        internal IStatusManager Body = null!;
        internal ScriptExecutor Career = null!;
        internal RoleTable Role = null!;
        internal ScopeRef Battle;
        internal CareerMoment Kind;
        internal ScopeRef Adventure;
        internal MapManager? OriginalMap;
        internal ScriptExecutor Source=null!;
    }

    private static void IdentifyMilestoneRoll(ScriptExecutor.DiceWrapper __instance, out RollSource? __state)
    {
        __state = null;
        var proof = diceRequest;
        diceRequest = null;
        var service = CareerScriptBridge.Current;
        var fight = FightManager.Instance;
        var role = RoleTable.Instance;
        var body = FightPlayer.Instance?.Status;
        if(proof==null||!ReferenceEquals(proof.Item2,__instance)||!ReferenceEquals(scriptSource,proof.Item1)||service==null||
            role==null||role.Id!=service.scopes.LocalPlayer.Id||service.scopes.OfKind(ScopeKind.Adventure).Cast<ScopeRef?>().SingleOrDefault() is not ScopeRef adventure||
            !service.scopes.IsLive(adventure))return;
        if(service.cards.Current is not ScopeRef battle)
        {
            if(fight?.IsFake==true||MapManager.Instance==null||RoleTable.Instance!=role||!OwnedMapScript(role,proof.Item1))return;
            __state=new RollSource{Role=role,Source=proof.Item1,Adventure=adventure,OriginalMap=MapManager.Instance,Kind=CareerMoment.ValueDiceRolled};
            return;
        }
        if(fight==null||fight.IsFake||body==null||!ReferenceEquals(proof.Item1.Self,body)||role.Id!=body.InstanceId||
            role.Career?.scriptExecutor is not ScriptExecutor career||!ReferenceEquals(career.Self,body)||
            !ReferenceEquals(fight.CheckDice,__instance)&&!ReferenceEquals(fight.DefaultDice,__instance))return;
        __state=new RollSource{Fight=fight,Role=role,Body=body,Career=career,Source=proof.Item1,Adventure=adventure,Battle=battle,
            Kind=ReferenceEquals(fight.CheckDice,__instance)?CareerMoment.CheckDiceRolled:CareerMoment.ValueDiceRolled};
    }

    private static void ApplyMilestoneRoll(RollSource? __state, Dice.State __result)
    {
        var service = CareerScriptBridge.Current;
        if(__state==null||__result==null||service==null||!service.scopes.IsLive(__state.Adventure))return;
        if(__state.OriginalMap!=null)
        {
            if(ReferenceEquals(__state.Role,RoleTable.Instance)&&ReferenceEquals(MapManager.Instance,__state.OriginalMap)&&OwnedMapScript(__state.Role,__state.Source))
                service.ApplyPersonalDice(__state,__result);
            return;
        }
        if (!service.scopes.IsLive(__state.Battle) ||
            !service.cards.Current.Equals(__state.Battle) || !ReferenceEquals(__state.Role, RoleTable.Instance) ||
            !ReferenceEquals(__state.Body,FightPlayer.Instance?.Status) || !ReferenceEquals(__state.Fight,FightManager.Instance)) return;
        foreach (var d in service.declarations.Values.Where(x => x.Spec.Milestones.Count > 0)
                     .OrderBy(x => x.Provider, StringComparer.Ordinal).ThenBy(x => x.Spec.Career,StringComparer.Ordinal).ToArray())
        {
            var registration = d.Handlers.FirstOrDefault(x => x.Key.IsActive);
            if (registration.Value == null) continue;
            var actor = service.Ensure(d, __state.Career);
            var turn = new Turn(service,actor,__state.Career,__state.Kind,d.Spec.Career,0,null,registration.Key) { Roll = __result };
            try { registration.Value(turn); }
            catch (Exception e) { service.RankWarn(__state.Battle, "本源骰子　" + e.GetBaseException().Message); }
            finally { turn.Closed = true; }
        }
        service.ApplyPersonalDice(__state,__result);
    }

    [ThreadStatic] private static ScriptExecutor? scriptSource;
    [ThreadStatic] private static Tuple<ScriptExecutor, ScriptExecutor.DiceWrapper>? diceRequest;
    [ThreadStatic] private static bool readingLuaDice;
    [ThreadStatic] private static bool readingCheckDice;
    [ThreadStatic] private static RollSource? currentVictory;
    private readonly ConditionalWeakTable<Fight_Win, RollSource> victories = new();
    private static readonly System.Reflection.FieldInfo UnitInFight = AccessTools.Field(typeof(FightManager), "fightUnit");

    private static void AttachMilestoneOrigins(Harmony patches)
    {
        void Guard(System.Reflection.MethodBase method, string begin, string end) => patches.Patch(method,
            prefix: new HarmonyMethod(typeof(CareerRuleService), begin), finalizer: new HarmonyMethod(typeof(CareerRuleService), end));
        Guard(AccessTools.Method(typeof(ScriptExecutor), "RunScript", new[]{ typeof(string) }), nameof(EnterDiceScript), nameof(ExitDiceScript));
        Guard(AccessTools.Method(typeof(ScriptExecutor), "DiceCheck"), nameof(EnterDiceCheck), nameof(ExitDiceCheck));
        // The owner is available when Lua reads self.CheckDice or self.DefaultDice. Internal shuffle/target RNG reads the shared dice directly.
        var wrapper = AccessTools.TypeByName("XLua.CSObjectWrap.ScriptExecutorWrap") ?? throw new TypeLoadException("ScriptExecutorWrap");
        foreach (var name in new[]{ "CheckDice", "DefaultDice" })
        {
            Guard(AccessTools.Method(wrapper, "_g_get_" + name), nameof(EnterLuaDice), nameof(ExitLuaDice));
            patches.Patch(AccessTools.PropertyGetter(typeof(ScriptExecutor), name),
                postfix: new HarmonyMethod(typeof(CareerRuleService), nameof(OwnedDice)));
        }
        foreach (var site in new[]{AccessTools.Method(typeof(FightCardManager), "Init"),
                     AccessTools.Method(typeof(ScriptExecutor), "SetStatus",new[]{typeof(string)})})
            Guard(site, nameof(SuspendDice), nameof(ResumeDice));
        patches.Patch(AccessTools.Method(typeof(Fight_Win), "Init"), prefix: new HarmonyMethod(typeof(CareerRuleService),nameof(EnterNativeVictory)));
        Guard(AccessTools.Method(typeof(Fight_Win), "ResetStates"), nameof(EnterVictorySettlement), nameof(ExitVictorySettlement));
    }

    private sealed class DiceFrame
    {
        internal ScriptExecutor? Previous;
        internal Tuple<ScriptExecutor, ScriptExecutor.DiceWrapper>? Request;
        internal bool Check;
    }

    private static void EnterDiceScript(ScriptExecutor __instance, out DiceFrame __state)
    {
        __state = new DiceFrame { Previous = scriptSource, Request = diceRequest, Check = readingCheckDice };
        scriptSource = __instance; diceRequest = null; readingCheckDice = false;
    }
    private static void ExitDiceScript(DiceFrame __state)
    { scriptSource = __state.Previous; diceRequest = __state.Request; readingCheckDice = __state.Check; }
    private static void EnterDiceCheck(ScriptExecutor __instance, out DiceFrame __state)
    { EnterDiceScript(__instance, out __state); readingCheckDice = true; }
    private static void ExitDiceCheck(DiceFrame __state) => ExitDiceScript(__state);
    private static void EnterLuaDice(out bool __state) { __state = readingLuaDice; readingLuaDice = true; }
    private static void ExitLuaDice(bool __state) => readingLuaDice = __state;
    private static void OwnedDice(ScriptExecutor __instance, ScriptExecutor.DiceWrapper __result)
    {
        if(__result==null)return;
        if(readingLuaDice)CareerScriptBridge.Current?.RememberLuaDie(__instance,__result);
        if(readingCheckDice&&ReferenceEquals(scriptSource,__instance))diceRequest=Tuple.Create(__instance,__result);
    }
    private static void SuspendDice(out DiceFrame __state)
    { __state = new DiceFrame { Previous = scriptSource, Request = diceRequest, Check = readingCheckDice }; diceRequest = null; scriptSource = null; readingCheckDice = false; }
    private static void ResumeDice(DiceFrame __state) => ExitDiceScript(__state);

    private static void EnterNativeVictory(Fight_Win __instance)
    {
        var h = CareerScriptBridge.Current;
        var fight = FightManager.Instance;
        var role = RoleTable.Instance;
        if (h == null || fight == null || fight.IsFake || fight.fightType != FightType.Win || !ReferenceEquals(UnitInFight.GetValue(fight), __instance) || !h.cards.Current.HasValue ||
            role == null || role.Id != h.scopes.LocalPlayer.Id || FightPlayer.Instance?.Status is not IStatusManager body || role.Id != body.InstanceId) return;
        h.victories.Remove(__instance);
        h.victories.Add(__instance, new RollSource{Fight = fight, Role = role, Body = body, Battle = h.cards.Current.Value});
    }
    private static void EnterVictorySettlement(Fight_Win __instance, out RollSource? __state)
    {
        var h = CareerScriptBridge.Current;
        __state = currentVictory;
        currentVictory = h != null && h.victories.TryGetValue(__instance, out var original) && h.scopes.IsLive(original.Battle) &&
            ReferenceEquals(FightManager.Instance,original.Fight) && ReferenceEquals(FightPlayer.Instance?.Status,original.Body) ? original : null;
        h?.victories.Remove(__instance);
    }
    private static void ExitVictorySettlement(RollSource? __state) => currentVictory = __state;

    private sealed class OpeningStep
    {
        internal RoleTable Role = null!;
        internal IStatusManager Body = null!;
        internal DataConfig Item = null!;
        internal Active Actor = null!;
        internal SessionAccess Issuer = null!;
        internal FightManager Fight = null!;
        internal string Blessing = "", Room = "";
        internal long Generation;
        internal Action<IOriginBlessingTurn>? Apply;
    }
    private readonly Dictionary<(ScopeRef Scope, string Step), OpeningStep> pendingOpenings = new();
    private void ApplyMilestoneOpenings()
    {
        foreach (var pair in pendingOpenings.Where(p => p.Value.Apply != null).ToArray())
        {
            var job = pair.Value;
            var room = network.CurrentMembership;
            if (room.RoomId != job.Room || room.Generation != job.Generation || !job.Issuer.IsActive || !scopes.IsLive(pair.Key.Scope) ||
                !cards.Current.Equals(pair.Key.Scope) || !Live(job.Actor) || !ReferenceEquals(FightManager.Instance,job.Fight) ||
                !ReferenceEquals(FightPlayer.Instance?.Status,job.Body) || !ReferenceEquals(RoleTable.Instance,job.Role) ||
                !job.Role.blessingConfigs.Any(b=>ReferenceEquals(b,job.Item)) ||
                job.Fight.fightType == FightType.None || job.Fight.fightType == FightType.Win || job.Fight.fightType == FightType.Loss || job.Fight.fightType == FightType.Escape)
            { job.Apply = null; continue; }
            var window = new Turn(this,job.Actor,job.Actor.Executor,CareerMoment.BattleOpened,job.Blessing,0,null,job.Issuer);
            try
            {
                if (!window.HasActiveMilestone(job.Blessing)) continue;
                var work = job.Apply; job.Apply = null; work!(window);
            }
            catch (Exception e) { RankWarn(pair.Key.Scope,"本源开战步骤　" + e.GetBaseException().Message); }
            finally { window.Closed = true; }
        }
    }

    private void RemoveTemporarySeals(ScopeRef scope)
    {
        if (!issuedSeals.Remove(scope, out var grants)) return;
        foreach (var item in grants)
            if (item.Role.enchasedDict.TryGetValue(item.Card, out var current) && ReferenceEquals(current, item.Seal) &&
                !item.Role.cardList.Concat(item.Role.UnCardList).Any(c => c.InstanceID == item.Card))
                item.Role.enchasedDict.Remove(item.Card);
    }

    private sealed partial class Turn : IOriginBlessingTurn
    {
        internal Dice.State? Roll;
        public int RolledValue { get { CheckRead(); return (Roll ?? throw new InvalidOperationException("当前位置没有原生掷骰结果。")).Value; } }
        public int RolledBonus { get { CheckRead(); return (Roll ?? throw new InvalidOperationException("当前位置没有原生掷骰结果。")).Bonus; } }
        public void SetRoll(int value, int bonus)
        {
            Check();
            if (Roll == null) throw new InvalidOperationException("当前位置没有原生掷骰结果。");
            new Dice.State(value, bonus).CopyTo(Roll);
        }

        public void AtMilestoneOpening(string blessing, string step, Action<IOriginBlessingTurn> apply)
        {
            Check();
            if (Moment != CareerMoment.BattleOpened || !ValidId(step) || apply == null || active.Battle == null) return;
            var spec = active.Rule.Spec.Milestones.FirstOrDefault(m => m.Blessing == blessing);
            var role = RoleTable.Instance;
            if (spec == null || role == null || role.Id != Player.Id || !role.VarsMap.TryGetValue(spec.Attribute,out var score) ||
                score < spec.Minimum || !role.ExtraordinaryBlessings.Contains(blessing) || FightManager.Instance?.IsFake != false) return;
            var original = OriginalBlessings(role,blessing);
            if (original.Length != 1) return;
            var room = host.network.CurrentMembership;
            var id = RankHash(active.Rule.Provider,active.Rule.Spec.Career,Player.Id,blessing,step,original[0].InstanceID);
            if (host.pendingOpenings.TryAdd((Battle,id),new OpeningStep { Role = role, Body = executor.Self, Item = original[0], Actor = active,
                Issuer = source, Fight = FightManager.Instance, Room = room.RoomId, Generation = room.Generation, Blessing = blessing, Apply = apply }))
                host.ApplyMilestoneOpenings();
        }

        public bool HasActiveMilestone(string blessing)
        {
            CheckRead();
            var rule = active.Rule.Spec.Milestones.FirstOrDefault(x => x.Blessing == blessing);
            var role = RoleTable.Instance;
            if (rule == null || role == null || role.Id != Player.Id || FightManager.Instance?.IsFake != false ||
                !role.VarsMap.TryGetValue(rule.Attribute,out int value) || value < rule.Minimum ||
                !ReferenceEquals(executor.Self, FightPlayer.Instance?.Status) || executor.Self.InstanceId != role.Id) return false;
            var scopes = host.scopes.OfKind(ScopeKind.Adventure);
            if (scopes.Count != 1) return false;
            string key = MilestoneKey + RankHash(role.Id, active.Rule.Provider, blessing);
            Grant? grant = null;
            if (host.IsFieldAuthority && host.verifiedMilestones.TryGetValue((scopes[0],key),out string json))
            {
                var save = GameSaveManager.GetNowSave();
                if (save != null) grant = ReadGrant(json,key,WalletNative.SaveId(save),role.Id);
            }
            else if (host.ownMilestones.TryGetValue(scopes[0],out var items)) items.TryGetValue(key,out grant);
            return grant != null && !grant.Retired && MatchesGrant(role,grant);
        }

        public void GiveEnchantedCard(string card, string enchantment, params string[] tags)
        {
            Check();
            var role = RoleTable.Instance;
            var ui = UIManager.Instance?.GetUI<FightUI>("FightUI");
            if (role == null || role.Id != Player.Id || ui == null || !ValidId(card) || !ValidId(enchantment) ||
                tags == null || tags.Any(t => !ValidId(t)) || GameConfigManager.Instance.GetTable(DataType.Card)?.GetOneById(card) == null ||
                GameConfigManager.Instance.GetTable(DataType.EnchTag)?.GetOneById(enchantment) == null)
                throw new InvalidOperationException("原角色、卡牌或火漆原件不可用。");
            var original = new DataConfig(card,DataType.Card);
            var seal = new DataConfig(enchantment,DataType.EnchTag);
            original.Vars.TryGetValue("Tag",out string prior);
            var originalTags = (prior ?? "").Split(new[]{'|',',','，',' ',';','；'},StringSplitOptions.RemoveEmptyEntries);
            original.Vars["Tag"] = string.Join("|",originalTags.Concat(tags).Distinct(StringComparer.Ordinal));
            role.enchasedDict.Add(original.InstanceID,seal);
            var scope = Battle;
            if (!host.issuedSeals.TryGetValue(scope,out var inventory)) host.issuedSeals[scope] = inventory = new();
            inventory.Add((role,original.InstanceID,seal));
            // The normal native entry includes configured overflow policies. It can move this exact card to a pile.
            ui.CreateCardItem(original);
        }

        public void RestoreVictoryHealth()
        {
            Check();
            var role = RoleTable.Instance;
            var body = executor.Self;
            if (Moment != CareerMoment.Victory || currentVictory == null || !currentVictory.Battle.Equals(Battle) ||
                !ReferenceEquals(currentVictory.Fight, FightManager.Instance) || !ReferenceEquals(currentVictory.Role, role) ||
                !ReferenceEquals(currentVictory.Body,body) || role == null || role.Id != Player.Id ||
                !ReferenceEquals(FightPlayer.Instance?.Status, body) || body.InstanceId != role.Id || body.MaxHp <= 0 ||
                FightManager.Instance == null || FightManager.Instance.IsFake) return;
            body.CurHp = body.MaxHp;
            body.UpdateStatus(true);
            role.San = role.MaxSan;
            GameSaveManager.UpdateRoles(role);
        }
    }
}
