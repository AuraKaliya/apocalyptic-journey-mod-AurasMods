using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Witch.Core;
using Witch.Mod;

namespace Aura.Hosting.Tests
{
    // Each case starts a fresh Mono process. We supply the host's input and successful
    // directory set, then dispatch the real Witch.Core registry in its documented order.
    public static class HostCycleChecks
    {
        public static void Run(string scenario, string fixtureRoot)
        {
            var products = scenario switch {
                "single-terrias" => new[] { "Terrias" },
                "single-auratools" => new[] { "AuraTools" },
                _ => new[] { "Terrias", "AuraTools" }
            };
            var host = new LoadFixture(fixtureRoot, products);
            var previous = Debug.unityLogger.logHandler;
            Debug.unityLogger.logHandler = host;
            try
            {
                switch (scenario)
                {
                    case "original-handshake": OriginalHandshake(host); break;
                    case "single-terrias": Single(host, "Terrias"); break;
                    case "single-auratools": Single(host, "AuraTools"); break;
                    case "dual": Dual(host, false); break;
                    case "dual-reverse": Dual(host, true); break;
                    case "reload": Reload(host); break;
                    case "host-reject": HostRejection(host); break;
                    case "versions": VersionChoice(host); break;
                    case "incompatible": Incompatible(host); break;
                    case "generation": CurrentGeneration(host, "Terrias", "AuraTools"); break;
                    case "generation-reverse": CurrentGeneration(host, "AuraTools", "Terrias"); break;
                    case "restart": Restart(host); break;
                    case "subset-after-update": case "subset-higher-changed": case "subset-native-dependent":
                    case "subset-module-dependent": case "subset-tampered": case "subset-strict-existing": case "subset-native-table-changed":
                        UpdatedSubset(host,scenario);break;
                    case "native-tables": NativeTables(host); break;
                    case "native-latched": NativeLatched(host); break;
                    case "native-reopened": NativeReopened(host); break;
                    case "failed-highest": FailedHighest(host); break;
                    case "damaged-auratools": DamagedCopy(host, "AuraTools", "Terrias"); break;
                    case "damaged-terrias": DamagedCopy(host, "Terrias", "AuraTools"); break;
                    case "missing-resource": MissingResource(host); break;
                    default: throw new ArgumentException("Unknown host cycle case: " + scenario);
                }
            }
            finally
            {
                Debug.unityLogger.logHandler = previous;
            }
        }

        private static void OriginalHandshake(LoadFixture host)
        {
            // Both release packages are intact. Stop at the real host's failed-load gate before any Unity module can run.
            host.Begin("Terrias", "AuraTools");
            host.Enter("Terrias", "AuraTools");
            host.Finish();
            foreach (var product in new[] { "Terrias", "AuraTools" })
            {
                host.Count(1, "event=entry.registered", "provider=" + product, "assembly=" + product + ".Entry");
                host.Count(1, "event=package.skipped", "provider=" + product, "entered=True", "hostLoaded=False");
                host.Count(1, "event=version.candidate", "provider=" + product);
            }
            host.Count(1, "event=host.packages-complete", "enabledPackages=2 entered=2 successful=0");
            host.Count(1, "event=version.unavailable");
            host.Count(0, "event=bootstrap.rejected");
            host.ExpectNoRuntimeOrChoice();
        }

        private static void Single(LoadFixture host, string product)
        {
            host.Begin(product);
            host.Enter(product);
            host.MarkLoaded(product);
            host.Finish();
            host.ExpectActive(1, product);
            host.Count(0, "event=bootstrap.rejected");
            host.ProbeNativeCallbacks();
        }

        private static void Dual(LoadFixture host, bool reverse)
        {
            string first = reverse ? "AuraTools" : "Terrias";
            string second = reverse ? "Terrias" : "AuraTools";
            host.Begin(first, second);
            host.Enter(first);
            object shared = AppDomain.CurrentDomain.GetData("AuraMods.Bootstrap.Register.v1");
            host.Enter(second);
            if (shared == null || !ReferenceEquals(shared, AppDomain.CurrentDomain.GetData("AuraMods.Bootstrap.Register.v1")))
                throw new InvalidOperationException("The two entry assemblies did not share their registration delegate.");
            host.Enter(first);
            host.Count(0, "event=module.activated");
            host.MarkLoaded(first, second);
            host.Finish();
            host.Finish();
            host.Enter(second);
            host.ExpectActive(1, first, second);
            host.Count(2, "event=entry.reused");
            host.ProbeNativeCallbacks();
        }

