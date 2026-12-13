using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Newtonsoft.Json.Linq;
using Witch.Core;
using Witch.Mod;

namespace Aura.Core.Hosting.Bootstrap
{
    internal sealed class HostLoadCycle
    {
        private const string LoadKey = "GameConfigManager.LoadModWithDependencies";
        private const string PrecompileKey = "GameConfigManager.PreCompileScripts";
        private const string BattleKey = "Fight_Start.Init";
        private static readonly StringComparer RootComparer = StringComparer.OrdinalIgnoreCase;
        private readonly Action<string> output;
        private readonly string runtime = Guid.NewGuid().ToString("N");
        private readonly int mainThread = Thread.CurrentThread.ManagedThreadId;
        private readonly Dictionary<string, (string Product, Assembly Entry)> entries = new Dictionary<string, (string, Assembly)>(RootComparer);
        private readonly HashSet<string> conflictingEntries = new HashSet<string>(RootComparer);
        private readonly Dictionary<string, string> residentDigests = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SortedDictionary<string, string>> nativeTables =
            new Dictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> tableRestartReasons = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> knownProductsByRoot = new Dictionary<string, string>(RootComparer);
        private int generation;
        private bool open;
        private bool completed;
        private Action? pending;
        private const string VerifiedChoiceKey="AuraMods.Bootstrap.ContinueVerified.v1";
        private Func<string[],bool>? pendingVerified;
        private bool verifyingChoice;
        private Dictionary<string,ModConfig>? roundConfigs;
        private Func<string,bool>? roundLoaded;
        private readonly Dictionary<string,ulong> workshopIds=new Dictionary<string,ulong>(RootComparer);
        private Action<string, int, Action<string>>? deactivate;

        private readonly Queue<string[]> startup = new();
        private Action<string,int,string[]>? observer;
        private bool player;
        internal HostLoadCycle(Action<string> log) => output = log;
        internal static HostLoadCycle ForPlayer(Action<string> log) => new HostLoadCycle(log) { player = true };

        internal void Register(string product, string root, Assembly entry)
        {
            EnsureMainThread();
            root = Canonical(root);
            // If the host externally cleared its registry, a later handshake must not
            // resurrect delegates or modules from a completed earlier load.
            if (open && completed && ModHookRegistry.GetAfter(LoadKey)?.Contains(OnLoaded) != true)
                Reset();
            if (!open)
            {
                generation++;
                startup.Clear(); observer = null;
                open = true;
                completed = false;
                Log("round.started", "domain=" + AppDomain.CurrentDomain.Id);
            }

            if (entries.TryGetValue(root, out var old))
            {
                if (old.Product != product || old.Entry != entry)
                {
                    conflictingEntries.Add(root);
                    Log("entry.conflict", "provider=" + product + " root=" + root);
                }
                else Log("entry.reused", "provider=" + product);
            }
            else if (completed)
            {
                Log("entry.late", "provider=" + product + " root=" + root);
                return;
            }
            else
            {
                entries.Add(root, (product, entry));
                Log("entry.registered", "provider=" + product + " assembly=" + entry.GetName().Name);
            }

            ModHookRegistry.AddBefore(LoadKey, BeforeLoad);
            ModHookRegistry.AddAfter(LoadKey, OnLoaded);
            ModHookRegistry.AddBefore(PrecompileKey, BeforePrecompile);
            ModHookRegistry.AddAfter(PrecompileKey, AfterPrecompile);
            ModHookRegistry.AddAfter(BattleKey, AfterBattleStart);
        }

        private void BeforeLoad(ModHookContext context)
        {
            if (context.Target is GameConfigManager && context.Arguments?.Length == 1 &&
                context.Arguments[0] is IEnumerable<ModConfig>) Reset();
        }

        private void OnLoaded(ModHookContext context)
        {
            if (context.Target is GameConfigManager host && context.Arguments?.Length == 1 &&
                context.Arguments[0] is IEnumerable<ModConfig> round)
                Complete(round, host.IsModLoadedInCurrentRuntime);
        }

        private void BeforePrecompile(ModHookContext context)
        {
            if (open && context.Target is GameConfigManager) Log("host.precompile.before");
        }

        private void AfterPrecompile(ModHookContext context)
        {
            if (open && context.Target is GameConfigManager) Log("host.precompile.after");
        }

