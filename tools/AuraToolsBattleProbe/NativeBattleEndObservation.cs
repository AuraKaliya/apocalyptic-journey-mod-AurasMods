using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

/// <summary>Observes real lifecycle boundaries; only the separately labelled wave-request matrix stubs creation.</summary>
internal sealed class NativeBattleEndObservation : IDisposable
{
    private static NativeBattleEndObservation? active;
    private readonly Harmony harmony=new("AuraToolsBattleProbe.BattleEnd");
    private const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
    internal readonly NativeVitalObservation Vital;
    internal Func<object,long?> Identity=null!;
    internal Action? BeforeWin,BeforeWinLogic,AfterReset;
    internal Exception? Error;
    internal bool SuppressCreation;
    internal readonly List<string> CreationRequests=new();
    internal readonly List<string> LaterDestructions=new();
    internal NativeBattleEndObservation(NativeVitalObservation vital)
    {
        if(active!=null)throw new InvalidOperationException("Battle end observer already active.");active=this;Vital=vital;
        void Patch(Type type,string name,string hook,bool postfix=false,Func<MethodInfo,bool>? predicate=null)
        {
            var method=type.GetMethods(Flags).Single(x=>x.Name==name&&(predicate==null||predicate(x)));
            var patch=new HarmonyMethod(typeof(NativeBattleEndObservation),hook);
            harmony.Patch(method,prefix:postfix?null:patch,postfix:postfix?patch:null);
        }
        Patch(typeof(ScriptExecutor),"Clear",nameof(ClearExecutor));
        Patch(typeof(EventCenter),"Clear",nameof(ClearStatus),predicate:x=>x.GetParameters().Single().ParameterType==typeof(object));
        Patch(typeof(EventCenter),"Clear",nameof(ClearEvents),predicate:x=>x.GetParameters().Single().ParameterType==typeof(EventDispose[]));
        Patch(typeof(OtherObj),"DeadEffect",nameof(Fade),true);
        Patch(typeof(EnemyManager),"AddEnemy",nameof(CreateEnemy));
        Patch(typeof(UIManager),"CloseUI",nameof(CloseUi),predicate:x=>x.GetParameters().Length==1);
        Patch(typeof(FightUI),"EndInstance",nameof(EndSelection));
        Patch(typeof(FightUI),"ShowChest",nameof(Chest),true);
        Patch(typeof(FightManager),"CmdChangeType",nameof(RequestWin),predicate:x=>x.GetParameters().Length==1);
        Patch(typeof(FightManager),"ResetPlayerTurnDoneState",nameof(ResetTurn));
        Patch(typeof(Fight_Win),"Init",nameof(WinInit));
        Patch(typeof(Fight_Win),"WinLogic",nameof(WinLogic));
        Patch(typeof(Fight_Win),"ResetStates",nameof(ResetStates),true);
    }
    private static void Observe(Action<NativeBattleEndObservation> action)
    {
        var observer=active;if(observer==null||!observer.Vital.Recording||observer.Error!=null)return;
        try{action(observer);}catch(Exception error){observer.Error=error;}
    }
    private void Owned(string prefix,object value)
    {
        var id=Identity(value);if(id==null)throw new InvalidOperationException("Unknown lifecycle owner: "+value.GetType().FullName);
        Vital.Trace.Add(prefix+id);
    }
    private static void ClearExecutor(ScriptExecutor __instance)=>Observe(x=>x.Owned("clear-executor:",__instance));
    private static void ClearStatus(object __0)=>Observe(x=>
    {
        if(__0 is not StatusManager status)return;
        if((bool)typeof(StatusManager).GetField("hasDestroyed",Flags)!.GetValue(status)){x.LaterDestructions.Add(status.InstanceId);return;}
        x.Owned("clear-status:",status);
    });
    private static void ClearEvents(EventDispose[] __0)=>Observe(x=>
    {if(__0.Contains(EventDispose.OnFightEnd)&&__0.Contains(EventDispose.OnTrigger))x.Vital.Trace.Add("clear-fight-events");});
    private static void Fade(OtherObj __instance)=>Observe(x=>x.Owned("fade:",__instance.Status));
    private static bool CreateEnemy(string __0,ref string __result)
    {
        var observer=active;if(observer==null||!observer.SuppressCreation)return true;
        observer.CreationRequests.Add(__0);__result="controlled-wave-request";return false;
    }
    private static void CloseUi(string __0)=>Observe(x=>{if(__0=="DeckUI")x.Vital.Trace.Add("close-deck");else if(__0=="FightUI")x.Vital.Trace.Add("close-fight");});
    private static void EndSelection()=>Observe(x=>{if(FightUI.InIEn)x.Vital.Trace.Add("end-selection");});
    private static void Chest()=>Observe(x=>x.Vital.Trace.Add("chest"));
    private static void RequestWin(FightType __0)=>Observe(x=>{if(__0==FightType.Win)x.Vital.Trace.Add("request-win");});
    private static void ResetTurn()=>Observe(x=>x.Vital.Trace.Add("reset-turn"));
    private static void WinInit()=>Observe(x=>x.BeforeWin?.Invoke());
    private static void WinLogic()=>Observe(x=>x.BeforeWinLogic?.Invoke());
    private static void ResetStates()=>Observe(x=>x.AfterReset?.Invoke());
    public void Dispose(){harmony.UnpatchAll(harmony.Id);active=null;}
}
