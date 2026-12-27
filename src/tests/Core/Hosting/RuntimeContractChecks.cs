#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Hosting.Tests
{
    public sealed class CapturingModule : ICoreModule
    {
        internal const string SessionsKey = "Aura.Hosting.Tests.ProbeSessions";
        internal const string StopsKey = "Aura.Hosting.Tests.ProbeStops";
        private ICoreSession? session;

        public Result<Unit> Activate(ICoreSession activeSession)
        {
            session = activeSession;
            ((List<ICoreSession>)AppDomain.CurrentDomain.GetData(SessionsKey)!).Add(activeSession);
            if (activeSession.Module.Value == "Reject")
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "fixture refused activation");
            return Result<Unit>.Success(Unit.Value);
        }

        public void Deactivate(ModuleStopReason reason)
        {
            var stops = (List<string>)AppDomain.CurrentDomain.GetData(StopsKey)!;
            var result = session!.GetService<IModuleLifecycle>();
            stops.Add(session.Module.Value + "/" + reason + "/" + (result.IsSuccess ? "Open" : result.Error.Code.ToString()));
        }
    }

    public static class RuntimeContractChecks
    {
        private const string Runtime = "hosting-contract";
        private const string ProbePath = "Runtime/ContractProbe.dll";
        private const string ChangedProbePath = "Runtime/ContractProbeV2.dll";

        public static void Run(string fixtureRoot)
        {
            string terrias = Path.Combine(fixtureRoot, "Terrias");
            string tools = Path.Combine(fixtureRoot, "AuraTools");
            string packagePath = Path.Combine(terrias, "CorePackage.json");
            string toolsPath = Path.Combine(tools, "CorePackage.json");
            string probeFile = Path.Combine(terrias, ProbePath);
            string changedProbeFile = Path.Combine(terrias, ChangedProbePath);
            var originalTerrias = File.ReadAllBytes(packagePath);
            var originalTools = File.ReadAllBytes(toolsPath);
            if (File.Exists(probeFile) || File.Exists(changedProbeFile))
                throw new InvalidOperationException("Runtime contract checks require a fresh copy of the release packages.");
            var sessions = new List<ICoreSession>();
            var stops = new List<string>();
            AppDomain.CurrentDomain.SetData(CapturingModule.SessionsKey, sessions);
            AppDomain.CurrentDomain.SetData(CapturingModule.StopsKey, stops);
            var log = new List<string>();
            var roots = new[] { tools, terrias };
            try
            {
                var manifest = JObject.Parse(File.ReadAllText(packagePath));
                File.Copy(typeof(CapturingModule).Assembly.Location, probeFile);
                var probe = Fingerprint(probeFile, ProbePath);
                ((JArray)manifest["files"]!).Add(probe);
                var modules = (JArray)manifest["modules"]!;
                var terriasModules = modules.Select(m => "Terrias/" + (string)m["id"]!).ToArray();
                modules.Add(Declaration("Dependent", "Probe"));
                modules.Add(Declaration("Missing", "NoSuchModule"));
                modules.Add(Declaration("CycleA", "CycleB"));
                modules.Add(Declaration("CycleB", "CycleA"));
                modules.Add(Declaration("BlockedByCycle", "CycleA"));
                var unavailable = Declaration("Unavailable");
                unavailable["requiredCapabilities"] = new JArray("Unknown.Required");
                modules.Add(unavailable);
                var optional = Declaration("Optional");
                optional["optionalCapabilities"] = new JArray("Unknown.Optional");
                modules.Add(optional);
                modules.Add(Declaration("Probe"));
                modules.Add(Declaration("Reject"));
                modules.Add(Declaration("RejectedDependency", "Reject"));
                WriteManifest(packagePath, manifest);

                var toolsManifest = JObject.Parse(File.ReadAllText(toolsPath));
                var toolsModules = (JArray)toolsManifest["modules"]!;
                var toolKeys = toolsModules.Select(m => "AuraTools/" + (string)m["id"]!).ToArray();
                var allKeys = terriasModules.Concat(toolKeys).ToArray();
                var runtime = toolsModules.Single(m => (string?)m["id"] == "Runtime");
                ((JArray)runtime["dependsOn"]!).Add("Terrias/Dependent");
                WriteManifest(toolsPath, toolsManifest);
                RuntimeHost.Activate(Runtime, 1, roots, log.Add);
                Program.ExpectCallbacks("open", 1, allKeys);
                Require(Has(log, "event=module.activated provider=AuraTools module=Runtime"), "cross-provider dependency resolved");
                Require(Has(log, "event=module.rejected provider=Terrias module=Missing", "Terrias/NoSuchModule"), "missing dependency identified");
                Require(Has(log, "event=module.rejected provider=Terrias module=CycleA", "Terrias/CycleA -> Terrias/CycleB -> Terrias/CycleA"), "dependency cycle reported");
                Require(Has(log, "event=module.rejected provider=Terrias module=BlockedByCycle", "DependencyCycle"), "dependent of cycle blocked");
                Require(Has(log, "event=module.rejected provider=Terrias module=Unavailable", "Unknown.Required"), "missing required capability disables only its module");
                Require(Has(log, "event=module.optional-unavailable provider=Terrias module=Optional", "Unknown.Optional"), "optional capability recorded");
                Require(Has(log, "event=module.activated provider=Terrias module=Optional"), "optional module activated");
                Require(Has(log, "event=module.rejected provider=Terrias module=RejectedDependency", "Terrias/Reject"), "failed activation does not publish a dependency");
                Require(stops.Contains("Reject/ActivationFailed/ScopeClosed"), "partial activation cleaned up with a closed scope");
                int probeIndex = log.FindIndex(s => s.Contains("event=module.activated provider=Terrias module=Probe "));
                int dependentIndex = log.FindIndex(s => s.Contains("event=module.activated provider=Terrias module=Dependent "));
                int productIndex = log.FindIndex(s => s.Contains("event=module.activated provider=AuraTools module=Runtime "));
                Require(probeIndex >= 0 && probeIndex < dependentIndex && dependentIndex < productIndex, "provider-independent activation order");

                var oldSession = sessions.Single(s => s.Module.Value == "Probe");
                var service = oldSession.GetService<IModuleLifecycle>().Value;
                Require(service.IsActive && service.Generation == 1 && service.RuntimeId == Runtime, "active lifecycle identity");
                Require(service.HasCapability("Hosting.ModuleLifecycle") && !service.HasCapability("Unknown.Optional"), "real capability availability");
                Require(oldSession.GetScope(ScopeKind.Runtime, null, OwnerRef.System).Value.InstanceId == Runtime, "runtime scope belongs to active run");
                Require(oldSession.GetService<IDisposable>().Error.Code == CoreErrorCode.CapabilityUnavailable, "unavailable service has a structured reason");
                int count = sessions.Count;
                RuntimeHost.Activate(Runtime, 1, roots.Reverse().ToArray(), log.Add);
                Require(sessions.Count == count, "duplicate generation is idempotent");
                RuntimeHost.Activate(Runtime, 2, roots.Reverse().ToArray(), log.Add);
                Program.ExpectCallbacks("open", 1, allKeys);
                Program.ExpectCallbacks("close", 1, allKeys);
                Program.ExpectCallbacks("open", 2, allKeys);
                Require(sessions.Count == count * 2, "new generation activates exactly once");
                Require(!service.IsActive && !service.HasCapability("Hosting.ModuleLifecycle"), "retained service closes after reload");
                Require(oldSession.GetService<IModuleLifecycle>().Error.Code == CoreErrorCode.ScopeClosed &&
                    oldSession.GetScope(ScopeKind.Runtime, null, OwnerRef.System).Error.Code == CoreErrorCode.ScopeClosed, "retained session cannot resolve services or scopes");
                Require(stops.IndexOf("Dependent/Reload/ScopeClosed") >= 0 &&
                    stops.IndexOf("Dependent/Reload/ScopeClosed") < stops.IndexOf("Probe/Reload/ScopeClosed"), "reverse dependency release order");
                var current = sessions.Last(s => s.Module.Value == "Probe").GetService<IModuleLifecycle>().Value;
                RuntimeHost.Deactivate(Runtime, 1, log.Add);
                Require(current.IsActive && current.Generation == 2, "late release cannot affect current generation");
                RuntimeHost.Deactivate(Runtime, 2, log.Add);
                RuntimeHost.Activate(Runtime, 2, roots, log.Add);
                Program.ExpectCallbacks("open", 2, allKeys);
                Program.ExpectCallbacks("close", 2, allKeys);
                Require(!current.IsActive && sessions.Count == count * 2, "sealed generation cannot be reopened");

                // Replace the image without changing its AssemblyVersion or MVID. A valid new release digest still needs a restart.
                // Use a second release path so the test also runs on hosts that lock freshly loaded DLLs.
                File.Copy(probeFile, changedProbeFile);
                using (var changed = new FileStream(changedProbeFile, FileMode.Append, FileAccess.Write, FileShare.None)) changed.WriteByte(0x42);
                probe.Replace(Fingerprint(changedProbeFile, ChangedProbePath));
                foreach (var declaration in modules.OfType<JObject>().Where(module => (string?)module["assembly"] == ProbePath))
                    declaration["assembly"] = ChangedProbePath;
                WriteManifest(packagePath, manifest);
                File.WriteAllBytes(toolsPath, originalTools);
                log.Clear();
                RuntimeHost.Activate(Runtime, 3, roots, log.Add);
                Program.ExpectCallbacks("open", 3, allKeys);
                Require(Has(log, "event=module.rejected provider=Terrias module=Probe", "RestartRequired"), "resident module digest change requires restart");
                Require(Has(log, "event=module.activated provider=AuraTools module=Runtime"), "unrelated provider remains active");
                RuntimeHost.Deactivate(Runtime, 3, log.Add);

                using (var broken = new FileStream(changedProbeFile, FileMode.Append, FileAccess.Write, FileShare.None)) broken.WriteByte(0x43);
                log.Clear();
                RuntimeHost.Activate(Runtime, 4, roots, log.Add);
                Program.ExpectCallbacks("open", 4, toolKeys);
                Require(Has(log, "event=package.rejected", "digest", "ContractProbeV2.dll") &&
                    !Has(log, "event=module.activated provider=Terrias"), "corrupted package rejected before activation");
                Require(Has(log, "event=module.activated provider=AuraTools module=Runtime"), "corrupted sibling isolated");
                RuntimeHost.Deactivate(Runtime, 4, log.Add);

                var incompatible = JObject.Parse(System.Text.Encoding.UTF8.GetString(originalTerrias).TrimStart('\uFEFF'));
                incompatible["requiredApi"] = new JObject { ["minInclusive"] = "9.0.0", ["maxExclusive"] = "10.0.0" };
                WriteManifest(packagePath, incompatible);
                log.Clear();
                RuntimeHost.Activate(Runtime, 5, roots, log.Add);
                Program.ExpectCallbacks("open", 5, toolKeys);
                Require(Has(log, "event=package.rejected", "UnsupportedVersion", "Terrias", "9.0.0", "running="), "API range error reports expected and actual versions");
                Require(Has(log, "event=module.activated provider=AuraTools module=Runtime"), "compatible sibling still available");
                RuntimeHost.Deactivate(Runtime, 5, log.Add);

                // A previous entry assembly can win the handshake and pass both roots to the current Core.
                var previous = JObject.Parse(System.Text.Encoding.UTF8.GetString(originalTerrias).TrimStart('\uFEFF'));
                previous["apiVersion"] = previous["coreVersion"] = "0.1.213";
                previous["requiredApi"]!["minInclusive"] = "0.1.213";
                WriteManifest(packagePath, previous);
                log.Clear();
                RuntimeHost.Activate(Runtime, 6, roots, log.Add);
                Program.ExpectCallbacks("open", 6, toolKeys);
                Require(Has(log, "event=package.rejected", "UnsupportedVersion", "Terrias", "0.1.213", "predates") &&
                    !Has(log, "event=module.activated provider=Terrias"), "Old entry bypassed Core's API generation check.");
                Require(Has(log, "event=module.activated provider=AuraTools module=Runtime"), "Rejected generation hid the compatible sibling.");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Runtime contract checks failed. Current generation log:\n" + string.Join("\n", log), ex);
            }
            finally
            {
                RuntimeHost.Deactivate(Runtime, 6, log.Add);
                AppDomain.CurrentDomain.SetData(CapturingModule.SessionsKey, null);
                AppDomain.CurrentDomain.SetData(CapturingModule.StopsKey, null);
                File.WriteAllBytes(packagePath, originalTerrias);
                File.WriteAllBytes(toolsPath, originalTools);
            }
        }

        private static JObject Declaration(string id, params string[] dependencies) => new JObject
        {
            ["id"] = id,
            ["assembly"] = ProbePath,
            ["entryType"] = typeof(CapturingModule).FullName,
            ["dependsOn"] = new JArray(dependencies),
            ["requiredCapabilities"] = new JArray("Hosting.ModuleLifecycle")
        };

        private static JObject Fingerprint(string file, string relative)
        {
            using (var stream = File.OpenRead(file))
            using (var hash = SHA256.Create())
                return new JObject
                {
                    ["path"] = relative,
                    ["size"] = stream.Length,
                    ["sha256"] = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant(),
                    ["role"] = "product"
                };
        }

        private static void WriteManifest(string file, JObject manifest) => File.WriteAllText(file, manifest.ToString(Formatting.Indented));

        private static bool Has(IEnumerable<string> lines, params string[] fragments) =>
            lines.Any(line => fragments.All(fragment => line.IndexOf(fragment, StringComparison.Ordinal) >= 0));

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
