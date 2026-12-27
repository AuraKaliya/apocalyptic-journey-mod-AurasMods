#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Data.Save;
using HarmonyLib;
using Michsky.MUIP;
using Witch.UI.Window;

namespace Aura.Core.Combat.Cards;

internal sealed partial class NativeCombatCards
{
    private const string PaidPatch="Aura.Core.PaidCardContinuation";
    private static readonly MethodInfo OriginalTry=AccessTools.Method(typeof(CommonCardItem),"TryUse",Type.EmptyTypes);
    private static readonly MethodInfo InvokeCallback=AccessTools.Method(typeof(Action),nameof(Action.Invoke));
    private static bool tailsBound;
    private Harmony? paidHooks;

    private static MethodInfo PaidMethod(string name)=>AccessTools.Method(typeof(NativeCombatCards),name)
        ??throw new MissingMethodException(typeof(NativeCombatCards).FullName,name);

    internal void InstallPaidHooks()
    {
        if(paidHooks!=null)return;
        var hooks=new Harmony(PaidPatch);
        var common=AccessTools.DeclaredMethod(typeof(CommonCardItem),"$Rougamo_TrueUse",Type.EmptyTypes);
        var attack=AccessTools.DeclaredMethod(typeof(AttackCardItem),"$Rougamo_TrueUse",Type.EmptyTypes);
        // The two stand-ins belong solely to Core. They contain only the original native suffix.
        if(!tailsBound)
        {
            Harmony.ReversePatch(common,new HarmonyMethod(PaidMethod(nameof(CommonTail))),PaidMethod(nameof(OriginalSuffix)));
            Harmony.ReversePatch(attack,new HarmonyMethod(PaidMethod(nameof(AttackTail))),PaidMethod(nameof(OriginalSuffix)));
            tailsBound=true;
        }
        try
        {
            hooks.Patch(AccessTools.DeclaredMethod(typeof(CommonCardItem),"$Rougamo_TryUse",Type.EmptyTypes),
                transpiler:new HarmonyMethod(PaidMethod(nameof(ObserveNativePayment))));
            foreach(var original in new[]{common,attack})
            {
                hooks.Patch(original,transpiler:new HarmonyMethod(PaidMethod(nameof(HoldAfterPayment))));
                hooks.Patch(AccessTools.DeclaredMethod(original.DeclaringType,"TrueUse",Type.EmptyTypes),
                    prefix:new HarmonyMethod(PaidMethod(nameof(AllowCard))));
            }
            hooks.Patch(AccessTools.Method(typeof(SkillItem),"TrueUse",Type.EmptyTypes),prefix:new HarmonyMethod(PaidMethod(nameof(AllowSkill))));
            // Number-key card selection reads Keyboard.current directly, outside the gameplay input actions.
            foreach(var name in new[]{"OnEndTurnInput","UpdateCardKeyboardShortcut"})
                hooks.Patch(AccessTools.DeclaredMethod(typeof(FightUI),name),prefix:new HarmonyMethod(PaidMethod(nameof(AllowBattleShortcut))));
            foreach(var name in new[]{"OnPointerClick","OnSubmit"})
                hooks.Patch(AccessTools.DeclaredMethod(typeof(ButtonManager),name),prefix:new HarmonyMethod(PaidMethod(nameof(AllowTurnButton))));
            hooks.Patch(AccessTools.Method(typeof(FightUI),nameof(FightUI.onChangeTurnBtn)),prefix:new HarmonyMethod(PaidMethod(nameof(BeforePersonalEnd))));
            hooks.Patch(AccessTools.DeclaredMethod(typeof(FightUI),"OnEndTurnInput"),prefix:new HarmonyMethod(PaidMethod(nameof(MarkShortcut))),finalizer:new HarmonyMethod(PaidMethod(nameof(UnmarkInput))));
            foreach(var name in new[]{"OnPointerClick","OnSubmit"})
                hooks.Patch(AccessTools.DeclaredMethod(typeof(ButtonManager),name),prefix:new HarmonyMethod(PaidMethod(nameof(MarkButton))),finalizer:new HarmonyMethod(PaidMethod(nameof(UnmarkInput))));
            paidHooks=hooks;
        }
        catch {hooks.UnpatchAll(PaidPatch);throw;}
    }

    // No reconstruction of the original use loop, event sequence, or tag callbacks.
    // Locals and internal branches in the suffix are copied by Harmony from this game build.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CommonTail(CommonCardItem self,(bool,Action?) result)=>throw new InvalidOperationException("Unbound common paid tail.");
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AttackTail(AttackCardItem self,(bool,Action?) result)=>throw new InvalidOperationException("Unbound attack paid tail.");

