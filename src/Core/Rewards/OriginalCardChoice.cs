using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Aura.Core.Api.Rewards;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Events;
using Witch.UI.Window;
using UIManager = Witch.UI.UIManager;

namespace Aura.Core.Rewards;

internal sealed partial class NativeRewardSurface
{
    private sealed class RequestedChoice
    {
        internal NativeRewardSurface Surface=null!;
        internal RewardRow Row=null!;
        internal GameObject? View;
        internal HashSet<int>? Before;
        internal bool Entered,Counted,Installed,Cancelled;
    }
    private const string NativeChoicePatch="Aura.Core.Rewards.OriginalCardChoice";
    private static Harmony? choicePatches;
    [ThreadStatic] private static RequestedChoice? waitingForCall;
    [ThreadStatic] private static RequestedChoice? activeNativeCall;
    private RequestedChoice? requestedChoice;
    private readonly HashSet<string> enteredNativeChoices=new(StringComparer.Ordinal);

    internal static void AttachOriginalChoice(Action<string> log)
    {
        if(choicePatches!=null)return;
        var patches=new Harmony(NativeChoicePatch);
        try
        {
            var type=typeof(BattleRewardsUI);
            var body=AccessTools.Method(type,"$Rougamo_RandomSetCard")??throw new MissingMethodException(type.Name,"$Rougamo_RandomSetCard");
            patches.Patch(body,transpiler:Patch(nameof(ObserveOriginalSteps)));
            patches.Patch(AccessTools.Method(type,nameof(BattleRewardsUI.RandomSetCard)),prefix:Patch(nameof(EnterChoice)),finalizer:Patch(nameof(ExitChoice)));
            choicePatches=patches;
        }
        catch(Exception error)
        {
            patches.UnpatchAll(NativeChoicePatch);
            Diag.For(log, "reward.native-choice-unavailable")?.Write(("reason", error.GetBaseException()));
        }
    }
    internal static void DetachOriginalChoice()
    {
        choicePatches?.UnpatchAll(NativeChoicePatch);choicePatches=null;
    }
    private static HarmonyMethod Patch(string method)=>new HarmonyMethod(typeof(NativeRewardSurface),method){priority=Priority.First};
    private static void EnterChoice(BattleRewardsUI __instance,out RequestedChoice? __state)
    {
        __state=activeNativeCall;activeNativeCall=null;
        var next=waitingForCall;
        if(next==null||next.Entered||!ReferenceEquals(next.Surface.window,__instance))return;
        next.Entered=true;activeNativeCall=next;
    }
    private static void ExitChoice(RequestedChoice? __state)=>activeNativeCall=__state;

