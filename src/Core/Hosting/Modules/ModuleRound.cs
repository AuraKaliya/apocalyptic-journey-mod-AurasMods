#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Content.Catalog;
using Aura.Core.Presentation;

namespace Aura.Core.Hosting.Modules
{
    internal sealed class ModuleRound
    {
        private readonly ModuleAssemblyStore assemblies;
        private RoundServices? services;
        private NativeScopeHooks? native;
        private UnityViewHost? views;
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

        internal void ObserveBootstrap(string[] entry) => services?.Diagnostics.Bootstrap(entry);
        internal void Start(string[] successfulRoots, Action<string> log, INativeContentBoundary? catalogHost = null, string[][]? startup = null)
        {
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            if (successfulRoots.Length == 0) return;
            var modRoot = Directory.GetParent(Path.GetFullPath(successfulRoots[0])) ?? throw new InvalidDataException("Missing package parent.");
            bool isPlayer = modRoot.Name.Equals("Mods", StringComparison.OrdinalIgnoreCase) && modRoot.Parent != null &&
                Directory.Exists(Path.Combine(modRoot.Parent.FullName, "Managed"));
            string dataRoot = DataDirectory(modRoot,isPlayer);
            Directory.CreateDirectory(dataRoot);
            var diagnostics=new RuntimeDiagnostics(dataRoot,RuntimeId,Generation,log,echoEvents:!isPlayer);
            try
            {
                if(startup!=null)foreach(var entry in startup)diagnostics.Bootstrap(entry);
                if(isPlayer)NativeLuaAssemblies.Bind(diagnostics.Write);
                services=new RoundServices(RuntimeId,Generation,dataRoot,log,profileReady:!isPlayer,diagnostics:diagnostics);
                StartModules(successfulRoots,modRoot,isPlayer,catalogHost,elapsed);
            }
            catch(Exception error)
            {
                // The host reports the failure only after Stop has closed the journal.
                diagnostics.StartupFailed(error);
                if(services==null)diagnostics.Close();
                throw;
            }
        }

