using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class Program
{
    private static void Main(string[] args)
    {
        if (args.Length is <3 or >4 || args.Length==4&&args[3]!="P4"&&args[3]!="P5") throw new ArgumentException("Usage: AuraToolsRuleCompiler <Managed directory> <native candidate archive> <compile report.json> [P4|P5]");
        var managed = Path.GetFullPath(args[0]);
        AppDomain.CurrentDomain.AssemblyResolve += (_, request) => { var name = new AssemblyName(request.Name).Name!; if (name == "mscorlib" || name == "netstandard" || name.StartsWith("System", StringComparison.Ordinal)) return null; var path = Path.Combine(managed, name + ".dll"); return File.Exists(path) ? Assembly.LoadFrom(path) : null; };
        try { Compile(managed, Path.GetFullPath(args[1]), Path.GetFullPath(args[2]),args.Length==4,args.Length==4&&args[3]=="P5"); }
        catch (Exception error) { Console.Error.WriteLine(error.GetType().FullName + ": " + error.Message); Environment.ExitCode = 1; }
    }
    private static void Compile(string managed, string archivePath, string output,bool adventure,bool fullScope)
    {
        var archive = RuleArchive.ReadCandidate(File.ReadAllBytes(archivePath)); var path = Path.Combine(managed, "AllScripts.dll");
        using var sha = SHA256.Create(); var hash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(path))).Replace("-", "").ToLowerInvariant();
        if (archive.NativeAssemblies["AllScripts"] != hash) throw new InvalidDataException("The frozen content and inspected IL differ.");
        var witchHash = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(Path.Combine(managed, "Witch.dll")))).Replace("-", "").ToLowerInvariant();
        if (archive.NativeAssemblies["Witch"] != witchHash) throw new InvalidDataException("The frozen Lua host and inspected assembly differ.");
        var assembly = Assembly.LoadFrom(path);
        var definitions = Encoding.UTF8.GetString(archive.Files["definitions.jsonl"].ToArray()).Split('\n').Where(s => s.Length != 0).Select(JObject.Parse).ToDictionary(d => (string)d["id"]!);
        var coverage = Encoding.UTF8.GetString(archive.Files["coverage.jsonl"].ToArray()).Split('\n').Where(s => s.Length != 0).Select(JObject.Parse).Where(d => ((string)d["id"]!).StartsWith("binding:")).ToArray();
        var roots = new[] { "careercard_1", "careercard_3", "careercard_9", "careercard_23", "career_2", "career_17", "nocard_9", "nocard_10", "nocard_11", "nocard_12", "blessing_43", "blessing_44", "blessing_45", "blessing_46", "blessing_47", "blessing_48", "buff_timelock", "buff_revelation", "Crowdfundingcard_34", "blessing_114", "CrowdFundingRelic_45" };
        var dynamicRoots=definitions.Values.Where(d=>(string?)d["type"] is "Bless" or "Relic").SelectMany(d=>new[]{((string)d["id"]!,"OwnScript"),((string)d["id"]!,"InitScript")}).ToArray();
        var tagged=definitions.Values.Where(d=>(string?)d["type"]=="Card"&&new[]{"Instant","Combo","Recycle","Ouroboros"}.Any(tag=>((string?)d["fields"]?["Tag"]??"").Contains(tag))).Select(d=>(string)d["id"]!);
        var pending = new Queue<(string Id,string? Phase)>(roots.Concat(tagged).Concat(definitions.Keys.Where(id => id.StartsWith("Hard_", StringComparison.Ordinal))).Select(id=>(id,(string?)null)).Concat(dynamicRoots.Select(r=>(r.Item1,(string?)r.Item2)))); var seen = new HashSet<string>();var visitedBindings=new HashSet<string>(); var rows = new JArray(); var edges = new JArray();
        if(adventure)foreach(var definition in definitions.Values.Where(d=>(string?)d["type"] is "Event" or "Build" or "EnchTag" or "Food"))pending.Enqueue(((string)definition["id"]!,null));
        if(fullScope)foreach(var definition in definitions.Values)pending.Enqueue(((string)definition["id"]!,null));
        var known = NativeDifficultyPrograms.Programs.Concat(NativeSkillPrograms.Content).Concat(NativeSkillEffectsPrograms.Content).ToDictionary(p => p.Id);
        var linked=new Dictionary<string,RuleProgram>(known);
        foreach(var program in NativeP2Programs.All.Concat(NativeAdventurePrograms.All).Concat(NativeAdventureScriptPrograms.All).Concat(NativeAdventureUiPrograms.All).Concat(NativeBattleEntryPrograms.All).Concat(NativeAdventureStoragePrograms.All).Concat(NativeAdventureRecoveryPrograms.All).Concat(NativeActionPrograms.All).Concat(NativeAsyncPrograms.All).Concat(NativeIntentPrograms.All).Concat(NativeLifecyclePrograms.All).Concat(NativeEnemyDeathPrograms.All).Concat(NativeBuffPrograms.All).Concat(NativeVitalPrograms.All).Concat(NativeRoleWatchers.Programs).Concat(NativeSkillPrograms.Framework).Concat(NativeSkillEffectsPrograms.Framework))linked[program.Id]=program;
        while (pending.Count != 0)
        {
            var entry = pending.Dequeue();var id=entry.Id;if(!seen.Add(id+"/"+(entry.Phase??"*")))continue;
            foreach (var binding in coverage.Where(b => ((string)b["id"]!).Split('/')[1] == id&&(entry.Phase==null||((string)b["id"]!).EndsWith("/"+entry.Phase,StringComparison.Ordinal))))
            {
                if(!visitedBindings.Add((string)binding["id"]!))continue;
                var key = (string)binding["compiledKey"]!; var native = assembly.GetType("AllScripts.AllScripts+" + key)?.GetMethod("Execute", BindingFlags.Static | BindingFlags.Public);
                var bindingId = (string)binding["id"]!;
                var programId = "native:" + id + "/" + bindingId.Substring(bindingId.LastIndexOf('/') + 1); var issues = new JArray(); var supported = false; var shape = "cil";
                var sourceMatches = native != null && BindingSourceIdentity.Matches(binding["method"], BindingSourceIdentity.Describe(native));
                if (sourceMatches)
                {
                    supported = known.ContainsKey(programId); shape = supported ? "frozen-program" : "cil";
                    foreach (var method in Methods(native!.DeclaringType!)) foreach (var literal in Strings(method)) if (definitions.ContainsKey(literal)) { pending.Enqueue((literal,null)); edges.Add(new JObject { ["from"] = id, ["to"] = literal }); }
                    if (!supported) { var result = NativeValueProgramLowerer.Analyze(programId, native!.CreateDelegate(typeof(Action<ScriptExecutor>))); supported = result.Program != null; issues = new JArray(result.Issues);if(result.Program!=null)foreach(var program in result.Dependencies.Append(result.Program))linked[program.Id]=program; }
                }
                else if (binding["luaSource"] is JObject luaSource && BindingSourceIdentity.LuaWrapperMatches(binding["method"], Assembly.LoadFrom(Path.Combine(managed, "Witch.dll"))))
                {
                    var phase = bindingId.Substring(bindingId.LastIndexOf('/') + 1);
                    var result = NativeLuaDispatch.Compile(programId, phase, luaSource);
                    supported = result.Program != null; shape = "lua-observed-source"; issues = new JArray(result.Issues);
                    if (result.Program != null) linked[result.Program.Id] = result.Program;
                }
                else if (binding["dispatch"]?.ToString() == "empty" && binding["method"]?.Type == JTokenType.Null &&
                    (string?)binding["scriptFieldHash"] == "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855") { supported = true; shape = "empty"; }
                else issues.Add(native == null ? "unresolved-effective-dispatch" : "effective-dispatch-identity-mismatch");
                rows.Add(new JObject { ["binding"] = binding["id"], ["definitionHash"] = binding["definitionHash"], ["dispatch"] = binding["dispatch"], ["sourceMethod"] = binding["method"], ["luaSource"] = shape == "lua-observed-source" ? binding["luaSource"] : null,
                    ["program"] = programId, ["compiled"] = supported, ["shape"] = shape, ["issues"] = issues });
            }
        }
        var linkIssues=new JArray();foreach(var program in linked.Values)foreach(var instruction in program.Instructions.Where(i=>i.Key.Length>0&&(i.Code is RuleCode.Call or RuleCode.TryCall)))
        {if(!linked.TryGetValue(instruction.Key,out var callee))linkIssues.Add(program.Id+":missing-program:"+instruction.Key);else if(instruction.Arguments.Count!=callee.Parameters.Count)linkIssues.Add(program.Id+":call-arity:"+instruction.Key+":"+instruction.Arguments.Count+"/"+callee.Parameters.Count);}
        var symbols=new HashSet<string>(NativeBattleEnvironment.CompilePrimitiveSymbols(archive,linked.Values),StringComparer.Ordinal);
        foreach(var program in linked.Values)foreach(var instruction in program.Instructions.Where(i=>i.Code is RuleCode.Invoke or RuleCode.DeferInvoke))if(!symbols.Contains(instruction.Key))linkIssues.Add(program.Id+":missing-effect:"+instruction.Key);
        foreach(var operation in NativeAdventureContract.Operations)if(!linked.ContainsKey(NativeAdventurePrograms.Prefix+operation))linkIssues.Add("external-choice:missing-program:"+operation);
        foreach(var program in linked.Values)
        {
            var registers=new HashSet<string>(program.Parameters.Concat(program.Instructions.Select(i=>i.Output)).Concat(program.Instructions.Where(i=>i.Code==RuleCode.TryCall).SelectMany(i=>new[]{i.Other,i.Value!.AsText()})),StringComparer.Ordinal);
            foreach(var instruction in program.Instructions)
            {
                foreach(var register in instruction.Arguments.Concat(new[]{instruction.Input,instruction.Other}).Where(name=>name.Length>0&&!name.StartsWith("@",StringComparison.Ordinal)))
                    if(!registers.Contains(register)&&instruction.Code!=RuleCode.TryCall)linkIssues.Add(program.Id+":undefined-register:"+register);
                if(instruction.Code==RuleCode.BindDelegate&&!linked.ContainsKey(instruction.Key))linkIssues.Add(program.Id+":missing-delegate:"+instruction.Key);
                if(instruction.Value?.Kind==AuraToolsExp.BattleCore.StateValueKind.Symbol&&instruction.Value.AsText().StartsWith("native:framework/",StringComparison.Ordinal)&&!linked.ContainsKey(instruction.Value.AsText()))linkIssues.Add(program.Id+":missing-program-symbol:"+instruction.Value.AsText());
            }
        }
        var instant=Assembly.LoadFrom(Path.Combine(managed,"Witch.dll")).GetTypes().SelectMany(Methods).Where(CilRuleCompiler.IsInstantCardCallback).Select(m=>m.DeclaringType!.FullName+"."+m.Name).Distinct().ToArray();
        var report = new JObject { ["kind"] = "static-rule-compilation",["phase"]=fullScope?"P5":adventure?"P4":"P3", ["testsExecuted"] = false, ["gameStarted"] = false, ["qualified"] = false, ["assembly"] = hash,["linkedPrograms"]=linked.Count,["programIdentities"]=new JArray(linked.Values.OrderBy(p=>p.Id,StringComparer.Ordinal).Select(p=>new JObject{["id"]=p.Id,["fingerprint"]=p.Fingerprint})),["linkIssues"]=linkIssues,["instantCallbackRecipes"]=new JArray(instant),
            ["archiveSha256"] = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(archivePath))).Replace("-", "").ToLowerInvariant(),
            ["nativeAssemblies"] = JObject.FromObject(archive.NativeAssemblies), ["externalOperations"] = new JArray(NativeAdventureContract.Operations),
            ["definitionInventory"] = new JArray(definitions.Values.OrderBy(d => (string)d["type"]!, StringComparer.Ordinal).ThenBy(d => (string)d["id"]!, StringComparer.Ordinal)
                .Select(d => new JObject { ["key"] = "definition:" + d["type"] + "/" + d["id"], ["hash"] = d["hash"], ["type"] = d["type"], ["id"] = d["id"] })),
            ["acquisitionInventory"] = new JArray(Encoding.UTF8.GetString(archive.Files["acquisition.jsonl"].ToArray()).Split('\n').Where(s => s.Length != 0).Select(JObject.Parse)),
            ["roots"] = new JArray(roots), ["definitions"] = new JArray(seen.OrderBy(x => x)), ["bindings"] = rows, ["literalDependencyEdges"] = edges,
            ["uncompiled"] = rows.Count(r => !(bool)r["compiled"]!), ["dependencyDiscovery"] = "conservative literal references; dynamic dependencies require the separate root contract" };
        Directory.CreateDirectory(Path.GetDirectoryName(output)!); File.WriteAllText(output, report.ToString(Formatting.Indented), new UTF8Encoding(false));
        Console.WriteLine("Static compilation: " + rows.Count + " bindings; " + report["uncompiled"] + " unresolved; "+linkIssues.Count+" link issues. No game execution or behavioral test.");
    }
    private static IEnumerable<MethodInfo> Methods(Type type) => type.GetMethods(BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Concat(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(Methods));
    private static readonly Dictionary<short, OpCode> Opcodes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(op => op.Value);
    private static IEnumerable<string> Strings(MethodInfo method)
    {
        var bytes = method.GetMethodBody()?.GetILAsByteArray(); if (bytes == null) yield break;
        for (var cursor = 0; cursor < bytes.Length;)
        {
            short code = bytes[cursor++]; if (code == 0xfe) code = unchecked((short)(0xfe00 | bytes[cursor++])); var op = Opcodes[code];
            if (op.OperandType == OperandType.InlineString) yield return method.Module.ResolveString(BitConverter.ToInt32(bytes, cursor));
            cursor += op.OperandType switch { OperandType.InlineNone => 0, OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1, OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8, OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(bytes, cursor), _ => 4 };
        }
    }
}
