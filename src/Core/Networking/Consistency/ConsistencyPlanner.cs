#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Content.Catalog;

namespace Aura.Core.Networking.Consistency
{
    internal static class ConsistencyPlanner
    {
        private sealed class Candidate
        {
            internal PublishedResource Release;
            internal readonly SortedSet<string> Sources=new SortedSet<string>(StringComparer.Ordinal);
            internal ResourceTransferState State;
            internal string Reason="";
            internal Candidate(PublishedResource release){Release=release;}
        }

        internal static ConsistencyPlan Build(Guid token,RoomConfiguration room,Func<PublishedResource,bool> has)
        {
            var byMember=room.Received.ToDictionary(m=>m.Member,StringComparer.Ordinal);
            var unverified=room.Members.Where(m=>!byMember.ContainsKey(m)).Select(m=>m+": manifest not received")
                .Concat(room.Received.SelectMany(m=>m.Unavailable.Select(reason=>m.Member+": "+reason))).ToList();
            var observations=room.Received.SelectMany(m=>m.Resources.Concat(m.DependencyReleases)
                .Select(r=>(Member:m.Member,Resource:r))).ToLookup(o=>(o.Resource.Identity.Id,o.Resource.Identity.Version));
            var selected=new Dictionary<PublishedResourceRef,Candidate>();
            var roots=room.Received.SelectMany(m=>m.Resources.Where(r=>m.Member==room.Host || r.Descriptor.Policy==ResourceSyncPolicy.SyncFromAllMembers));
            var queue=new Queue<PublishedResource>(roots);
            while(queue.Count!=0)
            {
                var release=queue.Dequeue();
                var identity=release.Identity;
                if(selected.ContainsKey(identity)) continue;
                var c=new Candidate(release); selected.Add(identity,c);
                var group=observations[(identity.Id,identity.Version)].ToArray();
                foreach(var observation in group.Where(o=>o.Resource.Identity.Equals(identity) &&
                    (o.Resource.Descriptor.Policy==ResourceSyncPolicy.SyncFromAllMembers || o.Member==room.Host))) c.Sources.Add(observation.Member);
                bool conflict=group.Any(o=>!o.Resource.Identity.Equals(identity) || o.Resource.ByteLength!=release.ByteLength ||
                    !CatalogRules.Equal(o.Resource.Descriptor,release.Descriptor)||
                    release.Descriptor.Policy==ResourceSyncPolicy.SyncFromAllMembers&&
                        !o.Resource.Descriptor.Usages.SequenceEqual(release.Descriptor.Usages));
                if(conflict)
                {
                    c.State=ResourceTransferState.Conflict;
                    c.Reason="Conflicting release: "+string.Join(", ",group.Select(o=>o.Member+"="+o.Resource.Identity.Sha256).Distinct().OrderBy(x=>x,StringComparer.Ordinal));
                    continue;
                }
                if(c.Sources.Count==0){c.State=ResourceTransferState.Unverified;c.Reason="Host-published dependency is unavailable.";continue;}
                c.State=has(release)?ResourceTransferState.Verified:ResourceTransferState.Needed;
                foreach(var dep in release.Descriptor.Dependencies)
                {
                    var found=observations[(dep.Id,dep.Version)].FirstOrDefault(o=>o.Resource.Identity.Equals(dep));
                    if(found.Resource==null){c.State=ResourceTransferState.MissingDependency;c.Reason="Missing exact dependency "+dep;}
                    else queue.Enqueue(found.Resource);
                }
            }
            // A topological traversal propagates missing or conflicting dependencies and diagnoses cycles before requesting any work.
            var resolved=new HashSet<PublishedResourceRef>();
            var result=new List<Candidate>();
            while(resolved.Count<selected.Count)
            {
                var ready=selected.Where(kv=>!resolved.Contains(kv.Key) && kv.Value.Release.Descriptor.Dependencies.All(d=>!selected.ContainsKey(d)||resolved.Contains(d)))
                    .OrderBy(kv=>kv.Key.ToString(),StringComparer.Ordinal).ToArray();
                if(ready.Length==0)
                {
                    foreach(var kv in selected.Where(x=>!resolved.Contains(x.Key)).OrderBy(x=>x.Key.ToString(),StringComparer.Ordinal))
                    { kv.Value.State=ResourceTransferState.MissingDependency; kv.Value.Reason="Cyclic dependency chain for "+kv.Key; result.Add(kv.Value); }
                    break;
                }
                foreach(var kv in ready)
                {
                    var c=kv.Value;
                    if(c.State==ResourceTransferState.Verified || c.State==ResourceTransferState.Needed)
                        foreach(var dep in c.Release.Descriptor.Dependencies)
                            if(selected.TryGetValue(dep,out var target) && target.State!=ResourceTransferState.Verified && target.State!=ResourceTransferState.Needed)
                            { c.State=ResourceTransferState.MissingDependency; c.Reason="Unusable dependency "+dep+" ("+target.Reason+")"; break; }
                    resolved.Add(kv.Key); result.Add(c);
                }
            }
            var differences=new List<PackageDifference>();
            if(!byMember.TryGetValue(room.Host,out var host) || !byMember.TryGetValue(room.Local,out var local))
                differences.Add(new PackageDifference("Core",PackageDifferenceKind.Unknown,"Host or local package manifest is unavailable."));
            else ComparePackages(host,local,differences);
            return new ConsistencyPlan(token,room,differences,result.Select(c=>new RoomResource(c.Release,c.Sources,c.State,c.Reason)),unverified);
        }
        internal static void ComparePackages(MemberReleaseManifest host,MemberReleaseManifest local,List<PackageDifference> result)
        {
            if(host.RunningCore.Length==0 || local.RunningCore.Length==0)
                result.Add(new PackageDifference("Core",PackageDifferenceKind.Unknown,"Running Core version is unverified."));
            else if(host.RunningCore!=local.RunningCore) result.Add(new PackageDifference("Core",PackageDifferenceKind.RunningCore,
                "Running Core "+local.RunningCore+"; host "+host.RunningCore+". Restart after installing a verified target."));
            var matched=new HashSet<RoomPackage>();
            foreach(var hostDisk in host.Packages)
            {
                var target=ConsistencyService.HostTarget(hostDisk);
                if(hostDisk.RequiresRestart)result.Add(new PackageDifference(ConsistencyService.PackageKey(hostDisk),PackageDifferenceKind.RestartRequired,"Host has installed different bytes; its current process still uses the earlier release.",hostDisk));
                bool repeated=target.Id.Length!=0 && host.Packages.Count(p=>p.Id==target.Id)>1;
                var peers=local.Packages.Where(p=>p.Id.Length!=0 && p.Id==target.Id).ToArray();
                if(peers.Length==0) peers=local.Packages.Where(p=>(target.Id.Length==0 || p.Id.Length==0) && p.Name==target.Name &&
                    (p.WorkshopId.Length==0 || target.WorkshopId.Length==0 || p.WorkshopId==target.WorkshopId) &&
                    (p.Author.Length==0 || target.Author.Length==0 || p.Author==target.Author)).ToArray();
                foreach(var peer in peers) matched.Add(peer);
                string id=ConsistencyService.PackageKey(target);
                if(repeated || peers.Length>1 || target.Id.Length==0 && host.Packages.Count(p=>p.Name==target.Name && p.Author==target.Author)>1)
                { result.Add(new PackageDifference(id,PackageDifferenceKind.Unknown,"Ambiguous native package identity.",target)); continue; }
                if(peers.Length==0)
                {
                    if(target.Enabled) {result.Add(new PackageDifference(id,PackageDifferenceKind.Missing,
                        target.WorkshopId.Length==0?"Target source unavailable; manual installation required.":"Verify the exact release offered by workshop "+target.WorkshopId,target));
                        result.Add(new PackageDifference(id,PackageDifferenceKind.EnableLocally,"Enable the target using the native mod manager after installation.",target));}
                    continue;
                }
                var installed=peers[0];
                if(installed.RequiresRestart && host.Member!=local.Member)
                    result.Add(new PackageDifference(id,PackageDifferenceKind.RestartRequired,"The local process still has its earlier release loaded.",target,installed));
                if(target.Enabled!=installed.Enabled) result.Add(new PackageDifference(id,target.Enabled?PackageDifferenceKind.EnableLocally:PackageDifferenceKind.DisableLocally,
                    "Native enabled state differs.",target,installed));
                if(!target.Enabled)continue;
                if(target.Version.Length==0 || installed.Version.Length==0) result.Add(new PackageDifference(id,PackageDifferenceKind.Unknown,"Product version unavailable.",target,installed));
                else if(host.Member!=local.Member && target.Version!=installed.Version) result.Add(new PackageDifference(id,PackageDifferenceKind.Version,"Product versions differ.",target,installed));
                if(target.ReleaseDigest.Length==0 || installed.ReleaseDigest.Length==0 || target.Evidence!=installed.Evidence)
                    result.Add(new PackageDifference(id,PackageDifferenceKind.Unknown,"Comparable release fingerprints unavailable.",target,installed));
                else if(host.Member!=local.Member && target.ReleaseDigest!=installed.ReleaseDigest)
                    result.Add(new PackageDifference(id,PackageDifferenceKind.Content,"Same-scope release fingerprints differ.",target,installed));
            }
            foreach(var extra in local.Packages.Where(p=>p.Enabled && !matched.Contains(p)))
                result.Add(new PackageDifference(ConsistencyService.PackageKey(extra),PackageDifferenceKind.DisableLocally,"Extra enabled local package; its files can stay installed.",null,extra));
        }
    }
}
