using System;
using System.Collections;
using System.Linq;
using Terrias.Dll.GameApi;
using Terrias.Dll.Hooks.Ui;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;
using UnityEngine;
using Witch;
using Witch.UI.Window;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private IEnumerator SpiritManagement()
    {
        yield return Bootstrap();
        var eligibility = EnemyCatalogApi.InspectConfiguredProfile("base-game", "enemy_10009", "enemy_10009", "native-management-acceptance");
        Check(eligibility.Eligible && eligibility.Snapshot != null, "native management fixture resolves a registered Spirit species");
        var captured = SpiritCollectionApi.RecordCapture(eligibility.Snapshot!, "native-management-capture", 60);
        Check(captured.Success && captured.Instance != null, "native management fixture persists its owned captured Spirit");
        var uid = captured.Instance!.SpiritUid;
        SpiritCollectionService.SetDefaultParty(new[] { uid }, uid);
        SpiritManagementPanel.OpenWarehouse();
        yield return Until(() => SpiritManagementPanel.IsOpen, "native Spirit warehouse panel", 20);
        var root = GameObject.Find("Terrias_SpiritManagementPanel");
        Check(root != null, "native Spirit warehouse uses its production management window");
        ButtonWithLabel(root!, "放回仓库").onClick.Invoke(); yield return null;
        Check(!SpiritCollectionApi.DefaultParty().PartySlots.Contains(uid), "native warehouse removal commits the default party change");
        ButtonWithLabel(root!, "加入携带").onClick.Invoke(); yield return null;
        ButtonWithLabel(root!, "设为出战").onClick.Invoke(); yield return null;
        Check(SpiritCollectionApi.DefaultParty().ActiveSpiritUid == uid, "native warehouse add and active selection persist the same Spirit identity");
        var training = SpiritCollectionApi.TrainingView(SpiritCollectionApi.Find(uid)!);
        Check(training.LearnedIntents.Count > 0, "native Spirit training catalog exposes learned abilities");
        var previousIntent = training.EquippedIntents[0].Id;
        Check(!SpiritCollectionApi.EquipIntent(uid, 0, previousIntent),
            "production Spirit training rejects a no-op without changing the loadout");
        var intent = training.LearnedIntents.First(ability => ability.Id != previousIntent).Id;
        Check(SpiritCollectionApi.EquipIntent(uid, 0, intent), "production Spirit training transaction equips a learned intent");
        Check(SpiritCollectionApi.TrainingView(SpiritCollectionApi.Find(uid)!).EquippedIntents[0].Id == intent,
            "persisted Spirit training view contains the equipped intent");
        yield return Screenshot("native-spirit-warehouse");
        ButtonWithLabel(root!, "关闭").onClick.Invoke();
        yield return Until(() => !SpiritManagementPanel.IsOpen, "native Spirit warehouse close");
        SpiritManagementPanel.OpenWarehouse(); yield return null;
        Check(SpiritCollectionApi.DefaultParty().ActiveSpiritUid == uid,
            "native Spirit warehouse reopens with its persisted active selection");
        SpiritManagementPanel.Close();
        SpiritCollectionApi.BeginAdventure(); SpiritCollectionApi.SetActiveForAdventure(uid);
        yield return Battle();
        var card = FightUI.cardItemList.Single(view => SpiritCardFactory.TryRead(view.dataConfig, out _, out _));
        Check(SpiritCardFactory.TryRead(card.dataConfig, out var snapshot, out _)
            && snapshot.SpiritUid == uid && snapshot.EquippedIntentIds.Contains(intent),
            "native battle deployment consumes the stored Spirit training and party configuration");
        FightPlayer.Instance.CurPowerCount = 30;
        ((CommonCardItem)card).TrueUse(); yield return Settle();
        Check(SpiritStateStore.Active().Any(active => active.Snapshot.SpiritUid == uid),
            "managed Spirit deploys through the original native card use path");
        var enemy = EnemyManager.Instance.enemyList.First(value => value != null
            && EnemyCatalogApi.Inspect(value.Status, "native-capture-card").Eligible);
        var target = enemy.Status;
        target.CurHp = 1;
        var beforeCapture = SpiritCollectionApi.Collection().Instances.Select(instance => instance.SpiritUid).ToArray();
        var attempts = 0;
        while (!SpiritCollectionApi.Collection().Instances.Any(instance => !beforeCapture.Contains(instance.SpiritUid)) && attempts++ < 10)
            yield return Play(TerriasIds.SpiritBallCardId, target);
        Check(SpiritCollectionApi.Collection().Instances.Any(instance => !beforeCapture.Contains(instance.SpiritUid)),
            "native Spirit capture card persists an actual battle enemy in the collection");
        Check(!EnemyManager.Instance.enemyList.Contains(enemy),
            "native Spirit capture card settles the captured enemy out of the live battle");
        details["captureAttempts"] = attempts;
        yield return ExitBattle();
        Check(SpiritStateStore.Active().Count == 0, "managed Spirit releases its live battle state after teardown");
        details["scope"] = "Owned management fixture, real warehouse remove/add/active controls, training persistence, reopening, deployment, an actual native capture card against a controlled low-HP enemy, and teardown. Exhaustive growth/artifact combinations and capture-rate balance are not asserted here.";
    }
}
