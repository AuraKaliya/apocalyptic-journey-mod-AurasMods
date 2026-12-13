using System;
using System.Collections.Generic;
using System.Diagnostics;
using Witch.Core;

namespace Aura.Core.Hosting.Modules;

internal sealed partial class NativeScopeHooks
{
    private readonly Dictionary<string,long> starts=new(StringComparer.Ordinal);

    internal static void InstallTimings()
    {
        // Non-capturing delegates retain no world and ModHookRegistry deduplicates them.
        ModHookRegistry.AddBefore("ModeChoiceUI.Init",_=>Begin("mode"));
        ModHookRegistry.AddAfter("ModeChoiceUI.Init",_=>End("mode"));
        ModHookRegistry.AddBefore("GameEntryUI.Init",_=>Begin("preparation"));
        ModHookRegistry.AddAfter("GameEntryUI.Init",_=>End("preparation"));
        ModHookRegistry.AddBefore("DictionaryUI.Init",_=>Begin("codex"));
        ModHookRegistry.AddAfter("DictionaryUI.Init",_=>End("codex"));
        ModHookRegistry.AddBefore("DictionaryUI.TotalCreateItem",_=>Begin("codex-items"));
        ModHookRegistry.AddAfter("DictionaryUI.TotalCreateItem",_=>End("codex-items"));
        ModHookRegistry.AddBefore("SafeBoxUI.Awake",_=>Begin("vault"));
        ModHookRegistry.AddAfter("SafeBoxUI.Awake",_=>End("vault"));
        ModHookRegistry.AddBefore("FightUI.Init",_=>Begin("battle-ui"));
        ModHookRegistry.AddAfter("FightUI.Init",_=>End("battle-ui"));
        ModHookRegistry.AddBefore("Fight_Start.Init",_=>Begin("battle-start"));
        ModHookRegistry.AddAfter("Fight_Start.Init",_=>End("battle-start"));
    }
    private static void Begin(string area)
    {
        if(current!=null)current.starts[area]=Stopwatch.GetTimestamp();
    }
    private sealed class Sample
    {
        internal string Screen="";
        internal double Hook,Peak;
        internal int Frames,Last,Collections;
    }
    private readonly List<Sample> samples=new();
    private static void End(string area)
    {
        var scope=current;
        if(scope==null||!scope.starts.TryGetValue(area,out long start))return;
        scope.starts.Remove(area);
        scope.samples.Add(new Sample{Screen=area,Hook=FrameWork.Elapsed(start),
            Collections=GC.CollectionCount(0),Last=UnityEngine.Time.frameCount});
    }
    private long handStart;
    private int handFrames;
    private bool watchingHand;
    private double handPeak;
    private void WatchFirstHand()
    {
        handStart=starts.TryGetValue("battle-start",out long started)?started:Stopwatch.GetTimestamp();
        handFrames=0;handPeak=0;watchingHand=true;
    }
    private void ObserveHand(double ms)
    {
        handPeak=Math.Max(handPeak,ms);
        handFrames++;
        var player=FightPlayer.Instance;
        bool ready=manager!=null&&manager==FightManager.Instance&&manager.fightType==FightType.Player&&CardItem.canUse&&
            player!=null&&!string.IsNullOrEmpty(player.InstanceId)&&player.Status is {} status&&
            status.state!=IStatusManager.State.NoAction&&status.state!=IStatusManager.State.Dead&&
            Witch.UI.Window.FightUI.cardItemList is {Count:>0};
        double elapsed=FrameWork.Elapsed(handStart);
        if(!ready&&elapsed<30000)return;
        watchingHand=false;
        Diag.For(world.Log,"screen.timing")?.Write(("screen","first-hand"),("ready",ready),
            ("elapsedMs",Math.Round(elapsed,2)),("samples",handFrames),("peakFrameMs",Math.Round(handPeak,2)));
    }
    // This observation must not compete with deferred work for the frame budget.
    internal static void TickTimings()
    {
        var scope=current;
        if(scope==null||(!scope.watchingHand&&scope.samples.Count==0))return;
        try { CollectTimings(scope); }
        catch(Exception error)
        {
            scope.watchingHand=false;
            scope.samples.Clear();
            Diag.For(scope.world.Log,"frame.job-failed")?.Write(("job","screen.timing"),("reason",error.GetBaseException()));
        }
    }
    private static void CollectTimings(NativeScopeHooks scope)
    {
        int frame=UnityEngine.Time.frameCount;
        double ms=1000d*UnityEngine.Time.unscaledDeltaTime;
        if(scope.watchingHand)scope.ObserveHand(ms);
        for(int i=scope.samples.Count-1;i>=0;i--)
        {
            var s=scope.samples[i];
            if(s.Last==frame)continue;
            s.Last=frame;
            s.Peak=Math.Max(s.Peak,ms);
            if(++s.Frames<8)continue;
            scope.samples.RemoveAt(i);
            Diag.For(scope.world.Log,"screen.timing")?.Write(("screen",s.Screen),("hookMs",Math.Round(s.Hook,2)),
                ("samples",s.Frames),("peakFrameMs",Math.Round(s.Peak,2)),("gc0",GC.CollectionCount(0)-s.Collections));
        }
    }
}
