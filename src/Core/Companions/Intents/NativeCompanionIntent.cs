using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Companions;

/// <summary>Original EnemyCard script entry points. Calls are accepted only from a bound combat object.</summary>
public static class CompanionIntentBridge
{
    public static void Init(ScriptExecutor self)=>NativeCompanions.RunDeclared(self,0);
    public static void Target(ScriptExecutor self)=>NativeCompanions.RunDeclared(self,1);
    public static void Use(ScriptExecutor self)=>NativeCompanions.RunDeclared(self,2);
}
internal sealed partial class NativeCompanions
{
    [ThreadStatic] private static FightManager? planningIntent;
    [ThreadStatic] private static (FightManager Fight,List<Action<IEnumerator>> Slots)? actionSchedule;
    [ThreadStatic] private static (FightManager Fight,FightObject Actor)? finishingOriginal;
    [ThreadStatic] private static string? originalEndSender;
    private static readonly System.Reflection.FieldInfo DeclaredTurn=AccessTools.Field(typeof(FightManager),"fightUnit");
    private readonly ConditionalWeakTable<FightUnit,HashSet<FightObject>> completedIntentTurns=new();
    internal static bool IsPlanningIntent(FightManager battle)=>ReferenceEquals(planningIntent,battle);
    internal static void RunDeclared(ScriptExecutor self,int phase)=>active?.world.RunIntentScript(self,phase);
    private void AttachIntentPlanner()
    {
        Hook(typeof(ObjectAction),nameof(ObjectAction.ActionShow),pre:nameof(ChooseDeclaredAction),args:new[]{typeof(int)});
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.TrySendOnlineEvent),pre:nameof(OriginalIntentDispatch),args:new[]{typeof(string),typeof(string[])});
        Hook(typeof(FightManager),nameof(FightManager.DOAllAction),post:nameof(EnterOriginalIntentBatch));
        Hook(typeof(StatusManager),nameof(StatusManager.Hit),pre:nameof(BeforeSchoolHit),post:nameof(AfterSchoolHit),
            args:new[]{typeof(int),typeof(string),typeof(string),typeof(string)});
        Hook(typeof(StatusManager),"set_state",pre:nameof(BeforeSchoolHit),post:nameof(AfterSchoolState),args:new[]{typeof(IStatusManager.State)});
        Hook(typeof(OtherObj),nameof(OtherObj.DoAction),post:nameof(WaitForDeclared));
        Hook(typeof(FightManager),nameof(FightManager.DoAction),post:nameof(TrackScheduledEnd),args:new[]{typeof(FightObject)});
        Hook(typeof(OtherObj),nameof(OtherObj.EndRound),post:nameof(AfterIntentTargetTurn));
        Hook(typeof(FightManager),"InvokeUserCode_CmdAnnounceDone__String__Boolean",nameof(EnterEndSender),final:nameof(LeaveEndSender));
        Hook(typeof(FightManager),"UserCode_CmdAnnounceDone__String__Boolean",nameof(FreezePlayerEnd),post:nameof(FinishPlayerEnd));
    }
    private static bool OriginalIntentDispatch(ScriptExecutor __instance,string __0,string[] __1,ref bool __result)=>
        CompanionProjectionService.CaptureIntentTransport(__instance,__0,__1,ref __result);
    private static void BeforeSchoolHit(StatusManager __instance,out FightManager? __state)
    {var fight=FightManager.Instance;__state=fight!=null&&!fight.IsFake&&!FightUI.IsReset&&__instance!=null&&!string.IsNullOrEmpty(__instance.InstanceId)&&
        fight.statuses.TryGetValue(__instance.InstanceId,out var same)&&ReferenceEquals(same,__instance)&&IsRoleWriter(__instance)?fight:null;}
    private static void AfterSchoolHit(StatusManager __instance,FightManager? __state)
    {if(__state!=null&&ReferenceEquals(__state,FightManager.Instance))active?.world.ObserveSchoolContact(__instance,"Hit");}
    private static void AfterSchoolState(StatusManager __instance,FightManager? __state)
    {if(__state!=null&&ReferenceEquals(__state,FightManager.Instance))active?.world.ObserveSchoolContact(__instance,"State");}
    private static void EnterOriginalIntentBatch(FightManager __instance,ref IEnumerator __result)
    {if(__instance!=null&&__instance.isServer&&!__instance.IsFake&&__result!=null)__result=OriginalSelection(__instance,__result);}
    private static IEnumerator OriginalSelection(FightManager fight,IEnumerator original)
    {
        bool first=true;var slots=new List<Action<IEnumerator>>();
        try
        {
            while(true)
            {
                var old=planningIntent;var before=actionSchedule;bool moved;slots.Clear();
                try{actionSchedule=(fight,slots);if(first)planningIntent=fight;first=false;moved=original.MoveNext();}
                finally{planningIntent=old;actionSchedule=before;}
                if(!moved)yield break;
                if(original.Current is IEnumerator nested)foreach(var slot in slots)slot(nested);
                yield return original.Current;
            }
        }
        finally{(original as IDisposable)?.Dispose();}
    }
    private static bool ChooseDeclaredAction(OtherObj ___fatherObj,ObjectAction __instance,int __0,ref List<ObjectCard> __result)
    {
        var w=active?.world;
        if(w==null||___fatherObj is not Partner who||!w.PlannerOwns(who,__instance))return true;
        __result=w.ChooseIntent(who,__instance,__0);return false;
    }
    internal static void ShowDeclaredAction(ObjectAction actions,IEnumerable<ObjectCard> selected)
    {
        var cards=(List<ObjectCard>)AccessTools.Field(typeof(ObjectAction),"CardList").GetValue(actions);
        cards.Clear();cards.AddRange(selected);
    }
    private static void TrackScheduledEnd(FightManager __instance,FightObject __0,ref IEnumerator __result)
    {
        if(actionSchedule is not { } loop||!ReferenceEquals(loop.Fight,__instance)||__0==null||__result==null)return;
        bool chosen=false;var wrapper=RunScheduledEnd(__instance,__0,__result,()=>chosen);
        loop.Slots.Add(nested=>chosen=ReferenceEquals(wrapper,nested));__result=wrapper;
    }
    private static IEnumerator RunScheduledEnd(FightManager fight,FightObject actor,IEnumerator original,Func<bool> chosen)
    {
        object epoch=fight.TempVarsMap;
        try
        {
            while(true)
            {
                var old=finishingOriginal;bool more;
                try{finishingOriginal=chosen()&&ReferenceEquals(FightManager.Instance,fight)&&ReferenceEquals(epoch,fight.TempVarsMap)?(fight,actor):null;more=original.MoveNext();}
                finally{finishingOriginal=old;}
                if(!more)yield break;yield return original.Current;
            }
        }
        finally{(original as IDisposable)?.Dispose();}
    }
    private static void AfterIntentTargetTurn(FightObject __instance)
    {
        if(finishingOriginal is { } w&&ReferenceEquals(__instance,w.Actor))FinishPhysicalEnd(w.Fight,w.Actor);
    }
    private static void EnterEndSender(Mirror.NetworkConnectionToClient __2,out string? __state)
    {__state=originalEndSender;originalEndSender=__2==null?null:Networking.Commands.MirrorCommandDriver.PlayerOf(__2);}
    private static void LeaveEndSender(string? __state)=>originalEndSender=__state;
    private static void FreezePlayerEnd(FightManager __instance,string __0,bool __1,HashSet<string> ___playerTurnDoneSet,out FightObject? __state)
    {
        __state=null;
        if(!__1&&__instance.isServer&&!__instance.IsFake&&!FightUI.IsReset&&originalEndSender==__0&&
            DeclaredTurn.GetValue(__instance) is Fight_PlayerTurn&&!___playerTurnDoneSet.Contains(__0)&&__instance.statuses.TryGetValue(__0,out var body)&&
            body.CurHp>0&&body.fatherObject is FightPlayer or OtherPlayer)__state=body.fatherObject;
    }
    private static void FinishPlayerEnd(FightManager __instance,FightObject? __state)
    {if(__state!=null)FinishPhysicalEnd(__instance,__state);}
    private static void FinishPhysicalEnd(FightManager fight,FightObject actor)
    {
        if(active==null||fight.IsFake||FightUI.IsReset||!fight.isServer||!ReferenceEquals(fight,FightManager.Instance)||
            DeclaredTurn.GetValue(fight) is not FightUnit turn||!active.completedIntentTurns.GetOrCreateValue(turn).Add(actor))return;
        active.world.CompleteDelayedIntent(actor);
    }
    private static void WaitForDeclared(OtherObj __instance,ref IEnumerator __result)
    {
        if(active!=null&&__instance is Partner original&&__result!=null&&FightManager.Instance is FightManager manager&&
            active.world.PlannerOwns(original,original.FightAction))__result=WaitForReceipt(active,original,manager,__result);
    }
    private static IEnumerator WaitForReceipt(NativeCompanions host,Partner body,FightManager manager,IEnumerator original)
    {
        var window=manager.TempVarsMap;
        try
        {
            var until=RuntimeClock.AfterSeconds(10);
            while(RuntimeClock.Elapsed<until&&ReferenceEquals(active,host)&&ReferenceEquals(manager,FightManager.Instance)&&ReferenceEquals(window,manager.TempVarsMap)&&
                host.world.AwaitDeclaredPlan(body,manager))yield return null;
            while(original.MoveNext())
            {
                yield return original.Current;
                var due=RuntimeClock.AfterSeconds(20);
                while(RuntimeClock.Elapsed<due&&ReferenceEquals(active,host)&&ReferenceEquals(manager,FightManager.Instance)&&ReferenceEquals(window,manager.TempVarsMap)&&
                    host.world.WaitingOwnerWrites(body))yield return null;
            }
        }
        finally{(original as IDisposable)?.Dispose();}
    }
}
