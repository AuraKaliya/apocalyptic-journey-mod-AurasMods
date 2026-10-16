using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Data.Save;
using Terrias.Dll.GameApi;
using Terrias.Dll.Hooks;
using Terrias.Dll.Infrastructure;
using UnityEngine;
using UnityEngine.UI;
using Witch;
using Witch.UI;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private static string Label(Button button) => button.GetComponentInChildren<Text>()?.text
        ?? button.GetComponentInChildren<TMPro.TMP_Text>()?.text ?? "";
    private static Button ButtonWithLabel(GameObject root, string label) => root.GetComponentsInChildren<Button>().First(button => Label(button) == label);
    private IEnumerator Mode()
    {
        if (Kind.StartsWith("solar", StringComparison.Ordinal))
        {
            yield return Bootstrap("career_1", chooser => SolarMemoryRunLauncher.Start(chooser, new List<string>()), true);
            Check(SolarMemoryModeRuntime.IsSolarMemoryRun(), "native Solar Memory launcher selects its semantic mode");
            SolarMemoryFlowApi.StartOrResumePreparation();
            yield return Until(() => UnityEngine.Object.FindObjectsByType<Text>(FindObjectsSortMode.None).Any(text => text.text == "保留默认"), "Solar Memory deck picker", 25);
            var keep = UnityEngine.Object.FindObjectsByType<Text>(FindObjectsSortMode.None).First(text => text.text == "保留默认").GetComponentInParent<Button>();
            Check(keep != null, "native Solar Memory deck preparation has its production confirmation control");
            keep!.onClick.Invoke();
            yield return Until(() => SolarMemorySetupFlowRuntime.IsOriginWindowOpen, "Solar Memory origin allocation");
            var origin = GameObject.Find("Terrias_SolarMemoryOriginSetup");
            Check(origin != null, "native Solar Memory origin allocation window opens");
            var plus = origin!.GetComponentsInChildren<Button>().Where(button => Label(button) == "++").ToArray();
            for (var pass = 0; pass < 10; pass++) foreach (var button in plus) button.onClick.Invoke();
            ButtonWithLabel(origin, "确认").onClick.Invoke();
            yield return Until(() => GameObject.Find("Terrias_SolarMemoryBlessingPicker") != null, "Solar Memory blessing picker");
            var picker = GameObject.Find("Terrias_SolarMemoryBlessingPicker");
            ButtonWithLabel(picker, "自动填充").onClick.Invoke(); yield return null;
            ButtonWithLabel(picker, "确认").onClick.Invoke();
            yield return Until(SolarMemoryFlowApi.IsPreparationComplete, "Solar Memory authoritative preparation completion", 25);
            Check(RoleTable.Instance.blessingConfigs.Count >= SolarMemoryBlessingPickerRuntime.TotalBlessingQuota, "native Solar Memory preparation grants the declared blessing quota");
            Check(!SolarMemorySetupFlowRuntime.IsOriginWindowOpen && GameObject.Find("Terrias_SolarMemoryBlessingPicker") == null, "native Solar Memory preparation cleans up both modal windows");
            var saved = GameSaveManager.GetNowSave(); GameSaveManager.UpdateRoles(RoleTable.Instance); GameSaveManager.Save();
            var loaded = SaveInfo.Load(saved.Name);
            Check(loaded.GetValue<string>(TerriasIds.SolarMemoryModeKey) == "1", "native disk save retains Solar Memory mode identity");
            details["coverage"] = "Native launcher, map entry, deck/origin/blessing preparation, final role confirmation, disk persistence and modal cleanup. Boss campaign progression requires its own continuation cases.";
        }
        else
        {
            yield return Bootstrap("career_1", chooser =>
            {
                // Select a freshly created owned save; never delete a copied user challenge.
                var save = EndlessSeaRunLauncher.CreateSave();
                GameSaveManager.Select(save);
                typeof(EndlessSeaRunLauncher).GetMethod("LaunchSelectedSave", All)!.Invoke(null, new object[] { chooser, save });
            });
            Check(EndlessSeaModeRuntime.IsEndlessSeaRun(), "native Endless launcher selects its semantic mode");
            Check(EndlessSeaModeRuntime.CurrentFloor() == 1, "native Endless challenge starts on floor one");
            var save = GameSaveManager.GetNowSave();
            details["initialMap"] = save.mapTree;
            Check(save.mapTree != null, "native Endless challenge owns its generated map");
            yield return Battle();
            Check(Ready(), "native Endless challenge enters a battle");
            yield return ExitBattle();
            GameSaveManager.UpdateRoles(RoleTable.Instance); GameSaveManager.Save();
            var loaded = SaveInfo.Load(save.Name);
            Check(loaded.GetValue<string>(TerriasIds.EndlessSeaModeKey) == "1", "native disk save retains Endless mode identity");
            yield return Battle();
            Check(Ready(), "native Endless challenge starts the next battle after teardown");
            yield return ExitBattle();
            details["coverage"] = "Fresh owned launcher, semantic mode, native map generation, battle entry, teardown, disk persistence and next battle. Evacuation, milestone choices and floor progression are separate continuation cases.";
        }
    }
    private IEnumerator SolarBosses()
    {
        yield return Mode();
        foreach(var boss in new[]{TerriasIds.SolarBossOrbitMirrorLevelId,TerriasIds.SolarBossSecondSunLevelId,TerriasIds.SolarBossSaintWunaLevelId})
        {
            yield return Battle(boss);
            var player = FightPlayer.Instance.Status;
            player.MaxHp=50000;player.CurHp=50000;
            Check(EnemyManager.Instance.enemyList.Any(enemy=>enemy!=null && enemy.Status.CurHp>0), "native Solar boss spawns its actual enemies: "+boss);
            var before=player.CurHp;
            UIManager.Instance.GetUI<Witch.UI.Window.FightUI>("FightUI").onChangeTurnBtn();
            yield return Until(()=>FightManager.Instance.fightType!=FightType.Player,"Solar boss native enemy turn",20);
            yield return Until(Ready,"Solar boss next player turn",60);
            details[boss]=new{healthBefore=before,healthAfter=player.CurHp,enemies=EnemyManager.Instance.enemyList.Where(enemy=>enemy!=null).Select(enemy=>new{enemy.InstanceId,enemy.Status.CurHp}).ToArray()};
            Check(Ready(),"native Solar boss completes its enemy action cycle: "+boss);
            yield return Screenshot(boss);
            yield return ExitBattle();
        }
        details["coverage"]="All three actual Solar Memory boss instances and first native enemy action cycle; controlled battle-entry fixtures. This is not a complete natural map campaign or victory/ending-route proof.";
    }
}
