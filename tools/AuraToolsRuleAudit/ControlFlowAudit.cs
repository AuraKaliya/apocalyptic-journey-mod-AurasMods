using System.Reflection;
using System.Reflection.Emit;
using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAudit;

// The same recorded CIL inventory used for source provenance supplies the batch
// compiler worklist. This pass certifies only normal control-flow structure.
// It cannot promote a program: stack/local types and exception unwinding still
// require the executable frontend, and unreachable blocks are never discarded.
internal static class ControlFlowAudit
{
    private static readonly Dictionary<string, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(o => o.Name!, StringComparer.Ordinal);

    internal static JObject Analyze(JObject method)
    {
        var instructions = ((JArray)method["instructions"]!).Cast<JObject>().ToArray();
        var offsets = instructions.Select(i => (int)i["offset"]!).ToArray();
        if (offsets.Distinct().Count() != offsets.Length || offsets.Any(o => o < 0) || !offsets.SequenceEqual(offsets.OrderBy(o => o)))
            throw new InvalidDataException("Invalid instruction offsets: " + method["key"]);
        var index = offsets.Select((offset, position) => (offset, position)).ToDictionary(p => p.offset, p => p.position);
        var leaders = new SortedSet<int>(); var successors = new Dictionary<int, int[]>(); var issues = new JArray();
        if (offsets.Length > 0)
        {
            if (offsets[0] != 0) throw new InvalidDataException("Missing CIL entry instruction.");
            leaders.Add(0);
        }
        for (var i = 0; i < instructions.Length; i++)
        {
            var item = instructions[i]; var name = (string)item["opcode"]!;
            if (!Codes.TryGetValue(name, out var code)) throw new InvalidDataException("Unknown CIL instruction: " + name);
            var targets = new List<int>(); var next = i + 1 < instructions.Length ? offsets[i + 1] : (int?)null;
            var branch = code.OperandType == OperandType.InlineBrTarget || code.OperandType == OperandType.ShortInlineBrTarget;
            var conditional = code.FlowControl == FlowControl.Cond_Branch;
            var terminal = code.FlowControl == FlowControl.Return || code.FlowControl == FlowControl.Throw || code == OpCodes.Jmp;
            if (branch) targets.Add((int?)item["target"] ?? throw new InvalidDataException("Missing branch operand."));
            if (code == OpCodes.Switch)
            {
                if (item["targets"] is not JArray cases) throw new InvalidDataException("Missing switch table.");
                targets.AddRange(cases.Select(t => (int)t));
            }
            foreach (var target in targets)
            {
                if (!index.ContainsKey(target)) throw new InvalidDataException("Branch target is not an instruction boundary: " + target);
                leaders.Add(target);
            }
            var fallthrough = !terminal && (!branch || conditional);
            if (fallthrough && next.HasValue) targets.Add(next.Value);
            else if (fallthrough && !next.HasValue) issues.Add("method-falls-through:" + offsets[i]);
            if ((branch || conditional || terminal) && next.HasValue) leaders.Add(next.Value);
            successors[offsets[i]] = targets.Distinct().ToArray();
        }
        var starts = leaders.ToArray(); var blocks = new JArray(); var owner = new Dictionary<int, int>();
        for (var i = 0; i < starts.Length; i++)
        {
            var entries = offsets.Where(o => o >= starts[i] && (i + 1 == starts.Length || o < starts[i + 1])).ToArray();
            foreach (var offset in entries) owner[offset] = starts[i];
            blocks.Add(new JObject { ["start"] = starts[i], ["instructions"] = new JArray(entries), ["last"] = entries.Last() });
        }
        var graph = new Dictionary<int, int[]>();
        foreach (var block in blocks.Cast<JObject>())
        {
            var start = (int)block["start"]!;
            var targets = successors[(int)block["last"]!].Select(o => owner[o]).Distinct().ToArray();
            graph[start] = targets; block["successors"] = new JArray(targets);
        }
        var reachable = Reach(graph, offsets.Length > 0 ? 0 : (int?)null);
        foreach (var block in blocks.Cast<JObject>()) block["ordinaryEntryReachable"] = reachable.Contains((int)block["start"]!);
        var cycles = Cycles(graph);
        var exceptionRegions = (int)method["exceptionRegions"]!;
        if (exceptionRegions != 0) issues.Add("exception-region-edges-and-unwind-unresolved");
        if (instructions.Length == 0) issues.Add("no-cil-body");
        if (((JArray)method["unresolved"]!).Count > 0) issues.Add("metadata-operands-unresolved");
        return new JObject { ["key"] = method["key"], ["ilHash"] = method["ilHash"], ["blocks"] = blocks,
            ["cycles"] = cycles, ["issues"] = issues, ["normalEdgesValidated"] = true,
            ["completeControlFlow"] = issues.Count == 0, ["typesAndLocalMergesValidated"] = false,
            ["executableProgramCertified"] = false, ["unreachableBlocksExcluded"] = false };
    }