    private static int TryPosition(List<CodeInstruction> body)
    {
        var matches=body.Select((line,index)=>(line,index)).Where(x=>x.line.Calls(OriginalTry)).ToArray();
        if(matches.Length!=1)throw new InvalidOperationException("Expected one native TryUse in the paid-card body.");
        return matches[0].index;
    }

    private static IEnumerable<CodeInstruction> OriginalSuffix(IEnumerable<CodeInstruction> instructions)
    {
        var body=instructions.ToList();
        int beginning=TryPosition(body)+1;
        if(body.Skip(beginning).Count(i=>i.Calls(InvokeCallback))!=1)
            throw new InvalidOperationException("Expected one native after-use callback in TrueUse.");
        yield return new CodeInstruction(OpCodes.Ldarg_1);
        for(int i=beginning;i<body.Count;i++)yield return body[i];
    }

    // Witch 27595138 decides the timing once in TryUse. Only the early branch invokes
    // the delegate here. The returned delegate (including Ouroboros) stays in TrueUse.
    private static IEnumerable<CodeInstruction> ObserveNativePayment(IEnumerable<CodeInstruction> instructions)
    {
        var body=instructions.ToList();
        var setter=AccessTools.PropertySetter(typeof(FightPlayer),nameof(FightPlayer.CurPowerCount));
        int write=body.FindIndex(i=>i.Calls(setter));
        if(write<1 || body[write-1].opcode!=OpCodes.Sub || body.FindLastIndex(i=>i.Calls(setter))!=write)
            throw new InvalidOperationException("Expected one native power debit in CommonCardItem.TryUse.");
        // At sub the stack already holds the player, original power and computed debit.
        body[write-1].opcode=OpCodes.Ldarg_0;
        body[write].opcode=OpCodes.Call;
        body[write].operand=PaidMethod(nameof(WriteCardDebit));

        int at=body.FindIndex(i=>i.Calls(InvokeCallback));
        bool hasTiming=false;
        for(int i=write+1;i<at;i++)
            if(body[i-1].LoadsConstant((int)GameVar.LateThrow) && body[i].opcode==OpCodes.Call &&
                body[i].operand is MethodInfo method && method.DeclaringType==typeof(GameSaveManager) &&
                method.Name=="GetValue" && method.ReturnType==typeof(bool))hasTiming=true;
        if(!hasTiming || body.FindLastIndex(i=>i.Calls(InvokeCallback))!=at)
            throw new InvalidOperationException("Expected the early LateThrow callback in CommonCardItem.TryUse.");
        body[at].opcode=OpCodes.Ldarg_0;
        body[at].operand=null;
        body.Insert(at+1,new CodeInstruction(OpCodes.Call,PaidMethod(nameof(InvokeOrDeferEarly))));
        return body;
    }

    private static IEnumerable<CodeInstruction> HoldAfterPayment(IEnumerable<CodeInstruction> instructions,ILGenerator generator)
    {
        var body=instructions.ToList();
        int after=TryPosition(body)+1;
        var immediate=generator.DefineLabel();
        // The shipped Harmony exposes mscorlib.Label; netstandard2.1 omits that type forwarder.
        // Both are the same Unity Mono label at runtime.
        var labels=(IList)AccessTools.Field(typeof(CodeInstruction),"labels").GetValue(body[after]);
        labels.Add(immediate);
        body.InsertRange(after,new[]{
            new CodeInstruction(OpCodes.Dup),new CodeInstruction(OpCodes.Ldarg_0),
            new CodeInstruction(OpCodes.Call,PaidMethod(nameof(InterceptPaid))),
            new CodeInstruction(OpCodes.Brfalse,immediate),new CodeInstruction(OpCodes.Pop),new CodeInstruction(OpCodes.Ret)});
        return body;
    }

    private static bool AllowCard(CommonCardItem __instance)=>!ReferenceEquals(current?.resumingItem,__instance) &&
        (!BlocksPaidInput() || !ReferenceEquals(__instance.status,FightPlayer.Instance?.Status));
    private static bool AllowSkill(SkillItem __instance)=>!BlocksPaidInput() || !ReferenceEquals(__instance.status,FightPlayer.Instance?.Status);
    private static bool AllowBattleShortcut()=>!BlocksBattleInput()&&!Presentation.UnityViewHost.BlockBattleShortcut;
    private static bool AllowTurnButton(ButtonManager __instance)=>!BlocksBattleInput() || __instance!=UI?.turnButton;
    private static bool BlocksPaidInput()=>current?.heldPlay!=null||current?.closingTurn!=null||current?.world.SettlementPending?.Invoke()==true;
    private static bool BlocksBattleInput()
    {
        var host=current;
        if(host==null)return false;
        if(BlocksPaidInput())return true;
        if(host.releasedInputFrame<0)return false;
        if(host.releasedInputFrame==UnityEngine.Time.frameCount)return true;
        host.releasedInputFrame=-1;
        return false;
    }
}
