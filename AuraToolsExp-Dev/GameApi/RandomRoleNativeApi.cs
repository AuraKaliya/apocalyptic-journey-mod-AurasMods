using System;
using System.Reflection;
using HarmonyLib;
using Mirror;
using UnityEngine;
using Witch;
using Witch.UI.Window;
using AuraToolsExp.Dll.Features.RandomRole;

namespace AuraToolsExp.Dll.GameApi;

internal static class RandomRoleNativeApi
{
    private const BindingFlags InstancePrivate = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo Starting = typeof(GameEntryUI).GetField("HasStartGame", InstancePrivate)!;
    private static readonly MethodInfo CancelTransition = typeof(GameEntryUI).GetMethod("CancelCareerDetailTransition", InstancePrivate)!;
    private static readonly FieldInfo LobbyBaseHeight = typeof(AnimatorRole).GetField("baseHeight", InstancePrivate)!;
    private static Harmony? patches;

    internal static void Install()
    {
        if (patches != null) return;
        if (Starting == null || CancelTransition == null || LobbyBaseHeight == null) throw new MissingMemberException("Native preparation UI is incompatible.");
        var owner = new Harmony("AuraToolsExp.RandomRole.Start.v1");
        try
        {
            owner.Patch(AccessTools.Method(typeof(GameEntryUI), nameof(GameEntryUI.StartGame)),
                prefix: new HarmonyMethod(typeof(AuraToolsRandomRoleRuntime), nameof(AuraToolsRandomRoleRuntime.StartPrefix)));
            owner.Patch(AccessTools.Method(typeof(GameEntryUI), nameof(GameEntryUI.ChangeReady)),
                prefix: new HarmonyMethod(typeof(AuraToolsRandomRoleRuntime), nameof(AuraToolsRandomRoleRuntime.ReadyPrefix)));
            patches = owner;
        }
        catch { owner.UnpatchAll(owner.Id); throw; }
    }

    // Matches the native early-return guards, without performing any native start work.
    internal static bool CanStart(GameEntryUI entry) => entry != null && GameEntryUI.selectedSave != null
        && PlayerManager.Instance != null && PlayerManager.Instance.isServer && NetworkServer.active
        && entry.waitCount >= NetworkServer.connections.Count && entry.isHost;

    internal static void AllowRetry(GameEntryUI entry)
    {
        if (entry != null) Starting.SetValue(entry, false);
    }
    internal static void CancelPreview(GameEntryUI entry) => CancelTransition.Invoke(entry, null);

    // Match AnimatorRole.Init's lobby placement (needDialogueBox=true, yoff=false),
    // using the slot's Awake baseline and this sprite, never the previous career's offset.
    internal static Vector2 LobbyPosition(AnimatorRole slot, float height, float bottomPadding)
    {
        if (slot.SpecialScale) return slot.OriPos;
        var baseHeight = (float)LobbyBaseHeight.GetValue(slot);
        var offset = height != baseHeight
            ? ((height - baseHeight) / 2f - bottomPadding) * slot.transform.localScale.y
            : -bottomPadding;
        return slot.OriPos + new Vector2(0f, offset);
    }
}
