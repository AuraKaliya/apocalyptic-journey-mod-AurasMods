using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeEnemySpawnPrograms
{
    public const string Prefix = "native:framework/enemy-spawn/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var b = new NativeFlowBuilder("native.enemy-spawn."); b.I("allocate", "owner", "definition"); b.I("intent-configs", "configs", "owner"); b.C("index", StateValue.Int32(0));
        b.Label("loop"); b.Primitive("native.flow.more", "more", "configs", "index"); b.Branch("more", "card"); b.Jump("plan");
        b.Label("card"); b.Primitive("native.flow.at", "card", "configs", "index"); b.C("phase", StateValue.Text("InitScript")); b.Primitive("native.action.script", "program", "card", "phase"); b.DynamicCall("program", "card");
        b.I("heap-add", "", "owner", "card"); b.Increment("index"); b.Jump("loop");
        b.Label("plan"); b.Call(NativeIntentPrograms.Prefix + "plan", "", "owner"); b.Primitive("native.turn.assign-intents", "", "owner"); b.I("append", "card", "owner");
        b.C("phase", StateValue.Text("InitScript")); b.Primitive("native.action.script", "program", "card", "phase"); b.DynamicCall("program", "card"); b.Call(NativeBattleFlowPrograms.Prefix + "drain"); b.Return("owner");
        return new[] { b.Build(Prefix + "spawn", "definition") };
    }
}
