#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Networking.Consistency
{
    internal sealed partial class ConsistencyService
    {
        private sealed class Transfer
        {
            internal readonly string Id=Guid.NewGuid().ToString("N");
            internal readonly SessionAccess Owner;
            internal readonly Guid Plan;
            internal readonly RoomResource[] Items;
            internal readonly string Blocked;
            internal readonly List<PublishedResourceRef> Verified=new List<PublishedResourceRef>();
            internal int Index,Attempt;
            internal string Source="",Reason="",Staging="";
            internal long Offset;
            internal DateTime AwaitingUntil;
            internal SyncJobState State=SyncJobState.Receiving;
            internal RoomResource? Current=>Index<Items.Length?Items[Index]:null;
            internal Transfer(SessionAccess owner,ConsistencyPlan plan)
            {
                Owner=owner;Plan=plan.Token;
                Items=plan.Resources.Where(r=>r.State==ResourceTransferState.Verified || r.State==ResourceTransferState.Needed).ToArray();
                Blocked=string.Join(", ",plan.Unverified.Concat(plan.Resources.Where(r=>r.State!=ResourceTransferState.Verified && r.State!=ResourceTransferState.Needed)
                    .Select(r=>r.Release.Identity+" "+r.Reason)));
            }
            internal SyncJob Snapshot()=>new SyncJob(Id,State,Verified,Items.Skip(Index).Select(i=>i.Release.Identity),Reason,Offset,Current?.Release.ByteLength??0);
        }
        private readonly Dictionary<string,Transfer> jobs=new Dictionary<string,Transfer>(StringComparer.Ordinal);
        internal Func<DateTime> UtcNow {get;set;}=()=>DateTime.UtcNow;
        internal void Tick()
        {
            DateTime now=UtcNow();
            foreach(var task in jobs.Values.Where(j=>j.State==SyncJobState.Receiving && j.Staging.Length!=0 && now>=j.AwaitingUntil).ToArray())
                Pause(task,"Timed out waiting for member "+task.Source+" at offset "+task.Offset);
        }
        internal void NotifySendFailure(string member,string reason)
        {
            foreach(var task in jobs.Values.Where(j=>j.State==SyncJobState.Receiving && j.Source==member).ToArray())
                Pause(task,"Transport failed to reach "+member+" at offset "+task.Offset+": "+reason);
        }
        private void Pause(Transfer job,string reason)
        {
            job.State=SyncJobState.Interrupted;job.Reason=reason;
            Diag.For(log, "sync.interrupted")?.Write(
                ("job", job.Id), ("member", job.Source), ("offset", job.Offset),
                ("reason", reason));
        }
        private Result<SyncJob> Start(SessionAccess owner,ConsistencyPlan plan)
        {
            var existing=jobs.Values.FirstOrDefault(j=>j.Owner==owner && j.Plan==plan.Token && j.State==SyncJobState.Receiving);
            if(existing!=null)return Result<SyncJob>.Success(existing.Snapshot());
            var job=new Transfer(owner,plan);jobs.Add(job.Id,job);
            owner.OnClose(()=>
            {
                if(job.State==SyncJobState.Receiving || job.Staging.Length!=0)Stop(job,SyncJobState.Cancelled,"Requesting module closed.");
                jobs.Remove(job.Id);
            });
            Advance(job);
            return Result<SyncJob>.Success(job.Snapshot());
        }
        private Result<SyncJob> Job(SessionAccess owner,string id,bool cancel)
        {
            var guard=cancel?owner.CheckControl():owner.CheckRead(runtime);if(!guard.IsSuccess)return Result<SyncJob>.Failure(guard.Error);
            if(id==null || !jobs.TryGetValue(id,out var job) || !ReferenceEquals(owner,job.Owner))return Result<SyncJob>.Failure(CoreErrorCode.NotAuthorized,"Job belongs to another issuer or is unknown.");
            if(cancel && (job.State==SyncJobState.Receiving || job.State==SyncJobState.Interrupted))Stop(job,SyncJobState.Cancelled,"Cancelled by the requesting module.");
            return Result<SyncJob>.Success(job.Snapshot());
        }
        private Result<SyncJob> Retry(SessionAccess owner,string id)
        {
            var guard=owner.CheckControl();if(!guard.IsSuccess)return Result<SyncJob>.Failure(guard.Error);
            var seen=Job(owner,id,false);if(!seen.IsSuccess)return seen;
            var j=jobs[id];
            if(j.Plan!=planVersion)return Result<SyncJob>.Failure(CoreErrorCode.StaleRevision,"Membership or a publication changed. Rebuild the plan.");
            if(j.State==SyncJobState.Completed)return seen;
            if(j.State==SyncJobState.Cancelled || j.State==SyncJobState.RoomChanged)return Result<SyncJob>.Failure(CoreErrorCode.ScopeClosed,"The transfer was closed.");
            if(j.Staging.Length!=0)
            {
                // A lost response can be requested at the existing offset; already verified complete records are kept.
                j.State=SyncJobState.Receiving;j.Reason="";RequestChunk(j);
            }
            else
            {
                j.Attempt++;j.State=SyncJobState.Receiving;j.Reason="";Advance(j);
            }
            return Result<SyncJob>.Success(j.Snapshot());
        }
        private void Advance(Transfer j)
        {
            try
            {
                while(j.Current!=null && archive.Has(j.Current.Release))
                {j.Verified.Add(j.Current.Release.Identity);j.Index++;}
                var next=j.Current;
                if(next==null){Stop(j,j.Blocked.Length==0?SyncJobState.Completed:SyncJobState.Interrupted,j.Blocked);return;}
                var sources=next.Sources.Where(x=>x!=local && members.Contains(x)).ToArray();
                if(sources.Length==0){Stop(j,SyncJobState.Interrupted,"No currently published source for "+next.Release.Identity);return;}
                foreach(var dep in next.Release.Descriptor.Dependencies)
                    if(!j.Verified.Contains(dep)){Stop(j,SyncJobState.Interrupted,"Unverified dependency "+dep);return;}
                j.Source=sources[j.Attempt%sources.Length];j.Offset=0;j.Staging=archive.CreateStaging();
                RequestChunk(j);
            }
            catch(Exception ex) when(RoomArchive.Recoverable(ex)){Stop(j,SyncJobState.Interrupted,ex.GetBaseException().Message);}
        }
        private void RequestChunk(Transfer j)
        {
            if(Send==null){Stop(j,SyncJobState.Interrupted,"Room transport is unavailable.");return;}
            j.AwaitingUntil=UtcNow().AddSeconds(12);
            Emit(j.Source,"get",new JObject{["job"]=j.Id,["release"]=j.Current!.Release.Identity.ToString(),["offset"]=j.Offset});
        }
        private void ReceiveChunk(string member,JObject payload)
        {
            string key=ReleaseEvidence.Str(payload,"job",36);
            if(!jobs.TryGetValue(key,out var j) || j.State!=SyncJobState.Receiving || j.Source!=member || j.Current==null ||
                ReleaseEvidence.Str(payload,"release",600)!=j.Current.Release.Identity.ToString())return;
            try
            {
                long offset=ReleaseEvidence.Long(payload,"offset");
                if(offset<j.Offset)return;
                if(offset!=j.Offset)throw new InvalidDataException("Unexpected resource chunk offset "+offset);
                var item=j.Current.Release;
                byte[] bytes=Convert.FromBase64String(ReleaseEvidence.Str(payload,"data",12000));
                if(bytes.Length!=(int)Math.Min(ReleaseEvidence.ChunkSize,item.ByteLength-offset))throw new InvalidDataException("Resource chunk length mismatch.");
                using(var stream=new FileStream(j.Staging,FileMode.Open,FileAccess.Write,FileShare.None))
                {
                    if(stream.Length!=offset)throw new InvalidDataException("Staging offset changed.");
                    stream.Position=offset;stream.Write(bytes,0,bytes.Length);if(offset+bytes.Length==item.ByteLength)stream.Flush(true);
                }
                j.Offset+=bytes.Length;
                if(j.Offset<item.ByteLength){RequestChunk(j);return;}
                archive.Accept(item,j.Staging);
                ClearStaging(j);
                j.Verified.Add(item.Identity);j.Index++;
                Diag.For(log, "sync.resource-verified")?.Write(
                    ("room", room), ("generation", generation), ("job", j.Id),
                    ("member", member), ("release", item.Identity));
                Reproject();
                Advance(j);
            }
            catch(Exception ex) when(RoomArchive.Recoverable(ex)){Stop(j,SyncJobState.Interrupted,ex.GetBaseException().Message);}
        }
        private void Stop(Transfer j,SyncJobState state,string why)
        {
            j.State=state;j.Reason=why;j.Source="";ClearStaging(j);
            Diag.For(log, "sync.job")?.Write(
                ("room", room), ("generation", generation), ("job", j.Id),
                ("result", state), ("verified", j.Verified.Count), ("reason", why));
        }
        private void ClearStaging(Transfer j)
        {
            if(j.Staging.Length==0)return;
            try{if(File.Exists(j.Staging))File.Delete(j.Staging);}
            catch(Exception ex) when(RoomArchive.Recoverable(ex)){Diag.For(log, "sync.staging-cleanup-failed")?.Write(("job", j.Id), ("reason", ex.GetType().Name));}
            j.Staging="";j.Offset=0;
        }
    }
}
