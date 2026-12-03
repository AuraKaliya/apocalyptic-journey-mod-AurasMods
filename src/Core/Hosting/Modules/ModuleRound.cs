#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Hosting.Modules
{
    internal sealed class ModuleRound
    {
        private readonly ModuleAssemblyStore assemblies;
        private readonly List<(ModuleSession Session, ICoreModule Module)> active =
            new List<(ModuleSession, ICoreModule)>();
        private readonly HashSet<string> activeKeys = new HashSet<string>(StringComparer.Ordinal);

        internal string RuntimeId { get; }
        internal int Generation { get; }

        internal ModuleRound(string runtimeId, int generation, ModuleAssemblyStore assemblies)
        {
            RuntimeId = runtimeId;
            Generation = generation;
            this.assemblies = assemblies;
        }

        internal void Start(string[] successfulRoots, Action<string> log)
        {
            Version api = PackageManifest.NormalizeVersion(typeof(ICoreModule).Assembly.GetName().Version!);
            Version core = PackageManifest.NormalizeVersion(typeof(RuntimeHost).Assembly.GetName().Version!);
            var packages = new List<PackageManifest>();
            foreach (string directory in successfulRoots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var package = PackageManifest.Read(directory, api);
                    if (package.BundledCore > core)
                        throw new InvalidDataException($"RestartRequired: provider={package.Id} bundled Core={package.BundledCore} running={core}.");
                    packages.Add(package);
                }
                catch (Exception ex)
                {
                    log("event=package.rejected root=" + directory + " reason=" + ex.GetBaseException().Message);
                }
            }
            var declarations = new Dictionary<string, ModuleDeclaration>(StringComparer.Ordinal);
            foreach (var group in packages.GroupBy(package => package.Id, StringComparer.Ordinal))
            {
                if (group.Count() > 1)
                {
                    log("event=package.rejected provider=" + group.Key + " reason=DuplicateProvider");
                    continue;
                }
                var package = group.First();
                log($"event=package.ready provider={package.Id} productVersion={package.ProductVersion} bundledCore={package.BundledCore} bundledApi={package.BundledApi}");
                foreach (var module in package.Modules) declarations.Add(module.Key, module);
            }
            StartInDependencyOrder(declarations, log);
            log($"event=runtime.activated core={core} api={api} activeModules={active.Count} hostRoots={successfulRoots.Length}");
        }

        private void StartInDependencyOrder(Dictionary<string, ModuleDeclaration> modules, Action<string> log)
        {
            var dependents = modules.Keys.ToDictionary(key => key, _ => new List<string>(), StringComparer.Ordinal);
            var waiting = new Dictionary<string, int>(StringComparer.Ordinal);
            var ready = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var module in modules.Values)
            {
                int predecessors = 0;
                foreach (var dependency in module.Dependencies)
                {
                    if (!dependents.TryGetValue(dependency, out var downstream)) continue;
                    downstream.Add(module.Key);
                    predecessors++;
                }
                waiting.Add(module.Key, predecessors);
                if (predecessors == 0) ready.Add(module.Key);
            }
            while (ready.Count > 0)
            {
                string key = ready.Min!;
                ready.Remove(key);
                var module = modules[key];
                string? missing = module.Dependencies.FirstOrDefault(id => !activeKeys.Contains(id));
                if (missing != null) Reject(module, "DependencyUnavailable " + missing, log);
                else StartModule(module, log);
                waiting.Remove(key);
                foreach (string downstream in dependents[key])
                {
                    if (--waiting[downstream] == 0) ready.Add(downstream);
                }
            }

            // Every unvisited vertex is in a cycle or leads to one. Include the causal chain in its receipt.
            foreach (string key in waiting.Keys.OrderBy(id => id, StringComparer.Ordinal))
            {
                var path = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                string next = key;
                while (seen.Add(next))
                {
                    path.Add(next);
                    next = modules[next].Dependencies.First(waiting.ContainsKey);
                }
                path.Add(next);
                Reject(modules[key], "DependencyCycle " + string.Join(" -> ", path), log);
            }
        }

        private void StartModule(ModuleDeclaration module, Action<string> log)
        {
            var session = new ModuleSession(RuntimeId, Generation, module.Provider, module.LocalId);
            var unavailable = module.Required.Where(key => !session.HasCapability(key)).ToArray();
            if (unavailable.Length != 0)
            {
                session.Close();
                Reject(module, "CapabilityUnavailable " + string.Join(",", unavailable), log);
                return;
            }
            foreach (string capability in module.Optional.Where(key => !session.HasCapability(key)))
                log($"event=module.optional-unavailable provider={module.Provider} module={module.LocalId} capability={capability}");

            ICoreModule? instance = null;
            try
            {
                var assembly = assemblies.Load(module.AssemblyFile);
                var type = assembly.GetType(module.EntryType, throwOnError: true, ignoreCase: false)!;
                if (type.Assembly != assembly || !type.IsVisible || type.IsAbstract || !typeof(ICoreModule).IsAssignableFrom(type))
                    throw new InvalidDataException("Expected a public, concrete ICoreModule: " + module.EntryType);
                instance = (ICoreModule)Activator.CreateInstance(type)!;
                var result = instance.Activate(session);
                if (result == null) throw new InvalidDataException("Module returned no activation result.");
                if (!result.IsSuccess) throw new InvalidOperationException(result.Error.Code + " " + result.Error.Message);
                active.Add((session, instance));
                activeKeys.Add(module.Key);
                log($"event=module.activated provider={module.Provider} module={module.LocalId}");
            }
            catch (Exception ex)
            {
                session.Close();
                if (instance != null) StopModule(session, instance, ModuleStopReason.ActivationFailed, log);
                Reject(module, ex.GetBaseException().Message, log);
            }
        }

        private static void Reject(ModuleDeclaration module, string reason, Action<string> log) =>
            log($"event=module.rejected provider={module.Provider} module={module.LocalId} reason={reason}");

        internal void Stop(Action<string> log)
        {
            foreach (var item in active) item.Session.Close();
            for (int index = active.Count - 1; index >= 0; index--)
                StopModule(active[index].Session, active[index].Module, ModuleStopReason.Reload, log);
            active.Clear();
            activeKeys.Clear();
            log("event=runtime.deactivated");
        }

        private static void StopModule(ModuleSession session, ICoreModule module, ModuleStopReason reason, Action<string> log)
        {
            try
            {
                module.Deactivate(reason);
                log($"event=module.stopped provider={session.Provider} module={session.Module} reason={reason}");
            }
            catch (Exception ex)
            {
                log($"event=module.stop-failed provider={session.Provider} module={session.Module} reason={ex.GetBaseException().Message}");
            }
        }
    }
}
