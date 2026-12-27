#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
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
        public string Adventure="",Perspective="",Name="",GameBuild="",CoreVersion="",RulesVersion="",UpdatedUtc="",Mode="",Role="";
        public long ContentRevision;
    }
    internal sealed class SealedView
    {
        public int Format=2;
        public string Adventure="",Perspective="",Id="",CreatedUtc="";
        public long Head;
        public long[]? Facts,Checkpoints;
        public long[]? Decisions;
        public string[]? Observations;
        public RecordGap[]? Gaps;
    }

    /// <summary>Runtime records append to a compressed journal. Original per-event files remain readable.</summary>
    internal sealed class RecordStore
    {
        private readonly string root;
        private readonly Action<string> log;
        private readonly Dictionary<(string,string),WeakReference<RecordBook>> loaded=new Dictionary<(string,string),WeakReference<RecordBook>>();
        private readonly Dictionary<string,RecordFavorites> favorites=new Dictionary<string,RecordFavorites>(StringComparer.Ordinal);
        private readonly Dictionary<string,string> favoriteStamps=new Dictionary<string,string>(StringComparer.Ordinal);
        internal RecordStore(string root,Action<string> log){this.root=Path.Combine(root,"Records");this.log=log;}
        internal RecordJournal? Writer {get;private set;}
        internal void BeginRecording()=>Writer??=new RecordJournal();
        internal void Close()
        {
            try{Writer?.Dispose();}
            finally{Writer?.ReportFailures(log);Writer=null;}
        }
        private string Profile(string owner)=>AtomicFileStore.Resolve(root,RecordJson.Key("profile",owner).Substring(0,24));
        private string BookPath(string owner,string adventure)=>AtomicFileStore.Resolve(Profile(owner),"runs/"+RecordJson.Key("run",adventure).Substring(0,24));
        private string SealPath(string owner,string id)=>AtomicFileStore.Resolve(Profile(owner),"sealed/"+RecordJson.Key("seal",id).Substring(0,24)+".json");
        private string FavoritesPath(string owner)=>AtomicFileStore.Resolve(Profile(owner),"favorites.json");
        internal string ProfileDirectory(string owner)=>Profile(owner);
        internal string RunsDirectory(string owner)=>AtomicFileStore.Resolve(Profile(owner),"runs");
        internal string SealedDirectory(string owner)=>AtomicFileStore.Resolve(Profile(owner),"sealed");
        internal string RecordDirectory(string owner,string adventure)=>BookPath(owner,adventure);
        internal string SealedPath(string owner,string id)=>SealPath(owner,id);
        // Deletion and rewriting only ever touch direct children of this profile's runs/sealed folders.
        internal bool IsDirectChild(string owner,string path,string folder)
        {
            try
            {
                string profile=Path.GetFullPath(Profile(owner));
                string parent=Path.GetFullPath(AtomicFileStore.Resolve(profile,folder));
                string target=Path.GetFullPath(path);
                return parent.StartsWith(profile+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&
                    string.Equals(Path.GetDirectoryName(target),parent,StringComparison.OrdinalIgnoreCase);
            }
            catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is ArgumentException||ex is NotSupportedException||ex is UnauthorizedAccessException)
            {return false;}
        }
        private string FavoriteStamp(string path)
        {
            try
            {
                var info=new FileInfo(path);
                return info.Exists?info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)+"/"+info.Length.ToString(CultureInfo.InvariantCulture):"missing";
            }
            catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException||ex is ArgumentException||ex is NotSupportedException){return "unavailable";}
        }
        internal RecordFavorites Favorites(string owner)
        {
            string path=FavoritesPath(owner);string stamp=FavoriteStamp(path);
            if(favorites.TryGetValue(owner,out var known)&&favoriteStamps.TryGetValue(owner,out var previous)&&previous==stamp)return known;
            var value=RecordFavorites.Load(path,owner,log);
            favorites[owner]=value;favoriteStamps[owner]=stamp;return value;
        }
        internal void SaveFavorites(string owner,RecordFavorites value)
        {
            string path=FavoritesPath(owner);
            value.Owner=owner;value.Save(path);
            favorites[owner]=value;favoriteStamps[owner]=FavoriteStamp(path);
        }
        private void Enrich(string owner,RecordInfo info)
        {
            var marks=Favorites(owner);
            info.Favorite=marks.IsRecordFavorite(info.Id);
            info.HasFavorites=marks.HasFavorites(info.Id);
        }
        internal bool IsLoaded(RecordBook book)=>book!=null&&book.HasArchive&&IsLoaded(book.Header.Perspective,book.Header.Adventure,book);
        internal bool IsLoaded(string owner,string adventure)=>IsLoaded(owner,adventure,null);
        private bool IsLoaded(string owner,string adventure,RecordBook? expected)
        {
            if(string.IsNullOrEmpty(owner)||string.IsNullOrEmpty(adventure))return false;
            return loaded.TryGetValue((owner,adventure),out var entry)&&entry.TryGetTarget(out var current)&&
                (expected==null||ReferenceEquals(current,expected));
        }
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
            ready=new RecordBook(directory,header,log,Writer);loaded[key]=new WeakReference<RecordBook>(ready);return ready;
        }
        // A memory-only book holds temporary or relay facts until the adventure record becomes persisted.
        internal RecordBook OpenMemory(ArchiveHeader proposal)
        {
            if(proposal==null)throw new ArgumentNullException(nameof(proposal));
            if(proposal.Format!=1)throw new ArgumentException("Unsupported record format.");
            if(string.IsNullOrWhiteSpace(proposal.Perspective)||string.IsNullOrWhiteSpace(proposal.Adventure)||
                proposal.Perspective.Length>150||proposal.Adventure.Length>150)throw new ArgumentException("Invalid memory record identity.");
            return new RecordBook(proposal);
        }
        internal RecordBook? TryOpen(ArchiveHeader proposal)
        {
            if(proposal==null)throw new ArgumentNullException(nameof(proposal));
            var key=(proposal.Perspective,proposal.Adventure);
            if(loaded.TryGetValue(key,out var entry)&&entry.TryGetTarget(out var ready))return ready;
            string path=AtomicFileStore.Resolve(BookPath(key.Perspective,key.Adventure),"record.json");
            if(!Exists(path))return null;
            return Open(proposal,false);
        }
        internal void Attach(RecordBook book)
        {
            if(book==null)throw new ArgumentNullException(nameof(book));
            var header=book.Header;
            if(string.IsNullOrWhiteSpace(header.Perspective)||string.IsNullOrWhiteSpace(header.Adventure)||
                header.Perspective.Length>150||header.Adventure.Length>150)throw new InvalidDataException("Invalid adventure record identity.");
            if(book.HasArchive)
            {
                if(!book.PersistWrites||book.HasPendingWrites||!book.HasJournal||book.JournalFailed)
                {
                    BeginRecording();
                    if(!book.HasJournal||book.JournalFailed)
                    {
                        string existing=book.ArchiveDirectory??throw new InvalidDataException("Missing record directory.");
                        if(!string.Equals(Path.GetFullPath(existing),Path.GetFullPath(BookPath(header.Perspective,header.Adventure)),StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("Misplaced adventure record.");
                        book.AttachJournal(Writer!,RecordJournal.LastNumber(existing),book.Head);
                    }
                    book.FlushPending();
                    if(book.HasPendingWrites)throw new IOException("记录写入失败，待持久化内容仍保留在内存中。");
                    book.ResumeArchive();
                }
                loaded[(header.Perspective,header.Adventure)]=new WeakReference<RecordBook>(book);
                return;
            }
            string target=BookPath(header.Perspective,header.Adventure);
            string path=AtomicFileStore.Resolve(target,"record.json");
            using(var lease=Lock(path))
            {
                if(Exists(path))
                {
                    var existing=Read<ArchiveHeader>(path);
                    if(existing.Format!=1||existing.Perspective!=header.Perspective||existing.Adventure!=header.Adventure)
                        throw new InvalidDataException("Adventure identity or record perspective mismatch.");
                    throw new IOException("该冒险已有持久化记录，临时记录不能覆盖原记录。");
                }
                Write(path,header);
            }
            book.AttachDirectory(target);
            loaded[(header.Perspective,header.Adventure)]=new WeakReference<RecordBook>(book);
            BeginRecording();
            book.AttachJournal(Writer!,0,book.Head);
            book.FlushPending();
            if(book.HasPendingWrites)throw new IOException("记录写入失败，待持久化内容仍保留在内存中。");
            book.ResumeArchive();
        }
        internal void Evict(RecordBook book)
        {
            if(book==null||!book.HasArchive)return;
            var key=(book.Header.Perspective,book.Header.Adventure);
            if(loaded.TryGetValue(key,out var entry)&&entry.TryGetTarget(out var current)&&ReferenceEquals(current,book))loaded.Remove(key);
        }
        internal string AdventureOf(string owner,string id)
        {
            if(string.IsNullOrWhiteSpace(id)||id.Length>150)throw new ArgumentException("Invalid record identity.");
            string path=SealPath(owner,id);
            if(!Exists(path))return id;
            var seal=Read<SealedView>(path);
            if(seal.Format!=1&&seal.Format!=2||seal.Id!=id||seal.Perspective!=owner||seal.Head<0)throw new InvalidDataException("Invalid sealed perspective.");
            return seal.Adventure;
        }
        internal IReadOnlyList<string> RelatedIds(string owner,string adventure)
        {
            if(string.IsNullOrWhiteSpace(adventure)||adventure.Length>150)throw new ArgumentException("Invalid adventure identity.");
            var ids=new List<string>{adventure};
            string directory=SealedDirectory(owner);
            if(!Directory.Exists(directory))return Array.AsReadOnly(ids.ToArray());
            foreach(string path in Directory.EnumerateFiles(directory,"*.json").OrderBy(p=>p,StringComparer.Ordinal))
            {
                string name=Path.GetFileName(path);
                if(name.StartsWith("."))continue;
                try
                {
                    var seal=Read<SealedView>(AtomicFileStore.Resolve(directory,name));
                    if(seal.Format!=1&&seal.Format!=2||seal.Perspective!=owner||seal.Head<0||string.IsNullOrEmpty(seal.Id))continue;
                    if(!string.Equals(seal.Adventure,adventure,StringComparison.Ordinal))continue;
                    if(!string.Equals(Path.GetFullPath(SealPath(owner,seal.Id)),Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))continue;
                    if(!ids.Contains(seal.Id))ids.Add(seal.Id);
                }
                catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is JsonException||ex is UnauthorizedAccessException||ex is ArgumentException)
                {Diag.For(log,"records.sealed-view-unavailable")?.Write(("reason",ex.GetBaseException()));}
            }
            return Array.AsReadOnly(ids.ToArray());
        }
        internal (RecordBook Book,RecordInfo Info) Resolve(string owner,string id)
        {
            if(string.IsNullOrWhiteSpace(id)||id.Length>150)throw new ArgumentException("Invalid record identity.");
            string path=SealPath(owner,id);SealedView? seal=Exists(path)?Read<SealedView>(path):null;
            if(seal!=null&&(seal.Format!=1&&seal.Format!=2||seal.Id!=id||seal.Perspective!=owner||seal.Head<0))throw new InvalidDataException("Invalid sealed perspective.");
            var book=Open(new ArchiveHeader{Perspective=owner,Adventure=seal?.Adventure??id},false);
            var info=book.Info(seal);Enrich(owner,info);
            return(seal==null?book:book.Snapshot(seal),info);
        }
        internal RecordInfo Seal(RecordBook book,long head)
        {
            if(!book.HasArchive)throw new InvalidOperationException("记录尚未持久化，暂时不能封存。");
            book.Fence();
            book=book.PersonalRead();
            head=Math.Min(head,book.Head);
            var seal=new SealedView{Adventure=book.Header.Adventure,Perspective=book.Header.Perspective,Head=head,CreatedUtc=RecordJson.Stamp(),
                Decisions=book.Decisions.Keys.Where(k=>k<=head).OrderBy(k=>k).ToArray()};
            seal.Facts=book.Facts.Keys.Where(n=>n<=head).ToArray();
            seal.Checkpoints=book.Checkpoints.Keys.Where(n=>n<=head).ToArray();
            seal.Observations=book.Observations.Where(p=>p.Value.AfterSequence<=head).Select(p=>p.Key).OrderBy(k=>k,StringComparer.Ordinal).ToArray();
            seal.Gaps=book.Corrupt.Where(g=>g.FromSequence<=head).ToArray();
            seal.Id=RecordJson.Key("sealed",seal.Adventure,seal.Perspective,head.ToString(CultureInfo.InvariantCulture),
                RecordJson.Encode(seal.Facts),RecordJson.Encode(seal.Checkpoints),RecordJson.Encode(seal.Observations),RecordJson.Encode(seal.Gaps),RecordJson.Encode(seal.Decisions));
            var path=SealPath(seal.Perspective,seal.Id);
            using(var lease=Lock(path))if(!Exists(path))Write(path,seal);
            return Resolve(seal.Perspective,seal.Id).Info;
        }
        internal IReadOnlyList<RecordInfo> List(string owner)
        {
            var rows=new List<RecordInfo>();string prefix=Profile(owner),runs=AtomicFileStore.Resolve(prefix,"runs"),seals=AtomicFileStore.Resolve(prefix,"sealed");
            if(Directory.Exists(runs))foreach(string directory in Directory.EnumerateDirectories(runs))
            {
                if(Path.GetFileName(directory).StartsWith("."))continue;
                string path=AtomicFileStore.Resolve(runs,Path.GetFileName(directory)+"/record.json");
                if(!File.Exists(path))continue;
                try
                {
                    var h=Read<ArchiveHeader>(path);
                    if(h.Format!=1||h.Perspective!=owner||!string.Equals(BookPath(owner,h.Adventure),Path.GetFullPath(directory),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Misplaced adventure record.");
                    if(loaded.TryGetValue((owner,h.Adventure),out var weak)&&weak.TryGetTarget(out var book))rows.Add(book.PersonalRead().Info(null));
                    else
                    {
                        string folder=AtomicFileStore.Resolve(directory,"facts"),mark=AtomicFileStore.Resolve(directory,"authority-head.json");
                        string? last=Directory.Exists(folder)?Directory.EnumerateFiles(folder,"*.json").OrderByDescending(f=>f,StringComparer.Ordinal).FirstOrDefault():null;
                        long.TryParse(Path.GetFileNameWithoutExtension(last),NumberStyles.None,CultureInfo.InvariantCulture,out var seq);
                        if(Exists(mark))seq=Math.Max(seq,Read<long>(mark));
                        last=RecordJournal.Last(directory,ref seq)??last;
                        rows.Add(RecordBook.Describe(h,null,seq,last==null?h.UpdatedUtc:File.GetLastWriteTimeUtc(last).ToString("o",CultureInfo.InvariantCulture)));
                    }
                }
                catch(Exception ex){rows.Add(Damaged(Path.GetFileName(directory),ex));}
            }
            if(Directory.Exists(seals))foreach(string path in Directory.EnumerateFiles(seals,"*.json"))
            {
                if(Path.GetFileName(path).StartsWith("."))continue;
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
            foreach(var row in rows)if(row.Readable)Enrich(owner,row);
            return Array.AsReadOnly(rows.OrderByDescending(x=>x.UpdatedUtc,StringComparer.Ordinal).ThenBy(x=>x.Id,StringComparer.Ordinal).ToArray());
            RecordInfo Damaged(string key,Exception failure)
            {
                string reason=failure.GetBaseException().Message;Diag.For(log, "records.header-unavailable")?.Write(("view", key), ("reason", reason));
                return new RecordInfo{Id=key,Perspective=owner,Name="无法读取的记录 "+key,Readable=false,StatusReason=reason};
            }
        }
    }

    internal sealed partial class RecordBook
    {
        private string directory;
        internal readonly ArchiveHeader Header;
        internal readonly SortedDictionary<long,ArchivedFact> Facts=new SortedDictionary<long,ArchivedFact>();
        internal readonly SortedDictionary<long,ArchivedCheckpoint> Checkpoints=new SortedDictionary<long,ArchivedCheckpoint>();
        internal readonly Dictionary<string,RecordObservation> Observations=new Dictionary<string,RecordObservation>(StringComparer.Ordinal);
        internal readonly List<RecordGap> Corrupt=new List<RecordGap>();
        private readonly Dictionary<(string Battle,string Operation,string Step),long> identities=new();
        private readonly List<JournalRow> pending=new();
        private bool persistWrites=true;
        private bool loading;
        private RecordJournal? journal;
        private RecordJournal.StreamState? stream;
        internal long Head {get;private set;}
        // In-memory DPT views retain the host's sequence numbers.
        internal long FirstSequence {get;private set;}=1;
        internal RecordFact? LatestRound {get;private set;}
        internal long ScoreRevision {get;private set;}
        internal int JourneyRevision {get;private set;}
        private readonly List<RecordFact> starts=new();
        internal long FirstRecordedRound(string battle,long after)
        {
            long first=long.MaxValue;
            foreach(var start in starts)if(start.Sequence>after&&start.Sequence<first&&start.BattleId==battle)first=start.Sequence;
            return first;
        }
        internal long LastMilliseconds {get;private set;}
        internal readonly ContributionStatistics.Index Contributions=new();
        /// <summary>False pauses every write into memory; On Attach those rows are submitted to the journal in order.</summary>
        internal bool PersistWrites {get=>persistWrites;set=>persistWrites=value;}
        /// <summary>A persisted run directory exists. Memory-only books have no directory and never touch the filesystem.</summary>
        internal bool HasArchive=>!string.IsNullOrEmpty(directory);
        internal bool HasPendingWrites=>pending.Count>0;
        internal bool CanQueue=>journal!=null&&PersistWrites;
        internal bool HasJournal=>journal!=null&&stream!=null;
        internal bool JournalFailed=>stream!=null&&Volatile.Read(ref stream.Failure)!=null;
        internal string? ArchiveDirectory=>HasArchive?directory:null;
        internal IReadOnlyCollection<RecordResources> ResourceManifests=>resourceCache.Values;
        private RecordBook(string directory,ArchiveHeader header){this.directory=directory;Header=header;persistWrites=false;}
        // Memory-only book used for temporary DPT and capture-disabled relay before Attach.
        internal RecordBook(ArchiveHeader header){directory="";Header=header;persistWrites=false;}
        internal void AttachDirectory(string target)
        {
            if(HasArchive)throw new InvalidOperationException("A record directory is already assigned.");
            directory=target??throw new ArgumentNullException(nameof(target));
        }
        internal void AttachJournal(RecordJournal writer,long number,long head)
        {
            if(!HasArchive)throw new InvalidOperationException("A record directory is required before attaching a journal.");
            if(journal!=null&&stream!=null&&Volatile.Read(ref stream.Failure)==null)throw new InvalidOperationException("A journal is already attached to this record.");
            journal=writer;stream=new RecordJournal.StreamState(directory,Header,number,head,this);
        }
        internal void FlushPending()
        {
            if(!HasJournal)throw new InvalidOperationException("A journal is required to persist pending record rows.");
            if(pending.Count==0)return;
            var rows=pending.ToArray();pending.Clear();
            int index=0;
            while(index<rows.Length)
            {
                int end=Math.Min(rows.Length,index+512);
                for(;index<end;index++)
                {
                    journal!.Submit(stream!,rows[index],Head);
                    if(Volatile.Read(ref stream!.Failure)!=null)break;
                }
                if(Volatile.Read(ref stream!.Failure)!=null)
                {
                    Restore(index);
                    return;
                }
                if(index<rows.Length)
                {
                    try{journal!.Fence(stream);}
                    catch(IOException){Restore(index);throw;}
                }
                else journal!.Flush();
            }
            void Restore(int from)
            {
                if(from<rows.Length)pending.InsertRange(0,rows.Skip(from).ToArray());
            }
        }
        private readonly HashSet<long> relayFacts=new(),relayPoints=new();
        private readonly HashSet<string> relayObservations=new(StringComparer.Ordinal);
        private RecordBook? personalView;
        private (long Head,int Facts,int Observations,int Points,int Decisions,int Gaps) personalStamp;

        // The authoritative book can also serve guests. Exclude relay-only rows without renumbering later facts.
        internal RecordBook PersonalRead()
        {
            if(!HasRelayFacts)return this;
            var state=(Head,Facts.Count,Observations.Count,Checkpoints.Count,Decisions.Count,Corrupt.Count);
            if(personalView!=null&&personalStamp.Equals(state))return personalView;
            long last=Head;
            while(last>0&&relayFacts.Contains(last))last--;
            var view=new SealedView
            {
                Head=last,Facts=Facts.Keys.Where(k=>!relayFacts.Contains(k)).ToArray(),
                Checkpoints=Checkpoints.Keys.Where(k=>!relayPoints.Contains(k)&&!relayFacts.Contains(k)).ToArray(),
                Decisions=Decisions.Keys.Where(k=>!relayPoints.Contains(k)).ToArray(),
                Observations=Observations.Keys.Where(k=>!relayObservations.Contains(k)).ToArray()
            };
            personalView=Snapshot(view);personalStamp=state;
            return personalView;
        }

        internal RecordBook Snapshot(SealedView seal)
        {
            var result=new RecordBook(directory,Header);
            foreach(var item in resourceCache)result.resourceCache[item.Key]=item.Value;
            IEnumerable<long> available=seal.Facts??Facts.Values.Where(r=>r.Fact.Sequence<=seal.Head&&string.CompareOrdinal(r.Fact.RecordedUtc,seal.CreatedUtc)<=0).Select(r=>r.Fact.Sequence);
            foreach(long position in available)
                if(position<=seal.Head&&Facts.TryGetValue(position,out var entry))result.Index(position,entry);
            foreach(long position in seal.Checkpoints??Checkpoints.Keys.Where(k=>result.Facts.ContainsKey(k)))
                if(position<=seal.Head&&Checkpoints.TryGetValue(position,out var cp))result.IndexCheckpoint(position,cp);
            foreach(long key in seal.Decisions??Array.Empty<long>())
                if(result.Checkpoints.ContainsKey(key)&&Decisions.TryGetValue(key,out var point))result.Decisions[key]=point;
            foreach(string key in (IEnumerable<string>?)seal.Observations??Observations.Keys)
                if(Observations.TryGetValue(key,out var value)&&value.AfterSequence<=seal.Head&&
                    (seal.Observations!=null||string.CompareOrdinal(value.ObservedUtc,seal.CreatedUtc)<=0)){
                    result.Observations[key]=value;
                    if(Performances.TryGetValue(key,out var pose))result.Performances[key]=pose;
                }
            result.Corrupt.AddRange(seal.Gaps??Corrupt.Where(g=>g.FromSequence<=seal.Head));result.Head=seal.Head;return result;
        }
        internal RecordBook(string directory,ArchiveHeader header,Action<string> log,RecordJournal? writer=null)
        {
            this.directory=directory;Header=header;persistWrites=true;
            loading=true;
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
                catch(Exception ex){Diag.For(log, "records.private-observation-unavailable")?.Write(("reason", ex.GetBaseException()));}
            }
            var number=RecordJournal.Load(directory,header,ApplyBatch,(end,reason)=>
            {
                long from=end==0?Math.Max(1,Head+1):Math.Max(1,Math.Min(Head+1,end));
                Corrupt.Add(Gap(from,Math.Max(end,from),RecordGapKind.Storage,reason,true));
                Head=Math.Max(Head,end);
                Diag.For(log, "records.batch-unavailable")?.Write(("through", end), ("reason", reason));
            });
            loading=false;
            journal=writer;
            if(writer!=null)stream=new RecordJournal.StreamState(directory,header,number,Head,this);
            void Load(string name,Action<long,string> apply,bool fact)
            {
                string parent=AtomicFileStore.Resolve(directory,name);if(!Directory.Exists(parent))return;
                foreach(string file in Directory.EnumerateFiles(parent,"*.json").OrderBy(x=>x,StringComparer.Ordinal))
                {
                    if(!long.TryParse(Path.GetFileNameWithoutExtension(file),NumberStyles.None,CultureInfo.InvariantCulture,out long seq)||seq<=0)continue;
                    if(fact)Head=Math.Max(Head,seq);
                    try{apply(seq,AtomicFileStore.Resolve(parent,Path.GetFileName(file)));}
                    catch(Exception ex) when(ex is IOException||ex is JsonException||ex is ArgumentException||ex is InvalidOperationException||ex is InvalidDataException)
                    {Corrupt.Add(Gap(seq,seq,RecordGapKind.Storage,"Unreadable "+name+" entry at "+seq,fact));Diag.For(log, "records.read-gap")?.Write(("sequence", seq), ("reason", ex.GetBaseException()));}
                }
            }
        }
        internal static RecordGap Gap(long from,long through,RecordGapKind type,string text,bool affectsRounds=false)=>new RecordGap{
            FromSequence=from,ThroughSequence=through,Kind=type,Reason=text,AffectsRoundCount=affectsRounds};
        private static (string,string,string) Identity(RecordFact f)=>(f.BattleId,f.OperationId,f.StepId);
        private readonly Dictionary<string,long> battleHeads=new(StringComparer.Ordinal);
        // A peer can receive this page after another fight has started. Never borrow the archive-wide head.
        internal bool TryAttachInteraction(RecordObservation value)
        {
            if(value.Player!=Header.Perspective||value.AdventureId!=Header.Adventure||
                !battleHeads.TryGetValue(value.BattleId,out long at))return false;
            value.AfterSequence=at;
            value.Id=RecordJson.Key(value.Player,value.BattleId,value.OperationId,value.StepId,value.Kind.ToString());
            PutObservation(value);
            return true;
        }
        internal bool Contains(RecordFact f)=>identities.ContainsKey(Identity(f));
        internal RecordFact? ByStep(string battle,string operation,string step)=>identities.TryGetValue((battle,operation,step),out long sequence)?Facts[sequence].Fact:null;
        internal RecordResources ReadResources(string digest)
        {
            if(digest==null||digest.Length!=64||!digest.All(Uri.IsHexDigit))throw new FileNotFoundException("No resource manifest was observed for this sequence.");
            if(resourceCache.TryGetValue(digest,out var current))return current;
            if(!HasArchive)throw new FileNotFoundException("No resource manifest was observed for this sequence.");
            var value=RecordStore.Read<RecordResources>(AtomicFileStore.Resolve(directory,"resources/"+digest+".json"));
            if(value.Digest!=digest||value.Digest!=ResourceDigest(value))throw new InvalidDataException("Recorded resource manifest identity does not match.");
            return value;
        }
        internal static string ResourceDigest(RecordResources value)=>RecordJson.Key(value.Revision.ToString(CultureInfo.InvariantCulture),RecordJson.Encode(value.Entries),RecordJson.Encode(value.Unavailable));
        internal void PutResources(RecordResources value)
        {
            if(value.Digest!=ResourceDigest(value))throw new InvalidDataException("Invalid recorded resource manifest.");
            if(resourceCache.ContainsKey(value.Digest))return;
            if(!PersistWrites||!HasArchive)
            {
                resourceCache.Add(value.Digest,value);Pending(new JournalRow{Resources=value});return;
            }
            if(journal!=null)
            {
                resourceCache.Add(value.Digest,value);Queue(new JournalRow{Resources=value});return;
            }
            string path=AtomicFileStore.Resolve(directory,"resources/"+value.Digest+".json");
            if(RecordStore.Exists(path)){ReadResources(value.Digest);return;}
            using var lease=RecordStore.Lock(path);
            if(RecordStore.Exists(path)){ReadResources(value.Digest);return;}
            RecordStore.Write(path,value);
        }
        private bool ValidObservation(RecordObservation value)=>value.Player==Header.Perspective&&value.AdventureId==Header.Adventure&&
            value.Id==RecordJson.Key(value.Player,value.BattleId,value.OperationId,value.StepId,value.Kind.ToString())&&value.AfterSequence>=0;
        internal void PutObservation(RecordObservation value,SceneCommit? presentation=null)
        {
            if(!ValidObservation(value))throw new InvalidDataException("Private observation owner or identity differs from its record.");
            if(Observations.ContainsKey(value.Id))return;
            if(value.Kind==RecordObservationKind.AdventureJournal)JourneyRevision++;
            // The local roster can arrive after the last score event on a guest.
            if(value.Kind==RecordObservationKind.BattleMember)ScoreRevision++;
            if(!PersistWrites||!HasArchive)
            {
                Protect(value.Draw);Observations.Add(value.Id,value);
                if(presentation!=null)Performances.Add(value.Id,presentation);
                Pending(new JournalRow{Local=value,Scene=presentation});return;
            }
            if(journal!=null)
            {
                Protect(value.Draw);Observations.Add(value.Id,value);
                if(presentation!=null)Performances.Add(value.Id,presentation);
                Queue(new JournalRow{Local=value,Scene=presentation});return;
            }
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
            var key=Identity(f);
            if(identities.TryGetValue(key,out var other)&&other!=seq)throw new InvalidDataException("A fact identity points to two logical sequences.");
            f.Party=Array.AsReadOnly(f.Party.ToArray());if(f.Before!=null)Protect(f.Before);if(f.After!=null)Protect(f.After);Protect(f.Draw);
            IndexOriginal(seq,value);
        }
        // Also used by read-only views of facts already verified and protected by the source book.
        private void IndexOriginal(long seq,ArchivedFact value)
        {
            var f=value.Fact;
            if(!string.IsNullOrEmpty(f.BattleId))battleHeads[f.BattleId]=Math.Max(seq,battleHeads.GetValueOrDefault(f.BattleId));
            identities[Identity(f)]=seq;Facts[seq]=value;Head=Math.Max(Head,seq);LastMilliseconds=Math.Max(LastMilliseconds,f.PresentationMilliseconds);
            if(f.Kind==RecordEventKind.RoundOpened)
            {
                starts.Add(f);
                if(LatestRound==null||LatestRound.Sequence<seq)LatestRound=f;
            }
            if(f.Kind is RecordEventKind.MapAdvanced or RecordEventKind.BattleResult)JourneyRevision++;
            if(f.Kind is RecordEventKind.RoundOpened or RecordEventKind.BattleOpened or RecordEventKind.BattleClosed or
                RecordEventKind.AttributionResolved||f.Gap.HasValue||f.Effect==Aura.Core.Api.Combat.Effects.CombatEffectKind.Damage||seq<Head)
                ScoreRevision++;
            Contributions.Added(f);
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
            if(!PersistWrites||!HasArchive)
            {
                Index(seq,value);Pending(new JournalRow{Fact=value});return true;
            }
            if(journal!=null)
            {
                Index(seq,value);Queue(new JournalRow{Fact=value});return true;
            }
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
            if(!PersistWrites||!HasArchive){Head=head;Pending(new JournalRow{Advertised=head});return;}
            if(journal!=null){Head=head;Queue(new JournalRow{Advertised=head});return;}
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
            if(!PersistWrites||!HasArchive)
            {
                IndexCheckpoint(cp.Sequence,cp);Pending(new JournalRow{Point=cp});return;
            }
            if(journal!=null)
            {
                IndexCheckpoint(cp.Sequence,cp);Queue(new JournalRow{Point=cp});return;
            }
            string path=FileAt("checkpoints",cp.Sequence);
            using var lease=RecordStore.Lock(path);
            if(RecordStore.Exists(path)){IndexCheckpoint(cp.Sequence,RecordStore.Read<ArchivedCheckpoint>(path));return;}
            RecordStore.Write(path,cp);IndexCheckpoint(cp.Sequence,cp);
        }
        internal RecordInfo Info(SealedView? seal)=>Describe(Header,seal,Head,Facts.TryGetValue(Head,out var entry)?entry.Fact.RecordedUtc:Facts.Values.LastOrDefault()?.Fact.RecordedUtc??Header.UpdatedUtc);
        internal static RecordInfo Describe(ArchiveHeader h,SealedView? seal,long head,string utc)=>new RecordInfo{Id=seal?.Id??h.Adventure,AdventureId=h.Adventure,Name=h.Name,
            Perspective=h.Perspective,Mode=h.Mode,Role=h.Role,GameBuild=h.GameBuild,CoreVersion=h.CoreVersion,RulesVersion=h.RulesVersion,
            ContentRevision=h.ContentRevision,LastSequence=seal?.Head??head,Sealed=seal!=null,UpdatedUtc=seal?.CreatedUtc??utc};
    }
}
