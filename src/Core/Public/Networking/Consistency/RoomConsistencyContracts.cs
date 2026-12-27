#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Networking.Consistency
{
    public enum PackageDifferenceKind { Missing, EnableLocally, DisableLocally, Version, Content, Unknown, RunningCore, RestartRequired }
    public enum ResourceTransferState { Verified, Needed, Conflict, MissingDependency, Unverified }
    public enum SyncJobState { Receiving, Completed, Interrupted, Cancelled, RoomChanged }
    public enum PackageSyncState { Running, Completed, NeedsAttention, RoomChanged }
    public enum PackageItemState { Queued, CheckingWorkshop, Installing, Verified, EnableLocally, DisableLocally, ManualInstallation, RestartRequired, Failed, RoomChanged }

    public sealed class RoomPackage
    {
        public string Id { get; }
        public string Name { get; }
        public string Author { get; }
        public string WorkshopId { get; }
        public bool Enabled { get; }
        public string Version { get; }
        public string BundledCore { get; }
        public string ReleaseDigest { get; }
        public string Evidence { get; }
        public bool RequiresRestart {get;}
        public string RunningProductVersion {get;}
        public string RunningReleaseDigest {get;}
        internal RoomPackage(string id,string name,string author,string workshop,bool enabled,string version,string core,string digest,string evidence,
            bool requiresRestart=false,string runningVersion="",string runningDigest="")
        { Id=id; Name=name; Author=author; WorkshopId=workshop; Enabled=enabled; Version=version; BundledCore=core; ReleaseDigest=digest; Evidence=evidence;
            RequiresRestart=requiresRestart;RunningProductVersion=runningVersion;RunningReleaseDigest=runningDigest; }
    }
    public sealed class MemberReleaseManifest
    {
        public string Member { get; }
        public long Revision { get; }
        public string RunningCore { get; }
        public IReadOnlyList<RoomPackage> Packages { get; }
        public IReadOnlyList<PublishedResource> Resources { get; }
        public IReadOnlyList<PublishedResource> DependencyReleases { get; }
        public IReadOnlyList<string> Unavailable { get; }
        internal MemberReleaseManifest(string member,long revision,string running,IEnumerable<RoomPackage> packages,
            IEnumerable<PublishedResource> resources,IEnumerable<PublishedResource> dependencies,IEnumerable<string> unavailable)
        { Member=member; Revision=revision; RunningCore=running; Packages=Array.AsReadOnly(packages.ToArray());
            Resources=Array.AsReadOnly(resources.ToArray()); DependencyReleases=Array.AsReadOnly(dependencies.ToArray()); Unavailable=Array.AsReadOnly(unavailable.ToArray()); }
    }
    public sealed class RoomConfiguration
    {
        public string RoomId { get; }
        public long MemberGeneration { get; }
        public string Host { get; }
        public string Local { get; }
        public IReadOnlyList<string> Members { get; }
        public IReadOnlyList<MemberReleaseManifest> Received { get; }
        internal RoomConfiguration(string id,long generation,string host,string local,IEnumerable<string> members,IEnumerable<MemberReleaseManifest> manifests)
        { RoomId=id; MemberGeneration=generation; Host=host; Local=local; Members=Array.AsReadOnly(members.ToArray()); Received=Array.AsReadOnly(manifests.ToArray()); }
    }
    public sealed class PackageDifference
    {
        public string Id { get; }
        public PackageDifferenceKind Kind { get; }
        public string Reason { get; }
        public RoomPackage? Host { get; }
        public RoomPackage? Local { get; }
        internal PackageDifference(string id,PackageDifferenceKind kind,string reason,RoomPackage? host=null,RoomPackage? local=null)
        { Id=id; Kind=kind; Reason=reason; Host=host; Local=local; }
    }
    public sealed class RoomResource
    {
        public PublishedResource Release { get; }
        public IReadOnlyList<string> Sources { get; }
        public ResourceTransferState State { get; }
        public string Reason { get; }
        internal RoomResource(PublishedResource release,IEnumerable<string> sources,ResourceTransferState state,string reason)
        { Release=release; Sources=Array.AsReadOnly(sources.ToArray()); State=state; Reason=reason; }
    }
    public sealed class ConsistencyPlan
    {
        internal Guid Token { get; }
        public RoomConfiguration Room { get; }
        public IReadOnlyList<PackageDifference> Packages { get; }
        public IReadOnlyList<RoomResource> Resources { get; }
        public IReadOnlyList<string> Unverified { get; }
        internal ConsistencyPlan(Guid token,RoomConfiguration room,IEnumerable<PackageDifference> packages,IEnumerable<RoomResource> resources,IEnumerable<string> unverified)
        { Token=token; Room=room; Packages=Array.AsReadOnly(packages.ToArray()); Resources=Array.AsReadOnly(resources.ToArray());
            Unverified=Array.AsReadOnly(unverified.ToArray()); }
    }
    public sealed class SyncJob
    {
        public string Id { get; }
        public SyncJobState State { get; }
        public IReadOnlyList<PublishedResourceRef> Verified { get; }
        public IReadOnlyList<PublishedResourceRef> Pending { get; }
        public string Reason { get; }
        public long ReceivedBytes {get;}
        public long ExpectedBytes {get;}
        internal SyncJob(string id,SyncJobState state,IEnumerable<PublishedResourceRef> verified,IEnumerable<PublishedResourceRef> pending,string reason,long received,long expected)
        { Id=id; State=state; Verified=Array.AsReadOnly(verified.ToArray()); Pending=Array.AsReadOnly(pending.ToArray()); Reason=reason; ReceivedBytes=received;ExpectedBytes=expected; }
    }
    public sealed class PackageSyncItem
    {
        public string Id { get; }
        public PackageItemState State { get; }
        public string Reason { get; }
        public bool? DesiredNativeEnabled { get; }
        internal PackageSyncItem(string id,PackageItemState state,string reason,bool? enable=null){Id=id;State=state;Reason=reason;DesiredNativeEnabled=enable;}
    }
    public sealed class PackageSyncJob
    {
        public string Id { get; }
        public PackageSyncState State { get; }
        public IReadOnlyList<PackageSyncItem> Items { get; }
        internal PackageSyncJob(string id,PackageSyncState state,IEnumerable<PackageSyncItem> items)
        { Id=id;State=state;Items=Array.AsReadOnly(items.ToArray()); }
    }
    /// <summary>Optional lobby button. Bind an existing Boolean field of the calling tool session.</summary>
    public interface ILobbyStatusControl
    {
        Result<Unit> BindLobbyStatus(string localSetting);
    }

    public interface IRoomConsistencyApi
    {
        Result<RoomConfiguration> GetSessionConfiguration(ScopeRef lobby);
        Result<ConsistencyPlan> CompareSessionConfiguration(ScopeRef lobby);
        Result<SyncJob> RequestResourceSync(ConsistencyPlan plan);
        Result<SyncJob> GetJob(string id);
        Result<SyncJob> RetryJob(string id);
        Result<SyncJob> CancelJob(string id);
        Result<PackageSyncJob> RequestPackageSync(ConsistencyPlan plan,IReadOnlyList<string> packageIds,bool playerConfirmed);
        Result<PackageSyncJob> GetPackageJob(string id);
        Result<PackageSyncJob> RetryPackageJob(string id);
    }
}
