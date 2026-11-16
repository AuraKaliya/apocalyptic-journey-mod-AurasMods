using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class CilClosureCompilerTests
{
    private sealed class Bindings : ICilEffectBindings
    {
        public string TypeOf(Type type) => type == typeof(int) ? "i4" : type == typeof(string) ? "text" : "opaque:" + type.FullName;
        public CilEffectBinding? Resolve(MemberInfo member) => null;
    }
    private static int Shared(int seed)
    {
        var value = seed;
        Func<int> read = () => value;
        Action increment = () => value += 3;
        increment(); value += 5; return read();
    }
    private static void TwoUnsupportedCallbacks(int seed)
    {
        Action first = () => _ = Math.Abs(seed);
        Action second = () => _ = Math.Sign(seed);
        first(); second();
    }
    internal static int Run(BattleSnapshot snapshot)
    {
        var count = 0;
        void Check(bool valid, string message) { if (!valid) throw new InvalidOperationException(message); count++; }
        var bindings = new CilClosureBindings(new Bindings(), t => t.DeclaringType == typeof(CilClosureCompilerTests) && t.Name.Contains("DisplayClass"));
        var result = CilRuleCompiler.Compile(typeof(CilClosureCompilerTests).GetMethod(nameof(Shared), BindingFlags.NonPublic | BindingFlags.Static)!, "test:compiled-closure", new[] { "seed" }, bindings);
        Check(result.Program != null, string.Join(";", result.Issues));
        var programs = bindings.Programs.Append(result.Program!).Select(p => RuleProgramJson.Decode(RuleProgramJson.Encode(p))).ToArray();
        Check(programs.Length == 3 && programs.All(p => p.SchemaVersion == 3), "Callback bodies and heap layouts use v3 transport");
        var source = snapshot.Fork(); source.Frames.Clear(); source.Boundary = DecisionBoundary.Action;
        foreach (var seed in new[] { -4, 0, 7, int.MaxValue })
        {
            var machine = RuleMachine.Start(source.Build(), programs, result.Program!.Id, 5, new[] { StateValue.Int32(seed) }, "compiled-closure");
            var pauses = 0;
            while (true)
            {
                var progress = machine.Advance(1);
                if (progress.Kind == RuleAdvanceKind.Completed) break;
                Check(progress.Kind == RuleAdvanceKind.BudgetIncomplete, progress.Detail);
                machine = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs);
                if (++pauses > 300) throw new InvalidOperationException("Closure program did not drain.");
            }
            Check(machine.ReturnValue!.AsInt32() == Shared(seed), "Shared mutable capture agrees with CLR across every instruction boundary");
            var heap = machine.Snapshot().Entities.Where(e => e.Definition == "cil:delegate/v1").ToArray();
            Check(heap.Length == 2 && heap[0].Fields["target"].AsReference() == heap[1].Fields["target"].AsReference(), "Distinct delegates retain their shared target identity");
        }
        Check(source.Entities.Values.All(e => !e.Definition.StartsWith("cil:heap/")), "Compilation and execution preserve source state");
        var original = System.Text.Encoding.UTF8.GetString(RuleProgramJson.Encode(result.Program!));
        var rejected = false;
        try { RuleProgramJson.Decode(System.Text.Encoding.UTF8.GetBytes(original.Replace("aura.rule-program.v3", "aura.rule-program.v2"))); }
        catch (System.IO.InvalidDataException) { rejected = true; }
        Check(rejected, "Heap instruction version cannot be downgraded");
        var blocked = CilRuleCompiler.Compile(typeof(CilClosureCompilerTests).GetMethod(nameof(TwoUnsupportedCallbacks), BindingFlags.NonPublic | BindingFlags.Static)!,
            "test:all-callback-blockers", new[] { "seed" }, bindings);
        Check(blocked.Program == null && blocked.Issues.Any(i => i.Contains("System.Math.Abs")) && blocked.Issues.Any(i => i.Contains("System.Math.Sign")),
            "An unsupported callback does not hide later callback dependency blockers");
        return count;
    }
}