        private void StartModules(string[] successfulRoots,DirectoryInfo modRoot,bool isPlayer,
            INativeContentBoundary? catalogHost,System.Diagnostics.Stopwatch elapsed)
        {
            var services=this.services!;
            Action<string> log=services.Diagnostics.Write;
            if (isPlayer) { native = NativeScopeHooks.Prepare(services); FrameWork.Start(log); }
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
                    services.Diagnostics.Module(Path.GetFileName(directory),"",ModuleHealth.Rejected,"发布包清单、版本或依赖无法加载");
                    Diag.For(log, "package.rejected")?.Write(("root", directory), ("reason", ex.GetBaseException()));
                }
            }
            var declarations = new Dictionary<string, ModuleDeclaration>(StringComparer.Ordinal);
            foreach (var group in packages.GroupBy(package => package.Id, StringComparer.Ordinal))
            {
                if (group.Count() > 1)
                {
                    services.Diagnostics.Module(group.Key,"",ModuleHealth.Rejected,"提供者标识重复");
                    Diag.For(log, "package.rejected")?.Write(("provider", group.Key), ("reason", "DuplicateProvider"));
                    continue;
                }
                var package = group.First();
                services.Diagnostics.Module(package.Id,"",ModuleHealth.Available,package.ProductVersion.ToString());
                services.Content.AddPackage(package.Id,package.ProductVersion,package.Root,package.Files);
                services.Consistency.AddPackage(package);
                services.Modes.AddEndingProvider(package);
                Diag.For(log, "package.ready")?.Write(
                    ("provider", package.Id), ("productVersion", package.ProductVersion), ("bundledCore", package.BundledCore),
                    ("bundledApi", package.BundledApi));
                foreach (var module in package.Modules) declarations.Add(module.Key, module);
            }
            if (catalogHost != null) services.Content.AttachNative(catalogHost);
            else if (isPlayer) services.Content.AttachNative();
            if (isPlayer)
            {
                services.Tactics.NativeLibrary=services.Content.TacticalRows;
                services.Tactics.ReadSkillBar=f=>Combat.Tactics.TacticalService.CaptureSkills(f,services.Careers);
                services.Content.DefinitionsChanged+=services.Tactics.InvalidateBooks;
                services.Tactics.Knowledge.Owns=services.Content.OwnsTactical;
                services.Simulation.Forecasts.OwnsDefinition=services.Content.OwnsCombatRow;
                services.Projections.OwnsCombatRow=services.Content.OwnsCombatRow;
                services.Careers.OwnsCombatRow=services.Content.OwnsCombatRow;
                services.Careers.AllowsCareerGroup=services.Content.AllowsCareerGroup;
                services.Content.DefinitionsChanged+=services.Simulation.Forecasts.OnDefinitionsChanged;
                ObserveGamePackages(modRoot.FullName);
                foreach(var installed in services.Consistency.InstalledForDiagnostics())
                    services.Diagnostics.Installed(installed.Id,installed.Enabled);
                services.Diagnostics.InventoryReady();
            }
            double modulesStart=elapsed.Elapsed.TotalMilliseconds;
            StartInDependencyOrder(declarations, log);
            double modulesEnd=elapsed.Elapsed.TotalMilliseconds;
            if (active.Count != 0) native?.Attach();
            if (isPlayer && active.Count != 0)
            {
                services.Inventory.AttachNative();
                services.Rewards.AttachNative();
                services.Shops.AttachNative();
                services.Markets.AttachNative();
                services.AttachCombat();
                services.Records.AttachNative();
                services.Projections.AttachNative();
                services.Captures.AttachNative();
                var modeCards=new Aura.Core.GUI.ModeCards();
                services.Modes.AttachNative(modeCards);
                services.Map.AttachNative();
                services.Events.AttachNative();
                services.MediaSignals.AttachNative(modeCards);
                services.SharedInventory.AttachNative();
            }
            if(active.Count!=0)services.RecoverMediaPreferences();
            if (isPlayer && active.Count != 0) services.NetworkActions.AttachMirror();
            if (isPlayer && active.Count != 0)
                views = UnityViewHost.Attach(services.Scopes,services.Views,services.Choices,services.Content.ResolveFile,
                    () => services.Content.ResourceRevision.Value,log,services.Content.ReadLibrarySearch,services.Content.ReadCommonControls,services.Content.ReadArchiveAsset,
                    services.MediaSignals.GuiEntryArtwork,()=>services.MediaSignals.GuiIconRevision,services.MediaSignals,services.Worlds);
            if(isPlayer&&active.Count!=0)NativeScopeHooks.InstallTimings();
            Diag.For(log, "runtime.activated")?.Write(
                ("core", core), ("api", api), ("activeModules", active.Count),
                ("hostRoots", successfulRoots.Length));
            Diag.For(log,"startup.phases")?.Write(("prepareMs",modulesStart),("modulesMs",modulesEnd-modulesStart),
                ("nativeMs",elapsed.Elapsed.TotalMilliseconds-modulesEnd));
            services.Diagnostics.Started(packages.Select(p=>p.Id),active.Count,elapsed.Elapsed.TotalMilliseconds);
        }

        // A game instance has a single writable root next to Mods. Test
        // hosts remain self-contained, even when launched from another cwd.
        internal static string DataDirectory(DirectoryInfo mods,bool player) => player
            ? Path.GetFullPath(Path.Combine(mods.Parent!.FullName,"ModsData","AuraCore"))
            : Path.GetFullPath(Path.Combine(mods.FullName,"ModData"));

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private void ObserveGamePackages(string modsRoot) =>
            services!.Consistency.ObserveNativeInventory(modsRoot, Singleton<GameConfigManager>.Instance.modConfigs);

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
            var session = services!.Bind(module.Provider, module.LocalId);
            var unavailable = module.Required.Where(key => !session.HasCapability(key)).ToArray();
            if (unavailable.Length != 0)
            {
                session.Close();
                Reject(module, "CapabilityUnavailable " + string.Join(",", unavailable), log);
                return;
            }
            var optional=module.Optional.Where(key=>!session.HasCapability(key)).ToArray();
            foreach (string capability in optional)
                Diag.For(log, "module.optional-unavailable")?.Write(("provider", module.Provider), ("module", module.LocalId), ("capability", capability));

            ICoreModule? instance = null;
            var timer=System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var assembly = assemblies.Load(module.AssemblyFile);
                var type = assembly.GetType(module.EntryType, throwOnError: true, ignoreCase: false)!;
                if (type.Assembly != assembly || !type.IsVisible || type.IsAbstract || !typeof(ICoreModule).IsAssignableFrom(type))
                    throw new InvalidDataException("Expected a public, concrete ICoreModule: " + module.EntryType);
                instance = (ICoreModule)Activator.CreateInstance(type)!;
                using var configBatch=services!.Settings.BatchConfiguration();
                var result = instance.Activate(session);
                if (result == null) throw new InvalidDataException("Module returned no activation result.");
                if (!result.IsSuccess) throw new InvalidOperationException(result.Error.Code + " " + result.Error.Message);
                active.Add((session, instance));
                activeKeys.Add(module.Key);
                services.Diagnostics.Module(module.Provider,module.LocalId,optional.Length==0?ModuleHealth.Available:ModuleHealth.Degraded,
                    optional.Length==0?"":"缺少可选能力 "+string.Join(", ",optional));
                Diag.For(log, "module.activated")?.Write(("provider",module.Provider),("module",module.LocalId),("elapsedMs",timer.Elapsed.TotalMilliseconds));
            }
            catch (Exception ex)
            {
                session.Close();
                if (instance != null) StopModule(session, instance, ModuleStopReason.ActivationFailed, log);
                Reject(module, ex.GetBaseException().Message, log);
            }
        }

        private void Reject(ModuleDeclaration module, string reason, Action<string> log)
        {
            string visible=reason.StartsWith("CapabilityUnavailable ",StringComparison.Ordinal)||reason.StartsWith("Dependency",StringComparison.Ordinal)||
                reason.StartsWith("MissingDependency",StringComparison.Ordinal)?reason:"模块入口或初始化失败";
            services!.Diagnostics.Module(module.Provider,module.LocalId,ModuleHealth.Rejected,visible);
            Diag.For(log, "module.rejected")?.Write(("provider", module.Provider), ("module", module.LocalId), ("reason", reason));
        }

        internal void Stop(Action<string> log)
        {
            if(services!=null)log=services.Diagnostics.Write;
            if(native!=null) FrameWork.Stop();
            native?.Detach();
            views?.Detach();
            foreach (var item in active) item.Session.Close();
            for (int index = active.Count - 1; index >= 0; index--)
                StopModule(active[index].Session, active[index].Module, ModuleStopReason.Reload, log);
            active.Clear();
            activeKeys.Clear();
            services?.Close();
            if(services==null)Diag.For(log, "runtime.deactivated")?.Write();
        }

        private static void StopModule(ModuleSession session, ICoreModule module, ModuleStopReason reason, Action<string> log)
        {
            try
            {
                module.Deactivate(reason);
                Diag.For(log, "module.stopped")?.Write(("provider", session.Provider), ("module", session.Module), ("reason", reason));
            }
            catch (Exception ex)
            {
                Diag.For(log, "module.stop-failed")?.Write(("provider", session.Provider), ("module", session.Module), ("reason", ex.GetBaseException()));
            }
        }
    }
}
