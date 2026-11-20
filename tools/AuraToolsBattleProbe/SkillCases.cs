using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using HarmonyLib;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator RunSkillCase()
    {
        if (Kind is "ordinary-release" or "ordinary-release-evergreen" or "ordinary-release-card-3")
        {
            var fixture = OrdinaryReleaseFixture.Resolve(Kind == "ordinary-release-evergreen"
                ? OrdinaryReleaseFixture.EvergreenLevel : OrdinaryReleaseFixture.BaselineLevel,
                Kind == "ordinary-release-card-3" ? OrdinaryReleaseFixture.DrawCardVariant : null);
            var accountSync = new Harmony("AuraToolsBattleProbe.IsolatedSteamAchievements");
            var unlock = typeof(AchievementRuntimeService).GetMethod("UnlockSteamAchievement", All)!;
            accountSync.Patch(unlock, prefix: new HarmonyMethod(typeof(Probe), nameof(SuppressExternalAchievementWrite)));
            details["externalAchievementWritesDisabled"] = true;
            try
            {
                ConfigureActionFixture();
                Application.targetFrameRate = 12;
                yield return Bootstrap(permanentDeck: fixture.PermanentDeck);
                level = fixture.Level;
                yield return Battle();
                yield return OrdinaryReleaseCase(fixture);
            }
            finally { accountSync.Unpatch(unlock, HarmonyPatchType.Prefix, accountSync.Id); }
            yield break;
        }
        if (Kind == "adventure")
        {
            ConfigureActionFixture();
            Application.targetFrameRate = 15;
            yield return Bootstrap();
            yield return Battle();
            yield return AdventureCase();
            yield break;
        }
        var career = Kind == "action" ? "career_9" : Kind == "blessing" ? "career_7" : Kind == "form" ? "career_2" : Kind == "popularity" ? "career_17" : Kind == "primitives" || Kind == "difficulty" || Kind == "numbers" || Kind == "buff" || Kind == "targets" || Kind == "vitals" || Kind == "end" ? "career_1" : throw new InvalidOperationException("Unknown skill probe: " + Kind);
        if (Kind == "action" || Kind == "buff") ConfigureActionFixture();
        yield return Bootstrap(career);
        var popularityBeforeBattle = SpecialInt("popularity");
        yield return Battle();
        using var trace = new NativeProgramTrace();
        if (Kind == "action") yield return ActionCase();
        else if (Kind == "blessing") yield return BlessingCase(trace);
        else if (Kind == "form") yield return FormCase(trace);
        else if (Kind == "popularity") yield return PopularityCase(trace, popularityBeforeBattle);
        else if (Kind == "difficulty") yield return DifficultyCase();
        else if (Kind == "numbers") yield return NumberCase();
        else if (Kind == "buff") yield return BuffCase();
        else if (Kind == "targets") yield return TargetCase();
        else if (Kind == "vitals") yield return VitalCase();
        else if (Kind == "end") yield return BattleEndCase();
        else yield return PrimitiveCase();
        Check(!trace.Overflow && trace.Error == null, "native program observer completed");
        details["nativeProgramOrder"] = trace.Entries.ToArray();
    }

    private static bool SuppressExternalAchievementWrite() => false;

    private IEnumerator BlessingCase(NativeProgramTrace trace)
    {
        var skill = Skill("careercard_9");
        var original = Capture("conversion-before");
        var cooldown = RoleTable.Instance.SkillTime["careercard_9"];
        var permanentCount = RoleTable.Instance.cardList.Count;
        skill.TrueUse(); yield return Choice();
        var choice = Capture("conversion-choice");
        Check(choice.Snapshot.Frames.Single().Program.Contains("careercard_9") && RoleTable.Instance.SkillTime["careercard_9"] == CardConversionRules.BeginCooldown(true, cooldown), "conversion choice retains paid cooldown");
        UIManager.Instance.GetUI<DeckUI>("DeckUI").Close(); yield return Stable();
        Check(RoleTable.Instance.SkillTime["careercard_9"] == cooldown && RoleTable.Instance.cardList.Count == permanentCount, "conversion cancellation refunds only its cooldown");
        var before = Capture("conversion-retry");
        skill.TrueUse(); yield return Choice();
        var picked = UIManager.Instance.GetUI<DeckUI>("DeckUI").GetComponentsInChildren<DisplayCard>().First(x => x.dataConfig != null && x.gameObject.activeInHierarchy);
        var card = picked.dataConfig;
        var selected = CardId(before.Snapshot, card.InstanceID);
        long[] Zone(CardZoneKind kind) => before.Snapshot.Zones.Single(x => x.Kind == kind).Cards.ToArray();
        var metadata = before.Snapshot.Entities.Where(x => x.Kind == EntityKind.Card).Select(x =>
        {
            var definition = before.Document.Definitions[x.Definition].Data;
            return new ConversionCard(x.Id, definition["Id"], x.Fields["vars/InstanceID"].AsText(),
                Number(definition, "Expend"), Number(definition, "Rarity", 1), x.Fields.TryGetValue("vars/Tag", out var tag) && tag.AsText().Contains("Eternal"));
        }).ToArray();
        var expected = CardConversionRules.Resolve(new SelectionPrompt(1, Zone(CardZoneKind.Draw), 1, 1, false, true), selected, metadata,
            Zone(CardZoneKind.PermanentDeck), Zone(CardZoneKind.Reserve), Zone(CardZoneKind.Draw), Zone(CardZoneKind.Discard), Zone(CardZoneKind.Hand), Zone(CardZoneKind.InPlay));
        var oldBlessings = RoleTable.Instance.blessingConfigs.Count(x => x.data["Id"] == expected.Blessing);
        var traceStart = trace.Entries.Count;
        picked.GetComponentInParent<Michsky.MUIP.ButtonManager>().onClick.Invoke(); yield return Stable();
        var after = Capture("conversion-confirmed");
        Check(after.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.PermanentDeck).Cards.SequenceEqual(expected.Permanent) &&
            after.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.SequenceEqual(expected.Draw) &&
            after.Snapshot.Zones.Single(x => x.Kind == CardZoneKind.Discard).Cards.SequenceEqual(expected.Discard) &&
            RoleTable.Instance.blessingConfigs.Count(x => x.data["Id"] == expected.Blessing) == oldBlessings + 1,
            "conversion removes the instance and adds a persistent blessing");
        var actualOrder = trace.Entries.Skip(traceStart).Where(x => expected.ProgramOrder.Contains(x)).ToArray();
        Check(actualOrder.SequenceEqual(expected.ProgramOrder), "blessing OwnScript precedes explicit FightScript");
        details["convertedBlessing"] = expected.Blessing;
        var persistentIds = RoleTable.Instance.cardList.Select(x => x.InstanceID).ToArray();
        yield return ExitCurrentBattle(); yield return Battle();
        Capture("conversion-next-battle");
        Check(RoleTable.Instance.cardList.Select(x => x.InstanceID).SequenceEqual(persistentIds) &&
            RoleTable.Instance.blessingConfigs.Count(x => x.data["Id"] == expected.Blessing) == oldBlessings + 1,
            "converted deck and blessing persist into next battle");
    }

    private IEnumerator FormCase(NativeProgramTrace trace)
    {
        RoleTable.Instance.SpecialVarMap["DoomPower"] = "7";
        var doom = FightPlayer.Instance.Status.GetBuff("buff_DoomPower"); if (doom != null) doom.buffConfig.Level = 7;
        var before = Capture("form-before");
        var expected = FormProjection(before).Enter();
        Skill("careercard_3").TrueUse();
        yield return Until(() => FightPlayer.Instance.Id == "career_4", "native form switch"); yield return Stable();
        var entered = Capture("form-entered");
        var actual = FormProjection(entered);
        Check(actual.CombatCareer == expected.CombatCareer && actual.OriginalCareer == expected.OriginalCareer && actual.Strength == expected.Strength &&
            actual.Perceive == expected.Perceive && actual.CapturedIncrement == 7 && actual.Cooldown == expected.Cooldown, "form keeps original identity and captured increment");
        RoleTable.Instance.SpecialVarMap["DoomPower"] = "19"; if (doom != null) doom.buffConfig.Level = 19;
        expected = expected.WithDoomPower(19).Clear();
        var buff = (BuffItem)FightPlayer.Instance.Status.GetBuff("SpecialBuff_CalamityIncarnates");
        var clearStart = trace.Entries.Count;
        buff.ClearBuff(); buff.ClearBuff();
        yield return Until(() => FightPlayer.Instance.Id == "career_2", "native form clear"); yield return Stable();
        var cleared = FormProjection(Capture("form-cleared"));
        Check(cleared.Strength == expected.Strength && cleared.Perceive == expected.Perceive && cleared.DoomPower == 19 && cleared.CapturedIncrement == null &&
            trace.Entries.Skip(clearStart).Count(x => x == "SpecialBuff_CalamityIncarnates/ClearScript") == 1, "form clear uses saved increment exactly once");
        yield return ExitCurrentBattle(); yield return Battle();
        var next = FormProjection(Capture("form-next-battle"));
        Check(next.CombatCareer == "career_2" && next.CapturedIncrement == null && next.Strength == RoleTable.Instance.VarsMap["Strength"] &&
            next.Perceive == RoleTable.Instance.VarsMap["Perceive"] && next.DoomPower == 19, "form temporary growth clears while adventure growth persists");
    }

    private IEnumerator PopularityCase(NativeProgramTrace trace, int previousPopularity)
    {
        var skill = Skill("careercard_23");
        var before = Capture("popularity-before");
        var projection = new PopularityProjection(previousPopularity, 0, false).BeginBattle().StartRound();
        Check(SpecialInt("popularity") == projection.Popularity && Number(skill.Vars, "IdolPopularitySpendCount") == 0, "popularity battle start and first round initialization");
        Check(projection.TrySpend(out var paid), "popularity first action is affordable");
        skill.TrueUse(); yield return Choice();
        var pending = Capture("popularity-choice");
        Check(pending.Snapshot.Frames.Single().Program.Contains("AddCardByDeck") && pending.Snapshot.Frames.Single().Prompt!.Candidates.Count == 4 &&
            SpecialInt("popularity") == paid.Popularity && Number(skill.Vars, "IdolPopularitySpendCount") == paid.Uses, "popularity payment precedes generated choices");
        UIManager.Instance.GetUI<DeckUI>("DeckUI").Close(); yield return Stable();
        skill.DataUpdate();
        Check(SpecialInt("popularity") == paid.CancelSelection().Popularity && Number(skill.Vars, "IdolPopularitySpendCount") == paid.Uses &&
            Number(skill.Vars, "DesVal1") == paid.NextCost, "popularity cancellation and UI refresh preserve paid count");
        Check(!skill.TryUse(), "unaffordable popularity action is rejected");
        // Controlled resource injection, followed by the normal spend/choice/create path.
        RoleTable.Instance.SpecialVarMap["popularity"] = "30";
        FightPlayer.Instance.Status.GetBuff("buff_popularity").buffConfig.Level = 30;
        projection = new PopularityProjection(30, paid.Uses, false);
        projection.TrySpend(out paid);
        var traceStart = trace.Entries.Count;
        skill.TrueUse(); yield return Choice();
        var selection = Capture("popularity-retry-choice");
        var menu = UIManager.Instance.GetUI<DeckUI>("DeckUI");
        var picked = menu.GetComponentsInChildren<DisplayCard>().First(x => x.dataConfig != null && x.gameObject.activeInHierarchy);
        var selectedConfig = picked.dataConfig;
        var selected = CardId(selection.Snapshot, selectedConfig.InstanceID);
        var zoneExpected = selection.DeckRetrieval().Resume(selection.Snapshot.Frames.Single().Prompt!, SelectionEndReason.Confirmed, selected).ProjectCreationDrain();
        picked.GetComponentInParent<Michsky.MUIP.ButtonManager>().onClick.Invoke();
        yield return Until(() => FightUI.cardItemList.Any(x => ReferenceEquals(x.dataConfig, selectedConfig)) ||
            FightCardManager.Instance.cardList.Any(x => ReferenceEquals(x, selectedConfig)), "selected generated card reaches a native zone");
        yield return Stable();
        var after = Capture("popularity-confirmed");
        details["generatedChoiceComparison"] = new { selected, differences = zoneExpected.Differences(after.DeckRetrieval()),
            expectedPopularity = paid.Popularity, actualPopularity = SpecialInt("popularity"), expectedUses = paid.Uses, actualUses = Number(skill.Vars, "IdolPopularitySpendCount") };
        Check(zoneExpected.Differences(after.DeckRetrieval()).Count == 0 && FightUI.cardItemList.Any(x => ReferenceEquals(x.dataConfig, selectedConfig)) &&
            SpecialInt("popularity") == paid.Popularity && Number(skill.Vars, "IdolPopularitySpendCount") == paid.Uses,
            "generated card retains identity and escalating payment");
        Check(trace.Entries.Skip(traceStart).Any(x => x == selectedConfig.data["Id"] + "/InitScript"), "generated card executes native creation initialization");
        Singleton<EventCenter>.Instance.EventTrigger("StartRound" + FightPlayer.Instance.Status.InstanceId, fromNetwork: true);
        yield return Stable();
        Check(SpecialInt("popularity") == paid.StartRound().Popularity && Number(skill.Vars, "IdolPopularitySpendCount") == paid.Uses, "later round grows popularity without resetting skill");
        yield return PartialGeneratedSelection(skill);
        yield return FullHandGeneration(skill);
        var persistent = SpecialInt("popularity");
        yield return ExitCurrentBattle(); yield return Battle();
        Capture("popularity-next-battle");
        Check(SpecialInt("popularity") == new PopularityProjection(persistent, 0, false).BeginBattle().StartRound().Popularity &&
            Number(Skill("careercard_23").Vars, "IdolPopularitySpendCount") == 0, "popularity persists and new skill instance resets next battle");
    }

    private IEnumerator PartialGeneratedSelection(SkillItem skill)
    {
        var source = new List<IDataConfig> { new DataConfig("nocard_9", DataType.Card), new DataConfig("nocard_10", DataType.Card),
            new DataConfig("nocard_11", DataType.Card), new DataConfig("nocard_12", DataType.Card) };
        ((ScriptExecutor)skill.dataConfig.scriptExecutor).WarpAddCardByDeck("3", source, "");
        yield return Choice();
        var menu = UIManager.Instance.GetUI<DeckUI>("DeckUI");
        var cards = menu.GetComponentsInChildren<DisplayCard>().Where(x => x.dataConfig != null && x.gameObject.activeInHierarchy).ToArray();
        var chosen = new[] { cards[2], cards[0] };
        foreach (var card in chosen) card.GetComponentInParent<Michsky.MUIP.ButtonManager>().onClick.Invoke();
        var partial = Capture("generated-partial-selection");
        var frame = partial.Snapshot.Frames.Single();
        var selected = chosen.Select(x => CardId(partial.Snapshot, x.dataConfig.InstanceID)).ToArray();
        Check(frame.Prompt!.Ordered && frame.Prompt.Maximum == 3 && frame.Prompt.Minimum == 1 && frame.Prompt.Selected.SequenceEqual(selected),
            "partial generated selection retains click order");
        frame.Prompt.Resolve(frame.Prompt.Id, SelectionEndReason.Confirmed, selected);
        var expected = partial.DeckRetrieval();
        foreach (var id in selected) expected = expected.Resume(frame.Prompt, SelectionEndReason.Confirmed, id);
        expected = expected.ProjectCreationDrain();
        var configs = chosen.Select(x => x.dataConfig).ToArray();
        menu.Close();
        yield return Until(() => configs.All(config => FightUI.cardItemList.Any(x => ReferenceEquals(x.dataConfig, config)) ||
            FightCardManager.Instance.cardList.Any(x => ReferenceEquals(x, config))), "partial choices reach native zones");
        yield return Stable();
        Check(expected.Differences(Capture("generated-partial-closed").DeckRetrieval()).Count == 0,
            "closing a partial selection commits chosen cards");
    }

    private IEnumerator FullHandGeneration(SkillItem skill)
    {
        var ui = UIManager.Instance.GetUI<FightUI>("FightUI");
        while (FightUI.cardItemList.Count + ui.createCardQueue.Count < ui.CardTopCount)
            ui.CreateCardItem(new DataConfig("card_1", DataType.Card));
        yield return Stable();
        var projection = new PopularityProjection(SpecialInt("popularity"), Number(skill.Vars, "IdolPopularitySpendCount"), false);
        Check(projection.TrySpend(out var paid) && skill.TryUse(), "full hand does not forbid popularity skill");
        skill.TrueUse(); yield return Choice();
        var pending = Capture("full-hand-generation-choice");
        var menu = UIManager.Instance.GetUI<DeckUI>("DeckUI");
        var card = menu.GetComponentsInChildren<DisplayCard>().First(x => x.dataConfig != null && x.gameObject.activeInHierarchy);
        var config = card.dataConfig;
        var selected = CardId(pending.Snapshot, config.InstanceID);
        var expected = pending.DeckRetrieval().Resume(pending.Snapshot.Frames.Single().Prompt!, SelectionEndReason.Confirmed, selected).ProjectCreationDrain();
        card.GetComponentInParent<Michsky.MUIP.ButtonManager>().onClick.Invoke();
        yield return Until(() => FightCardManager.Instance.cardList.Any(x => ReferenceEquals(x, config)), "generated overflow enters draw pile");
        yield return Stable();
        Check(expected.Differences(Capture("full-hand-generation-confirmed").DeckRetrieval()).Count == 0 &&
            ReferenceEquals(FightCardManager.Instance.cardList.Last(), config) && SpecialInt("popularity") == paid.Popularity,
            "full hand generation appends the same instance to draw pile");
    }

    private static CalamityProjection FormProjection(BattleCaptureResult capture)
    {
        var adventure = capture.Snapshot.Entities.Single(x => x.Kind == EntityKind.Adventure);
        var battle = capture.Snapshot.Entities.Single(x => x.Kind == EntityKind.Battle);
        var player = capture.Snapshot.Entities.Single(x => x.Id == battle.Fields["localPlayer"].AsReference());
        var buff = capture.Snapshot.Entities.FirstOrDefault(x => x.Kind == EntityKind.Buff && x.OwnerId == player.Id && x.Fields["BuffId"].AsText() == "SpecialBuff_CalamityIncarnates");
        int? increment = null;
        if (buff != null)
        {
            var config = capture.Snapshot.Entities.Single(x => x.Id == buff.Fields["config"].AsReference());
            increment = int.Parse(config.Fields["vars/ThisCount"].AsText(), CultureInfo.InvariantCulture);
        }
        var career = capture.Snapshot.Entities.Single(x => x.Id == adventure.Fields["career"].AsReference());
        return new CalamityProjection(career.Fields["definitionId"].AsText(), player.Fields["player/id"].AsText(),
            int.Parse(adventure.Fields["role/special/DoomPower"].AsText(), CultureInfo.InvariantCulture),
            battle.Fields["temporaryAttributes/Strength"].AsInt32(), battle.Fields["temporaryAttributes/Perceive"].AsInt32(), increment,
            adventure.Fields["skillTime/careercard_3"].AsInt32());
    }
    private static long CardId(BattleSnapshot snapshot, string key) => snapshot.Entities.Single(x => x.Kind == EntityKind.Card && x.Fields.TryGetValue("vars/InstanceID", out var id) && id.AsText() == key).Id;
    private static int Number(IDictionary<string, string> data, string key, int fallback = 0) => data.TryGetValue(key, out var value) && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : fallback;
    private static int SpecialInt(string key) => Number(RoleTable.Instance.SpecialVarMap, key);
    private static SkillItem Skill(string key) => UnityEngine.Object.FindObjectsByType<SkillItem>(FindObjectsSortMode.None).Single(x => x.gameObject.activeInHierarchy && x.dataConfig.data["Id"] == key);
    private IEnumerator Choice() => Until(() => UIManager.Instance.GetUI<DeckUI>("DeckUI") != null, "native skill choice");
    private IEnumerator ExitCurrentBattle()
    {
        using var transition = new NativeMapTransitionObservation();
        FightManager.Instance.ChangeUnit(FightType.Escape);
        yield return Until(() => FightManager.Instance.fightType == FightType.None && UIManager.Instance.GetUI<FightUI>("FightUI") == null, "native battle cleanup", 40);
        yield return Until(() => transition.Ready && transition.Opened, "fresh native map transition acknowledgement", 40);
        yield return AdventureMapReady();
    }
}
