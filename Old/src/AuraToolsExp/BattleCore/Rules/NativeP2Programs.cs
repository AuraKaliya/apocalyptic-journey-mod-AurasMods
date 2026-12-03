using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeP2Programs
{
    public static IReadOnlyList<RuleProgram> All { get; } = NativeBattleFlowPrograms.All.Concat(NativeTurnPrograms.All).Concat(NativeTurnCardPrograms.All)
        .Concat(NativeTerminalPrograms.All).Concat(NativeEnemySpawnPrograms.All).Concat(NativePresentationTimeline.Programs)
        .Concat(new[] { NativeUnityCoroutineQueue.Program }).Concat(NativeAmbientPrograms.All).Concat(NativeCardScriptPrograms.All).Concat(NativeDicePrograms.All).Concat(NativeCombatExtensionPrograms.All).Concat(NativeComplexCardPrograms.All).Concat(NativeTargetPrograms.All).Concat(NativeEnumerablePrograms.All).Concat(NativeCardObjectPrograms.All).Concat(NativeP3OperationPrograms.All).Concat(NativeHandSelectionPrograms.All).Concat(NativeRewardPrograms.All).Concat(Finishes()).ToArray();
    private static IEnumerable<RuleProgram> Finishes()
    {
        foreach (var name in new[] { "draw-after-wait", "draw-finish", "card-destroy", "shuffle-finish", "grave-enter-finish", "grave-revive-finish" })
        {
            var b = new NativeFlowBuilder("native.presentation-finish.");
            if (name == "card-destroy") { b.I("view", "view", "owner"); b.Event("clear-native-owner", "", "view"); }
            b.I(name, "", "owner"); b.Return(); yield return b.Build(NativeTurnCardPrograms.Prefix + name, "owner");
        }
    }
}
