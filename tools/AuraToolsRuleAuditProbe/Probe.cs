using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Aura.Testing;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Witch;
using Witch.Core;
using Witch.Mod;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsRuleAuditProbe;

public static class Entry
{
    [ModInitialize]
    public static void Initialize(ModConfig config)
    {
        const string prefix = "-aura-rule-audit=";
        var argument = Environment.GetCommandLineArgs().SingleOrDefault(x => x.StartsWith(prefix, StringComparison.Ordinal));
        if (argument == null) return;
        var split = argument.IndexOf('=', prefix.Length);
        if (split < 0) throw new InvalidDataException("Missing audit mode/output.");
        var mode = argument.Substring(prefix.Length, split - prefix.Length);
        var output = Path.GetFullPath(argument.Substring(split + 1));
        AuditEnvironment.Initialize(output, mode);
        var probe = new GameObject("AuraTools.RuleAudit.ReadOnly").AddComponent<Probe>();
        probe.Output = output; probe.Mode = mode;
        UnityEngine.Object.DontDestroyOnLoad(probe.gameObject);
    }
}

public sealed class Probe : MonoBehaviour
{
    internal string Output = "", Mode = "";
    private IEnumerator Start()
    {
        Application.runInBackground = true;
        var deadline = Time.realtimeSinceStartup + 90;
        while (UIManager.Instance?.GetUI<MainMenuUI>("MainMenuUI") == null)
        {
            if (Time.realtimeSinceStartup > deadline) { Finish("Native menu did not become ready."); yield break; }
            yield return null;
        }
        yield return null;
        try
        {
            var isolation = AuraToolsModIsolation.Verify(Output);
            if ((int)isolation["loadedCount"]! != (Mode == "native" ? 1 : 2)) throw new InvalidDataException("Incorrect baseline product set.");
            var first = Inventory.Capture(Mode);
            var second = Inventory.Capture(Mode);
            if (!JToken.DeepEquals(first, second)) throw new InvalidDataException("Consecutive read-only catalogues differ.");
            File.WriteAllText(Path.Combine(Output, "inventory.json"), first.ToString(Formatting.None));
            AuditEnvironment.WriteInitialAssemblies();
            Finish(null, first);
        }
        catch (Exception error) { Finish(error.ToString()); }
    }

    private void Finish(string? error, JObject? inventory = null)
    {
        File.WriteAllText(Path.Combine(Output, "report.json"), JsonConvert.SerializeObject(new {
            success = error == null, scenario = "rule-audit-" + Mode, error, trainingEligible = false,
            checks = error != null ? Array.Empty<string>() : new[] { "exact MOD allowlist matches", "empty isolated profile", "consecutive read-only catalogues match", "native assemblies retain installed bytes" },
            details = new { definitions = ((JArray?)inventory?["definitions"])?.Count ?? 0,
                bindings = ((JArray?)inventory?["bindings"])?.Count ?? 0, mode = Mode }
        }, Formatting.Indented));
        Application.Quit(error == null ? 0 : 1);
    }
}

// This probe can run with no Aura product or shared assembly loaded. Reflection
// is used only to report the optional product's initialization, never to change it.
internal static class AuditEnvironment
{
    private static string output = "", original = "", digest = "", mode = "";
    private static readonly List<string> errors = new();
    internal static void Initialize(string directory, string selectedMode)
    {
        if (selectedMode != "native" && selectedMode != "effective") throw new InvalidDataException("Unknown rule audit mode.");
        output = directory; mode = selectedMode;
        var data = Path.GetFullPath(Application.dataPath);
        var mapping = JObject.Parse(File.ReadAllText(Path.Combine(Directory.GetParent(data)!.FullName, "acceptance-fixture.json")));
        if (!string.Equals((string)mapping["gameData"]!, data, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals((string)mapping["reportDirectory"]!, output, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Audit must use its owned fixture.");
        original = Path.Combine(Application.persistentDataPath, "SaveData"); digest = Digest(original);
        var profile = Path.Combine(output, "profile");
        if (Directory.Exists(profile)) throw new InvalidDataException("Audit requires a fresh empty profile.");
        Directory.CreateDirectory(profile);
        typeof(Globals).GetField("resolvedSavePath", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, profile);
        typeof(Globals).GetField("saveDataMigrationChecked", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, true);
        Application.logMessageReceived += (_, stack, type) => { if (type == LogType.Exception) errors.Add(stack); };
        Application.quitting += Finish;
        WriteInitialAssemblies();
    }
    internal static void WriteInitialAssemblies() => File.WriteAllText(Path.Combine(output, "environment.json"), JsonConvert.SerializeObject(new {
        isolated = true, nativeSavePath = Globals.SavePath, originalProfile = original, originalDigest = digest,
        profileSeed = "empty", unity = Application.unityVersion, assemblies = Inventory.Assemblies()
    }, Formatting.Indented));
    private static void Finish()
    {
        File.WriteAllText(Path.Combine(output, "environment-final.json"), JsonConvert.SerializeObject(new {
            isolated = Globals.SavePath == Path.Combine(output, "profile"), userProfileUnchanged = Digest(original) == digest,
            unhandledExceptions = errors, products = mode == "native" ? Array.Empty<object>() : new[] { Product() },
            runtimes = AppDomain.CurrentDomain.GetAssemblies().Where(a => new[] { "Aura.Shared", "Aura.Skin.Native", "Aura.Director.DetourBackend", "0Harmony", "AuraToolsExp.BattleCore" }.Contains(a.GetName().Name))
                .Select(a => new { name = a.GetName().Name, path = a.Location, sha256 = AuraToolsModIsolation.Hash(a.Location) }).ToArray()
        }, Formatting.Indented));
    }
    private static object Product()
    {
        var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("AuraToolsExp.Dll.Entry", false)).Single(t => t != null)!;
        var report = type.GetProperty("Initialization", BindingFlags.Public | BindingFlags.Static)!.GetValue(null);
        var steps = ((IEnumerable)report!.GetType().GetProperty("Steps")!.GetValue(report)).Cast<object>().ToArray();
        return new { id = "AuraToolsExp", path = type.Assembly.Location, sha256 = AuraToolsModIsolation.Hash(type.Assembly.Location),
            ready = steps.Length > 0 && steps.All(s => s.GetType().GetProperty("State")!.GetValue(s)!.ToString() == "Ready") };
    }
    private static string Digest(string root)
    {
        if (!Directory.Exists(root)) return "missing";
        return Inventory.HashText(string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => p.Substring(root.Length) + "=" + AuraToolsModIsolation.Hash(p)))).ToUpperInvariant();
    }
}