        private void AfterBattleStart(ModHookContext context)
        {
            if (deactivate != null && context.Target is Fight_Start) Log("host.battle-start");
        }

        internal void Reset()
        {
            EnsureMainThread();
            if (!open) return;
            open = false;
            ClearChoice();
            var stop = deactivate;
            deactivate = null;
            try
            {
                stop?.Invoke(runtime, generation, RuntimeLog);
            }
            finally
            {
                entries.Clear();
                roundConfigs=null;roundLoaded=null;
                conflictingEntries.Clear();
                workshopIds.Clear();
                Log("round.closed");
                startup.Clear(); observer = null;
            }
        }

        internal void Complete(IEnumerable<ModConfig> configs, Func<string, bool> isLoaded)
        {
            EnsureMainThread();
            if (!open || completed) return;
            completed = true;
            try
            {
                var byNativeId = new Dictionary<string, ModConfig>(StringComparer.OrdinalIgnoreCase);
                foreach (var config in configs)
                    if (config != null && !byNativeId.ContainsKey(config.ModId))
                        byNativeId.Add(config.ModId, config);
                roundConfigs=byNativeId;roundLoaded=isLoaded;

                var packages = new List<BootstrapPackage>();
                var eligible = new List<BootstrapPackage>();
                var recovered=new HashSet<string>(RootComparer);
                foreach(var mods in entries.Keys.Select(root=>Directory.GetParent(root)?.FullName).Where(p=>p!=null).Distinct(RootComparer))
                    recovered.UnionWith(VerifiedPackageUpdate.RecoverPending(mods!,output));
                foreach (var config in byNativeId.Values.Where(m => m.Enabled))
                {
                    string root = Canonical(config.DirectoryName);
                    workshopIds[root]=config.WorkshopPublishedFileId;
                    bool entered = entries.TryGetValue(root, out var registration);
                    bool known = knownProductsByRoot.TryGetValue(root, out var previousProduct);
                    if (!entered && !known && !File.Exists(Path.Combine(root, BootstrapPackage.ManifestName))) continue;
                    bool loaded = isLoaded(config.DirectoryName);
                    bool mayHaveReadTables = entered || loaded || FindUnavailableDependency(config, byNativeId, _ => true,
                        new HashSet<string>(StringComparer.OrdinalIgnoreCase)) == null;
                    BootstrapPackage? package = null;
                    try
                    {
                        if(recovered.Contains(root) || VerifiedPackageUpdate.Recover(root,output))
                            throw new RestartRequiredException("An interrupted workshop installation was completed. Restart to load its verified files.");
                        package = new BootstrapPackage(root);
                        knownProductsByRoot[root] = package.Product;
                        packages.Add(package);
                        // The host may consume these tables before invoking any entry or
                        // marking Setup successful. Even a failed provider leaves a snapshot.
                        if (mayHaveReadTables) CheckNativeTables(package.Product, root, package);
                        if (!entered || !loaded)
                        {
                            Log("package.skipped", "provider=" + package.Product + " entered=" + entered + " hostLoaded=" + loaded);
                            continue;
                        }
                        if (conflictingEntries.Contains(root) || package.Product != registration.Product)
                            throw new InvalidDataException("Product identity differs from its native entry.");
                        var unavailable = FindUnavailableDependency(config, byNativeId, isLoaded, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                        if (unavailable != null)
                            throw new InvalidDataException("Missing native dependency: " + unavailable);
                        using var entry = new BootstrapAssembly(package.Entry);
                        entry.VerifyBound(registration.Entry, residentDigests);
                        eligible.Add(package);
                    }
                    catch (Exception ex)
                    {
                        ReportFailure(ex, root);
                        if (package == null && mayHaveReadTables)
                        {
                            // Host table consumption is independent of the release manifest.
                            // A broken or removed manifest cannot hide an intermediate revision.
                            string identity = previousProduct ?? (entered ? registration.Product : config.ModName);
                            if (!string.IsNullOrWhiteSpace(identity))
                            {
                                knownProductsByRoot[root] = identity;
                                try { CheckNativeTables(identity, root, null); }
                                catch (Exception tableError) { ReportFailure(tableError, root); }
                            }
                        }
                    }
                }
                Log("host.packages-complete", "enabledPackages=" + packages.Count + " entered=" + entries.Count + " successful=" + eligible.Count);
                if (packages.Count != 0) SelectRuntime(packages, eligible);
            }
            catch (Exception ex)
            {
                ReportFailure(ex, "load-round");
            }
        }

        private void CheckNativeTables(string product, string root, BootstrapPackage? package)
        {
            if (tableRestartReasons.TryGetValue(product, out var restart))
                throw new RestartRequiredException(restart);
            SortedDictionary<string, string> current;
            string? issue = null;
            try
            {
                current = package == null ? BootstrapPackage.CaptureUnpublishedNativeTables(root) :
                    package.CaptureNativeTables(out issue);
            }
            catch (Exception ex)
            {
                restart = "Cannot verify previously consumed native Data/Text. " + ex.Message;
                tableRestartReasons[product] = restart;
                throw new RestartRequiredException(restart);
            }
            if (nativeTables.TryGetValue(product, out var previous) && !previous.SequenceEqual(current))
            {
                var changed = previous.Keys.Union(current.Keys, StringComparer.Ordinal).Where(key =>
                    !previous.TryGetValue(key, out var oldHash) || !current.TryGetValue(key, out var newHash) ||
                    oldHash != newHash);
                restart = "Previously consumed native Data/Text changed. Files=" + string.Join(",", changed) +
                    (issue == null ? "" : " " + issue);
                // A later disk rollback does not undo rows already merged into the host.
                tableRestartReasons[product] = restart;
                throw new RestartRequiredException(restart);
            }
            nativeTables[product] = current;
            if (issue != null) throw new InvalidDataException(issue);
        }

        private static string? FindUnavailableDependency(ModConfig config, Dictionary<string, ModConfig> configs,
            Func<string, bool> isLoaded, HashSet<string> visiting)
        {
            if (!visiting.Add(config.ModId)) return config.ModId;
            if (config.Dependencies != null)
            {
                foreach (var id in config.Dependencies)
                {
                    if (!configs.TryGetValue(id, out var dependency) || !dependency.Enabled || !isLoaded(dependency.DirectoryName))
                        return id;
                    var unavailable = FindUnavailableDependency(dependency, configs, isLoaded, visiting);
                    if (unavailable != null) return id + "/" + unavailable;
                }
            }
            visiting.Remove(config.ModId);
            return null;
        }

        private void SelectRuntime(List<BootstrapPackage> packages, List<BootstrapPackage> eligible)
        {
            var ordered = packages.OrderByDescending(p => p.CoreVersion)
                .ThenBy(p => p.Product, StringComparer.Ordinal).ThenBy(p => p.Root, RootComparer).ToList();
            Version maximum = ordered[0].CoreVersion;
            var duplicates = new HashSet<string>(packages.GroupBy(p => p.Product, StringComparer.Ordinal)
                .Where(g => g.Count() > 1).Select(g => g.Key), StringComparer.Ordinal);
            foreach (var package in ordered)
            {
                Log("version.candidate", "provider=" + package.Product + " core=" + package.CoreVersion + " api=" + package.ApiVersion);
                if (duplicates.Contains(package.Product))
                    Log("package.rejected", "provider=" + package.Product + " reason=duplicate-product");
            }
            // Enabled packages determine the required release. Only host-successful,
            // unambiguous owners with verified disk images can actually supply it.
            var highest = ordered.Where(p => p.CoreVersion == maximum && eligible.Contains(p) &&
                !duplicates.Contains(p.Product)).ToArray();
            var sources = FindSources(highest);
            if (sources.Length == 0)
            {
                Log("version.unavailable", "core=" + maximum + " reason=no-verified-host-successful-source");
                return;
            }
            var target = sources[0];
            if (sources.Select(p => p.SharedFingerprint()).Distinct(StringComparer.Ordinal).Count() != 1)
                throw new InvalidDataException("Conflicting verified shared files for Core " + maximum);
            foreach (var package in ordered.Where(p => !duplicates.Contains(p.Product) && !p.Supports(target.ApiVersion)))
                Log("package.rejected", "provider=" + package.Product + " reason=incompatible-api bundled=" + package.ApiVersion + " required=[" +
                    package.MinimumApi + "," + package.MaximumApi + ") actual=" + target.ApiVersion +
                    " modules=" + string.Join(",", package.ModuleIds));
            Log("version.selected", "provider=" + target.Product + " core=" + target.CoreVersion + " api=" + target.ApiVersion);
            var accepted = eligible.Where(p => !duplicates.Contains(p.Product) && p.Supports(target.ApiVersion) &&
                    (p.CoreVersion != maximum || sources.Contains(p)))
                .OrderBy(p => p.Product, StringComparer.Ordinal).ToArray();
            if (accepted.Length == 0) return;
            if (packages.All(p => p.CoreVersion == target.CoreVersion))
            {
                Activate(target, accepted);
                return;
            }

            // The workshop/UI phase resolves this after the player selects the installed
            // versions. A saved click can never apply to a later round or changed manifest.
            int requestedGeneration = generation;
            pending = () => ApplyExisting(requestedGeneration, ordered, sources, accepted);
            AppDomain.CurrentDomain.SetData(EntryHandshake.UseInstalledKey, pending);
            var originals=new Dictionary<string,string>(RootComparer);
            try
            {
                foreach(var package in accepted)
                    originals.Add(package.Root,NativeDescriptor(package.Root));
                pendingVerified=written=>ApplyVerified(requestedGeneration,ordered,sources,accepted,originals,written);
                AppDomain.CurrentDomain.SetData(VerifiedChoiceKey,pendingVerified);
            }
            catch(Exception ex){Log("version.subset-unavailable","reason="+ex.GetBaseException().Message);}
            Log("version.awaiting-choice", "selected=" + target.CoreVersion);
            var parent=Directory.GetParent(target.Root);
            if(parent!=null && parent.Name.Equals("Mods",StringComparison.OrdinalIgnoreCase) && parent.Parent!=null &&
                Directory.Exists(Path.Combine(parent.Parent.FullName,"Managed")))
            {
                var decision=pending;
                var installs=ordered.Select(p=>new WorkshopStartupWindow.Install(p,workshopIds.TryGetValue(p.Root,out var id)?id:0));
                WorkshopStartupWindow.Show(installs,()=>open && generation==requestedGeneration && ReferenceEquals(pending,decision),decision,output,pendingVerified);
            }
        }

        private BootstrapPackage[] FindSources(BootstrapPackage[] candidates)
        {
            var available = new List<BootstrapPackage>();
            foreach (var candidate in candidates)
            {
                try
                {
                    var images = OpenShared(candidate);
                    foreach (var image in images) image.Dispose();
                    available.Add(candidate);
                }
                catch (Exception ex)
                {
                    Log("package.rejected", "provider=" + candidate.Product + " reason=shared-files detail=" + ex.Message);
                }
            }
            return available.ToArray();
        }

        private void ApplyExisting(int requestedGeneration, List<BootstrapPackage> installed,
            BootstrapPackage[] sources, BootstrapPackage[] accepted)
        {
            EnsureMainThread();
            if (!open || pending == null || verifyingChoice || generation != requestedGeneration) return;
            ClearChoice();
            try
            {
                if (installed.Any(p => !p.IsCurrent()))
                    throw new RestartRequiredException("Installed package changed after the startup plan was prepared.");
                var checkedPackages = new HashSet<BootstrapPackage>();
                foreach (var package in sources.Concat(accepted).Distinct())
                {
                    try
                    {
                        CheckNativeTables(package.Product, package.Root, package);
                        checkedPackages.Add(package);
                    }
                    catch (Exception ex) { ReportFailure(ex, package.Root); }
                }
                var current = FindSources(sources.Where(checkedPackages.Contains).ToArray());
                if (current.Length == 0)
                {
                    Log("version.unavailable", "core=" + sources[0].CoreVersion + " reason=no-verified-host-successful-source");
                    return;
                }
                var remaining = accepted.Where(p => checkedPackages.Contains(p) && (!sources.Contains(p) || current.Contains(p))).ToArray();
                if (remaining.Length != 0) Activate(current[0], remaining);
            }
            catch (Exception ex)
            {
                ReportFailure(ex, "installed-choice");
            }
        }

        private void ClearChoice()
        {
            if (pending == null) return;
            var domain = AppDomain.CurrentDomain;
            if (ReferenceEquals(domain.GetData(EntryHandshake.UseInstalledKey), pending))
                domain.SetData(EntryHandshake.UseInstalledKey, null);
            if (ReferenceEquals(domain.GetData(VerifiedChoiceKey),pendingVerified))domain.SetData(VerifiedChoiceKey,null);
            pendingVerified=null;
            pending = null;
        }
        private static string NativeDescriptor(string root)
        { using var file=File.OpenRead(PackageFile.ResolveExisting(root,"ModConfig.json"));return PackageFile.Digest(file); }
        private bool ApplyVerified(int requestedGeneration,List<BootstrapPackage> original,BootstrapPackage[] sources,BootstrapPackage[] accepted,
            Dictionary<string,string> descriptorHashes,string[] written)
        {
            EnsureMainThread();
            if(!open || verifyingChoice || generation!=requestedGeneration || pending==null || pendingVerified==null || roundConfigs==null || roundLoaded==null ||
                written==null || written.Length==0)return false;
            verifyingChoice=true;
            try
            {
                var updated=new HashSet<string>(written.Select(Canonical),RootComparer);
                if(updated.Any(root=>!original.Any(p=>RootComparer.Equals(root,p.Root))))throw new InvalidDataException("Updated installation is outside this round.");
                var latest=new Dictionary<string,BootstrapPackage>(RootComparer);
                foreach(var p in original)
                {
                    var now=new BootstrapPackage(p.Root);latest.Add(p.Root,now);
                    if(now.Product!=p.Product || (!updated.Contains(p.Root) && now.ManifestDigest!=p.ManifestDigest))
                        throw new InvalidDataException("Unexpected package change: "+p.Product);
                    if(updated.Contains(p.Root))
                    {
                        if(now.ManifestDigest==p.ManifestDigest)throw new InvalidDataException("No verified release change for "+p.Product);
                        try{CheckNativeTables(p.Product,p.Root,now);}catch(Exception ex){ReportFailure(ex,p.Root);}
                    }
                }
                var selected=sources[0];
                if(latest.Values.Max(p=>p.CoreVersion)!=selected.CoreVersion ||
                    latest.Values.Where(p=>p.CoreVersion==selected.CoreVersion).Any(p=>p.SharedFingerprint()!=selected.SharedFingerprint()))
                    throw new RestartRequiredException("The highest shared Core release or its assembly fingerprints changed.");
                var current=FindSources(sources.Where(p=>latest[p.Root].CoreVersion==selected.CoreVersion &&
                    latest[p.Root].SharedFingerprint()==selected.SharedFingerprint()).OrderBy(p=>updated.Contains(p.Root)).ToArray());
                if(current.Length==0)throw new RestartRequiredException("No previously verified highest Core source is still present.");
                var candidates=new HashSet<BootstrapPackage>();
                foreach(var p in accepted.Where(p=>!updated.Contains(p.Root)))
                {
                    try
                    {
                        if(!entries.TryGetValue(p.Root,out var entered) || entered.Product!=p.Product || conflictingEntries.Contains(p.Root) ||
                            !roundLoaded(p.Root) || NativeDescriptor(p.Root)!=descriptorHashes[p.Root])throw new InvalidDataException("Native registration or descriptor changed.");
                        CheckNativeTables(p.Product,p.Root,p);
                        foreach(var file in p.Files)
                        {
                            if(file.Relative.Split('/').Any(s=>(s.Equals("ModData",StringComparison.OrdinalIgnoreCase) || s.Equals("ModsData",StringComparison.OrdinalIgnoreCase))||s.Equals("Drafts",StringComparison.OrdinalIgnoreCase)))
                                throw new InvalidDataException("Private path in release manifest.");
                            using var verified=file.OpenVerified();
                        }
                        using var entry=new BootstrapAssembly(p.Entry);entry.VerifyBound(entered.Entry,residentDigests);
                        candidates.Add(p);
                    }
                    catch(Exception ex){ReportFailure(ex,p.Root);}
                }
                var members=new HashSet<string>(original.Select(p=>p.Root),RootComparer);
                var allowed=new HashSet<string>(candidates.Select(p=>p.Root),RootComparer);
                bool NativeAvailable(string dir){string path=Canonical(dir);return roundLoaded(dir) && (!members.Contains(path)||allowed.Contains(path));}
                foreach(var p in candidates.ToArray())
                {
                    var config=roundConfigs.Values.FirstOrDefault(c=>RootComparer.Equals(Canonical(c.DirectoryName),p.Root));
                    if(config==null || !config.Enabled || FindUnavailableDependency(config,roundConfigs,NativeAvailable,new HashSet<string>(StringComparer.OrdinalIgnoreCase))!=null)
                    {candidates.Remove(p);allowed.Remove(p.Root);}
                }
                var runnable=RunnablePackages(candidates);
                candidates.RemoveWhere(p=>!runnable.Contains(p.Product));
                if(candidates.Count==0)throw new RestartRequiredException("No unchanged, independently usable module package remains.");
                var safe=candidates.OrderBy(p=>p.Product,StringComparer.Ordinal).ToArray();
                // ModuleRound subsequently validates each module's own provider/module DAG against exactly these roots.
                Activate(current[0],safe);ClearChoice();
                Log("version.safe-subset","providers="+string.Join(",",safe.Select(p=>p.Product))+" omitted="+string.Join(",",original.Where(p=>!candidates.Contains(p)).Select(p=>p.Product)));
                return true;
            }
            catch(Exception ex){ReportFailure(ex,"verified-subset");return false;}
            finally{verifyingChoice=false;}
        }
        private static HashSet<string> RunnablePackages(IEnumerable<BootstrapPackage> candidates)
        {
            var nodes=new Dictionary<string,(string Provider,string[] Dependencies)>(StringComparer.Ordinal);
            foreach(var p in candidates)
            {
                var data=JObject.Parse(File.ReadAllText(PackageFile.ResolveExisting(p.Root,BootstrapPackage.ManifestName)));
                if(!p.IsCurrent())throw new InvalidDataException("Module manifest changed while checking its dependencies.");
                foreach(var module in (JArray)data["modules"]!)
                {
                    string key=p.Product+"/"+(string)module["id"]!;
                    var deps=(module["dependsOn"] as JArray??new JArray()).Values<string>().Select(d=>
                        d!=null && d.Contains("/")?d:p.Product+"/"+d).ToArray();
                    nodes.Add(key,(p.Product,deps));
                }
            }
            var ready=new HashSet<string>(StringComparer.Ordinal);
            int before;
            do
            {
                before=ready.Count;
                foreach(var node in nodes)if(node.Value.Dependencies.All(ready.Contains))ready.Add(node.Key);
            }while(before!=ready.Count);
            return new HashSet<string>(ready.Select(key=>nodes[key].Provider),StringComparer.Ordinal);
        }

        private static List<BootstrapAssembly> OpenShared(BootstrapPackage selected)
        {
            var files = new List<BootstrapAssembly>();
            try
            {
                foreach (var (expected, file) in selected.SharedImages())
                {
                    var image = new BootstrapAssembly(file);
                    files.Add(image);
                    if (image.Name != expected)
                        throw new InvalidDataException("Expected " + expected + " but found " + image.Name);
                    if ((expected == "Aura.Core" && image.Version != selected.CoreVersion) ||
                        (expected == "Aura.Core.Api" && image.Version != selected.ApiVersion) ||
                        (expected == "0Harmony" && image.Version != new Version(2, 4, 2, 0)))
                        throw new InvalidDataException("Assembly version disagrees with manifest: " + image.Name + "/" + image.Version);
                }
                return files;
            }
            catch
            {
                foreach (var file in files) file.Dispose();
                throw;
            }
        }

        private void Activate(BootstrapPackage selected, BootstrapPackage[] accepted)
        {
            var files = OpenShared(selected);
            try
            {
                foreach (var image in files) image.FindResident(residentDigests);
                var loaded = files.Select(f => f.Load(residentDigests)).ToArray();
                var core = loaded.Single(a => a.GetName().Name == "Aura.Core");
                var host = core.GetType("Aura.Core.Hosting.Modules.RuntimeHost", true)!;
                var start = (Action<string, int, string[], Action<string>>)Delegate.CreateDelegate(
                    typeof(Action<string, int, string[], Action<string>>), host, "Activate");
                deactivate = (Action<string, int, Action<string>>)Delegate.CreateDelegate(
                    typeof(Action<string, int, Action<string>>), host, "Deactivate");
                string[] roots = accepted.Select(p => p.Root).ToArray();
                if (player && host.GetMethod("ActivateWithDiagnostics") != null && host.GetMethod("ObserveBootstrap") != null)
                {
                    var activate = (Action<string,int,string[],Action<string>,string[][]>)Delegate.CreateDelegate(
                        typeof(Action<string,int,string[],Action<string>,string[][]>),host,"ActivateWithDiagnostics");
                    observer = (Action<string,int,string[]>)Delegate.CreateDelegate(typeof(Action<string,int,string[]>),host,"ObserveBootstrap");
                    activate(runtime,generation,roots,RuntimeLog,startup.ToArray());
                    startup.Clear();
                }
                else start(runtime, generation, roots, RuntimeLog);
            }
            finally
            {
                foreach (var file in files) file.Dispose();
            }
        }

        private void EnsureMainThread()
        {
            if (Thread.CurrentThread.ManagedThreadId != mainThread)
                throw new InvalidOperationException("The host load cycle must run on its original Unity thread.");
        }

        private static string Canonical(string path)
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private void RuntimeLog(string message)
        {
            if (!player) { output("[Aura.Core] " + message); return; }
            // Earlier runtimes still use the v1 text callback. Keep private paths and raw exception text out of Unity.
            if (message.StartsWith("event=",StringComparison.Ordinal))
            {
                var kind = message.Split(' ')[0];
                if (kind == "event=runtime.activated") output("[Aura.Core] 运行时初始化完成");
                else if (kind is "event=runtime.failed" or "event=runtime.rejected" or "event=module.rejected" or "event=package.rejected")
                    output("[Aura.Core][错误] " + kind);
                return;
            }
            int suffix=message.LastIndexOf(" runtime=",StringComparison.Ordinal);
            output("[Aura.Core] " + (suffix<0?message:message.Substring(0,suffix)));
        }
        private void Observe(string name,string detail)
        {
            string Field(string key)
            {
                foreach(var item in detail.Split(' '))
                    if(item.StartsWith(key+"=",StringComparison.Ordinal))
                    {
                        string value=item.Substring(key.Length+1);
                        if(value.Length<=80 && value.All(c=>char.IsLetterOrDigit(c)||c=='.'||c=='_'||c=='-'))return value;
                    }
                return "";
            }
            var row = new[]{name,Field("provider"),Field("core"),Field("api"),Field("reason"),Field("successful"),
                Field("entered"),Field("hostLoaded"),Field("assembly"),DateTime.UtcNow.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)};
            if(observer!=null)observer(runtime,generation,row);
            else { if(startup.Count==128)startup.Dequeue(); startup.Enqueue(row); }
            string? line = name switch
            {
                "round.started" => "开始加载 MOD，轮次 " + generation,
                "host.packages-complete" => "游戏确认加载 " + row[5] + " 个接入 Core 的包",
                "version.selected" => "选用 Core " + row[2] + "，接口 " + row[3],
                "version.awaiting-choice" => "[提示] 随包版本不同，等待玩家选择",
                "version.safe-subset" => "[警告] 仅启用已核实的兼容模块",
                "bootstrap.restart-required" => "[警告] 已加载的数据发生变化，需要重启游戏",
                "bootstrap.rejected" or "entry.conflict" or "package.rejected" or "version.unavailable" =>
                    "[错误] " + name + " " + row[1] + " " + row[4],
                "package.skipped" or "entry.late" or "version.subset-unavailable" => "[警告] " + name + " " + row[1],
                _ => null
            };
            if(line!=null)output("[Aura.Core] "+line);
        }

        private void Log(string name, string detail = "")
        {
            if (player)
            {
                try { Observe(name,detail); } catch (Exception) { /* Bootstrap diagnostics are optional. */ }
                return;
            }
            RuntimeLog("event=" + name + " runtime=" + runtime + " generation=" + generation +
                (detail.Length == 0 ? "" : " " + detail));
        }

        private void ReportFailure(Exception error, string source)
        {
            Log(error is RestartRequiredException ? "bootstrap.restart-required" : "bootstrap.rejected",
                "source=" + source + " reason=" + error.GetType().Name + " " + error.Message.Replace('\r', ' ').Replace('\n', ' '));
        }
    }
}
