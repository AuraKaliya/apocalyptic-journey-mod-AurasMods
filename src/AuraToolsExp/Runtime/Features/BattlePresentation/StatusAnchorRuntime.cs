using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace AuraToolsExp.Dll.Features.BattlePresentation;

/// <summary>Finalize native anchor projection after animation callbacks and before canvas rendering.</summary>
public static class StatusAnchorRuntime
{
    private static readonly HashSet<StatusManager> Statuses = new();
    private static readonly List<StatusManager> Current = new();
    private static RectTransform? canvas;
    private static bool installed, refreshing;
    public static long RefreshCount { get; private set; }
    public static void Initialize()
    {
        if (installed) return;
        new Harmony("AuraToolsExp.StatusAnchors").Patch(typeof(StatusManager).GetMethod(nameof(StatusManager.UpdateObjPos))!,
            postfix: new HarmonyMethod(typeof(StatusAnchorRuntime).GetMethod(nameof(Observe), BindingFlags.NonPublic | BindingFlags.Static)!));
        foreach (var status in UnityEngine.Object.FindObjectsByType<StatusManager>(FindObjectsInactive.Include, FindObjectsSortMode.None)) Observe(status);
        Canvas.willRenderCanvases += RefreshBeforeRender;
        installed = true;
    }
    private static void Observe(StatusManager __instance) { if (__instance != null) Statuses.Add(__instance); }
    public static void RefreshBeforeRender()
    {
        if (refreshing || Camera.main == null) return;
        if (canvas == null) canvas = GameObject.Find("Canvas")?.GetComponent<RectTransform>();
        if (canvas == null) return;
        refreshing = true;
        try
        {
            Statuses.RemoveWhere(s => s == null);
            Current.Clear(); Current.AddRange(Statuses);
            foreach (var status in Current)
            {
                if (status == null || !status.isActiveAndEnabled || status.statusBarObj == null || !status.statusBarObj.activeInHierarchy) continue;
                var bottom = status.transform.Find("bottom"); if (bottom == null) continue;
                var expected = PositionUtility.ScreenPointToCanvasPoint(canvas, Camera.main.WorldToScreenPoint(bottom.position));
                var actual = (Vector2)status.statusBarObj.transform.localPosition;
                if ((expected - actual).sqrMagnitude <= 0.00000001f) continue;
                // Keep StatusManager as the single writer for all related anchors;
                // do not overwrite the bar with a parallel projection implementation.
                status.UpdateObjPos(); RefreshCount++;
            }
        }
        finally { Current.Clear(); refreshing = false; }
    }
}
