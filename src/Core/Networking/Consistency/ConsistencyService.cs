#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.Mod;

namespace Aura.Core.Networking.Consistency
{
    internal sealed partial class ConsistencyService
    {
        private readonly IResourceApi published;
        private readonly RoomArchive archive;
        private readonly ScopeRef runtime;
        private readonly Action<string> log;
        internal RoomPackage[] InstalledForDiagnostics()=>installed.Values.ToArray();
        private readonly Dictionary<string,RoomPackage> installed=new Dictionary<string,RoomPackage>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,MemberReleaseManifest> manifests=new Dictionary<string,MemberReleaseManifest>(StringComparer.Ordinal);
        private Dictionary<PublishedResourceRef, PublishedResource> lastVerified = new Dictionary<PublishedResourceRef, PublishedResource>();
        private Dictionary<ResourceId, PublishedResourceRef> selectedRoots = new Dictionary<ResourceId, PublishedResourceRef>();
        internal IEnumerable<PublishedResourceRef> SelectedRoots => selectedRoots.Values;
        private readonly SortedSet<string> members=new SortedSet<string>(StringComparer.Ordinal);
        private string room="",host="",local="",localDigest="";
        private long generation,sequence;
        private Guid planVersion;
        internal event Action<string,string>? Send;
        internal event Action<IReadOnlyList<PublishedResource>?>? ProjectedResourcesChanged;
        internal ConsistencyService(string dataRoot,IResourceApi localPublished,ScopeRef runtime,Action<string> log)
        { published=localPublished; this.runtime=runtime; this.log=log; archive=new RoomArchive(dataRoot); }
        internal IRoomConsistencyApi Bind(SessionAccess access)=>new Session(this,access);
        private readonly Dictionary<string,PackageManifest> runningPackages=new(StringComparer.OrdinalIgnoreCase);
        internal void AddPackage(PackageManifest package)
        {
            StoreInstalled(package.Root,ReleaseEvidence.FromPackage(package,package.Id,"","",true));
            runningPackages[package.Root]=package;
        }
        internal void ObservePackage(string sourceKey,string id,string name,string author,string workshop,bool enabled,string version,string core,string digest,string evidence)
        { StoreInstalled(sourceKey,new RoomPackage(id,name,author,workshop,enabled,version,core,digest,evidence)); }
        internal void ObserveNativeInventory(string modsRoot,IEnumerable<ModConfig> configs)
        {
            nativeConfigs.Clear();nativeRoot=Path.GetFullPath(modsRoot);
            var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var mod in configs)
            {
                if(mod==null)continue;
                string dir="unresolved-native-"+seen.Count;
                string workshop=mod.WorkshopPublishedFileId==0?"":mod.WorkshopPublishedFileId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                try
                {
                    dir=DirectInstallation(modsRoot,mod.DirectoryName);
                    // Inspect only the release descriptor before asking the native package reader to open any declared files.
                    string manifest=AtomicFileStore.Resolve(dir,"CorePackage.json");
                    if(!File.Exists(manifest)) throw new InvalidDataException("No verified Core package manifest.");
                    runningPackages.TryGetValue(dir,out var active);
                    var pkg=ReleaseEvidence.ReadCandidate(dir,active);
                    StoreInstalled(dir,ReleaseEvidence.FromPackage(pkg,mod.ModName??pkg.Id,mod.ModAuthor??"",workshop,mod.Enabled));
                }
                catch(Exception ex) when(RoomArchive.Recoverable(ex))
                {
                    ObservePackage(dir,mod.ModId??"",mod.ModName??"",mod.ModAuthor??"",workshop,mod.Enabled,mod.ModVersion??"","","","unverified");
                    Diag.For(log, "sync.package-unverified")?.Write(("provider", (mod.ModName??"")), ("reason", ex.GetType().Name));
                }
                if(Path.IsPathRooted(dir))nativeConfigs[dir]=mod;
                seen.Add(dir);
            }
            foreach(var key in installed.Keys.Where(k=>!seen.Contains(k)).ToArray()) installed.Remove(key);
            RefreshLocal();
        }
        internal static string DirectInstallation(string modsRoot,string nativeDirectory)
        {
            string root=Path.GetFullPath(modsRoot).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            if(string.IsNullOrWhiteSpace(nativeDirectory))throw new InvalidDataException("Native installation directory is missing.");
            string value=nativeDirectory.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            string full=Path.GetFullPath(Path.IsPathRooted(value)?value:Path.Combine(root,value));
            if(!string.Equals(Path.GetDirectoryName(full),root,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Native installation is outside the immediate Mods directory.");
            return AtomicFileStore.Resolve(root,Path.GetFileName(full));
        }
        internal void SetRoom(string roomId,long membershipGeneration,string hostMember,string localMember,IEnumerable<string> roomMembers)
        {
            var next=new SortedSet<string>(roomMembers,StringComparer.Ordinal);
            if(string.IsNullOrWhiteSpace(roomId) || membershipGeneration<0 || next.Count>64 || !next.Contains(hostMember) || !next.Contains(localMember))
                throw new ArgumentException("Incomplete authenticated room membership.");
            if(room==roomId && generation>membershipGeneration)return;
            if(room==roomId && generation==membershipGeneration)
            {
                if(host!=hostMember || local!=localMember || !members.SetEquals(next))Diag.For(log, "sync.membership-rejected")?.Write(("reason", "ChangedWithoutGeneration"));
                return;
            }
            LeaveRoom();
            room=roomId;generation=membershipGeneration;host=hostMember;local=localMember;members.UnionWith(next);
            Diag.For(log, "sync.room")?.Write(("room", room), ("generation", generation), ("members", string.Join(",",members)));
            RefreshLocal();
        }
        internal void LeaveRoom()
        {
            foreach(var task in jobs.Values.Where(j=>j.State==SyncJobState.Receiving || j.Staging.Length!=0).ToArray()) Stop(task,SyncJobState.RoomChanged,"Room membership changed.");
            foreach(var task in packageJobs.Values.Where(p=>p.State==PackageSyncState.Running).ToArray())ClosePackageJob(task);
            manifests.Clear();members.Clear();fragments.Clear();room="";host="";local="";localDigest="";sequence=0;planVersion=Guid.NewGuid();
            lastVerified.Clear();
            selectedRoots.Clear();
            ProjectedResourcesChanged?.Invoke(null);
        }
        internal RoomPackage[] EnabledLocalPackages()=>installed.Values.Where(p=>p.Enabled)
            .OrderBy(p=>p.Name,StringComparer.CurrentCulture).ThenBy(p=>p.Id,StringComparer.Ordinal).ToArray();
        internal void RefreshLocal()
        {
            if(room.Length==0)return;
            var found=published.GetPublishedManifest(runtime);
            var resources=found.IsSuccess?found.Value.Entries.ToArray():Array.Empty<PublishedResource>();
            var missing=found.IsSuccess?found.Value.Unavailable.Keys.Select(k=>k.ToString()).ToList():new List<string>{"published manifest unavailable"};
            var deps=new Dictionary<PublishedResourceRef,PublishedResource>();
            var queue=new Queue<PublishedResourceRef>(resources.SelectMany(r=>r.Descriptor.Dependencies));
            var seen=new HashSet<PublishedResourceRef>(resources.Select(r=>r.Identity));
            while(queue.Count!=0)
            {
                var id=queue.Dequeue();if(!seen.Add(id))continue;
                var item=published.ResolveResource(id,runtime);if(!item.IsSuccess){missing.Add(id.ToString());continue;}
                deps.Add(id,item.Value);foreach(var d in item.Value.Descriptor.Dependencies)queue.Enqueue(d);
            }
            var m=new MemberReleaseManifest(local,sequence+1,typeof(ConsistencyService).Assembly.GetName().Version?.ToString()??"",
                installed.Values.OrderBy(p=>p.Id,StringComparer.Ordinal).ThenBy(p=>p.Name,StringComparer.Ordinal),resources.OrderBy(r=>r.Identity.ToString(),StringComparer.Ordinal),
                deps.Values.OrderBy(r=>r.Identity.ToString(),StringComparer.Ordinal),missing.OrderBy(x=>x,StringComparer.Ordinal));
            var doc=ReleaseEvidence.Manifest(m);doc["revision"]=0;string digest=AtomicFileStore.Digest(AtomicFileStore.Utf8(doc.ToString(Formatting.None)));
            if(localDigest==digest)return;
            localDigest=digest; sequence=m.Revision;manifests[local]=m;Invalidate("Local published manifest changed.");
            foreach(var member in members.Where(x=>x!=local).ToArray())SendManifest(member);
        }
        private void Invalidate(string why)
        {
            planVersion=Guid.NewGuid();
            foreach(var task in jobs.Values.Where(j=>j.State==SyncJobState.Receiving || j.Staging.Length!=0).ToArray())Stop(task,SyncJobState.Interrupted,why);
            Reproject();
        }
        private void Reproject()
        {
            if(ProjectedResourcesChanged==null)return;
            var plan = Plan().Resources;
            var roots = manifests.Values.SelectMany(m => m.Resources.Where(r => m.Member == host || r.Descriptor.Policy == ResourceSyncPolicy.SyncFromAllMembers))
                .Select(r => r.Identity).Distinct().GroupBy(r => r.Id).ToArray();
            var sources = new HashSet<PublishedResourceRef>(manifests.Values.SelectMany(m => m.Resources.Concat(m.DependencyReleases)
                .Where(r => m.Member == host || r.Descriptor.Policy == ResourceSyncPolicy.SyncFromAllMembers)).Select(r => r.Identity));
            var usable = new Dictionary<PublishedResourceRef, PublishedResource>();
            foreach (var item in plan)
                if (item.State == ResourceTransferState.Verified && item.Release.Descriptor.Dependencies.All(usable.ContainsKey))
                    usable[item.Release.Identity] = item.Release;
            // Within one membership generation keep the last verified edition while its replacement is
            // conflicting or incomplete. Removing a source from the room still withdraws its resources.
            var inspected = new HashSet<PublishedResourceRef>();
            bool Retain(PublishedResourceRef id)
            {
                if (usable.ContainsKey(id)) return true;
                if (!inspected.Add(id) || !lastVerified.TryGetValue(id, out var old) || !archive.Has(old)) return false;
                if (!old.Descriptor.Dependencies.All(d => sources.Contains(d) && Retain(d))) return false;
                usable[id] = old;
                return true;
            }
            var nextRoots = new Dictionary<ResourceId, PublishedResourceRef>();
            foreach (var group in roots)
            {
                var target = group.OrderByDescending(r => r.Version).First();
                if (usable.ContainsKey(target)) nextRoots[group.Key] = target;
                else if (selectedRoots.TryGetValue(group.Key, out var previous) && Retain(previous)) nextRoots[group.Key] = previous;
                else
                {
                    var lower = group.Where(usable.ContainsKey).OrderByDescending(r => r.Version).FirstOrDefault();
                    if (lower.Version != null) nextRoots[group.Key] = lower;
                }
            }
            selectedRoots = nextRoots;
            lastVerified = usable;
            ProjectedResourcesChanged(usable.Values.ToArray());
        }
        private void SendManifest(string target)=>Emit(target,"manifest",ReleaseEvidence.Manifest(manifests[local]));
        private RoomConfiguration Snapshot()=>new RoomConfiguration(room,generation,host,local,members,manifests.Values.OrderBy(x=>x.Member,StringComparer.Ordinal));
        private ConsistencyPlan Plan()=>ConsistencyPlanner.Build(planVersion,Snapshot(),archive.Has);
        private SessionAccess? lobbyControl;
        internal string? LobbyStatusSetting {get;private set;}
        private sealed class Session : IRoomConsistencyApi, ILobbyStatusControl
        {
            public Result<Unit> BindLobbyStatus(string localSetting)
            {
                var check=access.CheckControl();
                if(!check.IsSuccess)return check;
                if(!access.ToolRuntime()||!Aura.Core.Content.Catalog.CatalogRules.Identifier(localSetting))
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"请绑定工具会话自己的大厅开关。");
                string key=access.Provider.Value+"/"+localSetting;
                if(owner.LobbyStatusSetting!=null)
                    return owner.LobbyStatusSetting==key&&owner.lobbyControl==access?check:
                        Result<Unit>.Failure(CoreErrorCode.Conflict,"已有大厅入口设置。");
                owner.LobbyStatusSetting=key;owner.lobbyControl=access;
                access.OnClose(()=>{owner.LobbyStatusSetting=null;owner.lobbyControl=null;});
                return check;
            }
            private readonly ConsistencyService owner;private readonly SessionAccess access;
            private readonly Dictionary<Guid,ScopeRef> plans=new Dictionary<Guid,ScopeRef>();
            internal Session(ConsistencyService owner,SessionAccess access){this.owner=owner;this.access=access;}
            private Result<Unit> Room(ScopeRef scope)
            {
                var valid=access.CheckRead(scope);if(!valid.IsSuccess)return valid;
                return scope.Kind==ScopeKind.Lobby && owner.room.Length!=0?Result<Unit>.Success(Unit.Value):
                    Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"No live room for this lobby.");
            }
            public Result<RoomConfiguration> GetSessionConfiguration(ScopeRef scope)
            {var r=Room(scope);return r.IsSuccess?Result<RoomConfiguration>.Success(owner.Snapshot()):Result<RoomConfiguration>.Failure(r.Error);}
            public Result<ConsistencyPlan> CompareSessionConfiguration(ScopeRef scope)
            {
                var r=Room(scope);if(!r.IsSuccess)return Result<ConsistencyPlan>.Failure(r.Error);
                var plan=owner.Plan();plans.Clear();plans[plan.Token]=scope;return Result<ConsistencyPlan>.Success(plan);
            }
            public Result<SyncJob> RequestResourceSync(ConsistencyPlan plan)
            {
                var guard=access.CheckControl();if(!guard.IsSuccess)return Result<SyncJob>.Failure(guard.Error);
                if(plan==null || plan.Token!=owner.planVersion || !plans.TryGetValue(plan.Token,out var scope) || !Room(scope).IsSuccess)
                    return Result<SyncJob>.Failure(CoreErrorCode.StaleRevision,"Recheck this room before starting a transfer.");
                return owner.Start(access,owner.Plan());
            }
            public Result<SyncJob> GetJob(string id)=>owner.Job(access,id,false);
            public Result<SyncJob> CancelJob(string id)=>owner.Job(access,id,true);
            public Result<SyncJob> RetryJob(string id)=>owner.Retry(access,id);
            public Result<PackageSyncJob> RequestPackageSync(ConsistencyPlan plan,IReadOnlyList<string> packageIds,bool playerConfirmed)
            {
                var guard=access.CheckControl();if(!guard.IsSuccess)return Result<PackageSyncJob>.Failure(guard.Error);
                if(!playerConfirmed)return Result<PackageSyncJob>.Failure(CoreErrorCode.NotAuthorized,"Package updates require the local player's confirmation.");
                if(plan==null || plan.Token!=owner.planVersion || !plans.TryGetValue(plan.Token,out var scope) || !Room(scope).IsSuccess)
                    return Result<PackageSyncJob>.Failure(CoreErrorCode.StaleRevision,"Recheck the host target before installing.");
                return owner.StartPackages(access,plan,packageIds);
            }
            public Result<PackageSyncJob> GetPackageJob(string id)=>owner.PackageJob(access,id,false);
            public Result<PackageSyncJob> RetryPackageJob(string id)=>owner.PackageJob(access,id,true);
        }
    }
}
