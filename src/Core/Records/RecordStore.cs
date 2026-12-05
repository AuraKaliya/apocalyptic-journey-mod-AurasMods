#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Records;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace Aura.Core.Records
{
    internal static class RecordJson
    {
        private sealed class PublicRecords : DefaultContractResolver
        {
            protected override JsonProperty CreateProperty(MemberInfo member,MemberSerialization flags)
            {
                var property=base.CreateProperty(member,flags);
                if(member is PropertyInfo p && p.DeclaringType?.Namespace==typeof(RecordFact).Namespace && p.GetSetMethod(true)!=null)
                    property.Writable=true;
                return property;
            }
        }
        private static readonly JsonSerializerSettings Settings=new JsonSerializerSettings {
            ContractResolver=new PublicRecords(),ConstructorHandling=ConstructorHandling.AllowNonPublicDefaultConstructor,
            NullValueHandling=NullValueHandling.Ignore,DateParseHandling=DateParseHandling.None,MaxDepth=64 };
        internal static string Encode<T>(T item)=>JsonConvert.SerializeObject(item,Formatting.None,Settings);
        internal static T Decode<T>(string json)=>JsonConvert.DeserializeObject<T>(json,Settings)??throw new InvalidDataException("Missing record content.");
        internal static string Key(params string[] fields)=>AtomicFileStore.Key(new JArray(fields).ToString(Formatting.None));
        internal static string Stamp()=>DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture);
    }

    internal sealed class ArchivedFact
    {
        public RecordFact Fact=null!;
        public string[] Audience=Array.Empty<string>();
    }
    internal sealed class ArchivedCheckpoint
    {
        public string Adventure="",Battle="",Perspective="",NativeBatch="";
        public long Sequence,Milliseconds;
        public RecordedUnit[] Units=Array.Empty<RecordedUnit>();
        public RecordGapKind[] Gaps=Array.Empty<RecordGapKind>();
        public JObject? Simulation;
    }
    internal sealed class ArchiveHeader
    {
        public int Format=1;
        public string Adventure="",Perspective="",Name="",GameBuild="",CoreVersion="",RulesVersion="",UpdatedUtc="";
        public long ContentRevision;
    }
    internal sealed class SealedView
    {
        public int Format=2;
        public string Adventure="",Perspective="",Id="",CreatedUtc="";
        public long Head;
        public long[]? Facts,Checkpoints;
        public string[]? Observations;
        public RecordGap[]? Gaps;
    }

    /// <summary>Immutable fact files are committed before publication. The directory itself is the recoverable sequence index.</summary>
    internal sealed class RecordStore
    {
        private readonly string root;
        private readonly Action<string> log;
        private readonly Dictionary<(string,string),WeakReference<RecordBook>> loaded=new Dictionary<(string,string),WeakReference<RecordBook>>();
        internal RecordStore(string root,Action<string> log){this.root=Path.Combine(root,"Records");this.log=log;}
        private string Profile(string owner)=>AtomicFileStore.Resolve(root,RecordJson.Key("profile",owner).Substring(0,24));
        private string BookPath(string owner,string adventure)=>AtomicFileStore.Resolve(Profile(owner),"runs/"+RecordJson.Key("run",adventure).Substring(0,24));
        private string SealPath(string owner,string id)=>AtomicFileStore.Resolve(Profile(owner),"sealed/"+RecordJson.Key("seal",id).Substring(0,24)+".json");
        internal static void Write<T>(string path,T data)
        {
            string body=RecordJson.Encode(data);
            var envelope=new JObject{["format"]=1,["digest"]=AtomicFileStore.Key(body),["body"]=body};
            AtomicFileStore.Write(path,AtomicFileStore.Utf8(envelope.ToString(Formatting.None)));
        }
        internal static FileStream Lock(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return new FileStream(path+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }
        internal static bool Exists(string path)
        {
            try{File.GetAttributes(path);return true;}
            catch(FileNotFoundException){return false;}
            catch(DirectoryNotFoundException){return false;}
        }
        internal static T Read<T>(string path)
        {
            var envelope=JObject.Parse(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)));
            if((int?)envelope["format"]!=1||envelope["body"]?.Type!=JTokenType.String)throw new InvalidDataException("Unsupported or incomplete record format.");
            string json=(string)envelope["body"]!;
            if((string?)envelope["digest"]!=AtomicFileStore.Key(json))throw new InvalidDataException("Record digest mismatch.");
            return RecordJson.Decode<T>(json);
        }
        internal RecordBook Open(ArchiveHeader proposal,bool create)
        {
            var key=(proposal.Perspective,proposal.Adventure);
            if(loaded.TryGetValue(key,out var entry)&&entry.TryGetTarget(out var ready))return ready;
            string directory=BookPath(key.Perspective,key.Adventure);string path=AtomicFileStore.Resolve(directory,"record.json");
            ArchiveHeader header;
            if(Exists(path))header=Read<ArchiveHeader>(path);
            else if(create)
            {
                using var lease=Lock(path);
                if(Exists(path))header=Read<ArchiveHeader>(path);
                else{header=proposal;Write(path,header);}
            }
            else throw new FileNotFoundException("Original adventure record is unavailable.");
            if(header.Format!=1||header.Perspective!=key.Perspective||header.Adventure!=key.Adventure)
                throw new InvalidDataException("Adventure identity or record perspective mismatch.");
            ready=new RecordBook(directory,header,log);loaded[key]=new WeakReference<RecordBook>(ready);return ready;
        }
        internal (RecordBook Book,RecordInfo Info) Resolve(string owner,string id)
        {
            if(string.IsNullOrWhiteSpace(id)||id.Length>150)throw new ArgumentException("Invalid record identity.");
            string path=SealPath(owner,id);SealedView? seal=Exists(path)?Read<SealedView>(path):null;
            if(seal!=null&&(seal.Format!=1&&seal.Format!=2||seal.Id!=id||seal.Perspective!=owner||seal.Head<0))throw new InvalidDataException("Invalid sealed perspective.");
            var book=Open(new ArchiveHeader{Perspective=owner,Adventure=seal?.Adventure??id},false);
            return(seal==null?book:book.Snapshot(seal),book.Info(seal));
        }
        internal RecordInfo Seal(RecordBook book,long head)
        {
            var seal=new SealedView{Adventure=book.Header.Adventure,Perspective=book.Header.Perspective,Head=head,CreatedUtc=RecordJson.Stamp()};
            seal.Facts=book.Facts.Keys.Where(n=>n<=head).ToArray();
            seal.Checkpoints=book.Checkpoints.Keys.Where(n=>n<=head).ToArray();
            seal.Observations=book.Observations.Where(p=>p.Value.AfterSequence<=head).Select(p=>p.Key).OrderBy(k=>k,StringComparer.Ordinal).ToArray();
            seal.Gaps=book.Corrupt.Where(g=>g.FromSequence<=head).ToArray();
            seal.Id=RecordJson.Key("sealed",seal.Adventure,seal.Perspective,head.ToString(CultureInfo.InvariantCulture),
                RecordJson.Encode(seal.Facts),RecordJson.Encode(seal.Checkpoints),RecordJson.Encode(seal.Observations),RecordJson.Encode(seal.Gaps));
            var path=SealPath(seal.Perspective,seal.Id);
            using(var lease=Lock(path))if(!Exists(path))Write(path,seal);
            return Resolve(seal.Perspective,seal.Id).Info;
        }
        internal IReadOnlyList<RecordInfo> List(string owner)
        {
            var rows=new List<RecordInfo>();string prefix=Profile(owner),runs=AtomicFileStore.Resolve(prefix,"runs"),seals=AtomicFileStore.Resolve(prefix,"sealed");
            if(Directory.Exists(runs))foreach(string directory in Directory.EnumerateDirectories(runs))
            {
                string path=AtomicFileStore.Resolve(runs,Path.GetFileName(directory)+"/record.json");
                if(!File.Exists(path))continue;
                try
                {
                    var h=Read<ArchiveHeader>(path);
                    if(h.Format!=1||h.Perspective!=owner||!string.Equals(BookPath(owner,h.Adventure),Path.GetFullPath(directory),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Misplaced adventure record.");
                    if(loaded.TryGetValue((owner,h.Adventure),out var weak)&&weak.TryGetTarget(out var book))rows.Add(book.Info(null));
                    else
                    {
                        string folder=AtomicFileStore.Resolve(directory,"facts"),mark=AtomicFileStore.Resolve(directory,"authority-head.json");
                        string? last=Directory.Exists(folder)?Directory.EnumerateFiles(folder,"*.json").OrderByDescending(f=>f,StringComparer.Ordinal).FirstOrDefault():null;
                        long.TryParse(Path.GetFileNameWithoutExtension(last),NumberStyles.None,CultureInfo.InvariantCulture,out var seq);
                        if(Exists(mark))seq=Math.Max(seq,Read<long>(mark));
                        rows.Add(RecordBook.Describe(h,null,seq,last==null?h.UpdatedUtc:File.GetLastWriteTimeUtc(last).ToString("o",CultureInfo.InvariantCulture)));
                    }
                }
                catch(Exception ex){rows.Add(Damaged(Path.GetFileName(directory),ex));}
            }
            if(Directory.Exists(seals))foreach(string path in Directory.EnumerateFiles(seals,"*.json"))
            {
                try
                {
                    var seal=Read<SealedView>(AtomicFileStore.Resolve(seals,Path.GetFileName(path)));
                    if(seal.Perspective!=owner||SealPath(owner,seal.Id)!=path)throw new InvalidDataException("Misplaced sealed record.");
                    var h=Read<ArchiveHeader>(AtomicFileStore.Resolve(BookPath(owner,seal.Adventure),"record.json"));
                    if(h.Perspective!=owner||h.Adventure!=seal.Adventure)throw new InvalidDataException("Misplaced sealed adventure.");
                    rows.Add(RecordBook.Describe(h,seal,seal.Head,seal.CreatedUtc));
                }
                catch(Exception ex){rows.Add(Damaged(Path.GetFileNameWithoutExtension(path),ex));}
            }
            return Array.AsReadOnly(rows.OrderByDescending(x=>x.UpdatedUtc,StringComparer.Ordinal).ThenBy(x=>x.Id,StringComparer.Ordinal).ToArray());
            RecordInfo Damaged(string key,Exception failure)
            {
                string reason=failure.GetBaseException().Message;log("event=records.header-unavailable view="+key+" reason="+reason);
                return new RecordInfo{Id=key,Perspective=owner,Name="无法读取的记录 "+key,Readable=false,StatusReason=reason};
            }
        }
    }

    internal sealed partial class RecordBook
    {
        private readonly string directory;
        internal readonly ArchiveHeader Header;
        internal readonly SortedDictionary<long,ArchivedFact> Facts=new SortedDictionary<long,ArchivedFact>();
        internal readonly SortedDictionary<long,ArchivedCheckpoint> Checkpoints=new SortedDictionary<long,ArchivedCheckpoint>();
        internal readonly Dictionary<string,RecordObservation> Observations=new Dictionary<string,RecordObservation>(StringComparer.Ordinal);
        internal readonly List<RecordGap> Corrupt=new List<RecordGap>();
        private readonly Dictionary<string,long> identities=new Dictionary<string,long>(StringComparer.Ordinal);
        internal long Head {get;private set;}
        internal long LastMilliseconds {get;private set;}
        private RecordBook(string directory,ArchiveHeader header){this.directory=directory;Header=header;}
        internal RecordBook Snapshot(SealedView seal)
        {
            var result=new RecordBook(directory,Header);
            IEnumerable<long> available=seal.Facts??Facts.Values.Where(r=>r.Fact.Sequence<=seal.Head&&string.CompareOrdinal(r.Fact.RecordedUtc,seal.CreatedUtc)<=0).Select(r=>r.Fact.Sequence);
            foreach(long position in available)
                if(position<=seal.Head&&Facts.TryGetValue(position,out var entry))result.Index(position,entry);
            foreach(long position in seal.Checkpoints??Checkpoints.Keys.Where(k=>result.Facts.ContainsKey(k)))
                if(position<=seal.Head&&Checkpoints.TryGetValue(position,out var cp))result.IndexCheckpoint(position,cp);
            foreach(string key in (IEnumerable<string>?)seal.Observations??Observations.Keys)
                if(Observations.TryGetValue(key,out var value)&&value.AfterSequence<=seal.Head&&
                    (seal.Observations!=null||string.CompareOrdinal(value.ObservedUtc,seal.CreatedUtc)<=0))result.Observations[key]=value;
            result.Corrupt.AddRange(seal.Gaps??Corrupt.Where(g=>g.FromSequence<=seal.Head));result.Head=seal.Head;return result;
        }
        internal RecordBook(string directory,ArchiveHeader header,Action<string> log)
        {
            this.directory=directory;Header=header;
            Load("facts",(n,path)=>Index(n,RecordStore.Read<ArchivedFact>(path)),true);
            Load("checkpoints",(n,path)=>IndexCheckpoint(n,RecordStore.Read<ArchivedCheckpoint>(path)),false);
            string advertised=AtomicFileStore.Resolve(directory,"authority-head.json");
            if(RecordStore.Exists(advertised))Head=Math.Max(Head,RecordStore.Read<long>(advertised));
            string local=AtomicFileStore.Resolve(directory,"local");
            if(Directory.Exists(local))foreach(var file in Directory.EnumerateFiles(local,"*.json"))
            {
                try
                {
                    string name=Path.GetFileName(file);
                    var observation=RecordStore.Read<RecordObservation>(AtomicFileStore.Resolve(local,name));
                    if(!ValidObservation(observation)||name!=observation.Id+".json")throw new InvalidDataException("Private observation identity mismatch.");
                    Protect(observation.Draw);Observations[observation.Id]=observation;
                }
                catch(Exception ex){log("event=records.private-observation-unavailable reason="+ex.GetBaseException().Message);}
            }
            void Load(string name,Action<long,string> apply,bool fact)
            {
                string parent=AtomicFileStore.Resolve(directory,name);if(!Directory.Exists(parent))return;
                foreach(string file in Directory.EnumerateFiles(parent,"*.json").OrderBy(x=>x,StringComparer.Ordinal))
                {
                    if(!long.TryParse(Path.GetFileNameWithoutExtension(file),NumberStyles.None,CultureInfo.InvariantCulture,out long seq)||seq<=0)continue;
                    if(fact)Head=Math.Max(Head,seq);
                    try{apply(seq,AtomicFileStore.Resolve(parent,Path.GetFileName(file)));}
                    catch(Exception ex) when(ex is IOException||ex is JsonException||ex is ArgumentException||ex is InvalidOperationException||ex is InvalidDataException)
                    {Corrupt.Add(Gap(seq,seq,RecordGapKind.Storage,"Unreadable "+name+" entry at "+seq,fact));log("event=records.read-gap sequence="+seq+" reason="+ex.GetBaseException().Message);}
                }
            }
        }
        internal static RecordGap Gap(long from,long through,RecordGapKind type,string text,bool affectsRounds=false)=>new RecordGap{
            FromSequence=from,ThroughSequence=through,Kind=type,Reason=text,AffectsRoundCount=affectsRounds};
        internal static string Identity(RecordFact f)=>RecordJson.Key(f.BattleId,f.OperationId,f.StepId);
        internal bool Contains(RecordFact f)=>identities.ContainsKey(Identity(f));
        internal RecordFact? ByStep(string battle,string operation,string step)=>identities.TryGetValue(RecordJson.Key(battle,operation,step),out long sequence)?Facts[sequence].Fact:null;
        internal RecordResources ReadResources(string digest)
        {
            if(digest==null||digest.Length!=64||!digest.All(Uri.IsHexDigit))throw new FileNotFoundException("No resource manifest was observed for this sequence.");
            var value=RecordStore.Read<RecordResources>(AtomicFileStore.Resolve(directory,"resources/"+digest+".json"));
            if(value.Digest!=digest||value.Digest!=ResourceDigest(value))throw new InvalidDataException("Recorded resource manifest identity does not match.");
            return value;
        }
        internal static string ResourceDigest(RecordResources value)=>RecordJson.Key(value.Revision.ToString(CultureInfo.InvariantCulture),RecordJson.Encode(value.Entries),RecordJson.Encode(value.Unavailable));
        internal void PutResources(RecordResources value)
        {
            if(value.Digest!=ResourceDigest(value))throw new InvalidDataException("Invalid recorded resource manifest.");
            string path=AtomicFileStore.Resolve(directory,"resources/"+value.Digest+".json");
            if(RecordStore.Exists(path)){ReadResources(value.Digest);return;}
            using var lease=RecordStore.Lock(path);
            if(RecordStore.Exists(path)){ReadResources(value.Digest);return;}
            RecordStore.Write(path,value);
        }
        private bool ValidObservation(RecordObservation value)=>value.Player==Header.Perspective&&value.AdventureId==Header.Adventure&&
            value.Id==RecordJson.Key(value.Player,value.BattleId,value.OperationId,value.StepId,value.Kind.ToString())&&value.AfterSequence>=0;
        internal void PutObservation(RecordObservation value)
        {
            if(!ValidObservation(value))throw new InvalidDataException("Private observation owner or identity differs from its record.");
            if(Observations.ContainsKey(value.Id))return;
            string path=AtomicFileStore.Resolve(directory,"local/"+value.Id+".json");
            using var lease=RecordStore.Lock(path);
            if(RecordStore.Exists(path))
            {
                var existing=RecordStore.Read<RecordObservation>(path);
                if(!ValidObservation(existing)||value.Id!=existing.Id)throw new InvalidDataException("Original private observation is unavailable.");
                value=existing;
            }
            else RecordStore.Write(path,value);
            Protect(value.Draw);Observations.Add(value.Id,value);
        }
        private string FileAt(string folder,long seq)=>AtomicFileStore.Resolve(directory,folder+"/"+seq.ToString("D16",CultureInfo.InvariantCulture)+".json");
        private void Index(long seq,ArchivedFact value)
        {
            var f=value.Fact;
            if(f==null||f.Sequence!=seq||seq<=0||f.AdventureId!=Header.Adventure||string.IsNullOrEmpty(f.OperationId)||string.IsNullOrEmpty(f.StepId)||
                f.PresentationMilliseconds<0||!Enum.IsDefined(typeof(RecordEventKind),f.Kind)||value.Audience==null)throw new InvalidDataException("Invalid or misplaced record fact.");
            string key=Identity(f);
            if(identities.TryGetValue(key,out var other)&&other!=seq)throw new InvalidDataException("A fact identity points to two logical sequences.");
            f.Party=Array.AsReadOnly(f.Party.ToArray());if(f.Before!=null)Protect(f.Before);if(f.After!=null)Protect(f.After);Protect(f.Draw);
            identities[key]=seq;Facts[seq]=value;Head=Math.Max(Head,seq);LastMilliseconds=Math.Max(LastMilliseconds,f.PresentationMilliseconds);
        }
        private static void Protect(RecordedUnit unit)=>unit.Buffs=Array.AsReadOnly(unit.Buffs.ToArray());
        private static void Protect(RecordedDraw? draw)
        {if(draw!=null){draw.Samples=Array.AsReadOnly(draw.Samples.ToArray());draw.Selected=Array.AsReadOnly(draw.Selected.ToArray());}}
        internal bool Put(ArchivedFact value)
        {
            long seq=value.Fact.Sequence;
            if(Facts.TryGetValue(seq,out var previous))
            {if(RecordJson.Encode(previous.Fact)!=RecordJson.Encode(value.Fact))throw new InvalidDataException("Conflicting authoritative facts at "+seq);return false;}
            if(Contains(value.Fact))throw new InvalidDataException("A duplicate fact was sent at a different sequence.");
            var path=FileAt("facts",seq);
            using var lease=RecordStore.Lock(path);
            if(RecordStore.Exists(path))
            {
                var existing=RecordStore.Read<ArchivedFact>(path);
                Index(seq,existing);
                if(RecordJson.Encode(existing.Fact)!=RecordJson.Encode(value.Fact))throw new InvalidDataException("A different original fact occupies sequence "+seq);
                return false;
            }
            if(value.Fact.AdventureId!=Header.Adventure||seq<=0)throw new InvalidDataException("Invalid event identity.");
            RecordStore.Write(path,value);Index(seq,value);return true;
        }
        internal void Advertise(long head)
        {
            if(head<=Head)return;
            string path=AtomicFileStore.Resolve(directory,"authority-head.json");
            using var lease=RecordStore.Lock(path);
            long old=RecordStore.Exists(path)?RecordStore.Read<long>(path):0;
            if(head>old)RecordStore.Write(path,head);
            Head=Math.Max(head,old);
        }
        private void IndexCheckpoint(long seq,ArchivedCheckpoint cp)
        {
            if(cp.Sequence!=seq||cp.Adventure!=Header.Adventure||cp.Perspective!=Header.Perspective||cp.Units==null||cp.Gaps==null)
                throw new InvalidDataException("Checkpoint identity differs from its archive.");
            foreach(var unit in cp.Units)Protect(unit);
            Checkpoints[seq]=cp;
        }
        internal void PutCheckpoint(ArchivedCheckpoint cp)
        {
            if(cp.Sequence<=0||cp.Sequence>Head)throw new InvalidDataException("Checkpoint has no preceding fact.");
            if(Checkpoints.ContainsKey(cp.Sequence))return;
            string path=FileAt("checkpoints",cp.Sequence);
            using var lease=RecordStore.Lock(path);
            if(RecordStore.Exists(path)){IndexCheckpoint(cp.Sequence,RecordStore.Read<ArchivedCheckpoint>(path));return;}
            RecordStore.Write(path,cp);IndexCheckpoint(cp.Sequence,cp);
        }
        internal RecordInfo Info(SealedView? seal)=>Describe(Header,seal,Head,Facts.Values.LastOrDefault()?.Fact.RecordedUtc??Header.UpdatedUtc);
        internal static RecordInfo Describe(ArchiveHeader h,SealedView? seal,long head,string utc)=>new RecordInfo{Id=seal?.Id??h.Adventure,AdventureId=h.Adventure,Name=h.Name,
            Perspective=h.Perspective,GameBuild=h.GameBuild,CoreVersion=h.CoreVersion,RulesVersion=h.RulesVersion,
            ContentRevision=h.ContentRevision,LastSequence=seal?.Head??head,Sealed=seal!=null,UpdatedUtc=seal?.CreatedUtc??utc};
    }
}
