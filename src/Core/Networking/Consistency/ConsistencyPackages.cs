#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Networking.Consistency
{
    internal sealed class PackageSource
    {
        internal readonly string? SourceRoot,InstalledRoot;
        internal readonly bool RuntimeTouched;
        internal readonly string Reason;
        internal PackageSource(string? sourceRoot,string? installedRoot,bool runtimeTouched,string reason)
        {SourceRoot=sourceRoot;InstalledRoot=installedRoot;RuntimeTouched=runtimeTouched;Reason=reason;}
    }
    internal sealed partial class ConsistencyService
    {
        internal Action<RoomPackage,RoomPackage?,Action<PackageSource>>? AcquirePackage {get;set;}
        internal Action<string,string,string,Action<string>>? InstallVerifiedPackage {get;set;}
        private sealed class PackageWork
        {
            internal readonly string Id=Guid.NewGuid().ToString("N");
            internal readonly SessionAccess Owner;
            internal readonly ConsistencyPlan Plan;
            internal readonly List<PackageSyncItem> Items;
            internal PackageSyncState State=PackageSyncState.Running;
            internal int Attempt;
            internal PackageWork(SessionAccess owner,ConsistencyPlan plan,IEnumerable<string> selected)
            {Owner=owner;Plan=plan;Items=selected.Select(id=>new PackageSyncItem(id,PackageItemState.Queued,"")).ToList();}
            internal PackageSyncJob Snapshot()=>new PackageSyncJob(Id,State,Items);
        }
        private readonly Dictionary<string,PackageWork> packageJobs=new Dictionary<string,PackageWork>(StringComparer.Ordinal);
        // A room change or Core module reload cannot unload native data/DLLs already consumed by this process.
        private static readonly Dictionary<string,(string Version,string Digest)> residentBeforeUpdate=new Dictionary<string,(string,string)>(StringComparer.OrdinalIgnoreCase);
        private void StoreInstalled(string directory,RoomPackage package)
        {
            lock(residentBeforeUpdate)
            {
                if(residentBeforeUpdate.TryGetValue(directory,out var old))
                    package=new RoomPackage(package.Id,package.Name,package.Author,package.WorkshopId,package.Enabled,package.Version,package.BundledCore,
                        package.ReleaseDigest,package.Evidence,true,old.Version,old.Digest);
            }
            installed[directory]=WithSelection(directory,package);
        }
        internal static RoomPackage HostTarget(RoomPackage p)=>!p.RequiresRestart?p:new RoomPackage(p.Id,p.Name,p.Author,p.WorkshopId,p.Enabled,
            p.RunningProductVersion,"",p.RunningReleaseDigest,p.RunningReleaseDigest.Length==0?"unverified":"release-v1");
        private Result<PackageSyncJob> StartPackages(SessionAccess access,ConsistencyPlan plan,IReadOnlyList<string> requested)
        {
            if(requested==null || requested.Count==0 || requested.Count>512 || requested.Any(string.IsNullOrWhiteSpace))
                return Result<PackageSyncJob>.Failure(CoreErrorCode.InvalidInput,"Select the published packages to check.");
            var ids=requested.Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray();
            if(!plan.Room.Received.Any(m=>m.Member==host))return Result<PackageSyncJob>.Failure(CoreErrorCode.SourceUnavailable,"The host manifest is unavailable.");
            var active=packageJobs.Values.FirstOrDefault(j=>j.State==PackageSyncState.Running && j.Plan.Token==plan.Token && j.Owner==access &&
                j.Items.Select(i=>i.Id).SequenceEqual(ids));
            if(active!=null)return Result<PackageSyncJob>.Success(active.Snapshot());
            var job=new PackageWork(access,plan,ids);packageJobs.Add(job.Id,job);
            access.OnClose(()=>{ClosePackageJob(job);packageJobs.Remove(job.Id);});
            AdvancePackage(job);
            return Result<PackageSyncJob>.Success(job.Snapshot());
        }
        private Result<PackageSyncJob> PackageJob(SessionAccess access,string id,bool retry)
        {
            var guard=retry?access.CheckControl():access.CheckRead(runtime);
            if(!guard.IsSuccess)return Result<PackageSyncJob>.Failure(guard.Error);
            if(id==null || !packageJobs.TryGetValue(id,out var job) || job.Owner!=access)
                return Result<PackageSyncJob>.Failure(CoreErrorCode.NotAuthorized,"Unknown package job or issuer.");
            if(retry && job.State!=PackageSyncState.Running && job.State!=PackageSyncState.Completed)
            {
                if(job.State==PackageSyncState.RoomChanged || job.Plan.Room.RoomId!=room || job.Plan.Room.MemberGeneration!=generation)
                    return Result<PackageSyncJob>.Failure(CoreErrorCode.StaleRevision,"Recheck the current room before retrying.");
                for(int i=0;i<job.Items.Count;i++)if(job.Items[i].State==PackageItemState.Failed || job.Items[i].State==PackageItemState.ManualInstallation)
                    job.Items[i]=new PackageSyncItem(job.Items[i].Id,PackageItemState.Queued,"");
                job.State=PackageSyncState.Running;job.Attempt++;AdvancePackage(job);
            }
            return Result<PackageSyncJob>.Success(job.Snapshot());
        }
        private void ClosePackageJob(PackageWork job)
        {
            if(job.State!=PackageSyncState.Running)return;
            job.State=PackageSyncState.RoomChanged;job.Attempt++;
            for(int i=0;i<job.Items.Count;i++)if(job.Items[i].State==PackageItemState.Queued || job.Items[i].State==PackageItemState.CheckingWorkshop)
                job.Items[i]=new PackageSyncItem(job.Items[i].Id,PackageItemState.RoomChanged,"Room or requester closed.");
        }
        internal static string PackageKey(RoomPackage p)=>p.Id.Length==0?p.Name:p.Id;
        private void AdvancePackage(PackageWork job)
        {
            while(job.State==PackageSyncState.Running)
            {
                int position=job.Items.FindIndex(i=>i.State==PackageItemState.Queued);
                if(position<0)
                {
                    job.State=job.Items.Any(i=>i.State==PackageItemState.Failed || i.State==PackageItemState.ManualInstallation)?
                        PackageSyncState.NeedsAttention:PackageSyncState.Completed;
                    return;
                }
                string id=job.Items[position].Id;
                var targets=job.Plan.Room.Received.Single(m=>m.Member==job.Plan.Room.Host).Packages.Where(p=>PackageKey(p)==id).Select(HostTarget).ToArray();
                var locals=installed.Values.Where(p=>PackageKey(p)==id).ToArray();
                var localInfo=locals.Length==1?locals[0]:null;
                void Record(PackageItemState state,string why)
                {
                    bool? enable=targets.Length==1 && targets[0].Enabled!=(localInfo?.Enabled??false)?targets[0].Enabled:state==PackageItemState.DisableLocally?false:(bool?)null;
                    job.Items[position]=new PackageSyncItem(id,state,why,enable);
                    Diag.For(log, "sync.package")?.Write(
                        ("room", room), ("job", job.Id), ("provider", id),
                        ("result", state), ("reason", why));
                }
                if(targets.Length>1 || locals.Length>1){Record(PackageItemState.ManualInstallation,"Ambiguous package identity.");continue;}
                var target=targets.FirstOrDefault();
                if(target==null && localInfo==null){Record(PackageItemState.ManualInstallation,"Package identity is absent from both manifests.");continue;}
                if(target==null || !target.Enabled)
                { Record(localInfo?.Enabled==true?PackageItemState.DisableLocally:PackageItemState.Verified,"Native enabled state is managed locally.");continue; }
                if(localInfo?.RequiresRestart==true && (host==local || localInfo.ReleaseDigest==target.ReleaseDigest))
                {Record(PackageItemState.RestartRequired,"Installed bytes and this process still differ. Restart to activate the installed release.");continue;}
                if(!StillTarget(target)){Record(PackageItemState.ManualInstallation,"The host target changed. Recheck the room.");continue;}
                if(!ReleaseEvidence.IsDigest(target.ReleaseDigest) || target.Id.Length==0)
                { Record(PackageItemState.ManualInstallation,"No comparable verified host release.");continue; }
                if(localInfo?.ReleaseDigest==target.ReleaseDigest && localInfo.Version==target.Version)
                { Record(localInfo.Enabled?PackageItemState.Verified:PackageItemState.EnableLocally,"Verified release is installed. Native activation is managed locally.");continue; }
                if(target.WorkshopId.Length==0 || AcquirePackage==null || InstallVerifiedPackage==null)
                {Record(PackageItemState.ManualInstallation,"No verifiable workshop source or local installer.");continue;}
                Record(PackageItemState.CheckingWorkshop,"Checking exact host release from workshop "+target.WorkshopId);
                int attempt=++job.Attempt;
                try
                {
                    AcquirePackage(target,localInfo,source=>
                    {
                        if(job.Attempt!=attempt || job.State!=PackageSyncState.Running || job.Items[position].State!=PackageItemState.CheckingWorkshop)return;
                        if(!job.Owner.CheckControl().IsSuccess || job.Plan.Room.MemberGeneration!=generation || job.Plan.Room.RoomId!=room || !StillTarget(target))
                        {ClosePackageJob(job);return;}
                        try
                        {
                            if(source==null || string.IsNullOrEmpty(source.SourceRoot) || string.IsNullOrEmpty(source.InstalledRoot))
                                Record(PackageItemState.ManualInstallation,source?.Reason??"No verified local installation target.");
                            else
                            {
                                var received=ReleaseEvidence.FromPackage(ReleaseEvidence.ReadCandidate(source.SourceRoot!),target.Name,target.Author,target.WorkshopId,target.Enabled);
                                if(!SameTarget(target,received))Record(PackageItemState.ManualInstallation,"Workshop currently supplies another release. Host "+target.ReleaseDigest+", available "+received.ReleaseDigest);
                                else
                                {
                                    var destination=Path.GetFullPath(source.InstalledRoot!);
                                    var acquired=Path.GetFullPath(source.SourceRoot!);
                                    if(string.Equals(destination,acquired,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Install and source directories coincide.");
                                    if(localInfo!=null && (!installed.TryGetValue(destination,out var installedInfo) || installedInfo.Id!=localInfo.Id))
                                        throw new InvalidDataException("The selected installation directory is not this native package.");
                                    Record(PackageItemState.Installing,"Installing only release-manifest files.");
                                    InstallVerifiedPackage!(destination,acquired,target.Id,log);
                                    var installedConfig=JObject.Parse(File.ReadAllText(AtomicFileStore.Resolve(destination,"ModConfig.json")));
                                    bool enabled=(bool?)installedConfig["Enabled"]??false;
                                    var actual=ReleaseEvidence.FromPackage(ReleaseEvidence.ReadCandidate(destination),target.Name,target.Author,target.WorkshopId,enabled);
                                    if(!SameTarget(target,actual))throw new InvalidDataException("Installed bytes differ from the selected host release.");
                                    if(source.RuntimeTouched) lock(residentBeforeUpdate)
                                        if(!residentBeforeUpdate.ContainsKey(destination)) residentBeforeUpdate.Add(destination,(localInfo?.Version??"",localInfo?.ReleaseDigest??""));
                                    StoreInstalled(destination,actual);RefreshLocal();
                                    Record(source.RuntimeTouched?PackageItemState.RestartRequired:actual.Enabled?PackageItemState.Verified:PackageItemState.EnableLocally,
                                        source.RuntimeTouched?"Installed release verified. Restart to load it.":"Installed release verified. Native activation stays local.");
                                }
                            }
                        }
                        catch(Exception ex)when(RoomArchive.Recoverable(ex)){Record(PackageItemState.Failed,ex.GetBaseException().Message);}
                        AdvancePackage(job);
                    });
                }
                catch(Exception ex)when(RoomArchive.Recoverable(ex)){Record(PackageItemState.Failed,ex.GetBaseException().Message);continue;}
                return;
            }
        }
        private bool StillTarget(RoomPackage selected)=>manifests.TryGetValue(host,out var main) && main.Packages.Count(p=>p.Id==selected.Id)==1 &&
            main.Packages.Any(p=>p.Enabled==selected.Enabled && SameTarget(HostTarget(p),selected));
        private static bool SameTarget(RoomPackage expected,RoomPackage actual)=>expected.Id==actual.Id && expected.Version==actual.Version &&
            expected.ReleaseDigest==actual.ReleaseDigest && expected.Evidence==actual.Evidence;
    }
}
