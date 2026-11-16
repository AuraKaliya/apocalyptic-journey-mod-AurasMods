using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAudit;

internal static class RequiredScopeTests
{
    internal static void Run()
    {
        var count = 0;
        void Check(bool condition, string why) { if (!condition) throw new InvalidOperationException(why); count++; }
        void Reject(Action action) { try { action(); } catch (InvalidDataException) { count++; return; } throw new Exception("Invalid scope was accepted."); }
        var native = JObject.Parse("""
        {"schema":"aura.rule-provenance-inventory.v1","mode":"native","trainingEligible":false,"scopeRevision":"fixture-r2","rootContractSha256":"contract",
         "nativeAssemblies":[{"name":"Witch","sha256":"w"},{"name":"Witch.Core","sha256":"c"},{"name":"AllScripts","sha256":"a"}],
         "definitions":[{"key":"definition:Card/a","id":"a","type":"Card","hash":"definition","fields":{"Id":"a","UseScript":""},"tableFields":{},"locked":false,"nativeOwner":null}],
         "bindings":[{"key":"binding:Card/a/UseScript","definition":"definition:Card/a","definitionHash":"definition","text":"","textHash":"empty","dispatch":"empty","delegates":[],"targetEnvironmentResolved":true}],
         "methods":[{"key":"Witch:1:Host::Use","assembly":"Witch","type":"Host","name":"Use","token":1,"ilHash":"body","references":[],"strings":[],"exceptionRegions":0,"unresolved":[]}],
         "roots":[{"key":"root:use","need":"C","methods":[{"key":"Witch:1:Host::Use","selector":"Use","role":"entry","ilHash":"body"}],"candidateTables":["Card"],"externalOperations":["choose"],"reason":"fixture"}],
         "compiled":[],"nativeModHooks":[],"patches":[]}
        """);
        var effective = (JObject)native.DeepClone(); effective["mode"] = "effective";
        var contract = JObject.Parse("""
        {"schemaVersion":1,"kind":"native-required-root-contract","profile":"fixture","scopeRevision":"fixture-r2",
         "roots":[{"id":"use","need":"C","methods":["Use"],"candidateTables":["Card"],"externalOperations":["choose"]}]}
        """);
        var compilation = JObject.Parse("""
        {"phase":"P5","archiveSha256":"archive","nativeAssemblies":{"Witch":"w","Witch.Core":"c","AllScripts":"a"},"externalOperations":["choose"],
         "definitionInventory":[{"key":"definition:Card/a","hash":"definition","type":"Card","id":"a"}],
         "bindings":[{"binding":"binding:Card/a/UseScript","definitionHash":"definition","dispatch":"empty","sourceMethod":null,"compiled":true,"shape":"empty","program":"native:a/UseScript","issues":[]}],
         "acquisitionInventory":[{"id":"a","type":"Card","definitionHash":"definition"}],"literalDependencyEdges":[]}
        """);
        JObject Build(JObject? c = null, JObject? e = null, JObject? r = null) => RequiredScope.Build(native, e ?? effective, c ?? compilation, r ?? contract, "contract");
        var scope = Build();
        Check((bool)scope["declaredEntryInventoryComplete"]! && !(bool)scope["semanticClosureComplete"]!, "Verified entries cannot certify dynamic scope.");
        Check((bool)scope["bindings"]![0]!["emptyVerified"]!, "Only genuinely absent callbacks qualify as empty bodies.");
        Check(((JArray)scope["roots"]![0]!["requiredCapabilities"]!).Count == 4 && ((JObject)scope["requiredDependencies"]!).ContainsKey("semantic:binding:Card/a/UseScript"), "Root obligations and capability edges are frozen together.");
        var changed = (JObject)compilation.DeepClone(); changed["bindings"] = new JArray(); Reject(() => Build(changed));
        changed = (JObject)compilation.DeepClone(); changed["definitionInventory"]![0]!["hash"] = "different"; Reject(() => Build(changed));
        changed = (JObject)compilation.DeepClone(); changed["externalOperations"] = new JArray("choose", "new-operation"); Reject(() => Build(changed));
        changed = (JObject)compilation.DeepClone(); changed["nativeAssemblies"]!["Witch"] = "other-host"; Reject(() => Build(changed));
        var wrong = (JObject)effective.DeepClone(); wrong["rootContractSha256"] = "changed-contract"; Reject(() => Build(e: wrong));
        wrong = (JObject)effective.DeepClone(); wrong["methods"]![0]!["ilHash"] = "changed-method"; Reject(() => Build(e: wrong));
        wrong = (JObject)effective.DeepClone(); wrong["roots"] = new JArray(); Reject(() => Build(e: wrong));
        changed = (JObject)compilation.DeepClone(); changed["bindings"]![0]!["dispatch"] = "cached-delegate";
        changed["bindings"]![0]!["sourceMethod"] = new JObject { ["assembly"] = "Witch", ["type"] = "LuaWrapper", ["method"] = "Invoke", ["token"] = 2, ["ilHash"] = "wrapper", ["targetType"] = "LuaEnvironment", ["invocationCount"] = 1 };
        changed["bindings"]![0]!["compiled"] = false;
        var materialized = Build(changed);
        Check(!(bool)materialized["bindings"]![0]!["emptyVerified"]! && !(bool)materialized["bindings"]![0]!["dispatchIdentityResolved"]!, "An empty field later bound to Lua remains unresolved.");
        Check((int)materialized["counts"]!["dispatchEvolutionPending"]! == 1, "Load-boundary dispatch changes stay visible.");
        const string emptyHash = "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855";
        native["bindings"]![0]!["textHash"] = emptyHash; effective["bindings"]![0]!["textHash"] = emptyHash;
        changed["bindings"]![0]!["shape"] = "lua-observed-source"; changed["bindings"]![0]!["compiled"] = true;
        changed["bindings"]![0]!["luaSource"] = new JObject { ["schema"] = "aura.lua-dispatch-source.v1", ["source"] = "", ["sourceSha256"] = emptyHash,
            ["chunkName"] = "UseScript", ["origin"] = "observed-load-string-result", ["wrapperVerified"] = true, ["disposed"] = false };
        var observedLua = Build(changed);
        Check((bool)observedLua["bindings"]![0]!["dispatchIdentityResolved"]! && !(bool)observedLua["bindings"]![0]!["emptyVerified"]! && !(bool)observedLua["bindings"]![0]!["semanticQualified"]!,
            "Observed Lua source resolves dispatch identity without qualifying environment execution as an absent callback.");
        changed["bindings"]![0]!["luaSource"]!["source"] = "side_effect()";
        Check(!(bool)Build(changed)["bindings"]![0]!["dispatchIdentityResolved"]!, "An observed wrapper cannot authenticate different source text.");
        changed["bindings"]![0]!["luaSource"]!["source"] = ""; changed["bindings"]![0]!["luaSource"]!["disposed"] = true;
        Check(!(bool)Build(changed)["bindings"]![0]!["dispatchIdentityResolved"]!, "Disposed Lua function evidence cannot resolve dispatch.");
        native["bindings"]![0]!["textHash"] = "empty"; effective["bindings"]![0]!["textHash"] = "empty";
        var row = new JObject { ["path"] = "scope.json", ["sha256"] = new string('a', 64) };
        var ledger = RequiredScope.Ledger(scope, row, row, compilation, new JArray(row));
        Check(((JArray)ledger["capabilities"]!).Any(c => (string?)c["id"] == "membership:root:use" && (string?)c["disposition"] == "unknown"), "Generated ledgers retain unresolved membership.");
        Check((string?)ledger["roots"]![0]!["scopeRoot"] == "root:use" && !(bool)ledger["roots"]![0]!["membershipComplete"]!, "Ledger roots remain bound to their scope denominator.");
        var actual = new JObject { ["assembly"] = "AllScripts", ["type"] = "AllScripts.AllScripts+a_UseScript", ["method"] = "Execute", ["token"] = 3, ["ilHash"] = "body", ["targetType"] = null, ["invocationCount"] = 1 };
        Check(BindingSourceIdentity.Matches(actual, actual), "Captured callable identity matches its inspected native body.");
        foreach (var key in new[] { "assembly", "type", "method", "token", "ilHash", "targetType", "invocationCount" })
        { var forged = (JObject)actual.DeepClone(); forged[key] = "changed"; Check(!BindingSourceIdentity.Matches(forged, actual), "Changed dispatch identity is rejected: " + key); }
        Check(!BindingSourceIdentity.Matches(null, actual), "A static registry body cannot stand in for an absent effective delegate.");
        Console.WriteLine("Required scope and dispatch identity: " + count + " assertions passed.");
    }
}
