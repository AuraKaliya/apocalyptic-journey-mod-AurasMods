using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed class DieDisplay
    {
        internal DieDisplay? Parent;
        internal RollSource? Source;
        internal ScriptExecutor.DiceWrapper Wrapper=null!;
        internal DiceIcon? Icon;
        internal string Title="";
        internal object? Epoch;
        internal bool Shown;
    }
    [ThreadStatic] private static DieDisplay? rollingDie,showingOriginal;
    private static void BeforeMilestoneRoll(ScriptExecutor.DiceWrapper __instance,out DieDisplay __state)
    {
        __state=new DieDisplay{Parent=rollingDie,Wrapper=__instance};
        rollingDie=__state;IdentifyMilestoneRoll(__instance,out __state.Source);
        __state.Epoch=FightManager.Instance?.TempVarsMap;
    }
    private static void AfterMilestoneRoll(DieDisplay __state,Dice.State __result)
    {
        ApplyMilestoneRoll(__state.Source,__result);
        ShowDeferredDie(__state,__result);
    }
    private static void LeaveDieDisplay(DieDisplay __state)
    {
        if(__state==null)return;
        try {ShowDeferredDie(__state,null);}
        finally {rollingDie=__state.Parent;}
    }
    private static void ShowDeferredDie(DieDisplay frame,Dice.State? final)
    {
        if(frame.Shown||frame.Icon==null)return;
        frame.Shown=true;var icon=frame.Icon;
        if(!icon.isActiveAndEnabled||!ReferenceEquals(FightManager.Instance?.TempVarsMap,frame.Epoch))return;
        if(final!=null){icon.value=final.Value;icon.bonus=final.Bonus;}
        icon.Roll(frame.Title);
    }
    private static readonly MethodInfo InternalDieRoll=AccessTools.Method(typeof(ScriptExecutor.DiceWrapper),nameof(ScriptExecutor.DiceWrapper.InternalRoll));
    private static readonly MethodInfo DisplayDie=AccessTools.Method(typeof(DiceIcon),nameof(DiceIcon.Roll));
    private static void AttachDieDisplay(Harmony patches)
    {
        patches.Patch(AccessTools.Method(typeof(ScriptExecutor.DiceWrapper),"$Rougamo_Roll"),
            transpiler:new HarmonyMethod(typeof(CareerRuleService),nameof(OriginateDieIcon)));
        patches.Patch(AccessTools.Method(typeof(ScriptExecutor.DiceWrapper),"$Rougamo_InternalRoll"),
            transpiler:new HarmonyMethod(typeof(CareerRuleService),nameof(DeferDieIcon)));
    }
    private static IEnumerable<CodeInstruction> OriginateDieIcon(IEnumerable<CodeInstruction> source)
        =>ReplaceDieCall(source,InternalDieRoll,AccessTools.Method(typeof(CareerRuleService),nameof(RollNativeWithDisplay)));
    private static IEnumerable<CodeInstruction> DeferDieIcon(IEnumerable<CodeInstruction> source)
        =>ReplaceDieCall(source,DisplayDie,AccessTools.Method(typeof(CareerRuleService),nameof(CaptureDieIcon)));
    private static IEnumerable<CodeInstruction> ReplaceDieCall(IEnumerable<CodeInstruction> source,MethodInfo original,MethodInfo replacement)
    {
        int count=0;
        foreach(var ins in source)
        {
            if(ins.Calls(original)){ins.opcode=OpCodes.Call;ins.operand=replacement;count++;}
            yield return ins;
        }
        if(count!=1)throw new InvalidOperationException("无法定位唯一原检定骰显示接点 "+original.Name);
    }
    private static Dice.State RollNativeWithDisplay(ScriptExecutor.DiceWrapper wrapper,int? target)
    {
        var parent=showingOriginal;
        showingOriginal=rollingDie?.Source!=null&&ReferenceEquals(rollingDie.Wrapper,wrapper)?rollingDie:null;
        try{return wrapper.InternalRoll(target);}
        finally{showingOriginal=parent;}
    }
    private static void CaptureDieIcon(DiceIcon original,string title)
    {
        if(showingOriginal==null||showingOriginal!=rollingDie||showingOriginal.Icon!=null)
        {original.Roll(title);return;}
        showingOriginal.Icon=original;showingOriginal.Title=title;
    }
}
