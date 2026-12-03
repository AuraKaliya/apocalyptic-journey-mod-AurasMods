using Terrias.Dll.Application;
using System;
using System.Linq;
using AuraShared.Core;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;
using Witch.Mod;

namespace Terrias.Dll.Hooks;

public static class MasqueradeRuntime
{
    public static void Initialize(ModConfig config)
    {
        TerriasBattleLifecycleRouter.Register("Masquerade", new TerriasBattleLifecycleSubscription
        {
            AdventureStarting = _ => MasqueradeApplication.ResetForBattle(),
            BattleInitializing = _ => MasqueradeApplication.ResetForBattle(),
            BattleRestarting = _ => MasqueradeApplication.ResetForBattle(),
            BattleOpening = _ => MasqueradeCarrierService.RestoreBattle(),
            BattleReady = _ => MasqueradeCarrierService.BattleReady(),
            OutcomeEntering = _ => MasqueradeApplication.ResetForBattle(),
            BattleEnded = _ => MasqueradeApplication.ResetForBattle()
        });
        TerriasBuffMutationRouter.Register("Masquerade.Carrier", new TerriasBuffMutationSubscription
        {
            Changed = change =>
            {
                if (change.BuffId == MasqueradeIds.RecordBuff) MasqueradeCarrierService.Changed(change.Status);
            }
        });
        AuraCardActionTransactionRouter.Register(config, TerriasIds.ModId, "Masquerade.Keywords", new AuraCardActionSubscription
        {
            Phases = AuraCardActionPhase.NativeStarted,
            Handler = action =>
            {
                if (action.Config?.scriptExecutor is not ScriptExecutor self) return;
                MasqueradeApplication.ApplyKeywords(self, action.TransactionId,
                    HasTag(action, MasqueradeIds.FacesTag), HasTag(action, MasqueradeIds.SelvesTag));
            }
        }, TerriasLog.Debug, TerriasLog.Warn);
        TerriasCardLifecycleRouter.Register("Masquerade.TransformedCards", new TerriasCardLifecycleSubscription
        {
            AfterFightUiCreateCardItem = _ => MasqueradeBattleDeckApi.Normalize(),
            AfterScriptExecutorGetCardFromDeck = _ => MasqueradeBattleDeckApi.Normalize(),
            AfterFightUiCreateCardItemInternal = _ => MasqueradeBattleDeckApi.Normalize()
        });
    }

    private static bool HasTag(AuraCardActionContext action, string tag)
    {
        if (action.Card?.Tags?.Contains(tag) == true) return true;
        if (DictionaryUtil.ContainsToken(DictionaryUtil.Get(action.Config?.Vars, "Tag"), tag)
            || DictionaryUtil.ContainsToken(DictionaryUtil.Get(action.Config?.Vars, "SpecialTag"), tag)) return true;
        return action.Config != null && RoleTable.Instance?.enchasedDict != null
            && RoleTable.Instance.enchasedDict.TryGetValue(action.Config.InstanceID, out var enchantment)
            && DictionaryUtil.ContainsToken(DictionaryUtil.Get(enchantment.data, "Tag"), tag);
    }
}