        private static void Reload(LoadFixture host)
        {
            host.NormalRound("Terrias", "AuraTools");
            host.ExpectActive(1, "Terrias", "AuraTools");
            host.NormalRound("AuraTools");
            host.ExpectStopped(1, "Terrias", "AuraTools");
            host.ExpectActive(2, "AuraTools");
            host.Count(0, "event=module.activated provider=Terrias", "generation=2");

            host.NormalRound();
            host.ExpectStopped(2, "AuraTools");
            host.Count(1, "event=runtime.deactivated", "generation=2");
            if (ModHookRegistry.GetAfter("Fight_Start.Init")?.Count > 0)
                throw new InvalidOperationException("A battle callback survived disabling both packages.");
            host.NormalRound("Terrias");
            host.ExpectActive(3, "Terrias");
            host.Count(3, "event=runtime.activated");
            host.ProbeNativeCallbacks();
        }

        private static void HostRejection(LoadFixture host)
        {
            host.Native("AuraTools").Dependencies.Add(host.Native("Terrias").ModId);
            host.Begin("Terrias", "AuraTools");
            host.Enter("Terrias", "AuraTools");
            // Native MarkProcessed can visit a dependent even when Setup() returned false.
            host.MarkLoaded("AuraTools");
            host.Finish();
            host.Count(0, "event=module.activated");
            host.Count(1, "event=package.skipped", "provider=Terrias", "hostLoaded=False");
            host.Count(1, "event=bootstrap.rejected", "Missing native dependency");
            host.Native("AuraTools").Dependencies.Clear();
            host.Begin("Terrias", "AuraTools");
            host.Enter("Terrias", "AuraTools");
            host.MarkLoaded("AuraTools");
            host.Finish();
            host.ExpectActive(2, "AuraTools");
            host.Count(0, "event=module.activated provider=Terrias");
        }

        private static void VersionChoice(LoadFixture host)
        {
            host.InstallHigherBundle("AuraTools");
            host.NormalRound("AuraTools", "Terrias");
            var stale = host.Choice();
            host.Count(0, "event=runtime.activated");
            host.NormalRound("Terrias", "AuraTools");
            stale();
            host.Count(0, "event=runtime.activated");
            var current = host.Choice();
            current();
            current();
            host.ExpectActive(2, "Terrias", "AuraTools");
            host.Count(1, "event=runtime.activated");
            host.Count(2, "event=version.selected", "provider=AuraTools", "core=" + host.Higher.ToString(3));
            host.ExpectResidentCore(host.Higher);
        }

        private static void CurrentGeneration(LoadFixture host, string retired, string current)
        {
            // The default fixture advertises an old API. A real prior package can also exercise
            // the previous Entry winning the handshake, leaving the final check to the current Core.
            const string previousApi = "0.1.223";
            var entry = Path.Combine(host.Native(retired).DirectoryName, "Scripts", "Entry.dll");
            bool previousEntry = AssemblyName.GetAssemblyName(entry).Version!.ToString(3) == previousApi;
            if (!previousEntry)
                host.EditManifest(retired, json =>
                {
                    json["apiVersion"] = previousApi;
                    json["coreVersion"] = previousApi;
                    json["requiredApi"]!["minInclusive"] = previousApi;
                });
            host.NormalRound(retired,current);
            host.Choice()();
            if (previousEntry)
                host.Count(1,"event=package.rejected",retired,"UnsupportedVersion",previousApi);
            else
                host.Count(1,"event=package.rejected","provider="+retired,"reason=incompatible-api");
            host.Count(0,"event=module.activated provider="+retired);
            host.ExpectActive(1,current);
        }

        private static void Incompatible(LoadFixture host)
        {
            host.InstallHigherBundle("AuraTools");
            host.EditManifest("Terrias", json =>
            {
                json["requiredApi"]!["minInclusive"] = "0.2.0";
                json["requiredApi"]!["maxExclusive"] = "0.3.0";
                var modules = (JArray)json["modules"]!;
                var additional = (JObject)modules.Single(m => (string?)m["id"] == "Runtime").DeepClone();
                additional["id"] = "Additional";
                modules.Add(additional);
            });
            host.NormalRound("Terrias", "AuraTools");
            host.Choice()();
            host.Count(1, "event=package.rejected", "provider=Terrias", "reason=incompatible-api", "required=[0.2.0", "actual=" + host.Higher.ToString(3),
                "modules=" + string.Join(",", host.ModuleIds("Terrias").OrderBy(id => id, StringComparer.Ordinal)));
            host.Count(0, "event=module.activated provider=Terrias");
            host.ExpectActive(1, "AuraTools");
            host.ExpectResidentCore(host.Higher);
        }

