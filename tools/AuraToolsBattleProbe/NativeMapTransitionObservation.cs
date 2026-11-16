using System;
using HarmonyLib;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

// Fixture-only acknowledgements. Observes the actual post-escape command and its
// successor map UI, rather than accepting a stale map window from before battle.
internal sealed class NativeMapTransitionObservation : IDisposable
{
    private static NativeMapTransitionObservation? active;
    private readonly Harmony harmony = new("AuraToolsBattleProbe.MapTransition");
    internal bool Ready { get; private set; }
    internal bool Opened { get; private set; }
    internal NativeMapTransitionObservation()
    {
        if (active != null) throw new InvalidOperationException("A map transition observation is already active.");
        active = this;
        harmony.Patch(typeof(Witch.NormalMapManager).GetMethod("ReadyToChangeMap", Type.EmptyTypes),
            postfix: new HarmonyMethod(typeof(NativeMapTransitionObservation), nameof(AfterReady)));
        harmony.Patch(typeof(MapManager).GetMethod("MapUIStart", new[] { typeof(MapSelectUI) }),
            postfix: new HarmonyMethod(typeof(NativeMapTransitionObservation), nameof(AfterOpen)));
    }
    private static void AfterReady() { if (active != null) active.Ready = true; }
    private static void AfterOpen() { if (active != null) active.Opened = true; }
    public void Dispose() { harmony.UnpatchAll(harmony.Id); active = null; }
}
