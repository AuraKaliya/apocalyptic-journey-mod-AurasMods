using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.Dll.Config;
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
        Check(typeof(AuraToolsConfigService).Assembly.GetType(
            "AuraToolsExp.Dll.Features.AutoBattle.AuraToolsAutoBattleRuntime") == null,
            "retired automatic battle controller is absent from the product assembly");
        yield return Screenshot("tools-runtime-combat");
        yield return ExitBattle();
    }
}
