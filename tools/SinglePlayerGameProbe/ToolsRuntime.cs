using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.AutoBattle;
using UnityEngine;
using UnityEngine.UI;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private IEnumerator ToolsRuntime()
    {
        var starter = AuraToolsConfigService.MatchExperience.StarterDeck;
        starter.Enabled = true; starter.Mode = StarterDeckModes.Global;
        starter.GlobalProfile.CardIds = new List<string> { "card_1", "card_2", "card_1" };
        starter.GlobalProfile.RelicIds.Clear();
        AuraToolsConfigService.MatchExperience.SafeBox.Enabled = true;
        AuraToolsConfigService.MatchExperience.CardRefresh.Enabled = true;
        AuraToolsConfigService.MatchExperience.AutoBattle.Enabled = true;
        AuraToolsConfigService.MatchExperience.AutoBattle.CaptureTrainingSamples = false;
        AuraToolsConfigService.SaveMatchExperience();
        yield return Bootstrap("career_1", keepNativeDeck: true);
        details["starter"] = new { actualDeck=RoleTable.Instance.cardList.Select(card => card.data["Id"]).ToArray(),
            configured=starter.GlobalProfile.CardIds.ToArray(), gameVars=Data.Save.GameSaveManager.GetNowSave().GameVars,
            roleVars=RoleTable.Instance.SpecialVarMap };
        Observe(RoleTable.Instance.cardList.Select(card => card.data["Id"]).OrderBy(id => id)
            .SequenceEqual(new[] { "card_1", "card_1", "card_2" }), "native starter configuration changes the actual adventure deck");
        var safeBoxButton = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None)
            .FirstOrDefault(button => button.name == "AuraToolsSafeBoxButton");
        if (safeBoxButton != null)
        {
            var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
                {button=UnityEngine.EventSystems.PointerEventData.InputButton.Left};
            UnityEngine.EventSystems.ExecuteEvents.Execute(safeBoxButton.gameObject,pointer,UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
        }
        else Call(Tools("SafeBox.AuraToolsSafeBoxRuntime"), "HandleButtonClicked");
        for(var frame=0;frame<120;frame++)yield return null;
        var box = UnityEngine.Object.FindObjectsByType<SafeBoxUI>(FindObjectsSortMode.None).FirstOrDefault();
        Observe(box != null, "native portable safe box opens the production storage window");
        if(box != null)
        {
            box.Close();
            yield return Until(() => box == null, "native portable safe box close");
        }
        else details["safeBoxBlock"] = Call(Tools("SafeBox.AuraToolsSafeBoxRuntime"), "GetOpenBlockReason")!;
        yield return Battle();
        var modelRuntime = Tools("AutoBattle.AuraToolsAutoBattleModelRuntime");
        var library = ((IEnumerable)Call(modelRuntime, "SnapshotModelLibrary", "balanced")!).Cast<object>().ToArray();
        details["modelLibrary"] = library;
        var foundation = library.FirstOrDefault(item => Read(item, "ModelPurpose")?.ToString() == "foundation");
        Check(foundation != null, "native model library exposes a foundation model");
        var modelId = Read(foundation!, "ModelId")!.ToString()!;
        var acknowledge = new object?[] { modelId, "" };
        Call(modelRuntime, "TryAcknowledgeFoundationRisk", acknowledge);
        AuraToolsConfigService.MatchExperience.AutoBattle.SelectedModelId = modelId;
        AuraToolsConfigService.SaveAutoBattle();
        var activated = AuraToolsAutoBattleRuntime.TrySetModelApplicationMode("full", out var status, out var message);
        details["activation"] = new { activated, status, message };
        Check(activated && status.EffectiveMode == "full", "native model application accepts the requested active mode");
        yield return Until(()=>!AuraToolsAutoBattleRuntime.SnapshotModelApplicationStatus().ModelLoading,"native model load completion",60);
        status=AuraToolsAutoBattleRuntime.SnapshotModelApplicationStatus();details["loadedModelStatus"]=status;
        Observe(status.ModelLoaded && status.LoadedModelId==modelId,"native model runtime loads the selected model for active play");
        var health = EnemyManager.Instance.enemyList.Where(enemy => enemy != null).Sum(enemy => enemy.Status.CurHp);
        var shield = FightPlayer.Instance.Status.Defend; var power = FightPlayer.Instance.CurPowerCount;
        AuraToolsAutoBattleRuntime.SetActive(true);
        yield return Until(() => FightManager.Instance.fightType != FightType.Player
            || FightPlayer.Instance.Status.Defend > shield || FightPlayer.Instance.CurPowerCount < power
            || EnemyManager.Instance.enemyList.Where(enemy => enemy != null).Sum(enemy => enemy.Status.CurHp) < health,
            "native autonomous decision commits a legal action", 40);
        AuraToolsAutoBattleRuntime.SetActive(false);
        Check(!AuraToolsAutoBattleRuntime.Active, "native automatic battle returns control to the player");
        checks.Add("native autonomous decision commits a legal action");
        yield return Screenshot("tools-runtime-combat");
        yield return ExitBattle();
        Check(!AuraToolsAutoBattleRuntime.Active, "native automatic battle releases its battle session");
    }
}