        private static void Restart(LoadFixture host)
        {
            host.InstallHigherBundle("AuraTools");
            host.NormalRound("Terrias");
            host.ExpectActive(1, "Terrias");
            host.ExpectResidentCore(host.BaseVersion);
            host.NormalRound("AuraTools", "Terrias");
            host.Choice()();
            host.Count(1, "event=bootstrap.restart-required", "In-process assembly differs from disk");
            host.Count(1, "event=runtime.activated");
            host.ExpectResidentCore(host.BaseVersion);

            var root = host.Native("Terrias").DirectoryName;
            var folder = Directory.CreateDirectory(Path.Combine(root, "Data", "Card"));
            var path = Path.Combine(folder.FullName, "hosting.csv");
            File.WriteAllText(path, "Id\n7\n");
            host.EditManifest("Terrias", json =>
            {
                ((JArray)json["files"]!).Add(new JObject
                {
                    ["path"] = "Data/Card/hosting.csv", ["role"] = "resource",
                    ["size"] = new FileInfo(path).Length, ["sha256"] = LoadFixture.Digest(path)
                });
            });
            host.NormalRound("Terrias");
            host.Count(1, "event=bootstrap.restart-required", "Previously consumed native Data/Text changed");
            host.Count(1, "event=runtime.activated");
        }
        private static void UpdatedSubset(LoadFixture host,string scenario)
        {
            host.InstallHigherBundle("AuraTools");
            if(scenario=="subset-native-dependent")host.Native("AuraTools").Dependencies.Add(host.Native("Terrias").ModId);
            if(scenario=="subset-module-dependent")host.EditManifest("AuraTools",json=>
            {
                // A package is usable if *any* independent module survives. Make all of them require the omitted provider.
                foreach (var module in (JArray)json["modules"]!)
                    ((JArray)module["dependsOn"]!).Add("Terrias/Runtime");
            });
            host.NormalRound("AuraTools","Terrias");
            var strict=host.Choice();
            var verified=(Func<string[],bool>?)AppDomain.CurrentDomain.GetData("AuraMods.Bootstrap.ContinueVerified.v1")??
                throw new Exception("Missing new-generation verified-subset entry.");
            host.EditManifest("Terrias",json=>
            {
                json["productVersion"]="9.1.0";
                if(scenario=="subset-higher-changed")json["coreVersion"]=new Version(host.Higher.Major,host.Higher.Minor,host.Higher.Build+1).ToString();
            });
            var updated=host.Native("Terrias").DirectoryName;
            string cfg=Path.Combine(updated,"ModConfig.json");
            var native=JObject.Parse(File.ReadAllText(cfg));native["ModVersion"]="9.1.0";File.WriteAllText(cfg,native.ToString());
            if(scenario=="subset-tampered")
            {
                string path=Path.Combine(host.Native("AuraTools").DirectoryName,"Runtime","AuraTools.Runtime.dll");
                using var f=new FileStream(path,FileMode.Append,FileAccess.Write);f.WriteByte(0x71);
            }
            if(scenario=="subset-native-table-changed")
            {
                string directory=Path.Combine(host.Native("AuraTools").DirectoryName,"Data","Card");
                Directory.CreateDirectory(directory);File.WriteAllText(Path.Combine(directory,"unlisted-added.csv"),"Id\nId\nX");
            }
            if(scenario=="subset-strict-existing")
            {strict();host.Count(0,"event=runtime.activated");host.Count(1,"event=bootstrap.restart-required","Installed package changed");return;}
            bool success=verified(new[]{updated});
            if(scenario=="subset-after-update")
            {
                if(!success || verified(new[]{updated}))throw new Exception("Valid subset must activate exactly once.");
                host.ExpectActive(1, "AuraTools");host.Count(0,"event=module.activated provider=Terrias");
                host.Count(1,"event=version.safe-subset","providers=AuraTools","omitted=Terrias");
                host.ExpectResidentCore(host.Higher);
            }
            else
            {if(success)throw new Exception("Unsafe subset activated for "+scenario);host.Count(0,"event=runtime.activated");}
        }

