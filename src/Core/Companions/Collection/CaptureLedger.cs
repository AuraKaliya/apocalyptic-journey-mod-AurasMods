using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Aura.Core.Api.Companions;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions.Collection
{
    internal sealed class CaptureOrder
    {
        public string Id="",Operation="",Intent="",Save="",Host="",Player="",Policy="",Signature="",Collection="",Target="",Species="",Individual="",Battle="",Native="",Reason="";
        public string Variant="";
        public CaptureRetirementMode RetirementMode;
        public JObject? OriginalForm;
        public int CarryCapacity;
        public int? AdmissionHp,AdmissionMaxHp,OriginalEffectStep;
        public string[] SuppressSuccessors=Array.Empty<string>();
        public string? Play;
        public string Work="reserve";
        public long Admission,ExpectedRevision,FileRevision,Deadline,RetiredAt;
        public int BaseChance,Bonus,Budget,SuccessCost,FailureCost,Chance,Cost;
        public int WorldEpoch;
        public int? Roll;
        public bool Passed,StartedRemoval,Retired,Wave,Victory,FileSettled,ReleaseRequired;
        public CaptureStatus Status;
        internal CaptureOrder Copy()=>(CaptureOrder)MemberwiseClone();
        internal bool PinsIndividual=>Passed&&RetirementMode==CaptureRetirementMode.Captured&&HoldsTarget;
        internal bool HoldsTarget=>!Retired&&(Work=="reserve"||Status==CaptureStatus.AwaitingIndividual||Status==CaptureStatus.AwaitingRetirement||Passed&&(Status==CaptureStatus.NeedsReconciliation||Status==CaptureStatus.ReleasingSlot));
        internal CaptureReceipt Receipt()=>new CaptureReceipt(Id,Operation,Policy,Collection,Target,Individual,Status,Chance,Roll,Cost,Play,Admission,FileRevision,Wave,Victory,Reason,OriginalEffectStep,AdmissionHp,AdmissionMaxHp);
    }
    internal sealed class CaptureBook
    {
        public string Save="",Host="",Salt="";
        public Dictionary<string,CaptureOrder> Orders=new Dictionary<string,CaptureOrder>(StringComparer.Ordinal);
        [JsonIgnore] internal string Digest="";
    }
    internal sealed class FileAttempt
    {
        public string Host="",Save="",Player="",Capture="",Stage="",Error="";
        public int Used;
        public long RetryAfter;
        public bool Permanent;
        [JsonIgnore] internal string Digest="";
    }
    internal sealed class ReplicaRetirement
    {
        public string Save="",Host="",Target="",Battle="",Instance="",Species="",Variant="",Receipt="";
        [JsonProperty(DefaultValueHandling=DefaultValueHandling.Ignore)] public bool Captured;
        internal static ReplicaRetirement From(CaptureOrder order)=>new ReplicaRetirement{Captured=order.RetirementMode==CaptureRetirementMode.Captured,Save=order.Save,Host=order.Host,Target=order.Target,Battle=order.Battle,
            Instance=order.Native,Species=order.Species,Variant=order.Variant,Receipt=CaptureLedger.Key("replica",order.Id,order.Target)};
    }
    internal sealed class ReplicaEvidence
    {
        public string Player="",LocalBattle="",State="",Reason="";
        public long Generation;
        public ReplicaRetirement Original=new ReplicaRetirement();
    }
    internal sealed class CaptureLedger
    {
        private readonly string root;
        internal CaptureLedger(string root)=>this.root=root;
        internal static string Key(params string[] fields)=>AtomicFileStore.Key(new JArray(fields).ToString(Formatting.None));
        internal static string Json(object value)=>JsonConvert.SerializeObject(value,Formatting.None);
        internal static T Parse<T>(string json) where T:class=>OperationJournal.Parse(json).ToObject<T>()??throw new InvalidDataException("Empty capture record.");
        internal static bool DigestId(string? id)=>id!=null&&id.Length==64&&id.All(Uri.IsHexDigit);
        internal static string Id(string save,string player,string intent)=>Key(save,player,intent);
        private string PathFor(string role,params string[] identity)=>AtomicFileStore.Resolve(root,"Capture/"+role+"/"+Key(identity).Substring(0,40)+".json");
        private static T? Read<T>(string path,out string digest) where T:class
        {
            digest="";byte[] bytes;
            try{bytes=File.ReadAllBytes(path);}catch(FileNotFoundException){return null;}catch(DirectoryNotFoundException){return null;}
            var envelope=OperationJournal.Parse(AtomicFileStore.ReadUtf8(bytes)) as JObject;
            if(envelope?["schema"]?.Type!=JTokenType.Integer||(int)envelope["schema"]! !=1||envelope["body"] is not JObject body||
                (string?)envelope["digest"]!=AtomicFileStore.Key(body.ToString(Formatting.None)))throw new InvalidDataException("Capture journal checksum or schema differs: "+path);
            digest=AtomicFileStore.Digest(bytes);return body.ToObject<T>()??throw new InvalidDataException("Empty capture journal body.");
        }
        private static string Write(string path,string expected,object value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var lease=new FileStream(Path.ChangeExtension(path,".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            if(AtomicFileStore.Fingerprint(path)!=expected)throw new IOException("The recorded capture participant changed. Read its original decisions again.");
            var body=JObject.FromObject(value);var envelope=new JObject{["schema"]=1,["digest"]=AtomicFileStore.Key(body.ToString(Formatting.None)),["body"]=body};
            var bytes=AtomicFileStore.Utf8(envelope.ToString(Formatting.None));AtomicFileStore.Write(path,bytes);return AtomicFileStore.Digest(bytes);
        }
        internal CaptureBook Open(string save,string host)
        {
            var result=Read<CaptureBook>(PathFor("host",host,save),out var digest)??new CaptureBook{Save=save,Host=host,Salt=Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N")};
            if(result.Save!=save||result.Host!=host||!DigestId(result.Salt)||result.Orders==null||result.Orders.Any(p=>p.Value==null||p.Value.Id!=p.Key||
                p.Key!=Id(save,p.Value.Player,p.Value.Intent)||p.Value.Host!=host||p.Value.Save!=save||!DigestId(p.Value.Target)||!DigestId(p.Value.Signature)||
                p.Value.Individual!=Key(p.Value.Player,p.Value.Collection,p.Key)||!Enum.IsDefined(typeof(CaptureStatus),p.Value.Status)||p.Value.Cost<0||
                !Enum.IsDefined(typeof(CaptureRetirementMode),p.Value.RetirementMode)||p.Value.SuppressSuccessors==null||p.Value.SuppressSuccessors.Any(string.IsNullOrWhiteSpace)||
                p.Value.CarryCapacity<0||p.Value.CarryCapacity>128||p.Value.OriginalForm!=null&&!CompanionCollectionFile.MatchesForm(p.Value.OriginalForm,p.Value.Species,p.Value.Variant,p.Value.Native)||
                p.Value.AdmissionHp.HasValue!=p.Value.AdmissionMaxHp.HasValue||p.Value.AdmissionHp<=0||p.Value.AdmissionMaxHp<=0||p.Value.OriginalEffectStep<=0||p.Value.OriginalEffectStep>4096||
                p.Value.Roll.HasValue&&(p.Value.Roll<0||p.Value.Roll>9999||p.Value.Passed!=(p.Value.Roll<p.Value.Chance))||p.Value.Retired&&(!p.Value.Passed||p.Value.FileRevision<1)))
                throw new InvalidDataException("Capture journal identity or participant evidence differs.");
            result.Digest=digest;return result;
        }
        internal void Save(CaptureBook book)=>book.Digest=Write(PathFor("host",book.Host,book.Save),book.Digest,book);
        internal FileAttempt ReadAttempt(CaptureOrder row,string stage)
        {
            var item=Read<FileAttempt>(PathFor("owner",row.Host,row.Save,row.Player,row.Id,stage),out var digest)??new FileAttempt{Host=row.Host,Save=row.Save,Player=row.Player,Capture=row.Id,Stage=stage};
            if(item.Host!=row.Host||item.Save!=row.Save||item.Player!=row.Player||item.Capture!=row.Id||item.Stage!=stage||item.Used<0||item.Used>3)throw new InvalidDataException("Original file retry evidence differs.");
            item.Digest=digest;return item;
        }
        internal void Save(FileAttempt item)=>item.Digest=Write(PathFor("owner",item.Host,item.Save,item.Player,item.Capture,item.Stage),item.Digest,item);
        // The original v1 path remains the first local witness. A later correlated
        // battle has its own evidence; a runtime-only replay cannot replace either.
        private ReplicaEvidence? Replica(ReplicaRetirement orig,string player,string battle,out string path,out string previous)
        {
            ReplicaEvidence? ReadOriginal(string file,out string digest)
            {
                var row=Read<ReplicaEvidence>(file,out digest);
                if(row!=null&&(row.Player!=player||Json(row.Original)!=Json(orig)||row.LocalBattle==null||row.Generation<0||
                    row.State is not ("Applied" or "OriginalGone" or "AwaitingIdentity" or "AwaitingCleanup" or "NeedsReconciliation" or "ScopeClosed")||
                    row.State=="Applied"&&(row.LocalBattle.Length==0||row.Generation==0)||
                    row.State=="OriginalGone"&&row.LocalBattle.Length==0))
                    throw new InvalidDataException("Conflicting or incomplete replica retirement record.");
                return row;
            }
            path=PathFor("replica",orig.Host,orig.Save,player,orig.Target);
            var old=ReadOriginal(path,out previous);
            if(old==null||battle.Length==0||old.LocalBattle.Length==0||old.LocalBattle==battle)return old;
            path=PathFor("replica",orig.Host,orig.Save,player,orig.Target,battle);
            var local=ReadOriginal(path,out previous);
            if(local!=null&&local.LocalBattle!=battle)throw new InvalidDataException("Replica battle identity differs.");
            return local;
        }
        internal ReplicaEvidence? ReadReplica(ReplicaRetirement orig,string player,string battle)=>Replica(orig,player,battle,out _,out _);
        internal void RecordReplica(ReplicaEvidence evidence)
        {
            var old=Replica(evidence.Original,evidence.Player,evidence.LocalBattle,out string path,out string previous);
            if(old!=null&&(old.State is "Applied" or "OriginalGone"||old.LocalBattle.Length>0&&evidence.LocalBattle.Length==0))return;
            if(old==null||Json(old)!=Json(evidence))Write(path,previous,evidence);
        }
        // The per-save secret was persisted when the host accepted the request. Replaying after a lost commit produces the same unbiased draw.
        internal static int Roll(CaptureBook book,string operation)
        {
            using var mac=new HMACSHA256(AtomicFileStore.Utf8(book.Salt));
            for(int block=0;;block++)
            {
                var bytes=mac.ComputeHash(AtomicFileStore.Utf8(operation+"/"+block.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                for(int i=0;i<bytes.Length;i+=2){int n=(bytes[i]<<8)|bytes[i+1];if(n<60000)return n%10000;}
            }
        }
    }
}
