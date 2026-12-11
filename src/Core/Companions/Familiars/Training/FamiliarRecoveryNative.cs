using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Aura.Core.Api.Hosting;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class RecoveryWitness
    {
        internal string Key="",Player="",Room="";
        internal long Members,Round;
        internal ScopeRef Scope;
        internal FightManager Fight=null!;
        internal FightPlayer Actor=null!;
        internal StatusManager Body=null!;
        internal RoleTable Role=null!;
        internal object Epoch=null!;
        internal RecoveryRule[] Rules=Array.Empty<RecoveryRule>();
        internal bool Seen;
    }
    private const string RecoveryPatch="Aura.Core.Familiar.Revival";
    private Harmony? recoveryHooks;
    private FieldInfo? revivalOwner;
    private readonly Dictionary<object,RecoveryWitness> scheduledRevivals=new();
    [ThreadStatic] private static RecoveryWitness? nativeRevival;

    private void AttachOwnerRecovery()
    {
        network.Ticked+=PumpRecoveries;scopes.Changed+=BeginRecoveryOpening;scopes.Released+=EndRecoveryScope;
        var patches=new Harmony(RecoveryPatch);
        try
        {
            // Both methods belong to the same native closure. A late callback identifies its original body even after a battle reset.
            var type=typeof(StatusManager).GetNestedTypes(BindingFlags.NonPublic).Single(t=>t.GetMethod("<Resurrection>b__2",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public)!=null);
            var schedule=AccessTools.Method(type,"<Resurrection>g__FinishResurrection|1");
            var finish=AccessTools.Method(type,"<Resurrection>b__2");
            revivalOwner=AccessTools.Field(type,"<>4__this");
            if(schedule==null||finish==null||revivalOwner?.FieldType!=typeof(StatusManager))throw new MissingMethodException("原生复活调度或真实所有者不符。");
            HarmonyMethod Hook(string method)=>new(typeof(FamiliarSelectionService),method);
            patches.Patch(schedule,prefix:Hook(nameof(CaptureRevival)));
            patches.Patch(finish,prefix:Hook(nameof(EnterRevival)),transpiler:Hook(nameof(DirectRevivalDispatch)),finalizer:Hook(nameof(LeaveRevival)));
            patches.Patch(AccessTools.Method(typeof(EventCenter),"EventTrigger",new[]{typeof(string),typeof(bool)}),prefix:Hook(nameof(SeeOriginalLevel)));
            AttachRecoveryBasis(patches);
            recoveryHooks=patches;
        }
        catch(Exception error){patches.UnpatchAll(RecoveryPatch);Diag.For(log, "familiar.revival-hook-unavailable")?.Write(("reason", error.GetBaseException()));}
    }
    private void DetachOwnerRecovery()
    {
        network.Ticked-=PumpRecoveries;scopes.Changed-=BeginRecoveryOpening;scopes.Released-=EndRecoveryScope;
        recoveryHooks?.UnpatchAll(RecoveryPatch);recoveryHooks=null;scheduledRevivals.Clear();recoveryOpenings.Clear();openingBasis.Clear();recoveryWork.Clear();recoveryRules.Clear();
    }
    private RecoveryWitness? OriginalRecovery(ScopeRef scope,StatusManager original,RecoveryRule[] rules)
    {
        var fight=FightManager.Instance;var actor=FightPlayer.Instance;var role=RoleTable.Instance;var member=network.CurrentMembership;
        if(rules.Length==0||fight==null||fight.IsFake||FightUI.IsReset||!scopes.IsLive(scope)||!battleCards.Current.Equals(scope)||
            !host.HasLocalPlayer||role?.Id!=host.LocalPlayer.Id||actor==null||!ReferenceEquals(actor.Status,original)||!ReferenceEquals(original.fatherObject,actor)||
            role.Id!=original.InstanceId||original.IsApplyingAuthoritativeStatus||fight.statuses==null||
            !fight.statuses.TryGetValue(role.Id,out var seen)||!ReferenceEquals(seen,original))return null;
        return new RecoveryWitness{Key=Guid.NewGuid().ToString("N"),Player=role.Id,Room=member.RoomId,Members=member.Generation,Scope=scope,
            Fight=fight,Epoch=fight.TempVarsMap,Actor=actor,Role=role,Body=original,Round=benefits.ObservedPlayerRound(scope,role.Id,false),Rules=rules};
    }
    private bool StillRecovering(RecoveryWitness w)
    {
        var r=network.CurrentMembership;
        return scopes.IsLive(w.Scope)&&battleCards.Current.Equals(w.Scope)&&r.RoomId==w.Room&&r.Generation==w.Members&&
            host.HasLocalPlayer&&host.LocalPlayer.Id==w.Player&&ReferenceEquals(w.Fight,FightManager.Instance)&&!w.Fight.IsFake&&!FightUI.IsReset&&
            ReferenceEquals(w.Epoch,w.Fight.TempVarsMap)&&ReferenceEquals(w.Role,RoleTable.Instance)&&ReferenceEquals(w.Actor,FightPlayer.Instance)&&
            ReferenceEquals(w.Body,w.Actor.Status)&&ReferenceEquals(w.Body.fatherObject,w.Actor)&&w.Fight.statuses.TryGetValue(w.Player,out var live)&&
            ReferenceEquals(live,w.Body)&&w.Body.CurHp>0&&w.Body.state!=IStatusManager.State.Dead;
    }
    private static void CaptureRevival(object __instance)
    {
        if(current is not FamiliarSelectionService s)return;
        try
        {
            if(s.battleCards.Current is not ScopeRef scope||s.revivalOwner?.GetValue(__instance) is not StatusManager body)return;
            var rules=s.recoveryRules.Values.Where(r=>r.Spec.Kind==Api.Companions.FamiliarRecoveryKind.AfterRevival).ToArray();
            var w=s.OriginalRecovery(scope,body,rules);
            if(w!=null&&body.isResurrecting&&!s.scheduledRevivals.ContainsKey(__instance))s.scheduledRevivals[__instance]=w;
        }
        catch(Exception e){Diag.For(s.log, "familiar.revival-schedule-unavailable")?.Write(("reason", e.GetBaseException()));}
    }
    private static void EnterRevival(object __instance,out RecoveryWitness? __state)
    {
        __state=nativeRevival;nativeRevival=null;
        if(current is FamiliarSelectionService s&&s.scheduledRevivals.TryGetValue(__instance,out var w)){s.scheduledRevivals.Remove(__instance);nativeRevival=w;}
    }
    private static void LeaveRevival(RecoveryWitness? __state)
    {nativeRevival=__state;}
    private static IEnumerable<CodeInstruction> DirectRevivalDispatch(IEnumerable<CodeInstruction> instructions)
    {
        var emit=AccessTools.Method(typeof(EventCenter),"EventTrigger",new[]{typeof(string),typeof(bool)});
        var observing=AccessTools.Method(typeof(FamiliarSelectionService),nameof(DispatchRevival));
        int calls=0;
        foreach(var i in instructions)
        {
            if(i.Calls(emit)){calls++;i.opcode=OpCodes.Call;i.operand=observing;}
            yield return i;
        }
        if(calls!=2)throw new InvalidOperationException("原复活闭包的两个直接分派位置发生变化。");
    }
    private static void DispatchRevival(EventCenter events,string key,bool fromNetwork)
    {
        var w=nativeRevival;
        events.EventTrigger(key,fromNetwork);
        if(fromNetwork||w==null||w.Seen||key!="ResurrectionEnd"+w.Player||current is not FamiliarSelectionService s)return;
        w.Seen=true;
        try{if(s.StillRecovering(w))s.AcceptRecovery(w,false);else Diag.For(s.log, "familiar.revival-expired")?.Write(("original", w.Key));}
        catch(Exception e){Diag.For(s.log, "familiar.revival-observer-failed")?.Write(("reason", e.GetBaseException()));}
    }
}