    internal static JObject Worklist(JObject inventory, IReadOnlyCollection<JObject> analyses)
    {
        var methods = ((JArray)inventory["methods"]!).Cast<JObject>().ToDictionary(m => (string)m["key"]!, StringComparer.Ordinal);
        var requiredBy = methods.Keys.ToDictionary(k => k, _ => new HashSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var binding in ((JArray)inventory["bindings"]!).Cast<JObject>())
        {
            var pending = new Stack<string>(((JArray)binding["delegates"]!).Select(d => (string)d["method"]!)); var seen = new HashSet<string>(StringComparer.Ordinal);
            while (pending.Count > 0)
            {
                var key = pending.Pop(); if (!seen.Add(key) || !methods.TryGetValue(key, out var method)) continue;
                requiredBy[key].Add((string)binding["key"]!);
                foreach (var reference in (JArray)method["references"]!)
                    if (methods.ContainsKey((string)reference["member"]!)) pending.Push((string)reference["member"]!);
            }
        }
        var operationUsers = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void Operation(string key, string method)
        {
            if (!operationUsers.TryGetValue(key, out var users)) operationUsers.Add(key, users = new HashSet<string>(StringComparer.Ordinal));
            users.Add(method);
        }
        foreach (var method in methods.Values)
        {
            var key = (string)method["key"]!;
            foreach (var instruction in (JArray)method["instructions"]!)
            {
                Operation("opcode:" + instruction["opcode"], key);
                if (instruction["member"]?.Type == JTokenType.String) Operation("member:" + instruction["member"], key);
            }
            if ((int)method["exceptionRegions"]! > 0) Operation("family:exception-regions", key);
        }
        var rows = operationUsers.Select(p => new JObject { ["operation"] = p.Key, ["methods"] = p.Value.Count,
            ["affectedBindings"] = p.Value.SelectMany(m => requiredBy[m]).Distinct(StringComparer.Ordinal).Count(),
            ["support"] = "not-evaluated-by-structural-pass" }).OrderByDescending(r => (int)r["affectedBindings"]!).ThenBy(r => (string)r["operation"]!, StringComparer.Ordinal).ToArray();
        return new JObject { ["schema"] = "aura.batch-cil-worklist.v1", ["scopeRevision"] = inventory["scopeRevision"],
            ["stage"] = "P1-started", ["phaseComplete"] = false, ["trainingEligible"] = false,
            ["methodCount"] = analyses.Count, ["blocks"] = analyses.Sum(a => ((JArray)a["blocks"]!).Count),
            ["methodsWithCycles"] = analyses.Count(a => ((JArray)a["cycles"]!).Count > 0),
            ["completeStructuralGraphs"] = analyses.Count(a => (bool)a["completeControlFlow"]!),
            ["unresolvedStructuralGraphs"] = analyses.Count(a => !(bool)a["completeControlFlow"]!),
            ["qualifiedPrograms"] = 0, ["operations"] = new JArray(rows),
            ["limitation"] = "Whole-body operation and reverse-dependency inventory, not semantic blocker certification; stack/local merges, effects and independent transitions remain required." };
    }

    private static HashSet<int> Reach(Dictionary<int, int[]> graph, int? start)
    {
        var result = new HashSet<int>(); if (start == null) return result;
        var pending = new Stack<int>(); pending.Push(start.Value);
        while (pending.Count > 0) { var node = pending.Pop(); if (!result.Add(node)) continue; foreach (var next in graph[node]) pending.Push(next); }
        return result;
    }
    private static JArray Cycles(Dictionary<int, int[]> graph)
    {
        var order = new List<int>(); var visited = new HashSet<int>();
        foreach (var start in graph.Keys)
        {
            var stack = new Stack<(int Node, bool Exit)>(); stack.Push((start, false));
            while (stack.Count > 0)
            {
                var frame = stack.Pop();
                if (frame.Exit) { order.Add(frame.Node); continue; }
                if (!visited.Add(frame.Node)) continue;
                stack.Push((frame.Node, true)); foreach (var next in graph[frame.Node]) stack.Push((next, false));
            }
        }
        var reverse = graph.Keys.ToDictionary(k => k, _ => new List<int>());
        foreach (var pair in graph) foreach (var next in pair.Value) reverse[next].Add(pair.Key);
        visited.Clear(); var result = new JArray();
        foreach (var start in order.AsEnumerable().Reverse())
        {
            if (visited.Contains(start)) continue;
            var group = new List<int>(); var stack = new Stack<int>(); stack.Push(start);
            while (stack.Count > 0) { var node = stack.Pop(); if (!visited.Add(node)) continue; group.Add(node); foreach (var next in reverse[node]) stack.Push(next); }
            if (group.Count > 1 || graph[start].Contains(start)) result.Add(new JArray(group.OrderBy(n => n)));
        }
        return result;
    }
}
