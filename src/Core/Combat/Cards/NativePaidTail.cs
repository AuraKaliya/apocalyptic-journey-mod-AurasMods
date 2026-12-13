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
    private static bool tailsBound;
    private Harmony? paidHooks;

    private static MethodInfo PaidMethod(string name)=>AccessTools.Method(typeof(NativeCombatCards),name)
        ??throw new MissingMethodException(typeof(NativeCombatCards).FullName,name);

    private void InstallPaidHooks()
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
    private static void CommonTail(CommonCardItem self,(bool,Action?) result,bool late)=>throw new InvalidOperationException("Unbound common paid tail.");
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AttackTail(AttackCardItem self,(bool,Action?) result,bool late)=>throw new InvalidOperationException("Unbound attack paid tail.");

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
        yield return new CodeInstruction(OpCodes.Ldarg_1);
        int reads=0;
        for(int i=beginning;i<body.Count;i++)
        {
            var line=body[i];
            if(line.opcode==OpCodes.Call && line.operand is MethodInfo method && method.DeclaringType==typeof(GameSaveManager)
                && method.Name=="GetValue" && method.ReturnType==typeof(bool) && body[i-1].LoadsConstant((int)GameVar.LateThrow))
            {
                reads++;
                yield return new CodeInstruction(OpCodes.Pop).MoveLabelsFrom(line).MoveBlocksFrom(line);
                yield return new CodeInstruction(OpCodes.Ldarg_2);
            }
            else yield return line;
        }
        if(reads!=2)throw new InvalidOperationException("Expected both native LateThrow reads after TryUse.");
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
    private static bool AllowBattleShortcut()=>!BlocksBattleInput();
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
