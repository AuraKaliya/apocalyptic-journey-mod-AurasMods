using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Operations;
using HarmonyLib;
using UnityEngine;
using Witch.UI.Window;

namespace Aura.Core.Combat.Effects
{
    internal sealed class NativeCombatEffects : MonoBehaviour
    {
        private const string PatchId="Aura.Core.Combat.Effects";
        private static NativeCombatEffects? current;
        private CombatEffectsService service=null!;
        private Harmony harmony=null!;
        private Action<string> log=null!;
        private static Issued? issued;
        private static Frame? top;
        private static Writer? writing;
        private static Script? script;
        private static int signalDepth;
        private static StatusManager? checkingDeath;
        internal static bool Available=>current!=null&&current.enabled;
        internal static object? CurrentBuffFrame=>top;
        private sealed class Issued
        {internal readonly CombatCapture Capture;internal bool Entered;internal Issued(CombatCapture c)=>Capture=c;}
        private sealed class Frame
        {
            internal CombatCapture Capture=null!;
            internal StatusManager Target=null!;
            internal Frame? Parent;
            internal bool Owned,ActionRoot;
            internal OriginalStatusResolution? StatusResolution;
            internal Script? StatusScript;
            internal int SettingLevel;
            internal bool CheckCareerAmount;
            internal Careers.CareerRuleService.FieldOverflow? FieldOverflow;
            internal string? FieldRoundInput;
            internal int SignalDepth;
        }
        private sealed class Writer
        {
            internal CombatField Field;internal int Before,Desired,Children;
            internal StatusManager Target=null!;internal Writer? Parent;internal Frame? Frame;
            internal bool Standalone;
        }
        private sealed class Script
        {
            internal Script? Previous;internal string Source="",Origin="",RequestedType="";
            internal ScriptExecutor? DirectHealthSource;
            internal List<OriginalStatusResolution>? CompletedStatuses;
            internal int? Requested;internal StatusManager? Actor;internal OperationId Operation;internal int? Expected;internal int Observed;
        }
        internal static NativeCombatEffects Attach(CombatEffectsService service,Action<string> log)
        {
            var go=new GameObject("Aura.Core.CombatEffects");DontDestroyOnLoad(go);
            var hooks=go.AddComponent<NativeCombatEffects>();hooks.service=service;hooks.log=log;
            hooks.harmony=new Harmony(PatchId);
            try
            {
                hooks.Patch(typeof(StatusManager),"Hit",new[]{typeof(int),typeof(string),typeof(string),typeof(string)},nameof(Hit),nameof(End));
                hooks.Patch(typeof(StatusManager),"Heal",new[]{typeof(int),typeof(string)},nameof(Heal),nameof(End));
                hooks.Patch(typeof(StatusManager),"Resurrection",new[]{typeof(int)},nameof(Resurrect),nameof(End));
                hooks.Patch(typeof(StatusManager),"CheckDead",new[]{typeof(bool)},nameof(CheckDeath),nameof(CheckedDeath));
                hooks.Patch(typeof(StatusManager),"EnemyDead",new[]{typeof(float)},nameof(RemovingEnemy),nameof(RemovedEnemy));
                hooks.Patch(typeof(CustomDamageType),"ApplyDamage",null,nameof(Application));
                hooks.Patch(typeof(CustomDamageType),"ApplyHeal",null,nameof(HealApplied));
                hooks.harmony.Patch(AccessTools.Method(typeof(StatusManager),"UnDamageCalucate"),postfix:new HarmonyMethod(typeof(NativeCombatEffects),nameof(Resisted)));
                foreach(var field in new[]{"CurHp","MaxHp","Defend"})hooks.Patch(typeof(StatusManager),"set_"+field,new[]{typeof(int)},nameof(Write),nameof(Written));
                hooks.PatchSignals();
                hooks.harmony.Patch(typeof(EventCenter).GetMethods(BindingFlags.Instance|BindingFlags.NonPublic)
                .Single(m=>m.Name=="EventTriggerInternal"&&!m.IsGenericMethod&&m.GetParameters().Length==2),
                prefix:new HarmonyMethod(typeof(NativeCombatEffects),nameof(BeforeStatus)));
            hooks.Patch(typeof(EventCenter),"EventTrigger",new[]{typeof(string),typeof(bool)},nameof(FieldSignal),nameof(FieldSignalDone));
                hooks.Patch(typeof(BuffItem),"Init",new[]{typeof(BuffItemConfig),typeof(StatusManager),typeof(BuffBarUI)},nameof(FieldBuffCreated));
                foreach(string route in new[]{"Reliable","Unreliable"})
                {
                    string name="CmdEnqueueAction"+route+"__ActionCommandBase";
                    hooks.Patch(typeof(FightManager),"InvokeUserCode_"+name,null,nameof(FieldPeerEntering),nameof(FieldPeerLeft));
                    hooks.Patch(typeof(FightManager),"UserCode_"+name,null,nameof(FieldPeerPacket));
                }
                hooks.harmony.Patch(AccessTools.Method(typeof(StatusManager),"Init",new[]{typeof(FightObject)}),postfix:new HarmonyMethod(typeof(NativeCombatEffects),nameof(FieldBodyInitialized)));
                hooks.Patch(typeof(BuffBarUI),"AddBuff",new[]{typeof(string),typeof(int)},nameof(Add),nameof(End));
                hooks.Patch(typeof(BuffBarUI),"AddBuff",new[]{typeof(IBuffItemConfig)},nameof(AddConfig),nameof(End));
                hooks.Patch(typeof(BuffBarUI),"CreateNewBuff",new[]{typeof(string),typeof(int)},nameof(AdjustNewBuff),nameof(NewBuffDone));
                hooks.Patch(typeof(Fight.ActionCommand.UpdateBuff),"InternalExecute",Type.EmptyTypes,nameof(ApplyingBuffImage),nameof(BuffImageApplied));
                hooks.Patch(typeof(BuffBarUI),"RemoveBuff",new[]{typeof(string)},nameof(Remove),nameof(End));
                hooks.Patch(typeof(BuffItemConfig),"set_Level",new[]{typeof(int)},nameof(Level),nameof(LevelDone));
                hooks.harmony.Patch(AccessTools.PropertyGetter(typeof(BuffItemConfig),"UpperBound"),postfix:new HarmonyMethod(typeof(NativeCombatEffects),nameof(ReadStatusLimit)));
                hooks.Patch(typeof(BuffItem),"ClearBuff",Type.EmptyTypes,nameof(Clear),nameof(End));
                foreach(string name in new[]{"Damage","OnlineDamage","AddBuff","RemoveBuff","ChangeHp","PureChangeHp"})
                    hooks.Patch(typeof(ScriptExecutor),name,null,nameof(BeginScript),nameof(EndScript));
                current=hooks;Diag.For(log, "combat.hooks")?.Write(("status", "attached"), ("witch", typeof(GameConfigManager).Module.ModuleVersionId));
            }
            catch(Exception ex){hooks.harmony.UnpatchAll(PatchId);hooks.enabled=false;Destroy(go);Diag.For(log, "combat.hooks")?.Write(("status", "unavailable"), ("reason", ex.GetBaseException()));}
            return hooks;
        }
        private void Patch(Type type,string name,Type[]? args,string prefix,string? finish=null)
        {
            var target=AccessTools.Method(type,name,args)??throw new MissingMethodException(type.FullName,name);
            harmony.Patch(target,prefix:new HarmonyMethod(typeof(NativeCombatEffects),prefix),
                finalizer:finish==null?null:new HarmonyMethod(typeof(NativeCombatEffects),finish));
        }
        private void PatchSignals()
        {
            Type signal=typeof(Witch.Core.Event.EventInfo);
            var prefix=new HarmonyMethod(typeof(NativeCombatEffects),nameof(BeforeSignal));
            var finish=new HarmonyMethod(typeof(NativeCombatEffects),nameof(AfterSignal));
            foreach(var method in signal.GetMethods().Where(m=>m.Name=="Execute"))
            {
                if(!method.IsGenericMethodDefinition){harmony.Patch(method,prefix:prefix,finalizer:finish);continue;}
                foreach(var payload in new[]{typeof(HurtData),typeof(HealData),typeof(OutHealData),typeof(TrueData)})
                    harmony.Patch(method.MakeGenericMethod(payload),prefix:prefix,finalizer:finish);
            }
        }
        private static void BeforeSignal(out bool __state){__state=top!=null;if(__state)signalDepth++;}
        private static void AfterSignal(bool __state){if(__state)signalDepth--;}
        internal static void Issue(CombatCapture capture,Action native)
        {
            var before=issued;issued=new Issued(capture);
            try{native();}finally{issued=before;}
        }
        private void Update()=>service.FlushFacts();
        internal void NotifyDrawFailure(string reason)
        {
            try{Witch.UI.UIManager.Instance?.GetUI<CaptionUI>("CaptionUI")?.ShowCaption("抽取失败："+reason,CaptionStyle.Top,3f,1.5f,3);}
            catch(Exception ex){Diag.For(log, "combat.draw-notice-unavailable")?.Write(("reason", ex.GetBaseException()));}
        }
        internal void Dispose()
        {
            if(ReferenceEquals(current,this))current=null;enabled=false;harmony?.UnpatchAll(PatchId);
            top=null;writing=null;issued=null;script=null;Destroy(gameObject);
        }
        private static Frame? Start(StatusManager? target,StatusManager? actor,CombatEffectKind kind,string source,string type,int? amount)
        {
            try{return StartTracked(target,actor,kind,source,type,amount);}
            catch(Exception ex){Diag.For(current?.log, "combat.observation-unavailable")?.Write(("reason", ex.GetBaseException()));return null;}
        }
        private static Frame? StartTracked(StatusManager? target,StatusManager? actor,CombatEffectKind kind,string source,string type,int? amount)
        {
            var driver=current;if(driver==null||!driver.service.CanObserve||target==null||target.IsApplyingAuthoritativeStatus||!driver.service.CurrentBattle.HasValue)return null;
            var original=issued;var capture=original?.Capture;
            bool owned=original!=null&&!original.Entered&&ReferenceEquals(capture!.Before.Identity,target)&&capture.Result.Kind==kind&&
                (kind!=CombatEffectKind.Damage||(source==capture.Result.Source.DefinitionId&&actor?.InstanceId==capture.Result.Source.Executor?.InstanceId));
            bool actionRoot=false;
            if(owned)
            {
                original!.Entered=true;
                // Attack listeners can change state before Hit consumes its actual input.
                var atEntry=NativeCombatHost.Read(target);
                capture!.Result.HealthBefore=atEntry.Hp;capture.Result.MaxHealthBefore=atEntry.Max;capture.Result.ShieldBefore=atEntry.Shield;
                capture.LastBuffLevel=capture.Result.BuffBefore=atEntry.Level(capture.Result.ActualType);
            }
            else
            {
                var ids=driver.service.NextNative(script?.Operation.Value??top?.Capture.Result.Operation.Value);
                var executor=actor??script?.Actor;
                capture=driver.service.NativeStart(ids.Operation,ids.Step,top?.Capture.Result.Step,kind,
                    string.IsNullOrEmpty(source)?script?.Source??"":source,script?.Origin??"native",executor==null?null:NativeCombatHost.Read(executor),
                    NativeCombatHost.Read(target),type,amount);
                if(capture==null)return null;
                if(script!=null)script.Observed++;
                actionRoot=script==null&&top==null;
            }
            var frame=new Frame{Parent=top,Target=target,Capture=capture!,Owned=owned,ActionRoot=actionRoot,SignalDepth=signalDepth};
            top=frame;return frame;
        }
        private static void Hit(StatusManager __instance,ref int __0,ref string __1,string __2,string __3,out Frame? __state)
        {
            __state=null;if(current==null||FightManager.Instance==null)return;
            FightManager.Instance.statuses.TryGetValue(__3??"",out var actor);
            __state=Start(__instance,actor,CombatEffectKind.Damage,__2,__1,script?.Requested);
            if(__state==null)return;
            var receipt=__state.Capture.Result;
            if(script?.DirectHealthSource is ScriptExecutor executor&&__0>0&&__1=="Dot"&&__2==script.Source&&
                ReferenceEquals(executor.Self,__instance)&&ReferenceEquals(executor.status,__instance)&&__3==__instance.InstanceId)
            {
                __state.StatusResolution=current.service.ObserveOriginalStatus(executor,__instance,receipt);
                if(__state.StatusResolution!=null)__state.StatusScript=script;
            }
            if(!__state.Owned&&script?.RequestedType.Length>0)receipt.RequestedType=script.RequestedType;
            __state.Capture.Input(ref __0,ref __1);
            if(actor==null||__instance.statusBarObj==null)return;
            int filtered=__0;
            if(!string.IsNullOrEmpty(__2)&&__instance.DamageFilter.TryGetValue(__2,out var sourceReduction))filtered=(int)(filtered*(100f-sourceReduction)/100f);
            if(__instance.DamageFilter.TryGetValue(__1,out var typeReduction))filtered=(int)(filtered*(100f-typeReduction)/100f);
            receipt.Filtered=filtered;receipt.Confirmed|=CombatEvidence.Filtered;
        }
        private static void Heal(StatusManager __instance,int __0,string __1,out Frame? __state)=>
            __state=Start(__instance,null,CombatEffectKind.Heal,"",__1,__0);
        private static void Resurrect(StatusManager __instance,int __0,out Frame? __state)=>
            __state=Start(__instance,null,CombatEffectKind.Resurrected,"","Resurrection",__0);
        private static void CheckDeath(StatusManager __instance,bool __0,out StatusManager? __state)
        {__state=checkingDeath;if(__0)checkingDeath=__instance;}
        private static void CheckedDeath(StatusManager? __state)=>checkingDeath=__state;
        private sealed class Removal
        {internal CombatHostUnit Unit=null!;internal Enemy Enemy=null!;internal bool Death;internal CombatSettlement? InFlight;internal Action<CombatSettlement>? Confirmed;}
        private static void RemovingEnemy(StatusManager __instance,out Removal? __state)
        {
            __state=null;
            if(current==null||!current.service.CanObserve||!current.service.CurrentBattle.HasValue||
                !Mirror.NetworkServer.active&&Mirror.NetworkClient.active||!(__instance.fatherObject is Enemy enemy)||EnemyManager.Instance==null||
                !EnemyManager.Instance.enemyList.Contains(enemy))return;
            __state=new Removal{Unit=NativeCombatHost.Read(__instance),Enemy=enemy,Death=ReferenceEquals(checkingDeath,__instance),InFlight=top?.Capture.Result};
            if(__state.Death&&__state.Unit.Hp<=0)__state.Confirmed=current.service.CaptureEnemyDefeat(__state.Unit);
        }
        private static void RemovedEnemy(StatusManager __instance,Removal? __state,Exception? __exception)
        {
            if(__state==null||current==null||__exception!=null||EnemyManager.Instance==null||EnemyManager.Instance.enemyList.Contains(__state.Enemy))return;
            current.service.NativeRetired(__state.Unit,__instance==null?__state.Unit:NativeCombatHost.Read(__instance),__state.Death,__state.InFlight,__state.Confirmed);
        }
        private static void Application(StatusManager __0,ref int __1,StatusManager __3,int __4)
        {
            if(top==null||!ReferenceEquals(top.Target,__0)||top.Capture.Result.Kind!=CombatEffectKind.Damage)return;
            top.Capture.Application(ref __1,__4,FightManager.Instance!=null&&FightManager.Instance.CanTriggerFirstDeadRevive(__0,__3));
        }
        private static void HealApplied(StatusManager __0,int __1)
        {if(top!=null&&ReferenceEquals(top.Target,__0)&&top.Capture.Result.Kind==CombatEffectKind.Heal)top.Capture.HealAmount(__1);}
        private static void Resisted(StatusManager __instance,int __result)
        {if(top!=null&&__result<0&&ReferenceEquals(top.Target,__instance)&&top.Capture.Result.Kind==CombatEffectKind.Damage)top.Capture.Result.Evidence="resisted";}
        private static void End(Frame? __state,Exception? __exception)
        {
            if(__state==null)return;
            top=__state.Parent;var capture=__state.Capture;
            if(__exception!=null){capture.Failed=true;capture.Result.Evidence=__exception.GetBaseException().Message;}
            if(__exception==null&&__state.StatusResolution!=null&&__state.StatusScript!=null)
                (__state.StatusScript.CompletedStatuses??=new List<OriginalStatusResolution>()).Add(__state.StatusResolution);
            if(!capture.Failed&&buffImageDepth==0&&capture.Result.Kind==CombatEffectKind.AddBuff&&__state.Target?.fatherObject is Enemy)
                Careers.CareerScriptBridge.Current?.EnemyIncrease(__state.Target,capture.Result.ActualType,capture.Result.BuffBefore);
            if(__state.Owned)
            {
                if(__state.Target!=null)capture.NativeAfter=NativeCombatHost.Read(__state.Target);
                CompleteFieldOverflow(__state,__exception);
                return;
            }
            if(current==null)return;
            if(capture.OwnerStack!=null)
            {
                current.service.NativeOwnerStack(capture);
                if(__state.ActionRoot)current.service.NativeComplete(capture.Result.Target.Battle,capture.Result.Operation,!capture.Failed);
                return;
            }
            if(__state.Target==null){capture.Failed=true;capture.Result.Evidence="Target disappeared before observation.";}
            current.service.Record(capture,__state.Target==null?capture.Before:NativeCombatHost.Read(__state.Target));
            if(top!=null&&ReferenceEquals(top.Target,__state.Target)&&top.Capture.Result.ActualType==capture.Result.ActualType&&
                (top.Capture.Result.Kind==CombatEffectKind.AddBuff||top.Capture.Result.Kind==CombatEffectKind.RemoveBuff))
                top.Capture.LastBuffLevel=capture.Result.BuffAfter;
            if(__state.ActionRoot)current.service.NativeComplete(capture.Result.Target.Battle,capture.Result.Operation,!capture.Failed);
            CompleteFieldOverflow(__state,__exception);
        }
        private static void CompleteFieldOverflow(Frame frame,Exception? failure)
        {
            if(failure==null&&frame.FieldOverflow!=null)
            {
                try{frame.FieldOverflow.Complete();}
                catch(Exception error){Diag.For(current?.log, "field.overflow-failed")?.Write(("reason", error.GetBaseException()));}
            }
        }
        private static bool Add(BuffBarUI __instance,string __0,int __1,ref BuffBarUI __result,out Frame? __state)
        {
            __state=Buff(__instance.status,__0,__1,__1<0?CombatEffectKind.RemoveBuff:CombatEffectKind.AddBuff);
            if(__state!=null){__state.CheckCareerAmount=__1>0;__state.FieldRoundInput=Careers.CareerScriptBridge.Current?.BindRoundBar(__instance.status,__0,__1);}
            if(!RouteOwnerStack(__instance.status,__0,__1,ref __state,__instance))return true;
            __result=__instance;return false;
        }
        private static bool AddConfig(BuffBarUI __instance,IBuffItemConfig __0,ref BuffBarUI __result,out Frame? __state)
        {
            __state=null;
            return __0==null||Add(__instance,__0.BuffId,__0.Level,ref __result,out __state);
        }
        private static bool RouteOwnerStack(StatusManager? target,string buff,int amount,ref Frame? frame,BuffBarUI? bar=null)
        {
            if(buffImageDepth!=0||target==null||Careers.CareerScriptBridge.Current is not {} career||
                !career.RemoteStackTarget(target,buff,amount,bar))return false;
            frame??=Buff(target,buff,amount,CombatEffectKind.AddBuff);
            if(frame!=null)
            {
                int effective=CareerAmount(target,buff,amount);
                frame.Capture.OwnerStack=career.OrderRemoteStack(target,buff,effective,frame.Capture.Result);
            }
            else Diag.For(current?.log,"combat.owner-grant-unavailable")?.Write(("target",target.InstanceId),("buff",buff));
            return true;
        }
        private static int CareerAmount(StatusManager? target,string id,int level)
        {
            if(level<=0||!SameBuff(target,id)||!top!.CheckCareerAmount)return level;
            top.CheckCareerAmount=false;
            var career=Careers.CareerScriptBridge.Current;
            if(buffImageDepth!=0||target?.IsApplyingAuthoritativeStatus==true||target!=null&&Careers.NativeCareerStatusImage.Restoring(target,id)||
                career?.HasIssuedStackAmount(target,id)==true)return level;
            int effective=career?.AdjustBuff(script?.Actor,id,level)??level;
            top.FieldOverflow=career?.CaptureFieldOverflow(target,id,effective,top.FieldRoundInput);
            return effective;
        }
        private static string? fieldPeer;
        private static void FieldPeerEntering(Mirror.NetworkConnectionToClient __2,out string? __state)
        {
            __state=fieldPeer;
            fieldPeer=__2==null?null:Aura.Core.Networking.Commands.MirrorCommandDriver.PlayerOf(__2);
        }
        private static void FieldPeerLeft(string? __state)=>fieldPeer=__state;
        private static void FieldPeerPacket(Fight.ActionCommand.ActionCommandBase __0)
        {
            if(fieldPeer!=null&&__0 is Fight.ActionCommand.EventTriggerSync signal)
            {
                Careers.CareerScriptBridge.Current?.WitnessPeerTurn(fieldPeer,signal);
                Careers.CareerScriptBridge.Current?.WitnessHolderPacket(fieldPeer,signal);
                Adventure.Modes.NativeModes.WitnessPeerCreate(fieldPeer,signal);
            }
        }
        private static void FieldBodyInitialized(StatusManager __instance)=>Careers.CareerScriptBridge.Current?.ObserveFieldBody(__instance);
        private static void FieldBuffCreated(BuffItemConfig __0,StatusManager __1,BuffBarUI __2)
        {
            if(creatingBuff!=null&&creatingBuff.Config==null&&ReferenceEquals(creatingBuff.Bar,__2)&&creatingBuff.Id==__0.BuffId)
            {
                creatingBuff.Config=__0;
                __0.level=creatingBuff.Grant.Gain.Remainder;
            }
            top?.FieldOverflow?.Witness(__0,__1);
            Careers.CareerScriptBridge.Current?.SeeGrantPrimary(__1,__0);
        }
        private static void ReadStatusLimit(BuffItemConfig __instance,ref int __result)
        {
            try
            {
                var provider=Careers.CareerScriptBridge.Current?.OriginalStatusLimit;
                if(provider!=null)__result=provider(__instance,__result);
            }
            catch(Exception e){Diag.For(current?.log, "familiar.status-limit-unavailable")?.Write(("reason", e.GetBaseException()));}
        }
        private static bool BeforeStatus(string __0,object __1)
            =>__1 is not ScriptExecutor script||!__0.StartsWith("StartRound",StringComparison.Ordinal)||
                Careers.CareerScriptBridge.Current?.BeforeStatus(__0,script)!=false;

