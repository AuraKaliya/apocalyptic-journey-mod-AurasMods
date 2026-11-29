using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>CardItem.RunScript: enchantment first, base second; Draw/Drop restore both target scopes.</summary>
public static class NativeCardScriptPrograms
{
    public const string Prefix = "native:framework/card-script/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var b = new NativeFlowBuilder("native.card-script.");
        b.I("scope", "scope", "card", "phase"); b.Defer("restore", "scope"); b.I("bind-enchantment", "enchantment", "scope"); b.C("nil", StateValue.Reference(0)); b.Equal("none", "enchantment", "nil"); b.Branch("none", "base");
        b.Primitive("native.action.script", "program", "enchantment", "phase"); b.DynamicCall("program", "enchantment");
        b.Label("base"); b.C("pre", StateValue.Text("PreUseScript")); b.Equal("skip", "phase", "pre"); b.Branch("skip", "done");
        b.Primitive("native.action.script", "program", "card", "phase"); b.DynamicCall("program", "card"); b.Label("done"); b.Return();
        return new[] { b.Build(Prefix + "run", "card", "phase") };
    }
}