        private static void NativeTables(LoadFixture host)
        {
            // ExcelTableReader's Mods/ branch only selects direct, lowercase .csv/.xlsx
            // entries from one of LoadResource's named directories. Content parsing remains native.
            var data = host.WriteFile("Terrias", "Data/Card/old.csv", "Id\n7\n");
            var text = host.WriteFile("Terrias", "Text/KeyWordsDic/old.xlsx", "damaged workbook from older release");
            var nested = host.WriteFile("AuraTools", "Data/Card/Nested/ignored.csv", "unused");
            host.WriteFile("AuraTools", "Data/Card/readme.md", "unused");
            host.WriteFile("AuraTools", "Text/Dialogue/ignored.CSV", "unused");
            host.WriteFile("AuraTools", "Data/FightParent/not-a-host-directory.csv", "unused");
            host.WriteFile("AuraTools", "Text/loose.csv", "unused");
            host.NormalRound("Terrias", "AuraTools");
            host.Count(1, "event=bootstrap.rejected", "Unlisted native table: Data/Card/old.csv",
                "Unlisted native table: Text/KeyWordsDic/old.xlsx");
            host.ExpectActive(1, "AuraTools");
            host.Count(0, "event=module.activated provider=Terrias");

            File.Move(data, data + ".removed");
            File.Move(text, text + ".removed");
            File.WriteAllText(nested, "changed but still outside the native read set");
            host.NormalRound("AuraTools", "Terrias");
            host.Count(1, "event=bootstrap.restart-required", "Previously consumed native Data/Text changed",
                "Data/Card/old.csv", "Text/KeyWordsDic/old.xlsx");
            host.ExpectActive(2, "AuraTools");
            host.Count(0, "event=module.activated provider=Terrias");
        }

        private const string RoundTripTable = "Data/Card/release.csv";
        private const string OriginalRows = "Id,Name\nIdentifier,Display\n7,First\n";
        private const string ChangedRows = "Id,Name\nIdentifier,Display\n8,Second\n";

