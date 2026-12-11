#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Networking.Consistency;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Networking.Consistency
{
    internal sealed partial class ConsistencyService
    {
        private sealed class Fragments
        {
            internal readonly string Id;
            internal readonly byte[]?[] Parts;
            internal int Count;
            internal Fragments(string id,int count){Id=id;Parts=new byte[count][];}
        }
        private readonly Dictionary<string,Fragments> fragments=new Dictionary<string,Fragments>(StringComparer.Ordinal);
        private JObject Envelope(string kind,JObject body)=>new JObject { ["schema"]=1,["room"]=room,["generation"]=generation,["kind"]=kind,["body"]=body };
        private void Emit(string member,string kind,JObject body)
        {
            var env=Envelope(kind,body);
            string text=env.ToString(Formatting.None);
            byte[] bytes=AtomicFileStore.Utf8(text);
            if(bytes.Length<15000){Send?.Invoke(member,text);return;}
            int size=ReleaseEvidence.ChunkSize,count=(bytes.Length-1)/size+1;
            if(count>512)throw new InvalidDataException("Published manifest exceeds the supported wire size.");
            string id=Guid.NewGuid().ToString("N");
            for(int i=0;i<count;i++)
                Send?.Invoke(member,Envelope("part",new JObject {["id"]=id,["index"]=i,["count"]=count,
                    ["data"]=Convert.ToBase64String(bytes,i*size,Math.Min(size,bytes.Length-i*size))}).ToString(Formatting.None));
        }
        internal void Receive(string authenticatedMember,string packet)
        {
            if(room.Length==0 || authenticatedMember==local || !members.Contains(authenticatedMember) || packet==null || packet.Length>18000)return;
            try
            {
                var env=ReleaseEvidence.Parse(packet);
                if(!MatchesRoom(env))return;
                if(ReleaseEvidence.Str(env,"kind")=="part")
                {
                    var body=env["body"] as JObject??throw new InvalidDataException("Missing frame.");
                    int count=checked((int)ReleaseEvidence.Long(body,"count")),index=checked((int)ReleaseEvidence.Long(body,"index"));
                    if(count<1 || count>512 || index>=count)throw new InvalidDataException("Invalid frame number.");
                    string id=ReleaseEvidence.Str(body,"id",32);
                    byte[] bytes=Convert.FromBase64String(ReleaseEvidence.Str(body,"data",12000));
                    if(bytes.Length>ReleaseEvidence.ChunkSize || index<count-1 && bytes.Length!=ReleaseEvidence.ChunkSize)throw new InvalidDataException("Invalid frame size.");
                    if(!fragments.TryGetValue(authenticatedMember,out var set) || set.Id!=id)
                        fragments[authenticatedMember]=set=new Fragments(id,count);
                    if(set.Parts.Length!=count)throw new InvalidDataException("Conflicting frame count.");
                    if(set.Parts[index]!=null)
                    { if(!set.Parts[index]!.SequenceEqual(bytes))throw new InvalidDataException("Conflicting frame content.");return; }
                    set.Parts[index]=bytes;if(++set.Count<count)return;
                    fragments.Remove(authenticatedMember);
                    env=ReleaseEvidence.Parse(AtomicFileStore.ReadUtf8(set.Parts.SelectMany(p=>p!).ToArray()));
                    if(!MatchesRoom(env) || ReleaseEvidence.Str(env,"kind")!="manifest")throw new InvalidDataException("Only manifests may span frames.");
                }
                var payload=env["body"] as JObject??throw new InvalidDataException("Missing message body.");
                switch(ReleaseEvidence.Str(env,"kind"))
                {
                    case "manifest":
                        var m=ReleaseEvidence.ReadManifest(authenticatedMember,payload);
                        bool first=!manifests.TryGetValue(authenticatedMember,out var old);
                        if(!first && m.Revision<=old!.Revision)break;
                        manifests[authenticatedMember]=m;Invalidate("Published room manifest changed.");
                        Diag.For(log, "sync.manifest")?.Write(
                            ("room", room), ("generation", generation), ("member", authenticatedMember),
                            ("packages", m.Packages.Count), ("resources", m.Resources.Count));
                        if(first && manifests.ContainsKey(local)) SendManifest(authenticatedMember);
                        break;
                    case "get": Serve(authenticatedMember,payload);break;
                    case "bytes": ReceiveChunk(authenticatedMember,payload);break;
                    case "failed":
                        string id=ReleaseEvidence.Str(payload,"job");
                        if(jobs.TryGetValue(id,out var job) && job.Source==authenticatedMember && job.State==SyncJobState.Receiving &&
                            job.Current?.Release.Identity.ToString()==ReleaseEvidence.Str(payload,"release",600))Stop(job,SyncJobState.Interrupted,ReleaseEvidence.Str(payload,"reason",500));
                        break;
                }
            }
            catch(Exception ex) when(RoomArchive.Recoverable(ex))
            {Diag.For(log, "sync.packet-rejected")?.Write(("room", room), ("member", authenticatedMember), ("reason", ex.GetBaseException()));}
        }
        private bool MatchesRoom(JObject env)=>ReleaseEvidence.Long(env,"schema")==1 && ReleaseEvidence.Str(env,"room",256)==room && ReleaseEvidence.Long(env,"generation")==generation;
        private void Serve(string member,JObject request)
        {
            string job=ReleaseEvidence.Str(request,"job",36),key=ReleaseEvidence.Str(request,"release",600);
            long offset=ReleaseEvidence.Long(request,"offset");
            try
            {
                var here=manifests[local];
                var r=here.Resources.Concat(here.DependencyReleases).FirstOrDefault(a=>a.Identity.ToString()==key);
                if(r==null || r.Descriptor.Policy==Api.Content.ResourceSyncPolicy.SyncFromHost && local!=host)
                    throw new InvalidDataException("The requested record is outside this member's published resource set.");
                if(offset==0 && !archive.Has(r))throw new InvalidDataException("Published source is absent or damaged.");
                var bytes=archive.Chunk(r,offset);
                Emit(member,"bytes",new JObject { ["job"]=job,["release"]=key,["offset"]=offset,["data"]=Convert.ToBase64String(bytes) });
            }
            catch(Exception ex) when(RoomArchive.Recoverable(ex))
            {Emit(member,"failed",new JObject{["job"]=job,["release"]=key,["reason"]="Published source unavailable: "+ex.GetType().Name});}
        }
    }
}
