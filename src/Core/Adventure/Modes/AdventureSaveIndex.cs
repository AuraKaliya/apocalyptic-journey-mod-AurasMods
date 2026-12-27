using System;
using System.IO;
using Aura.Core.Api.Adventure.Modes;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes;

// One independent index per provider, account and registered entry. A directory containing
// only a payload is an interrupted first write, never evidence of a switch to that save.
internal sealed class AdventureSaveIndex
{
    internal sealed class Entry
    {
        public int Format,Schema;
        public string Scope="",Provider="",Account="",LocalId="",Id="",Name="",Created="",Progress="",Seal="";
        public AdventureSaveKind Kind;
        public long Revision,SavedUtcTicks;
        public bool Ended;
        internal string Checksum()=>AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]
            {Format,Schema,Scope,Provider,Account,LocalId,Kind,Id,Name,Created,Progress,Revision,SavedUtcTicks,Ended}));
    }

    internal readonly string LocalId,Owner,Provider;
    internal readonly AdventureSaveKind Kind;
    internal readonly int Schema;
    readonly string scope,root,folder,account;
    internal string Home=>AtomicFileStore.Resolve(root,folder);
    internal string IndexPath=>AtomicFileStore.Resolve(Home,"index.json");
    internal AdventureSaveIndex(string root,string provider,string owner,string localId,AdventureSaveKind kind,int schema)
    {
        if(!Worlds.WorldStore.ValidId(owner)||string.IsNullOrWhiteSpace(provider)||string.IsNullOrWhiteSpace(localId)||schema<1)
            throw new ArgumentException("Missing save identity");
        this.root=root;LocalId=localId;Owner=owner;Provider=provider;Kind=kind;Schema=schema;
        account=AtomicFileStore.Key(owner);
        scope=AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{provider,owner,kind.ToString(),localId}));
        // Keep Mono's temporary and backup paths short even under Steam's default installation.
        folder="Saves/"+scope.Substring(0,24);
    }
    internal IDisposable Writer()
    {
        Directory.CreateDirectory(Home);
        return new FileStream(AtomicFileStore.Resolve(Home,"writer.lock"),FileMode.OpenOrCreate,FileAccess.Write,FileShare.None);
    }
    internal string Payload(string id)
    {
        if(!Guid.TryParseExact(id,"N",out _))throw new InvalidDataException("Invalid adventure save id");
        string relative=id+(Kind==AdventureSaveKind.World?"/save.json":"/save.sav");
        string path=AtomicFileStore.Resolve(Home,relative);
        AtomicFileStore.Resolve(Home,relative+".bak");
        return path;
    }
    internal string Record=>AtomicFileStore.Resolve(Home,"commit.json");
    string Established=>AtomicFileStore.Resolve(Home,"established");
    internal static string PairStamp(string path)=>AtomicFileStore.Fingerprint(path)+"."+AtomicFileStore.Fingerprint(path+".bak");
    Entry? Read(string path)
    {
        try
        {
            var value=JsonConvert.DeserializeObject<Entry>(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)),
                new JsonSerializerSettings{MaxDepth=4});
            if(value==null||value.Format!=1||value.Revision<=0||value.Schema<=0||!Guid.TryParseExact(value.Id,"N",out _)||
                value.Name==null||value.Created==null||value.Progress==null||value.Seal!=value.Checksum())return null;
            if(value.Scope!=scope||value.Provider!=Provider||value.Account!=account||value.LocalId!=LocalId||value.Kind!=Kind)
                throw new IOException("Save index belongs to another account or provider");
            return value;
        }
        catch(Exception e) when(e is FileNotFoundException or DirectoryNotFoundException or JsonException or ArgumentException){return null;}
    }
    internal Entry? Current(out bool rebuild)
    {
        var head=Read(IndexPath);
        rebuild=false;
        if(head!=null)return head;
        // Never guess the latest game by scanning directories or dates. Only the last
        // verified pointer is a recovery source. A torn handoff requires explicit consent.
        var confirmed=Read(Record);
        rebuild=confirmed!=null||File.Exists(Record)||File.Exists(IndexPath)||File.Exists(Established);
        return confirmed;
    }
    internal string Stamp(Entry? entry,string evidence="")
    {
        var pair=entry==null||entry.Ended?"":PairStamp(Payload(entry.Id));
        var pointer=entry?.Seal??(AtomicFileStore.Fingerprint(IndexPath)+"."+AtomicFileStore.Fingerprint(Record));
        return AtomicFileStore.Key(scope+"/"+pointer+"/"+pair+"/"+evidence);
    }
    internal AdventureSaveSummary Summary(Entry? e,AdventureSaveStatus status,string stamp,string? progress=null)=>
        new(LocalId,Kind,status,e==null||e.Ended?"":e.Id,e?.Revision??0,e?.SavedUtcTicks??0,
            progress??(e==null||e.Ended?"":e.Progress),e?.Schema??Schema,stamp);

    // Called under the writer lease, after codec validation and readback. SaveInfo.Name stays
    // stable for native receipts even when the physical payload has moved or been imported.
    internal Entry Publish(Entry? previous,string id,string name,string created,string progress,bool ended=false)
    {
        if(!Guid.TryParseExact(id,"N",out _)||Current(out _)?.Seal!=previous?.Seal)
            throw new IOException("Save selection changed before publication");
        var next=new Entry{Format=1,Schema=Schema,Scope=scope,LocalId=LocalId,Provider=Provider,Kind=Kind,Account=account,
            Id=id,Name=name,Created=created,Progress=progress,
            Revision=checked((previous?.Revision??0)+1),SavedUtcTicks=DateTime.UtcNow.Ticks,Ended=ended};
        next.Seal=next.Checksum();
        WriteIndex(next);
        return next;
    }
    internal void Repair(Entry entry)
    {
        if(entry.Scope!=scope||entry.Seal!=entry.Checksum()||Current(out _)?.Seal!=entry.Seal)
            throw new IOException("Save selection changed during recovery");
        WriteIndex(entry);
    }
    void WriteIndex(Entry entry)
    {
        var data=AtomicFileStore.Utf8(JsonConvert.SerializeObject(entry));
        var current=Read(IndexPath);
        var mirror=Read(Record);
        if(File.Exists(IndexPath)&&current==null)Preserve(IndexPath);
        if(File.Exists(Record)&&mirror==null)Preserve(Record);
        if(current==null&&mirror!=null)
        {
            AtomicFileStore.Write(IndexPath,AtomicFileStore.Utf8(JsonConvert.SerializeObject(mirror)));
            current=Read(IndexPath)??throw new IOException("Cannot recover prior selection");
        }
        // The atomic index replacement is the only selection commit. Invalidate a prior
        // generation first so an interrupted handoff can never revive an ended game.
        if(current!=null&&mirror!=null&&(mirror.Id!=entry.Id||mirror.Ended!=entry.Ended))
            AtomicFileStore.Write(Record,AtomicFileStore.Utf8("{\"pending\":true}"));
        if(current?.Seal!=entry.Seal)AtomicFileStore.Write(IndexPath,data);
        if(Read(IndexPath)?.Seal!=entry.Seal)throw new IOException("Save index verification failed");
        try
        {
            if(!File.Exists(Established))AtomicFileStore.Write(Established,AtomicFileStore.Utf8(scope));
            AtomicFileStore.Write(Record,data);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            // A committed save stays committed. A subsequent explicit rebuild/commit retries the mirror.
            System.Diagnostics.Trace.TraceWarning("Adventure save index mirror unavailable: "+e.GetType().Name);
        }
    }
    internal void Preserve(string path)
    {
        var data=File.ReadAllBytes(path);
        string copy=AtomicFileStore.Resolve(Home,AtomicFileStore.Digest(data).Substring(0,32)+".damaged");
        if(!File.Exists(copy))AtomicFileStore.Write(copy,data);
        if(AtomicFileStore.Fingerprint(copy)!=AtomicFileStore.Digest(data))throw new IOException("Damaged save preservation failed");
    }
}