        private static void NativeLatched(LoadFixture host)
        {
            host.PublishTable("Terrias", RoundTripTable, OriginalRows);
            string toolsTable = host.PublishTable("AuraTools", RoundTripTable, OriginalRows);
            host.NormalRound("Terrias", "AuraTools");
            host.ExpectActive(1, "Terrias", "AuraTools");

            host.PublishTable("Terrias", RoundTripTable, ChangedRows);
            host.NormalRound("AuraTools", "Terrias");
            host.Count(1, "event=bootstrap.restart-required", "generation=2", "Terrias/" + RoundTripTable);
            host.ExpectActive(2, "AuraTools");

            host.PublishTable("Terrias", RoundTripTable, OriginalRows);
            host.NormalRound();
            host.NormalRound("Terrias", "AuraTools");
            host.Count(1, "event=bootstrap.restart-required", "generation=3", "Terrias/" + RoundTripTable);
            host.Count(0, "event=module.activated provider=Terrias", "generation=3");
            host.ExpectActive(3, "AuraTools");

            // A writer can make a native input unknowable at collection time. Releasing
            // its handle gives us an intact disk file, but no proof about host memory.
            using (File.Open(toolsTable, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                host.NormalRound("Terrias", "AuraTools");
            host.Count(1, "event=bootstrap.restart-required", "generation=4", "Cannot verify previously consumed native Data/Text");
            host.NormalRound("AuraTools", "Terrias");
            host.Count(1, "event=bootstrap.restart-required", "generation=5", "Cannot verify previously consumed native Data/Text");
            host.Count(0, "event=runtime.activated", "generation=5");
        }

        // The wrapper launches a second Mono process with the very same installation.
        private static void NativeReopened(LoadFixture host)
        {
            foreach (var product in new[] { "Terrias", "AuraTools" })
            {
                string file = Path.Combine(host.Native(product).DirectoryName, RoundTripTable);
                if (File.ReadAllText(file) != OriginalRows)
                    throw new InvalidOperationException("Expected the installation left by the A/B/A process: " + file);
            }
            host.NormalRound("AuraTools", "Terrias");
            host.ExpectActive(1, "AuraTools", "Terrias");
            host.Count(0, "event=bootstrap.restart-required");
            host.Count(0, "event=bootstrap.rejected");
        }

        private static void FailedHighest(LoadFixture host)
        {
            host.InstallHigherBundle("AuraTools");
            const string table = "Text/Dialogue/previous.csv";
            var path = host.WriteFile("AuraTools", table, "Id\n7\n");
            host.EditManifest("AuraTools", json => ((JArray)json["files"]!).Add(new JObject
            {
                ["path"] = table, ["role"] = "resource", ["size"] = new FileInfo(path).Length,
                ["sha256"] = LoadFixture.Digest(path)
            }));
            host.Begin("AuraTools", "Terrias");
            host.Enter("Terrias");
            host.MarkLoaded("Terrias");
            host.Finish();
            host.Count(1, "event=version.candidate", "provider=AuraTools", "core=" + host.Higher.ToString(3));
            host.Count(1, "event=version.unavailable", "core=" + host.Higher.ToString(3));
            host.ExpectNoRuntimeOrChoice();

            host.Begin("Terrias", "AuraTools");
            host.Enter("Terrias", "AuraTools");
            host.MarkLoaded("Terrias");
            host.Finish();
            host.Count(1, "event=package.skipped", "provider=AuraTools", "entered=True", "hostLoaded=False");
            host.Count(2, "event=version.unavailable", "core=" + host.Higher.ToString(3));
            host.ExpectNoRuntimeOrChoice();

            // The host may have read the first table before this missing entry's Setup
            // failed. Installing a now-valid entry cannot replace that consumed data.
            File.WriteAllText(path, "Id\n8\n");
            host.EditManifest("AuraTools", json => ((JArray)json["files"]!).Single(f => (string)f["path"]! == table)["sha256"] = LoadFixture.Digest(path));
            host.NormalRound("Terrias", "AuraTools");
            host.Count(1, "event=bootstrap.restart-required", "Previously consumed native Data/Text changed", table);
            host.Count(3, "event=version.unavailable", "core=" + host.Higher.ToString(3));
            host.ExpectNoRuntimeOrChoice();
        }

        private static void DamagedCopy(LoadFixture host, string broken, string healthy)
        {
            const string core = "Runtime/Aura.Core.dll";
            host.WriteFile(broken, core, "incomplete disk image");
            host.NormalRound(broken, healthy);
            host.Count(1, "event=package.rejected", "provider=" + broken, "reason=shared-files", "Aura.Core.dll");
            host.Count(1, "event=version.selected", "provider=" + healthy, "core=" + host.BaseVersion.ToString(3));
            host.ExpectActive(1, healthy);
            host.Count(0, "event=module.activated provider=" + broken);
            host.ExpectResidentCore(host.BaseVersion);

            host.InstallHigherBundle(broken);
            host.WriteFile(broken, core, "new incomplete disk image");
            host.NormalRound(healthy, broken);
            host.Count(1, "event=version.unavailable", "core=" + host.Higher.ToString(3));
            host.Count(1, "event=runtime.activated");
            host.ExpectResidentCore(host.BaseVersion);
        }

        private static void MissingResource(LoadFixture host)
        {
            const string item = "Resources/Companions/spirit-reactions.json";
            string path = Path.Combine(host.Native("Terrias").DirectoryName, item);
            string held = path + ".held";
            File.Move(path, held);
            try
            {
                host.NormalRound("Terrias", "AuraTools");
                host.Count(1, "event=package.rejected root=", "Terrias", "spirit-reactions.json");
                host.ExpectActive(1, "AuraTools");
            }
            finally { File.Move(held, path); }
            host.NormalRound("AuraTools", "Terrias");
            host.ExpectStopped(1, "AuraTools");
            host.ExpectActive(2, "Terrias", "AuraTools");
        }

        private sealed class LoadFixture : ILogHandler
        {
            internal Version BaseVersion { get; }
            internal Version Higher => new Version(BaseVersion.Major, BaseVersion.Minor, BaseVersion.Build + 1, 0);
            private const string Key = "GameConfigManager.LoadModWithDependencies";
            private readonly string root;
            private readonly List<string> messages = new List<string>();
            private readonly Dictionary<string, ModConfig> configs = new Dictionary<string, ModConfig>(StringComparer.Ordinal);
            private readonly GameConfigManager manager;
            private readonly HashSet<string> loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private List<ModConfig> round = new List<ModConfig>();

            internal LoadFixture(string root,string[] products)
            {
                this.root = Path.GetFullPath(root);
                BaseVersion = AssemblyName.GetAssemblyName(Path.Combine(this.root,products[0],"Runtime","Aura.Core.dll")).Version!;
                manager = (GameConfigManager)FormatterServices.GetUninitializedObject(typeof(GameConfigManager));
                var field = typeof(GameConfigManager).GetField("loadedModDirectories", BindingFlags.NonPublic | BindingFlags.Instance)
                    ?? throw new MissingFieldException(typeof(GameConfigManager).FullName, "loadedModDirectories");
                field.SetValue(manager, loaded);
                foreach (string name in products)
                {
                    string dir = Path.Combine(this.root, name);
                    var native = JObject.Parse(File.ReadAllText(Path.Combine(dir, "ModConfig.json")));
                    configs.Add(name, new ModConfig
                    {
                        DirectoryName = dir, ModName = (string)native["ModName"]!,
                        ModAuthor = (string)native["ModAuthor"]!, Dependencies = new List<string>()
                    });
                }
            }

            internal ModConfig Native(string product) => configs[product];

            internal string[] ModuleIds(string product)
            {
                var package = JObject.Parse(File.ReadAllText(Path.Combine(configs[product].DirectoryName, "CorePackage.json")));
                var ids = ((JArray)package["modules"]!).Select(m => (string)m["id"]!).ToArray();
                if (ids.Count(id => id == "Runtime") != 1 || ids.Distinct(StringComparer.Ordinal).Count() != ids.Length)
                    throw new InvalidDataException("Invalid product module identity for " + product);
                return ids;
            }

            internal void ExpectActive(int generation, params string[] products) => ExpectModules(generation, true, products);
            internal void ExpectStopped(int generation, params string[] products) => ExpectModules(generation, false, products);

            private void ExpectModules(int generation, bool opening, string[] products)
            {
                var keys = products.SelectMany(p => ModuleIds(p).Select(id => (Provider: p, Id: id))).ToArray();
                string gen = "generation=" + generation.ToString(CultureInfo.InvariantCulture);
                string action = opening ? "event=module.activated" : "event=module.stopped";
                Count(keys.Length, action, gen);
                foreach (var key in keys)
                    Count(1, action + " provider=" + key.Provider + " module=" + key.Id + " ", gen);
                if (opening)
                {
                    Count(1, "event=runtime.activated", "activeModules=" + keys.Length + " ", gen);
                    Count(0, "event=module.rejected", gen);
                }
                else Count(0, "event=module.stop-failed", gen);
                Program.ExpectCallbacks(opening ? "open" : "close", generation, keys.Select(k => k.Provider + "/" + k.Id));
            }

            internal string WriteFile(string product, string relative, string body)
            {
                string path = Path.Combine(configs[product].DirectoryName, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, body);
                return path;
            }

            internal string PublishTable(string product, string relative, string rows)
            {
                string path = WriteFile(product, relative, rows);
                EditManifest(product, manifest =>
                {
                    var files = (JArray)manifest["files"]!;
                    var entry = files.OfType<JObject>().SingleOrDefault(file => (string?)file["path"] == relative);
                    if (entry == null)
                    {
                        entry = new JObject { ["path"] = relative, ["role"] = "resource" };
                        files.Add(entry);
                    }
                    entry["size"] = new FileInfo(path).Length;
                    entry["sha256"] = Digest(path);
                });
                return path;
            }

            internal void ExpectNoRuntimeOrChoice()
            {
                if (AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Aura.Core") ||
                    AppDomain.CurrentDomain.GetData("AuraMods.Bootstrap.UseInstalled.v1") != null)
                    throw new InvalidOperationException("A failed highest package made a runtime available.");
                Count(0, "event=runtime.activated");
            }

            internal void NormalRound(params string[] products)
            {
                Begin(products);
                Enter(products);
                MarkLoaded(products);
                Finish();
            }

            internal void Begin(params string[] products)
            {
                var enabled = new HashSet<string>(products, StringComparer.Ordinal);
                foreach (var item in configs) item.Value.Enabled = enabled.Contains(item.Key);
                round = products.Select(p => configs[p]).Concat(configs.Where(p => !p.Value.Enabled).Select(p => p.Value)).ToList();
                Dispatch(ModHookRegistry.GetBefore(Key), manager, new object[] { round });
                ModHookRegistry.Clear();
                loaded.Clear();
            }

            internal void Enter(params string[] products)
            {
                foreach (string product in products)
                {
                    var config = configs[product];
                    var assembly = Assembly.LoadFrom(Path.Combine(config.DirectoryName, "Scripts", "Entry.dll"));
                    var init = assembly.GetTypes().SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                        .Single(m => m.GetCustomAttribute<ModInitializeAttribute>() != null);
                    init.Invoke(null, new object[] { config });
                }
            }

            internal void MarkLoaded(params string[] products)
            {
                foreach (var product in products)
                    loaded.Add(configs[product].DirectoryName.Replace('\\', '/').TrimEnd('/'));
            }

            internal void Finish() => Dispatch(ModHookRegistry.GetAfter(Key), manager, new object[] { round });

            internal void ProbeNativeCallbacks()
            {
                var pre = ModHookRegistry.GetBefore("GameConfigManager.PreCompileScripts");
                var post = ModHookRegistry.GetAfter("GameConfigManager.PreCompileScripts");
                var battle = ModHookRegistry.GetAfter("Fight_Start.Init");
                if (pre?.Count != 1 || post?.Count != 1 || battle?.Count != 1)
                    throw new InvalidOperationException("Expected one callback at each native probe.");
                Dispatch(pre, manager, Array.Empty<object>());
                Dispatch(post, manager, Array.Empty<object>());
                Dispatch(battle, FormatterServices.GetUninitializedObject(typeof(Fight_Start)), Array.Empty<object>());
                Count(1, "event=host.precompile.before");
                Count(1, "event=host.precompile.after");
                Count(1, "event=host.battle-start");
            }

            private static void Dispatch(IReadOnlyList<Action<ModHookContext>>? hooks, object target, object[] arguments)
            {
                if (hooks == null) return;
                var context = new ModHookContext { Target = target, Arguments = arguments };
                foreach (var hook in hooks) hook(context);
            }

            internal void EditManifest(string product, Action<JObject> edit)
            {
                string path = Path.Combine(configs[product].DirectoryName, "CorePackage.json");
                var manifest = JObject.Parse(File.ReadAllText(path));
                edit(manifest);
                File.WriteAllText(path, manifest.ToString());
            }

            internal void InstallHigherBundle(string product)
            {
                EditManifest(product, manifest =>
                {
                    manifest["coreVersion"] = Higher.ToString(3);
                    manifest["apiVersion"] = Higher.ToString(3);
                    foreach (var item in (JArray)manifest["files"]!)
                    {
                        string role = (string)item["role"]!;
                        if (role != "api" && role != "core" && role != "foundation") continue;
                        string relative = (string)item["path"]!;
                        string destination = Path.Combine(configs[product].DirectoryName, relative);
                        File.Copy(Path.Combine(root, "Higher", Path.GetFileName(relative)), destination, true);
                        item["size"] = new FileInfo(destination).Length;
                        item["sha256"] = Digest(destination);
                    }
                });
            }

            internal static string Digest(string path)
            {
                using var input = File.OpenRead(path);
                using var sha = SHA256.Create();
                return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
            }

            internal Action Choice() => AppDomain.CurrentDomain.GetData("AuraMods.Bootstrap.UseInstalled.v1") as Action
                ?? throw new InvalidOperationException("Expected pending same-round compatibility choice. " + string.Join("\n", messages));

            internal void ExpectResidentCore(Version expected)
            {
                var resident = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "Aura.Core");
                if (resident.GetName().Version != expected)
                    throw new InvalidOperationException("Wrong bound Core: " + resident.FullName);
            }

            internal void Count(int expected, params string[] parts)
            {
                int actual = messages.Count(m => parts.All(p => m.Contains(p)));
                if (actual != expected)
                    throw new InvalidOperationException("Expected " + expected + " occurrences of " + string.Join(" + ", parts) +
                        ", found " + actual + ".\n" + string.Join("\n", messages));
            }

            public void LogFormat(LogType logType, UnityEngine.Object context, string format, params object[] args)
            {
                string line = string.Format(CultureInfo.InvariantCulture, format, args);
                messages.Add(line);
                Console.WriteLine(line);
            }

            public void LogException(Exception exception, UnityEngine.Object context) => throw exception;
        }
    }
}
