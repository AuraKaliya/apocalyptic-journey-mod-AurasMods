using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Witch;
using Witch.Core;
using Witch.Mod;

namespace Aura.Testing;

internal static class AuraToolsModIsolation
{
    internal static JObject Verify(string output)
    {
        var input = JObject.Parse(File.ReadAllText(Path.Combine(output, "mod-isolation-input.json")));
        if (!Same((string)input["fixtureData"]!, Application.dataPath)) throw new InvalidDataException("Mod policy belongs to a different fixture.");
        var allowed = ((JArray)input["allowedMods"]!).Cast<JObject>().ToArray();
        var manager = Singleton<GameConfigManager>.Instance;
        var loaded = (IEnumerable)typeof(GameConfigManager).GetField("loadedModDirectories", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(manager);
        var loadedPaths = loaded.Cast<string>().ToArray();
        var rows = new JArray();
        foreach (var config in manager.modConfigs)
        {
            var isLoaded = loadedPaths.Any(path => Same(path, config.DirectoryName));
            var match = allowed.SingleOrDefault(row => Same((string)row["directory"]!, config.DirectoryName));
            rows.Add(new JObject { ["id"] = config.ModId, ["directory"] = config.DirectoryName, ["enabled"] = config.Enabled, ["loaded"] = isLoaded });
            if ((config.Enabled || isLoaded) && (match == null || (string)match["id"]! != config.ModId))
                throw new InvalidDataException("Unexpected enabled or loaded MOD: " + config.ModId);
        }
        foreach (var row in allowed)
        {
            if (!loadedPaths.Any(path => Same(path, (string)row["directory"]!))) throw new InvalidDataException("Required MOD did not load: " + row["id"]);
            foreach (var file in (JArray)row["files"]!)
                if (!File.Exists((string)file["path"]!) || Hash((string)file["path"]!) != (string)file["sha256"]!)
                    throw new InvalidDataException("Fixture input changed: " + file["path"]);
        }
        if (loadedPaths.Length != allowed.Length) throw new InvalidDataException("Unknown loaded MOD directory.");
        var modRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "Mods")) + Path.DirectorySeparatorChar;
        var fixtureRoot = Directory.GetParent(Path.GetFullPath(Application.dataPath))!.FullName;
        var sourceRoot = Directory.GetParent((string)input["sourceData"]!)!.FullName;
        var nativeRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "Managed")) + Path.DirectorySeparatorChar;
        var monoRoot = Path.Combine(fixtureRoot, "MonoBleedingEdge") + Path.DirectorySeparatorChar;
        var assemblies = new JArray();
        var nativeAssemblies = new JArray();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic))
        {
            var path = assembly.Location;
            if (string.IsNullOrEmpty(path)) continue;
            path = Path.GetFullPath(path);
            if (!path.StartsWith(modRoot, StringComparison.OrdinalIgnoreCase))
            {
                if (!path.StartsWith(nativeRoot, StringComparison.OrdinalIgnoreCase) && !path.StartsWith(monoRoot, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Assembly loaded from outside declared native/MOD roots: " + path);
                var source = Path.Combine(sourceRoot, path.Substring(fixtureRoot.Length + 1));
                if (!File.Exists(source) || Hash(path) != Hash(source)) throw new InvalidDataException("Native assembly input changed: " + path);
                nativeAssemblies.Add(new JObject { ["name"] = assembly.GetName().Name, ["sha256"] = Hash(path) });
                continue;
            }
            if (!allowed.Any(row => ((JArray)row["files"]!).Any(file => Same((string)file["path"]!, path))))
                throw new InvalidDataException("Unexpected MOD assembly: " + path);
            assemblies.Add(new JObject { ["name"] = assembly.GetName().Name, ["path"] = path, ["sha256"] = Hash(path) });
        }
        var result = new JObject { ["schemaVersion"] = 1, ["passed"] = true, ["mods"] = rows, ["modAssemblies"] = assemblies,
            ["nativeAssemblies"] = nativeAssemblies, ["policyInputSha256"] = Hash(Path.Combine(output, "mod-isolation-input.json")), ["loadedCount"] = loadedPaths.Length };
        File.WriteAllText(Path.Combine(output, "mod-isolation-result.json"), result.ToString(Formatting.Indented));
        return result;
    }

    internal static string Hash(string path)
    { using var file = File.OpenRead(path); using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", ""); }
    private static bool Same(string left, string right) => string.Equals(Path.GetFullPath(left).TrimEnd('\\', '/'), Path.GetFullPath(right).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
