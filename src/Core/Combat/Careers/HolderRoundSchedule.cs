using System;
using System.Collections;
using System.Collections.Generic;
using Witch.Core;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class HolderSchedule
    {
        internal FightManager Fight=null!;
        internal FightObject? Actor;
        internal object Epoch=null!;
        internal IEnumerator Iterator=null!;
        internal bool Admitted;
        internal readonly List<HolderSchedule> Children=new();
    }
    [ThreadStatic] private static HolderSchedule? scheduler,actorSlot;

    private static void TrackHolderSchedule(FightManager __instance,ref IEnumerator __result)
    {
        if(__result==null||__instance.IsFake||CareerScriptBridge.Current==null)return;
        var schedule=new HolderSchedule{Fight=__instance,Epoch=__instance.TempVarsMap,Admitted=true};
        __result=schedule.Iterator=WalkHolderSchedule(schedule,__result,true);
    }
    private static void TrackHolderSlot(FightManager __instance,FightObject __0,ref IEnumerator __result)
    {
        var parent=scheduler;
        if(parent==null||!parent.Admitted||__0 is not OtherObj||!ReferenceEquals(__instance,parent.Fight)||
            !ReferenceEquals(parent.Epoch,__instance.TempVarsMap)||__result==null)return;
        var slot=new HolderSchedule{Fight=__instance,Actor=__0,Epoch=parent.Epoch};
        __result=slot.Iterator=WalkHolderSchedule(slot,__result,false);
        parent.Children.Add(slot);
    }
    private static IEnumerator WalkHolderSchedule(HolderSchedule current,IEnumerator original,bool outer)
    {
        try
        {
            for(;;)
            {
                var wasScheduler=scheduler;var wasSlot=actorSlot;bool moved;
                current.Children.Clear();
                try
                {
                    scheduler=outer&&current.Admitted?current:null;
                    actorSlot=!outer&&current.Admitted?current:null;
                    moved=original.MoveNext();
                }
                finally{scheduler=wasScheduler;actorSlot=wasSlot;}
                if(!moved)yield break;
                object child=original.Current;
                foreach(var candidate in current.Children)
                    if(ReferenceEquals(candidate.Iterator,child))candidate.Admitted=true;
                current.Children.Clear();
                yield return child;
            }
        }
        finally{current.Children.Clear();(original as IDisposable)?.Dispose();}
    }
    private static void WatchOtherHolder(OtherObj __instance,ref IEnumerator __result)
    {
        var slot=actorSlot;var host=CareerScriptBridge.Current;
        if(slot==null||!slot.Admitted||host==null||!ReferenceEquals(slot.Actor,__instance)||__result==null||
            !ReferenceEquals(slot.Fight.TempVarsMap,slot.Epoch)||
            host.OpenHolderWindow(slot.Fight,NativeTurn.GetValue(slot.Fight) as FightUnit,__instance.Status as StatusManager,false) is not HolderWindow window)return;
        var body=new HolderSchedule{Fight=slot.Fight,Actor=__instance,Epoch=slot.Epoch};
        __result=body.Iterator=host.ReadOtherOpening(body,window,__result);
        slot.Children.Add(body);
    }
    private IEnumerator ReadOtherOpening(HolderSchedule slot,HolderWindow window,IEnumerator original)
    {
        try
        {
            for(;;)
            {
                var prior=runningHolder;bool moved;
                try
                {
                    runningHolder=slot.Admitted&&HolderWindowLive(window)?window:null;
                    if(runningHolder!=null&&!IsFieldAuthority)CaptureHolderRound(window,false,true);
                    moved=original.MoveNext();
                }
                finally{runningHolder=prior;}
                if(!moved)yield break;
                yield return original.Current;
            }
        }
        finally{(original as IDisposable)?.Dispose();}
    }
}
