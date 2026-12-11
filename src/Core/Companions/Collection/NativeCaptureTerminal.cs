using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using HarmonyLib;
using Mirror;
using Witch.UI.Window;

namespace Aura.Core.Companions.Collection
{
    internal sealed class NativeCaptureTerminal:IDisposable
    {
        private const string PatchId="Aura.Core.Companions.CaptureTerminal";
        private readonly Harmony hooks=new Harmony(PatchId);
        private static Action<string>? report;
        [ThreadStatic] private static Window? current;
        internal sealed class Window:IDisposable
        {
            internal readonly FightManager Fight;
            internal readonly EnemyManager Manager;
            internal readonly FightUI View;
            internal readonly StatusManager Original;
            internal readonly CaptureRetirementMode Mode;
            internal readonly string Capture;
            internal readonly HashSet<string> Suppress;
            internal readonly HashSet<ScriptExecutor> NativeDeathSources=new HashSet<ScriptExecutor>();
            internal ScriptExecutor? Callback;
            internal readonly int Count;
            internal int OriginalDepth,OtherDeath,WheelDepth;
            internal bool Wave,Victory;
            internal string? WheelUnit;
            private readonly Window? previous;
            internal bool Active=>ReferenceEquals(this,current)&&NetworkServer.active&&ReferenceEquals(Fight,FightManager.Instance)&&ReferenceEquals(Manager,EnemyManager.Instance);
            internal Window(FightManager fight,EnemyManager manager,FightUI view,StatusManager original,CaptureRetirementMode mode,string[] successors,string capture)
            {
                Fight=fight;Manager=manager;View=view;Original=original;Mode=mode;Count=manager.enemyList.Count;Capture=capture;
                Suppress=new HashSet<string>(successors,StringComparer.Ordinal);
                if(original.fatherObject is Enemy enemy)
                {
                    void Source(IScriptExecutor? s){if(s is ScriptExecutor script&&ReferenceEquals(script.Self,original))NativeDeathSources.Add(script);}
                    Source(enemy.dataConfig?.scriptExecutor);Source(original.MirrorSc);
                    if(enemy.FightAction!=null)foreach(var card in NativeCompanions.Deck(enemy.FightAction))Source(card?.dataConfig?.scriptExecutor);
                    if(enemy.dataConfig?.data!=null&&enemy.dataConfig.data.TryGetValue("AttributeText",out string traits))
                        foreach(var id in traits.Split(new[]{';',','},StringSplitOptions.RemoveEmptyEntries).Select(s=>s.Trim()))
                            if(original.GetBuff(id) is BuffItem buff)Source(buff.scriptExecutor);
                }
                previous=current;current=this;
            }
            public void Dispose(){if(ReferenceEquals(current,this))current=previous;}
        }
        internal static Window Open(FightManager fight,EnemyManager manager,FightUI view,StatusManager body,CaptureRetirementMode mode,string[] successors,string capture)
            =>new Window(fight,manager,view,body,mode,successors,capture);
        private readonly struct DeathCall
        {
            internal readonly Window? Frame;internal readonly bool Original;
            internal DeathCall(Window frame,bool original){Frame=frame;Original=original;}
        }
        internal NativeCaptureTerminal(Action<string> log)
        {
            void Patch(Type type,string method,string? prefix=null,string? postfix=null,string? final=null,Type[]? args=null)
            {
                HarmonyMethod? H(string? name)=>name==null?null:new HarmonyMethod(typeof(NativeCaptureTerminal),name);
                hooks.Patch(AccessTools.Method(type,method,args)??throw new MissingMethodException(type.FullName,method),H(prefix),H(postfix),finalizer:H(final));
            }
            try
            {
                Patch(typeof(StatusManager),nameof(StatusManager.CheckDead),nameof(EnterDeath),final:nameof(ExitDeath),args:new[]{typeof(bool)});
                Patch(typeof(StatusManager),nameof(StatusManager.EnemyDead),nameof(EnterDeath),final:nameof(ExitDeath),args:new[]{typeof(float)});
                Patch(typeof(StatusManager),"set_state",nameof(StateChanging),final:nameof(ExitDeath));
                Patch(typeof(StatusManager),"TryResurrectFromLiveCount",nameof(Resurrecting));
                Patch(typeof(StatusManager),"TryResurrectFromRebirthBuff",nameof(Resurrecting));
                Patch(typeof(EnemyManager),nameof(EnemyManager.TrySpawnNextWheelEnemy),nameof(EnterWheel),nameof(WheelResult),nameof(ExitWheel));
                Patch(typeof(EventCenter),"EventTriggerInternal",nameof(EnteringCallback),final:nameof(LeavingCallback),args:new[]{typeof(string),typeof(object)});
                Patch(typeof(ScriptExecutor),nameof(ScriptExecutor.AddEnemy),nameof(Spawning));
                Patch(typeof(EnemyManager),nameof(EnemyManager.AddEnemy),postfix:nameof(Spawned));
                Patch(typeof(FightUI),nameof(FightUI.CanWin),postfix:nameof(VictoryReturned));
                report=log;
            }
            catch{hooks.UnpatchAll(PatchId);throw;}
        }
        private static void EnterDeath(StatusManager __instance,out DeathCall __state)
        {
            __state=default;
            var w=current;if(w==null||!w.Active)return;
            bool owned=ReferenceEquals(w.Original,__instance);
            if(owned)w.OriginalDepth++;else w.OtherDeath++;
            __state=new DeathCall(w,owned);
        }
        private static void StateChanging(StatusManager __instance,IStatusManager.State __0,out DeathCall __state)
        {__state=default;if(__0==IStatusManager.State.Dead)EnterDeath(__instance,out __state);}
        private static void ExitDeath(DeathCall __state)
        {var w=__state.Frame;if(w!=null){if(__state.Original)w.OriginalDepth--;else w.OtherDeath--;}}
        private static bool Resurrecting(StatusManager __instance,ref bool __result)
        {
            var w=current;
            if(w==null||!w.Active||w.OriginalDepth==0||w.OtherDeath!=0||!ReferenceEquals(w.Original,__instance))return true;
            __result=false;return false;
        }
        private static void EnterWheel(EnemyManager __instance,out Window? __state)
        {
            __state=current;
            if(__state==null||!__state.Active||!ReferenceEquals(__instance,__state.Manager)){__state=null;return;}
            __state.WheelDepth++;
        }
        private static void ExitWheel(Window? __state){if(__state!=null)__state.WheelDepth--;}
        private static void WheelResult(Window? __state,bool __result)
        {if(__state!=null&&__state.OtherDeath==0&&__result&&__state.WheelUnit!=null)__state.Wave=true;}
        private static void VictoryReturned(FightUI __instance)
        {if(current is Window w&&w.Active&&w.OtherDeath==0&&ReferenceEquals(__instance,w.View))w.Victory=true;}
        private static void EnteringCallback(string __0,object __1,out ScriptExecutor? __state)
        {
            var w=current;__state=w?.Callback;if(w==null)return;
            w.Callback=w.Active&&w.OtherDeath==0&&w.OriginalDepth>0&&(__0=="Dead"+w.Original.InstanceId||__0=="BeforeDead"+w.Original.InstanceId)&&
                __1 is ScriptExecutor script&&w.NativeDeathSources.Contains(script)&&ReferenceEquals(script.Self,w.Original)?script:null;
        }
        private static void LeavingCallback(ScriptExecutor? __state){if(current is Window w)w.Callback=__state;}
        private static bool Spawning(ScriptExecutor __instance,string __0)
        {
            var w=current;
            if(w==null||!w.Active||w.OriginalDepth==0||w.OtherDeath!=0||w.WheelDepth!=0||!ReferenceEquals(w.Callback,__instance)||
                !ReferenceEquals(__instance.Self,w.Original))return true;
            if(w.Mode!=CaptureRetirementMode.AdaptedNativeDeath&&!w.Suppress.Contains((__0??"").Replace("*","").Trim())&&
                !(w.Count==1&&w.Manager.enemyList.Count==0))return true;
            Diag.For(report, "capture.successor-suppressed")?.Write(
                ("capture", w.Capture), ("native", w.Original.InstanceId), ("successor", __0),
                ("policy", w.Mode));
            return false;
        }
        private static void Spawned(EnemyManager __instance,string __result)
        {
            var w=current;
            if(w==null||!w.Active||w.WheelDepth==0||w.OtherDeath!=0||string.IsNullOrEmpty(__result)||!ReferenceEquals(__instance,w.Manager))return;
            var enemy=__instance.enemyList.Find(e=>e!=null&&e.Status?.InstanceId==__result);
            if(enemy==null)return;
            w.WheelUnit=__result;Diag.For(report, "capture.native-wheel")?.Write(("capture", w.Capture), ("native", w.Original.InstanceId), ("next", __result));
        }
        public void Dispose(){report=null;hooks.UnpatchAll(PatchId);}
    }
}
