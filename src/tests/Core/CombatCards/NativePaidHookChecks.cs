using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Aura.Core.Combat.Cards;

namespace Aura.Combat.Tests;

public static partial class CombatCardContractChecks
{
    private static void NativePaidHooks(string root)
    {
        // The ordinary board fixture bypasses both native TrueUse bodies and TryUse.
        // Install the real Harmony patches without starting the Unity scene or loading a save.
        var host=new NativeCombatCards(new Fixture(Path.Combine(root,"paid-hooks")).World);
        var witch=Assembly.Load("Witch");
        var script=witch.GetType("ScriptExecutor",true)!;
        var deck=witch.GetType("Witch.UI.Window.DeckUI",true)!;
        var selector=script.GetMethod("SelectDeckCards",BindingFlags.Instance|BindingFlags.NonPublic)!.GetParameters();
        var menu=deck.GetMethod("CreateDeckMenuForSelect")!.GetParameters();
        Assert(selector.Length==5&&menu.Length==3&&selector[1].ParameterType==menu[2].ParameterType&&
            selector[1].ParameterType==menu[1].ParameterType&&script.GetMethod("BurnCard")!=null&&script.GetMethod("ThrowCard")!=null,
            "Native selection source or entry changed.");
        var common=witch.GetType("CommonCardItem",true)!;
        var attack=witch.GetType("AttackCardItem",true)!;
        const BindingFlags instance=BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.DeclaredOnly;
        var points=new[]{common.GetMethod("$Rougamo_TryUse",instance)!,common.GetMethod("$Rougamo_TrueUse",instance)!,
            attack.GetMethod("$Rougamo_TrueUse",instance)!};
        var harmony=Assembly.Load("0Harmony");
        var info=harmony.GetType("HarmonyLib.Harmony",true)!.GetMethod("GetPatchInfo")!;
        var read=harmony.GetType("HarmonyLib.PatchProcessor",true)!.GetMethods()
            .Single(m=>m.Name=="GetCurrentInstructions" && m.GetParameters()[1].IsOut);
        MethodInfo[] Calls(MethodBase point)
        {
            var code=(IEnumerable)read.Invoke(null,new object?[]{point,null,int.MaxValue})!;
            return code.Cast<object>().Select(i=>i.GetType().GetField("operand")!.GetValue(i)).OfType<MethodInfo>().ToArray();
        }
        bool Installed(MethodBase method)
        {
            var patches=info.Invoke(null,new object[]{method});
            return patches!=null && ((IEnumerable<string>)patches.GetType().GetProperty("Owners")!.GetValue(patches)!)
                .Contains("Aura.Core.PaidCardContinuation");
        }
        for(int round=0;round<2;round++)
        {
            try
            {
                host.InstallPaidHooks();
                host.InstallPaidHooks();
                Assert(!host.ObservePickers(),"An inactive test host initialized the game script runtime.");
                Assert(points.All(Installed),"Missing native payment or common/attack continuation patch");
                var payment=Calls(points[0]);
                var hooks=payment.Where(m=>m.DeclaringType==typeof(NativeCombatCards)).Select(m=>m.Name);
                Assert(hooks.SequenceEqual(new[]{"WriteCardDebit","InvokeOrDeferEarly"}) &&
                    !payment.Any(m=>m.Name=="set_CurPowerCount"),"Only the actual TryUse debit may precede early callbacks");
                foreach(var point in points.Skip(1))
                {
                    var uses=Calls(point).Where(m=>m.Name is "TryUse" or "InterceptPaid").Select(m=>m.Name);
                    Assert(uses.SequenceEqual(new[]{"TryUse","InterceptPaid"}),"A paid play must cross the prelude exactly once");
                }
            }
            finally { host.Detach(); }
            Assert(!points.Any(Installed),"A paid-card hook survived unloading");
        }

        // Bind, but never execute, the actual Witch 27595138 closures. The old burn
        // callback ordinals now queue Instant and trigger Combo.
        Action Callback(string name)
        {
            var method=common.GetNestedTypes(BindingFlags.NonPublic).Append(common)
                .SelectMany(t=>t.GetMethods(instance|BindingFlags.Public))
                .Single(m=>m.Name==name && m.ReturnType==typeof(void) && m.GetParameters().Length==0);
            var target=FormatterServices.GetUninitializedObject(method.DeclaringType!);
            return (Action)method.CreateDelegate(typeof(Action),target);
        }
        var discard=Callback("<TryUse>b__11_0");
        var burn=Callback("<.cctor>b__5");
        var remove=Callback("<.cctor>b__6");
        var instant=Callback("<.cctor>b__7");
        var combo=Callback("<.cctor>b__8");
        var draw=Callback("ReturnToDrawPile");
        Action other=()=>throw new Exception("Foreign callback executed");
        Assert(NativeCombatCards.DispositionOnly(instant+combo+other)==null &&
            NativeCombatCards.DispositionOnly(instant+discard)==discard &&
            NativeCombatCards.DispositionOnly(combo+draw)==draw &&
            NativeCombatCards.DispositionOnly(burn+instant+remove+other)==burn+remove,
            "Cancelled play lost its native card destination or retained a gameplay effect");
    }
}
