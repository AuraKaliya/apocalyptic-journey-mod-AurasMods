using System;
using System.Linq;
using Data.Save;
using Witch;
using Witch.Core;
using Witch.Mod;

namespace AuraToolsExp.Dll.Features.StarterDeck;

internal static class StarterDeckHookAdapter
{
    internal static void Initialize(ModConfig modConfig)
    {
        RegisterAfter(modConfig, "GameEntryUI.Init", _ =>
        {
            StarterDeckCardCatalog.Invalidate("GameEntryUI.Init");
            StarterDeckCardCatalog.Warm("GameEntryUI.Init");
        });
        RegisterAfter(modConfig, "GameEntryUI.ShowCareer", _ => StarterDeckCardCatalog.Warm("GameEntryUI.ShowCareer"));
        RegisterBefore(modConfig, "GameEntryUI.StartGame", PrepareStarterDeckBeforeGameStart);
        RegisterBefore(modConfig, "PlayerManager.CmdSyncRoleTable", PrepareStarterDeckBeforeRoleSubmit);
        // NormalGame completes career/attribute/default-card initialization. A
        // replacement submitted earlier is subsequently extended by that method.
        RegisterAfter(modConfig, "GameEntryUI.NormalGame", context =>
            StarterDeckApplicationCoordinator.Apply(RoleTable.Instance, context, "GameEntryUI.NormalGame"));
    }

    private static void PrepareStarterDeckBeforeGameStart(ModHookContext context)
    {
        try
        {
            StarterDeckApplicationCoordinator.Prepare(RoleTable.Instance, "GameEntryUI.StartGame");
        }
        catch (Exception ex)
        {
            Infrastructure.AuraToolsLog.Error("[CustomStart] failed to reconcile loadout before start", ex);
        }
    }

    private static void PrepareStarterDeckBeforeRoleSubmit(ModHookContext context)
    {
        try
        {
            var roleTable = context.Arguments?.OfType<RoleTable>().FirstOrDefault() ?? RoleTable.Instance;
            StarterDeckApplicationCoordinator.Prepare(roleTable, "PlayerManager.CmdSyncRoleTable");
        }
        catch (Exception ex)
        {
            Infrastructure.AuraToolsLog.Error("[CustomStart] failed to reconcile loadout before local role submission", ex);
        }
    }

    private static void RegisterAfter(ModConfig config, string target, Action<ModHookContext> action) =>
        Infrastructure.AuraToolsHookRegistry.After(config, target, action, "StarterDeck");

    private static void RegisterBefore(ModConfig config, string target, Action<ModHookContext> action) =>
        Infrastructure.AuraToolsHookRegistry.Before(config, target, action, "StarterDeck");
}