    // Game 25641160 writes the counter between activating this clone and installing its native selection listener.
    private static IEnumerable<CodeInstruction> ObserveOriginalSteps(IEnumerable<CodeInstruction> instructions)
    {
        var source=instructions.ToList();
        int clone=source.FindIndex(i=>i.operand is MethodInfo m&&m.DeclaringType==typeof(UnityEngine.Object)&&
            m.Name==nameof(UnityEngine.Object.Instantiate)&&m.ReturnType==typeof(GameObject));
        int count=source.FindIndex(i=>i.opcode==OpCodes.Stfld&&Equals(i.operand,AccessTools.Field(typeof(BattleRewardsUI),nameof(BattleRewardsUI.CardCount))));
        int bound=source.FindIndex(i=>i.Calls(AccessTools.Method(typeof(UnityEvent),nameof(UnityEvent.AddListener),new[]{typeof(UnityAction)})));
        if(clone<0||count<=clone||bound<=count)throw new InvalidOperationException("原生选牌生成顺序与当前程序集不符。");
        for(int i=0;i<source.Count;i++)
        {
            yield return source[i];
            if(i==clone){yield return new CodeInstruction(OpCodes.Dup);yield return CodeInstruction.Call(typeof(NativeRewardSurface),nameof(ObservedClone));}
            else if(i==count)yield return CodeInstruction.Call(typeof(NativeRewardSurface),nameof(ObservedIncrement));
            else if(i==bound)yield return CodeInstruction.Call(typeof(NativeRewardSurface),nameof(ObservedListener));
        }
    }
    private static void ObservedClone(GameObject clone)
    {if(activeNativeCall is RequestedChoice original)original.View=clone;}
    private static void ObservedIncrement()
    {
        if(activeNativeCall is not RequestedChoice original)return;
        original.Counted=true;
        if(original.Cancelled)original.Surface.CancelIncompleteChoice();
    }
    private static void ObservedListener()
    {if(activeNativeCall is RequestedChoice original&&!original.Cancelled)original.Installed=true;}
    private void CaptureRequestedChoice(RewardEntryKind kind,HashSet<int> children)
    {if(kind==RewardEntryKind.CardChoice&&activeNativeCall!=null&&ReferenceEquals(activeNativeCall,requestedChoice))activeNativeCall.Before=children;}
    private void ForgetChoiceSnapshot(HashSet<int> snapshot)
    {
        if(!wasPresent.TryGetValue(RewardEntryKind.CardChoice,out var pending)||!pending.Contains(snapshot))return;
        var keep=pending.Where(s=>!ReferenceEquals(s,snapshot)).Reverse().ToArray();pending.Clear();
        foreach(var frame in keep)pending.Push(frame);
    }
    internal void CancelIncompleteChoice()
    {
        var original=requestedChoice;if(original==null||original.Installed)return;
        original.Cancelled=true;
        if(original.Counted)
        {
            original.Counted=false;
            if(window!=null&&window.CardCount>0)window.CardCount--;
        }
        var clone=original.View;
        if(clone!=null)
        {
            original.View=null;
            clone.SetActive(false);UnityEngine.Object.Destroy(clone);
        }
    }
    internal void GenerateCardChoice(RewardRow row)
    {
        if(choicePatches==null||Ledger.Closing||!ReferenceEquals(RoleTable.Instance,receiver)||window==null||window.itemList==null||window.item1==null||
            !ReferenceEquals(UIManager.Instance?.GetUI<BattleRewardsUI>("BattleRewardsUI"),window)||requestedChoice!=null)
            throw new InvalidOperationException("原奖励窗口、受益角色或生成接点不可用。");
        if(!enteredNativeChoices.Add(row.Id))throw new InvalidOperationException("该原奖励已经进入原生生成，不可再次调用。");
        var previous=waitingForCall;
        var lease=new RequestedChoice{Row=row,Surface=this};requestedChoice=waitingForCall=lease;
        int count=window.CardCount;Exception? fault=null;
        try
        {
            try{window.RandomSetCard();}catch(Exception error){fault=error;}
            if(!lease.Installed||lease.Cancelled)throw new InvalidOperationException("原生卡牌选择按钮未完成安装。",fault);
            if(Ledger.Find(row.Id)==null&&lease.Before!=null)BindGenerated(RewardEntryKind.CardChoice,0,lease.Before,true);
            if(!ReferenceEquals(Ledger.Find(row.Id),row)||!rows.TryGetValue(row,out var bound)||!bound.Generated||!ReferenceEquals(lease.View,bound.View))
                throw new InvalidOperationException("未能核对原生选择行与已登记的按钮。",fault);
            Diag.For(world.Log, "reward.native-card-appended")?.Write(
                ("scope", Ledger.Scope.InstanceId), ("provider", row.Provider), ("entry", row.Id),
                ("receiver", receiver.Id), ("object", bound.View.GetInstanceID()), ("before", count),
                ("after", window.CardCount), ("callback", (fault?.GetType().Name??"ok")));
        }
        finally
        {
            try{CancelIncompleteChoice();if(lease.Before!=null)ForgetChoiceSnapshot(lease.Before);}
            finally{waitingForCall=previous;requestedChoice=null;}
        }
    }
}
