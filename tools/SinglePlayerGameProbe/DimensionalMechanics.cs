using System;
using System.Collections;
using System.Linq;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;
using UnityEngine;
using UnityEngine.UI;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private string NativeCardId(string suffix) => Singleton<GameConfigManager>.Instance.GetTable(DataType.Card).Getlines()
        .First(row => row["Id"].EndsWith("_" + suffix, StringComparison.Ordinal) || row["Id"] == suffix)["Id"];

    private IEnumerator SelectDimensionalRole(string marker, string role)
    {
        yield return Until(() => GameObject.Find("Terrias_PolymorphRoleSelection") != null, "native dimensional role selection");
        var window = GameObject.Find("Terrias_PolymorphRoleSelection");
        var selection = window.GetComponentsInChildren<Button>().First(button => button.name == "Role-" + role);
        selection.onClick.Invoke();
        yield return Until(() => window == null, "native dimensional role selection closes");
        yield return UseDimensionalRoleCard(marker);
    }

    private IEnumerator UseDimensionalRoleCard(string marker)
    {
        yield return Until(() => FightUI.cardItemList.Any(card => card.dataConfig.Vars.ContainsKey(marker)), "native dimensional role card grant");
        var card = FightUI.cardItemList.First(view => view.dataConfig.Vars.ContainsKey(marker));
        var identity = card.dataConfig.InstanceID;
        FightPlayer.Instance.CurPowerCount = 30;
        ((CommonCardItem)card).TrueUse(); yield return Settle();
        Check(!FightUI.cardItemList.Any(view => view.dataConfig.InstanceID == identity), "native dimensional role token commits: " + marker);
        yield return Until(Ready, "native dimensional effect settlement", 35);
    }

    private IEnumerator DimensionalMechanics()
    {
        yield return Bootstrap(); yield return Battle();
        var originalCareer = RoleTable.Instance.Career.data["Id"];
        var originalDeck = RoleTable.Instance.cardList.Select(card => card.data["Id"]).ToArray();
        foreach (var enemy in EnemyManager.Instance.enemyList.Where(enemy => enemy != null))
        { enemy.Status.MaxHp = 10000; enemy.Status.CurHp = 10000; }
        yield return Play(NativeCardId("polymorph"));
        yield return SelectDimensionalRole(TerriasIds.PolymorphRoleIdKey, "Terrias_wuna_wuna");
        Check(PolymorphStateStore.IsEffectiveCombatRoleFor(FightPlayer.Instance.Status, "wuna"),
            "native polymorph changes the effective combat role");
        Check(PolymorphStateStore.ActiveLocal()?.OriginalCareerId == originalCareer,
            "native polymorph retains the original career for battle teardown");
        yield return Play(NativeCardId("witch_projection"));
        yield return UseDimensionalRoleCard(TerriasIds.ProjectionRoleIdKey);
        var projection = ProjectionStateStore.Active().Single();
        Check(FightManager.Instance.statuses.ContainsKey(projection.StatusId), "native projection registers a real allied combat status");
        Check(!string.IsNullOrWhiteSpace(projection.ExecutionRoutePlayerId), "native projection owns an authoritative local execution route");
        var controlled = EnemyManager.Instance.enemyList.First(enemy => enemy != null && enemy.Status.CurHp > 0);
        var id = NativeCardId("heart_change");
        FightPlayer.Instance.CurPowerCount = 30;
        var config = new DataConfig(id, DataType.Card);
        FightCardManager.Instance.cardList.Add(config); config.scriptExecutor.Self = FightPlayer.Instance.Status;
        ((ScriptExecutor)config.scriptExecutor).GetCardFromDeck(config);
        yield return Until(() => FightUI.cardItemList.Any(card => card.dataConfig.InstanceID == config.InstanceID), "native heart-change card draw");
        config.scriptExecutor.Target = controlled.Status;
        ((CommonCardItem)FightUI.cardItemList.First(card => card.dataConfig.InstanceID == config.InstanceID)).TrueUse();
        yield return Settle();
        Check(HeartChangeControlService.IsControlled(controlled.Status), "native heart-change controls the selected actual enemy");
        UIManager.Instance.GetUI<FightUI>("FightUI").onChangeTurnBtn();
        yield return Until(() => FightManager.Instance.fightType != FightType.Player, "native dimensional ally and enemy turn", 20);
        yield return Until(Ready, "native dimensional next player turn", 60);
        checks.Add("native projection and heart-change complete their actual turn cycle");
        yield return Screenshot("native-dimensional-combat");
        yield return ExitBattle();
        Check(ProjectionStateStore.Active().Count == 0 && !HeartChangeControlService.IsControlled(controlled.Status),
            "native battle teardown clears projection and heart-change ownership");
        Check(RoleTable.Instance.Career.data["Id"] == originalCareer && RoleTable.Instance.cardList.Select(card => card.data["Id"]).SequenceEqual(originalDeck),
            "native dimensional mechanics preserve the persistent role and deck");
        yield return Battle();
        Check(!PolymorphStateStore.IsEffectiveCombatRoleFor(FightPlayer.Instance.Status, "wuna") && ProjectionStateStore.Active().Count == 0,
            "next native battle starts without prior dimensional state");
        yield return ExitBattle();
    }
}
