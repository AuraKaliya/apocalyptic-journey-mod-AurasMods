using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using Witch;
using Witch.Core;

namespace Aura.Testing;

internal static class ProbeEnvironment
{
    private static string output = "";
    private static string originalProfile = "";
    private static string originalDigest = "";
    private static readonly List<string> exceptions = new();

    internal static void Initialize(string directory, bool freshProfile = false)
    {
        output = Path.GetFullPath(directory);
        var data = Path.GetFullPath(Application.dataPath);
        var marker = Path.Combine(Directory.GetParent(data)!.FullName, "acceptance-fixture.json");
        var mapping = File.Exists(marker) ? JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(marker)) : null;
        if (mapping == null || !string.Equals(mapping["gameData"], data, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(mapping["reportDirectory"], output, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Game acceptance must run from its owned isolated fixture.");
        Directory.CreateDirectory(output);
        // Do not call Globals.SavePath here: that accessor can migrate user data.
        originalProfile = Path.Combine(Application.persistentDataPath, "SaveData");
        originalDigest = Digest(originalProfile);
        var profile = Path.Combine(output, "profile");
        var restart = Environment.GetCommandLineArgs().Any(value => value == "-aura-probe-launch=1");
        if (restart)
        {
            if (!Directory.Exists(profile) || !File.Exists(Path.Combine(output, "report-launch-0.json")))
                throw new InvalidOperationException("Restart acceptance requires its owned first-launch evidence and profile.");
        }
        else if (freshProfile)
        {
            if (Directory.Exists(profile)) throw new InvalidOperationException("Fresh-profile acceptance requires an unused output directory.");
            Directory.CreateDirectory(profile);
        }
        else Copy(originalProfile, profile);
        var flags = BindingFlags.NonPublic | BindingFlags.Static;
        typeof(Globals).GetField("resolvedSavePath", flags)!.SetValue(null, profile);
        typeof(Globals).GetField("saveDataMigrationChecked", flags)!.SetValue(null, true);
        Application.logMessageReceived += (_, stack, type) =>
        {
            if (type == LogType.Exception) exceptions.Add(stack);
        };
        Application.quitting += Finish;
        var paths = new[] { typeof(Globals).Assembly.Location, typeof(GameApp).Assembly.Location,
            typeof(AuraShared.Core.AuraSharedRuntime).Assembly.Location,
            typeof(AuraToolsExp.Dll.Config.AuraToolsConfigService).Assembly.Location };
        File.WriteAllText(Path.Combine(output, "environment.json"), JsonConvert.SerializeObject(new
        {
            isolated = true, nativeSavePath = Globals.SavePath, sharedRoot = AuraShared.Core.AuraSharedPaths.RootDirectory,
            originalProfile, originalDigest, profileSeed = freshProfile ? "empty" : "user-copy", unity = Application.unityVersion,
            assemblies = paths.Select(path => new { path, sha256 = FileHash(path) }).ToArray()
        }, Formatting.Indented));
    }

    private static void Finish()
    {
        File.WriteAllText(Path.Combine(output, "environment-final.json"), JsonConvert.SerializeObject(new
        {
            isolated = Globals.SavePath == Path.Combine(output, "profile")
                && AuraShared.Core.AuraSharedPaths.RootDirectory.StartsWith(Path.GetFullPath(Application.dataPath) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
            userProfileUnchanged = originalDigest == Digest(originalProfile),
            unhandledExceptions = exceptions.ToArray(),
            products = new[] { Product("Terrias", "Terrias.Dll.Entry"), Product("AuraToolsExp", "AuraToolsExp.Dll.Entry") },
            runtimes = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => new[] { "Aura.Shared", "Aura.Skin.Native", "Aura.Director.DetourBackend", "0Harmony", "AuraToolsExp.BattleCore" }.Contains(a.GetName().Name))
                .Select(a => new { name = a.GetName().Name, path = a.Location, sha256 = File.Exists(a.Location) ? FileHash(a.Location) : "" }).ToArray()
        }, Formatting.Indented));
    }

    private static object Product(string id, string typeName)
    {
        var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(typeName, false)).FirstOrDefault(t => t != null);
        var report = type?.GetProperty("Initialization", BindingFlags.Public | BindingFlags.Static)?.GetValue(null)
            as AuraShared.Core.AuraSharedInitializationReport;
        var steps = report?.Steps ?? Array.Empty<AuraShared.Core.AuraInitializationStep>();
        var path = type?.Assembly.Location ?? "";
        return new {
            id, path, sha256 = File.Exists(path) ? FileHash(path) : "",
            ready = steps.Count > 0 && steps.All(s => s.State == AuraShared.Core.AuraInitializationState.Ready),
            steps = steps.Select(s => new { name = s.Name, state = s.State.ToString(), detail = s.Detail }).ToArray()
        };
    }

    private static void Copy(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        if (!Directory.Exists(source)) return;
        foreach (var entry in new DirectoryInfo(source).EnumerateFileSystemInfos())
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Profile contains a reparse point.");
            var target = Path.Combine(destination, entry.Name);
            if (entry is DirectoryInfo) Copy(entry.FullName, target);
            else File.Copy(entry.FullName, target, false);
        }
    }
    private static string Digest(string root)
    {
        if (!Directory.Exists(root)) return "missing";
        var inventory = string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .OrderBy(path => path, StringComparer.Ordinal).Select(path => path.Substring(root.Length) + "=" + FileHash(path)));
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(inventory))).Replace("-", "");
    }
    private static string FileHash(string path)
    {
        using var input = File.OpenRead(path); using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
    }
}
