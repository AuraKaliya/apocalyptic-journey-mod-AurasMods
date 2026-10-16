using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AuraShared.Core;
using Data.Save;
using Newtonsoft.Json;
using ButtonManager = Michsky.MUIP.ButtonManager;
using Terrias.Dll.Application;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;
using UnityEngine;
using UnityEngine.EventSystems;
using Witch;
using Witch.UI;
using Witch.UI.Component;
using Witch.UI.Window;

namespace MasqueradeGameProbe;

public sealed partial class Probe
{
    private string stage = "catalog";
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private IEnumerator Combat()
    {
        stage = "create isolated offline adventure";
        // Prevent this test run from publishing Steam achievement progress.
        var achievements = AchievementRuntimeService.Instance;
        foreach (var name in new[] { "userStatsReceivedCallback", "userStatsStoredCallback", "userAchievementStoredCallback" })
        {
            var field = achievements.GetType().GetField(name, PrivateInstance);
            (field?.GetValue(achievements) as IDisposable)?.Dispose();
            field?.SetValue(achievements, null);
        }
        achievements.GetType().GetField("steamStatsReady", PrivateInstance)?.SetValue(achievements, false);
        achievements.GetType().GetField("steamStatsRequested", PrivateInstance)?.SetValue(achievements, true);
        GameApp.STEAMBUILD = false; GameApp.OFFLINE = true;
        GameApp.Instance.ChangeTransportToKCP();
        UIManager.Instance.GetUI<MainMenuUI>("MainMenuUI")?.Close();
        UIManager.Instance.ShowUI<ModeChoiceUI>("ModeChoiceUI").CreateNewSave("Normal");
        yield return Until(() => PlayerManager.Instance != null && RoleTable.Instance != null && MapManager.Instance != null, "offline lobby", 35);
        var entry = UIManager.Instance.GetUI<GameEntryUI>("GameEntryUI");
        GameEntryUI.career = new DataConfig("career_1", DataType.Career);
        RoleTable.Instance.Career = GameEntryUI.career;
        RoleTable.Instance.IsStarted = true;
        RoleTable.Instance.cardList.Clear();
        for (var i = 0; i < 12; i++) RoleTable.Instance.cardList.Add(new DataConfig(i % 2 == 0 ? "card_1" : "card_2", DataType.Card));
        GameSaveManager.GetNowSave().isCheat = true;
        entry.SetReady(true, PlayerManager.Instance.PlayerId);
        entry.StartGame();
        yield return Until(() => FightManager.Instance != null && UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") != null, "adventure map", 40);
        var level = Singleton<GameConfigManager>.Instance.GetTable(DataType.Level).Getlines()
            .First(row => !row["Id"].Contains("Terrias") && !row["Id"].StartsWith("*"))["Id"];
        File.WriteAllText(Path.Combine(Output, "combat-level.txt"), level);
        FightManager.Instance.ReadyToInit(level);
        yield return Until(Ready, "native player turn", 40);

        var owner = FightPlayer.Instance.Status;
        owner.ClearAllBuff();
        owner.MaxHp = 200; owner.CurHp = 120; owner.Defend = 0;
        owner.AddBuff("buff_extraordinary", 40); owner.AddBuff("buff_impregnable", 3);
        yield return Play("initial", legacy: true);
        Check(BuffApi.Level(owner, MasqueradeIds.RecordBuff) == 1, "native faces keyword gains one layer before record");
        var record = MasqueradeApplication.Recorded(owner) ?? throw new InvalidOperationException("Initial record missing.");
        Check(record.Health == 120 && record.Power == 9, "record samples after native payment");
        Check(owner.Defend == 0 && record.Shield == 0, "initial records without granting shield");
        Check(record.BuffLevel("buff_extraordinary") == 40 && record.BuffLevel("buff_impregnable") == 3 && record.BuffCount == 2,
            "record includes extraordinary and impregnable but excludes its own carrier");
        var originalRecord = JsonConvert.SerializeObject(record);
        owner.GetBuff("buff_extraordinary").buffConfig.Level = 5;
        owner.GetBuff("buff_impregnable").buffConfig.Level = 1;
        owner.CurHp = 70; owner.Defend = 1;
        var lowDamage = owner.DamageCalculate(20);
        yield return Play("other");
        Check(BuffApi.Level(owner, "buff_extraordinary") == 40 && BuffApi.Level(owner, "buff_impregnable") == 3,
            "native buff exchange restores both previously omitted buffs");
        Check(owner.DamageCalculate(20) > lowDamage, "buff exchange changes the actual damage modifier");
        Check(MasqueradeApplication.Recorded(owner)!.BuffLevel("buff_extraordinary") == 5
            && MasqueradeApplication.Maximum(owner)!.BuffLevel("buff_extraordinary") == 40
            && MasqueradeApplication.Minimum(owner)!.BuffLevel("buff_extraordinary") == 5,
            "exchange stores outgoing buffs and synchronizes their minimum");
        Check(FightUI.cardItemList.Any(card => card.dataConfig.data["Id"] == MasqueradeIds.Staff), "selves keyword creates a staff in combat");
        var staff = FightUI.cardItemList.First(card => card.dataConfig.data["Id"] == MasqueradeIds.Staff);
        Check(staff.Tags.Contains("Burnout") && !staff.Tags.Contains(MasqueradeIds.SelvesTag),
            "generated staff carries burnout and no self-generating keyword");
        var stavesBefore = CountStaff();
        var target = EnemyManager.Instance.enemyList.First(enemy => enemy != null && enemy.Status.CurHp > 0).Status;
        target.MaxHp = 2000; target.CurHp = 2000; target.Defend = 0;
        var baseDamage = MasqueradeApplication.StaffDamage(owner);
        ((CommonCardItem)staff).TrueUse();
        yield return Settle();
        Check(target.CurHp < 2000 && baseDamage == 2, "staff deals native damage from aspects times recorded types");
        Check(CountStaff() == stavesBefore - 1, "playing the staff burns it without producing another copy");

        yield return Play("trace", "Buffs");
        Check(BuffApi.Level(owner, MasqueradeIds.RecordBuff) == 2 && MasqueradeApplication.Recorded(owner)!.BuffLevel("buff_extraordinary") == 40,
            "native selection commits the chosen record and one keyword layer");
        var payload = RoleTable.Instance.SpecialVarMap[MasqueradeIds.ArchiveKey];
        GameSaveManager.UpdateRoles(RoleTable.Instance);
        GameSaveManager.Save();
        var loaded = SaveInfo.Load(GameSaveManager.GetNowSave().Name);
        Check(loaded.roleTable[RoleTable.Instance.Id].SpecialVarMap[MasqueradeIds.ArchiveKey] == payload,
            "native disk save reload preserves the adventure payload");

        owner.RemoveBuff(MasqueradeIds.RecordBuff);
        Check(MasqueradeApplication.Recorded(owner) == null && MasqueradeApplication.StaffDamage(owner) == 0,
            "active dispel immediately closes record reads");
        Check(MasqueradeArchiveCodec.TryDecode(RoleTable.Instance.SpecialVarMap[MasqueradeIds.ArchiveKey],
            MasqueradePersistenceApi.AdventureId, owner.InstanceId, out var empty, out var zero)
            && zero == 0 && !empty.Record.BuffsRecorded, "active dispel clears the saved payload");
        yield return Play("initial");
        Check(BuffApi.Level(owner, MasqueradeIds.RecordBuff) == 1, "regaining aspects starts a fresh record after dispel");
        yield return Growth();
        var runDeck = JsonConvert.SerializeObject(RoleTable.Instance.cardList);
        var ordinaryBeforePeak = JsonConvert.SerializeObject(MasqueradeApplication.Recorded(owner));
        var peakHealth = MasqueradeApplication.Maximum(owner)!.Health!.Value;
        Check(peakHealth > owner.MaxHp, "unity fixture has a cultivated peak above maximum health");
        // Test an enchantment on an ordinary attack card: native same-type transform
        // must discard its script pointer as well as the visible tag.
        var extra = new DataConfig("card_1", DataType.Card);
        RoleTable.Instance.enchasedDict[extra.InstanceID] = new DataConfig(MasqueradeIds.Prefix + "ench_selves", DataType.EnchTag);
        FightCardManager.Instance.cardList.Add(extra);
        extra.scriptExecutor.Self = owner;
        ((ScriptExecutor)extra.scriptExecutor).GetCardFromDeck(extra);
        yield return Settle();
        yield return Play("unity");
        Check(owner.CurHp == peakHealth && owner.MaxHp == peakHealth && RoleTable.Instance.MaxSan == peakHealth,
            "unity applies its full health peak and raises permanent maximum health");
        Check(JsonConvert.SerializeObject(MasqueradeApplication.Recorded(owner)) == ordinaryBeforePeak,
            "unity preserves the ordinary record while applying extrema");
        Check(BuffApi.Level(owner, "buff_toxin") == 0, "unity inherits the cleansed negative minimum");
        var ui = UIManager.Instance.GetUI<FightUI>("FightUI");
        Check(FightUI.cardItemList.All(card => card is AttackCardItem && card.dataConfig.data["Id"] == MasqueradeIds.Staff
            && card.Tags.Contains("Burnout") && !card.Tags.Contains(MasqueradeIds.SelvesTag) && card.enchScriptExecutor == null),
            "unity transforms hand cards into clean native attack cards");
        Check(FightCardManager.Instance.cardList.Concat(FightCardManager.Instance.usedCardList).All(card => card.data["Id"] == MasqueradeIds.Staff),
            "unity transforms both draw and discard zones");
        File.WriteAllText(Path.Combine(Output, "unity-zones.json"), JsonConvert.SerializeObject(new
        {
            hand = FightUI.cardItemList.Count, queued = ui.createCardQueue.Count, limit = ui.CardTopCount,
            draw = FightCardManager.Instance.cardList.Count, discard = FightCardManager.Instance.usedCardList.Count
        }));
        Check(FightUI.cardItemList.Count + ui.createCardQueue.Count == ui.CardTopCount, "unity fills to the native hand limit including queued cards");
        Check(runDeck == JsonConvert.SerializeObject(RoleTable.Instance.cardList), "unity leaves adventure card objects unchanged");
        var savedLevel = BuffApi.Level(owner, MasqueradeIds.RecordBuff);
        var savedRecord = MasqueradeApplication.Recorded(owner)!.Health;
        var savedMaxHp = owner.MaxHp;
        GameSaveManager.UpdateRoles(RoleTable.Instance);
        GameSaveManager.Save();
        Check(SaveInfo.Load(GameSaveManager.GetNowSave().Name).roleTable[RoleTable.Instance.Id].MaxSan == savedMaxHp,
            "native disk save reload preserves increased maximum health");
        var screenshot = Path.Combine(Output, "unity-hand.png");
        var carrier = (BuffItem)owner.GetBuff(MasqueradeIds.RecordBuff);
        carrier.UpdateMsg(); carrier.UpdateTooltip();
        Check(carrier.buffConfig.dataConfig.Vars["DesVal1"].Contains("诸相记录")
            && !carrier.buffConfig.dataConfig.Vars["DesVal1"].Contains("其余BUFF"), "record tooltip contains compact data without the old explanations");
        carrier.keywordDisplay.OnPointerEnter(new PointerEventData(EventSystem.current));
        yield return new WaitForSecondsRealtime(0.8f);
        CaptureCombat(screenshot);
        carrier.keywordDisplay.OnPointerExit(new PointerEventData(EventSystem.current));

        stage = "next native battle";
        FightManager.Instance.ChangeUnit(FightType.Escape);
        yield return Until(() => FightManager.Instance.fightType == FightType.None && UIManager.Instance.GetUI<FightUI>("FightUI") == null, "battle exit", 35);
        // The UI disappears before its deferred destruction and terminal callbacks drain.
        yield return new WaitForSecondsRealtime(1);
        WriteBattleState("before-next-battle");
        FightManager.Instance.ReadyToInit(level);
        yield return Until(Ready, "second native battle", 40);
        owner = FightPlayer.Instance.Status;
        Check(BuffApi.Level(owner, MasqueradeIds.RecordBuff) == savedLevel && MasqueradeApplication.Recorded(owner)?.Health == savedRecord,
            "next native battle restores aspects and records");
        Check(FightCardManager.Instance.FightcardList.Any(card => card.data["Id"] != MasqueradeIds.Staff), "next native battle uses the original adventure deck");
        Check(owner.MaxHp == savedMaxHp && RoleTable.Instance.MaxSan == savedMaxHp,
            "next native battle retains increased maximum health");
        Check(File.Exists(screenshot), "native combat screenshot saved");
    }

    private static bool Ready() => FightManager.Instance != null && FightManager.Instance.fightType == FightType.Player
        && FightPlayer.Instance?.Status != null && CardItem.canUse && AuraBattleLifecycleStateRuntime.AcceptsCombatPresentation;

    private IEnumerator Until(Func<bool> condition, string name, float timeout = 20)
    {
        stage = name;
        var deadline = Time.realtimeSinceStartup + timeout;
        while (!condition())
        {
            if (Time.realtimeSinceStartup > deadline)
            {
                WriteBattleState("timeout");
                throw new InvalidOperationException("Timeout: " + name);
            }
            yield return null;
        }
    }

    private IEnumerator Settle()
    {
        yield return new WaitForSecondsRealtime(0.6f);
        yield return Until(() => UIManager.Instance.GetUI<FightUI>("FightUI")?.createCardQueue.Count == 0, "card creation drain");
        yield return null;
    }

    private IEnumerator Play(string id, string? choice = null, bool legacy = false, int mana = 10)
    {
        stage = "play " + id;
        yield return Until(Ready, "ready to play " + id);
        var ui = UIManager.Instance.GetUI<FightUI>("FightUI");
        if (MasqueradeBattleDeckApi.AvailableSlots() == 0) yield return DiscardHand();
        FightPlayer.Instance.CurPowerCount = mana;
        var config = new DataConfig(MasqueradeIds.Prefix + id, DataType.Card);
        if (legacy)
        {
            config.Vars["Tag"] = "";
            config.Vars.Remove(MasqueradeKeywordMigration.Marker);
        }
        FightCardManager.Instance.cardList.Add(config);
        config.scriptExecutor.Self = FightPlayer.Instance.Status;
        ((ScriptExecutor)config.scriptExecutor).GetCardFromDeck(config);
        yield return Until(() => FightUI.cardItemList.Any(card => card.dataConfig.InstanceID == config.InstanceID), "create " + id);
        var view = FightUI.cardItemList.First(card => card.dataConfig.InstanceID == config.InstanceID);
        Check(config.Vars["Usable"] == "1", "native card is usable: " + id);
        if (legacy) Check(view.Tags.Contains(MasqueradeIds.FacesTag), "legacy card draws with the migrated native keyword");
        ((CommonCardItem)view).TrueUse();
        if (choice != null)
        {
            yield return Until(() => UIManager.Instance.GetUI<DeckUI>("DeckUI") != null, "selection " + id);
            var menu = UIManager.Instance.GetUI<DeckUI>("DeckUI");
            var option = menu.GetComponentsInChildren<DisplayCard>().First(card => DictionaryUtil.Get(card.dataConfig.Vars, "MasqueradeChoice") == choice);
            option.transform.parent.GetComponent<ButtonManager>().onClick.Invoke();
            yield return Until(() => UIManager.Instance.GetUI<DeckUI>("DeckUI") == null, "selection commit " + id);
        }
        yield return Settle();
    }

    private IEnumerator DiscardHand()
    {
        // RemoveAllCards is the host's end-turn workflow and announces a finished turn.
        // Use native individual discards to prepare space without advancing the fixture's turn.
        foreach (var card in FightUI.cardItemList.ToArray()) if (card != null) card.InternalThrow(false);
        yield return Settle();
        Check(FightUI.cardItemList.Count == 0 && Ready(), "fixture discards without advancing the native turn");
    }

    private static int CountStaff() => FightUI.cardItemList.Count(card => card.dataConfig.data["Id"] == MasqueradeIds.Staff)
        + FightCardManager.Instance.cardList.Count(card => card.data["Id"] == MasqueradeIds.Staff)
        + FightCardManager.Instance.usedCardList.Count(card => card.data["Id"] == MasqueradeIds.Staff)
        + (UIManager.Instance.GetUI<FightUI>("FightUI")?.createCardQueue.Count(card => card.data["Id"] == MasqueradeIds.Staff) ?? 0);

    private void WriteBattleState(string name)
    {
        var ui = UIManager.Instance?.GetUI<FightUI>("FightUI");
        var owner = FightPlayer.Instance?.Status;
        File.WriteAllText(Path.Combine(Output, name + ".json"), JsonConvert.SerializeObject(new
        {
            stage, fight = FightManager.Instance?.fightType.ToString(), phase = AuraBattleLifecycleStateRuntime.CurrentPhase.ToString(),
            canUse = CardItem.canUse, hand = FightUI.cardItemList.Count, queue = ui?.createCardQueue.Count,
            hp = owner?.CurHp, alive = owner?.state.ToString(), roleDead = RoleTable.Instance?.isDead,
            aspects = BuffApi.Level(owner, MasqueradeIds.RecordBuff), ui = ui != null,
            record = MasqueradeApplication.Recorded(owner), timeScale = Time.timeScale
        }, Formatting.Indented));
    }
}