        private static void FieldSignal(string __0,bool __1,out Action? __state)
        {
            top?.FieldOverflow?.Witness(__0);
            Careers.CareerScriptBridge.Current?.SeeGrantSignal(__0);
            Careers.CareerScriptBridge.Current?.OpenRound(__0,__1);
            __state=null;
            __state+=Careers.CareerScriptBridge.Current?.BeginRankRound(__0,__1);
            __state+=Careers.CareerScriptBridge.Current?.BeginDifficultyRound(__0,__1);
        }
        private static void FieldSignalDone(Action? __state,Exception? __exception)
        {
            if(__state==null||__exception!=null)return;
            try{__state();}catch(Exception error){Diag.For(current?.log, "field.round-completion-failed")?.Write(("reason", error.GetBaseException()));}
        }
        private sealed class NewStack
        {
            internal Frame? Remote;
            internal NewStack? Previous;
            internal BuffBarUI Bar=null!;
            internal string Id="";
            internal BuffItemConfig? Config;
            internal Careers.CareerRuleService.StackGrant Grant=null!;
        }
        [ThreadStatic] private static NewStack? creatingBuff;
        [ThreadStatic] private static int buffImageDepth;
        private static void ApplyingBuffImage()=>buffImageDepth++;
        private static void BuffImageApplied()=>buffImageDepth--;
        private static bool AdjustNewBuff(BuffBarUI __instance,string __0,ref int __1,out NewStack? __state)
        {
            __state=null;
            Frame? direct=null;
            if(RouteOwnerStack(__instance.status,__0,__1,ref direct,__instance))
            {if(direct!=null)__state=new NewStack{Remote=direct};return false;}
            __1=CareerAmount(__instance.status,__0,__1);
            if(__1<=0||buffImageDepth!=0||__instance.isDisplay)return true;
            var grant=Careers.CareerScriptBridge.Current?.CaptureStackGain(__instance.status,__0,0,__1);
            if(grant==null)return true;
            __state=creatingBuff=new NewStack{Previous=creatingBuff,Bar=__instance,Id=__0,Grant=grant};
            return true;
        }
        private static void NewBuffDone(NewStack? __state,Exception? __exception)
        {
            if(__state==null)return;
            if(__state.Remote!=null){End(__state.Remote,__exception);return;}
            creatingBuff=__state.Previous;
            if(__exception!=null||__state.Config is not BuffItemConfig config)return;
            if(config.level==0&&!config.CanZero&&ReferenceEquals(__state.Bar.GetBuff(__state.Id)?.buffConfig,config))
                __state.Bar.RemoveBuff(__state.Id);
            __state.Grant.Complete();
        }
        private static void Remove(BuffBarUI __instance,string __0,out Frame? __state)=>__state=Buff(__instance.status,__0,null,CombatEffectKind.RemoveBuff);
        private static bool SameBuff(StatusManager? target,string? id)=>top!=null&&ReferenceEquals(top.Target,target)&&top.Capture.Result.ActualType==id&&
            (top.Capture.Result.Kind==CombatEffectKind.AddBuff||top.Capture.Result.Kind==CombatEffectKind.RemoveBuff);
        internal static void FlushBuffForRead(CombatHostUnit unit)
        {
            if(top!=null&&current!=null&&ReferenceEquals(top.Target,unit.Identity)&&
                (top.Capture.Result.Kind==CombatEffectKind.AddBuff||top.Capture.Result.Kind==CombatEffectKind.RemoveBuff))
                current.service.BuffBoundary(top.Capture,unit);
        }
        private static void Clear(BuffItem __instance,out Frame? __state)
        {
            var target=__instance.status as StatusManager;var id=__instance.buffConfig?.BuffId;
            __state=SameBuff(target,id)?null:Buff(target,id,null,CombatEffectKind.RemoveBuff);
        }
        private sealed class LevelWrite{internal Frame? Owner,Nested;internal Careers.CareerRuleService.StackGrant? Grant;}
        private static bool Level(BuffItemConfig __instance,ref int __0,out LevelWrite? __state)
        {
            __state=null;int delta=__0-__instance.level;if(delta==0)return true;
            var target=__instance.status as StatusManager;string id=__instance.BuffId;
            Careers.CareerRuleService.StackGrant? grant=null;
            if(delta>0)
            {
                Frame? direct=null;
                if(ReferenceEquals(target?.GetBuff(id)?.buffConfig,__instance)&&RouteOwnerStack(target,id,delta,ref direct))
                {if(direct!=null)__state=new LevelWrite{Nested=direct};return false;}
                int amount=CareerAmount(target,id,delta);
                if(buffImageDepth==0)
                    grant=Careers.CareerScriptBridge.Current?.CaptureStackGain(target,id,__instance.level,amount,__instance);
                __0=grant?.Gain.Remainder??(int)Math.Min(int.MaxValue,(long)__instance.level+amount);
            }
            if(SameBuff(target,id)&&top!.SettingLevel==0)
            {top.SettingLevel++;__state=new LevelWrite{Owner=top,Grant=grant};return true;}
            var frame=Buff(target,id,delta,delta<0?CombatEffectKind.RemoveBuff:CombatEffectKind.AddBuff);
            if(frame!=null){if(delta>0)frame.FieldOverflow=Careers.CareerScriptBridge.Current?.CaptureFieldOverflow(target,id,delta);frame.SettingLevel++;__state=new LevelWrite{Owner=frame,Nested=frame,Grant=grant};}
            else if(grant!=null)__state=new LevelWrite{Grant=grant};
            return true;
        }
        private static void LevelDone(LevelWrite? __state,Exception? __exception)
        {
            if(__state==null)return;
            if(__state.Owner!=null)__state.Owner.SettingLevel--;
            if(__state.Nested!=null)End(__state.Nested,__exception);
            if(__exception==null)__state.Grant?.Complete();
        }
        private static Frame? Buff(StatusManager? target,string? id,int? amount,CombatEffectKind kind)
        {
            if(target==null||string.IsNullOrWhiteSpace(id))return null;
            if(SameBuff(target,id)&&current!=null)current.service.BuffBoundary(top!.Capture,NativeCombatHost.Read(target));
            var parent=top;
            var frame=Start(target,null,kind,"",id!,amount.HasValue?Math.Abs(amount.Value):(int?)null);
            if(frame!=null)Careers.CareerScriptBridge.Current?.BindGrantFrame(target,id!,parent,frame);
            return frame;
        }
        private static int Value(StatusManager target,CombatField field)=>field==CombatField.Health?target.CurHp:field==CombatField.Shield?target.Defend:target.MaxHp;
        private static void Write(StatusManager __instance,MethodBase __originalMethod,int __0,out Writer? __state)
        {
            __state=null;if(current==null||__instance==null||__instance.IsApplyingAuthoritativeStatus||!current.service.CurrentBattle.HasValue)return;
            var field=__originalMethod.Name=="set_CurHp"?CombatField.Health:__originalMethod.Name=="set_Defend"?CombatField.Shield:CombatField.MaximumHealth;
            int before=Value(__instance,field);if(before==__0)return;
            var frame=top;bool standalone=frame==null||!ReferenceEquals(frame.Target,__instance)||frame.SignalDepth!=signalDepth;
            if(standalone)frame=Start(__instance,null,CombatEffectKind.StateChanged,"",field.ToString(),__0);
            if(frame==null)return;
            __state=new Writer{Parent=writing,Frame=frame,Field=field,Before=before,Target=__instance,Desired=__0,Standalone=standalone};
            writing=__state;
        }
        private static void Written(Writer? __state,Exception? __exception)
        {
            if(__state==null)return;
            var w=__state;writing=w.Parent;
            int actual=Value(w.Target,w.Field),net=actual-w.Before;
            Writer? outer=w.Parent;
            while(outer!=null&&(!ReferenceEquals(outer.Target,w.Target)||outer.Field!=w.Field))outer=outer.Parent;
            if(outer!=null)outer.Children+=net;
            if(outer==null||outer.Frame!=w.Frame)w.Frame!.Capture.Direct(w.Field,w.Before,w.Before+net-w.Children,w.Desired);
            if(w.Standalone)End(w.Frame,__exception);
        }
        private static void BeginScript(ScriptExecutor __instance,MethodBase __originalMethod,object[] __args,out Script? __state)
        {
            __state=null;if(current==null||!current.service.CurrentBattle.HasValue)return;
            IScriptExecutor executor=__instance;string source="";
            if(executor.dataConfig?.data!=null)executor.dataConfig.data.TryGetValue("Id",out source);
            string method=__originalMethod.Name;
            int? request=__args.Length>0&&int.TryParse(__args[0]?.ToString(),out var parsed)?parsed:(int?)null;
            var ids=current.service.NextNative(null);
            __state=new Script{Previous=script,DirectHealthSource=method=="ChangeHp"?__instance:null,Source=source??"",Actor=executor.Self as StatusManager,Requested=request,Operation=ids.Operation,
                Origin=CurrentCardTrigger()??script?.Origin??method,RequestedType=method=="Damage"&&__args.Length>1?__args[1]?.ToString()??"Normal":"",
                Expected=method=="Damage"?executor.Object?.Count:null};script=__state;
        }
        internal static Func<string?> CurrentCardTrigger=()=>Aura.Core.Combat.Cards.CombatCardService.CurrentEffectStep??
            Aura.Core.Combat.Cards.CombatCardService.CurrentPlayId;
        private static void EndScript(Script? __state,Exception? __exception)
        {
            if(__state==null)return;script=__state.Previous;var battle=current?.service.CurrentBattle;
            if(battle.HasValue&&__state.Observed>0)current!.service.NativeComplete(battle.Value,__state.Operation,__exception==null&&
                (!__state.Expected.HasValue||__state.Expected.Value==__state.Observed));
            if(__exception==null&&battle.HasValue&&__state.CompletedStatuses!=null)
                foreach(var completed in __state.CompletedStatuses)if(battle.Value.Equals(completed.Settlement.Target.Battle))completed.Complete();
        }
    }
}
