using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAudit;

internal static class AuditTests
{
    internal static void Run()
    {
        var count = 0;
        void Check(bool condition, string name) { if (!condition) throw new Exception(name); count++; }
        void Reject(Action action) { try { action(); } catch (InvalidDataException) { count++; return; } throw new Exception("Invalid evidence was accepted."); }
        var baseline = Fixture("native"); var effective = Fixture("effective");
        var result = ScopeAudit.Build(baseline, effective);
        Check((bool)result.Summary["auditDispositionComplete"]! && !(bool)result.Summary["trainingEligible"]!, "Audit does not certify rules.");
        Check(result.Nodes.Single(n => (string?)n["kind"] == "definition")["source"]!.Value<string>() == "verified-native-definition", "False NativeIds alone cannot exclude native content.");
        Check(result.Nodes.Single(n => (string?)n["kind"] == "binding")["need"]!.Value<string>() == "U", "Dialogue/table names do not prove presentation-only.");
        Check(result.Nodes.Any(n => ((string)n["key"]!).Contains("membership-and-acquisition")), "Dynamic acquisition obligation was lost.");
        var changed = (JObject)effective.DeepClone(); changed["bindings"]![0]!["textHash"] = "other";
        Check(ScopeAudit.Build(baseline, changed).Nodes.Single(n => (string?)n["kind"] == "binding")["source"]!.Value<string>() == "overridden-native-dispatch", "Same ID concealed overridden dispatch.");
        changed = (JObject)effective.DeepClone(); changed["definitions"]![0]!["nativeOwner"] = "Extension.Author";
        Check(ScopeAudit.Build(baseline, changed).Nodes.Single(n => (string?)n["kind"] == "definition")["source"]!.Value<string>() == "overridden-native-definition", "Loader owner was ignored.");
        changed = (JObject)effective.DeepClone(); changed["bindings"]![0]!["targetEnvironmentResolved"] = false;
        Check(ScopeAudit.Build(baseline, changed).Nodes.Any(n => ((string)n["key"]!).Contains("closure-or-lua-environment")), "Opaque Lua environment was qualified.");
        changed = (JObject)effective.DeepClone(); changed["definitions"] = new JArray(); changed["bindings"] = new JArray();
        Check(ScopeAudit.Build(baseline, changed).Nodes.Any(n => (string?)n["source"] == "missing-native-binding"), "Removed baseline bindings disappeared from audit.");
        changed = (JObject)effective.DeepClone(); changed["nativeAssemblies"] = new JArray("different"); Reject(() => ScopeAudit.Build(baseline, changed));
        var dirtyBase = (JObject)baseline.DeepClone(); dirtyBase["patches"] = new JArray(new JObject { ["method"] = "changed" }); Reject(() => ScopeAudit.Build(dirtyBase, effective));
        changed = (JObject)effective.DeepClone(); changed["scopeRevision"] = "other"; Reject(() => ScopeAudit.Build(baseline, changed));
        changed = (JObject)effective.DeepClone(); changed["bindings"]![0]!["definition"] = "missing"; Reject(() => ScopeAudit.Build(baseline, changed));
        changed = (JObject)effective.DeepClone(); changed["patches"] = new JArray(new JObject { ["method"] = "hook" });
        Check(ScopeAudit.Build(baseline, changed).Edges.Any(e => (string?)e["kind"] == "unreviewed-runtime-impact" && !(bool)e["resolved"]!), "Global hooks failed to block roots.");
        Check((int)result.Summary["counts"]!["explicitEmptyBindings"]! == 1 && (int)result.Summary["counts"]!["qualifiedCombatRoots"]! == 0, "Empty entries inflated qualification.");
        var nativeHooks = (JObject)baseline.DeepClone();
        nativeHooks["methods"] = new JArray(new JObject { ["key"] = "native-achievement", ["assembly"] = "Witch", ["ilHash"] = "native" });
        nativeHooks["nativeModHooks"] = new JArray(new JObject { ["key"] = "Before:SkillItem.TrueUse", ["delegates"] = new JArray(new JObject { ["method"] = "native-achievement", ["ilHash"] = "native" }) });
        Check(ScopeAudit.Build(nativeHooks, effective).Nodes.Any(n => (string?)n["source"] == "missing-native-hook"), "Removed native hooks disappeared.");
        nativeHooks["nativeModHooks"]![0]!["delegates"]![0]!["ilHash"] = "changed"; Reject(() => ScopeAudit.Build(nativeHooks, effective));
        JObject Graph(params JObject[] instructions) => new() { ["key"] = "test", ["ilHash"] = "frozen", ["exceptionRegions"] = 0, ["unresolved"] = new JArray(), ["instructions"] = new JArray(instructions) };
        JObject Op(int offset, string name, int? target = null) { var op = new JObject { ["offset"] = offset, ["opcode"] = name }; if (target != null) op["target"] = target; return op; }
        var branch = ControlFlowAudit.Analyze(Graph(Op(0, "ldc.i4.0"), Op(1, "brfalse.s", 6), Op(3, "nop"), Op(4, "br.s", 7), Op(6, "nop"), Op(7, "ret")));
        Check(((JArray)branch["blocks"]!).Count == 4 && (bool)branch["completeControlFlow"]!, "Conditional paths did not join.");
        var loop = ControlFlowAudit.Analyze(Graph(Op(0, "nop"), Op(1, "br.s", 0), Op(3, "ret")));
        Check(((JArray)loop["cycles"]!).Count == 1 && !(bool)loop["blocks"]![1]!["ordinaryEntryReachable"]!, "Loop or retained unreachable tail was lost.");
        var switchOp = Op(1, "switch"); switchOp["targets"] = new JArray(18, 20);
        var switchGraph = ControlFlowAudit.Analyze(Graph(Op(0, "ldc.i4.0"), switchOp, Op(14, "ret"), Op(18, "ret"), Op(20, "ret")));
        Check(((JArray)switchGraph["blocks"]![0]!["successors"]!).Count == 3, "Switch fallthrough was lost.");
        Reject(() => ControlFlowAudit.Analyze(Graph(Op(0, "br.s", 1), Op(2, "ret"))));
        Reject(() => ControlFlowAudit.Analyze(Graph(Op(0, "nop"), Op(0, "ret"))));
        Reject(() => ControlFlowAudit.Analyze(Graph(Op(0, "unknown-opcode"))));
        Check(!(bool)ControlFlowAudit.Analyze(Graph(Op(0, "nop")))["completeControlFlow"]!, "Fallthrough past method end passed.");
        var exception = Graph(Op(0, "ret")); exception["exceptionRegions"] = 1;
        Check(!(bool)ControlFlowAudit.Analyze(exception)["completeControlFlow"]!, "Omitted exception edges were certified.");
        Check(!(bool)branch["typesAndLocalMergesValidated"]! && !(bool)branch["executableProgramCertified"]!, "Structural CFG became executable certification.");
        Console.WriteLine($"Rule scope audit: {count} assertions passed.");
    }
    private static JObject Fixture(string mode)
    {
        var value = JObject.Parse("""
    {"schema":"aura.rule-provenance-inventory.v1","mode":"native","trainingEligible":false,"scopeRevision":"r1",
     "nativeAssemblies":[{"name":"AllScripts","sha256":"frozen"}],"patches":[],"nativeModHooks":[],"compiled":[],"methods":[],
     "definitions":[{"key":"definition:Dialogue/a","id":"a","type":"Dialogue","hash":"same","fields":{"Id":"a","UseScript":""},"tableFields":{},"locked":false,"nativeOwner":null,"declaredNativeId":false}],
     "bindings":[{"key":"binding:Dialogue/a/UseScript","definition":"definition:Dialogue/a","definitionHash":"same","text":"","textHash":"empty","dispatch":"empty","delegates":[],"targetEnvironmentResolved":true}],
     "roots":[{"key":"root:ordinary","need":"A","candidateTables":["*"],"reason":"all unresolved candidates retained"}]}
    """);
        value["mode"] = mode; return value;
    }
}
