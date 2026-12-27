using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.Adventure.Worlds;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Adventure.Modes;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Worlds;

internal sealed class WorldHero
{
    public string Player="",Name="",Hero="",Room="";
    public int X=500,Y=500,Experience,Health;
    public string[] Cards=Array.Empty<string>();
    internal WorldHero Copy()
    {
        var copy=(WorldHero)MemberwiseClone();
        copy.Cards=(string[])Cards.Clone();
        return copy;
    }
}

internal sealed class WorldSave
{
    public int Format=2;
    public string Id="",Owner="",Site="",Journey="";
    public long Revision,Hour=8;
    public List<WorldHero> Heroes=new();
    public List<string> Visited=new();
    public int Wins,Round,Enemy;
    public List<string> Fighters=new();
    public Dictionary<string,string> Played=new();
    public WorldJournal Journal=new();
    public WorldPulse Pulse=new();
    internal WorldHero? Find(string id)=>Heroes.FirstOrDefault(p=>p.Player==id);
    internal WorldSave Copy()
    {
        var next=(WorldSave)MemberwiseClone();
        next.Heroes=Heroes.Select(p=>p.Copy()).ToList();
        next.Journal=Journal.Copy();next.Pulse=Pulse.Copy();
        next.Visited=new(Visited);next.Fighters=new(Fighters);next.Played=new(Played);
        return next;
    }
}

// The account, provider and journey select the index. Only a verified world ID selects its payload.
internal sealed class WorldStore
{
    sealed class UnsupportedWorld:IOException {}
    readonly string owner,root,legacyKey;
    readonly AdventureSaveIndex index;
    readonly string previous;
    internal string Primary=>index.Payload(index.Current(out _)?.Id??Guid.Empty.ToString("N"));
    readonly WorldJourney journey;
    internal WorldStore(string root,string provider,WorldJourney definition,string player)
    {
        if(!ValidId(player))throw new ArgumentException("Missing host identity");
        journey=definition;owner=player;
        this.root=root;
        legacyKey=AtomicFileStore.Key(provider+"/"+definition.Id);
        previous="Worlds/"+AtomicFileStore.Key(legacyKey+":"+player)+"/save.json";
        index=new AdventureSaveIndex(root,provider,owner,journey.Id,AdventureSaveKind.World,2);
    }
    internal static bool ValidId(string value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>128||string.Equals(value.Trim(),"Unknown",StringComparison.OrdinalIgnoreCase))return false;
        foreach(char c in value)if(char.IsControl(c))return false;
        return true;
    }
    internal static bool PlayerName(string text)=>!string.IsNullOrWhiteSpace(text)&&text.Length<=28&&
        !text.Any(c=>char.IsControl(c)||c=='<'||c=='>'||char.IsSurrogate(c));
    // The old tree alone could exceed Mono's Windows path limit. Only descend when
    // the provider directory actually contains this account. Leave every source intact.
    WorldSave? Legacy(out bool backup)
    {
        backup=false;
        string previousPath=AtomicFileStore.Resolve(root,previous);
        if(File.Exists(previousPath)||File.Exists(previousPath+".bak"))
        {
            var single=Read(previousPath);
            if(single!=null)return single;
            backup=true;
            return Read(previousPath+".bak")??throw new InvalidDataException("No readable account world");
        }
        // Windows Mono can enumerate long directories but fail to open the returned files.
        // Canonicalize the trusted root before requesting extended-length paths. Resolve
        // still checks every relative segment and rejects reparse points.
        string full=AtomicFileStore.Resolve(root,"Worlds/"+legacyKey);
        if(full.Length<248&&!Directory.Exists(full))return null;
        if(Path.DirectorySeparatorChar=='\\'&&full.Length+108>=248&&!full.StartsWith(@"\\?\",StringComparison.Ordinal))
            full=full.StartsWith(@"\\",StringComparison.Ordinal)?@"\\?\UNC\"+full.Substring(2):@"\\?\"+full;
        string parent=full;
        if(!Directory.Exists(parent))return null;
        string key=AtomicFileStore.Key(owner);
        if(!Directory.EnumerateDirectories(parent).Any(d=>Path.GetFileName(d)==key))return null;
        string folder=AtomicFileStore.Resolve(parent,key);
        var ids=Directory.GetFiles(folder,"*.json*")
            .Where(x=>x.EndsWith(".json",StringComparison.Ordinal)||x.EndsWith(".json.bak",StringComparison.Ordinal))
            .OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(x=>x,StringComparer.Ordinal)
            .Select(p=>Path.GetFileName(p).Split('.')[0]).Where(id=>Guid.TryParseExact(id,"N",out _)).Distinct();
        bool found=false;
        foreach(string id in ids)
        {
            found=true;
            var save=Read(AtomicFileStore.Resolve(folder,id+".json"),id);
            if(save!=null)return save;
            save=Read(AtomicFileStore.Resolve(folder,id+".json.bak"),id);
            if(save!=null){backup=true;return save;}
        }
        if(found)throw new InvalidDataException("No readable account world");
        return null;
    }

    static string Progress(WorldSave save)=>save.Site+" / "+save.Hour.ToString(System.Globalization.CultureInfo.InvariantCulture);
    internal AdventureSaveSummary Inspect(bool rebuild=false)
    {
        using var lease=rebuild?index.Writer():null;
        var entry=index.Current(out var repair);
        WorldSave? save=null;
        bool backup=false;
        var status=AdventureSaveStatus.Empty;
        string evidence="";
        try
        {
            if(entry!=null)
            {
                if(entry.Schema>index.Schema)status=AdventureSaveStatus.Incompatible;
                else
                {
                    save=ReadPair(entry,out backup);
                    if(rebuild)index.Repair(entry);
                }
            }
            else if(repair)status=AdventureSaveStatus.Unreadable;
            else save=Legacy(out backup);
        }
        catch(UnsupportedWorld){status=AdventureSaveStatus.Incompatible;}
        catch(InvalidDataException){status=AdventureSaveStatus.Unreadable;}
        if(save!=null)status=backup?AdventureSaveStatus.Backup:AdventureSaveStatus.Ready;
        if(entry==null)
        {
            evidence=AdventureSaveIndex.PairStamp(AtomicFileStore.Resolve(root,previous));
            if(save!=null)evidence+=AtomicFileStore.Key(JsonConvert.SerializeObject(save));
        }
        return index.Summary(entry,status,index.Stamp(entry,evidence),save==null?null:Progress(save));
    }

    // Selection and guest joins only inspect. Acquire the writer again on confirmation.
    internal WorldSave Open(string display,out bool backup,AdventureSaveSummary? expected=null,bool startNew=false)
    {
        using var lease=index.Writer();
        var entry=index.Current(out bool repair);
        if(expected!=null)
        {
            var live=Inspect();
            if(live.Stamp!=expected.Stamp||live.Status!=expected.Status)throw new IOException("Account world changed");
        }
        if(startNew&&expected==null)throw new InvalidOperationException("Missing new world confirmation");
        if(!startNew&&entry!=null)
        {
            if(entry.Schema>index.Schema)throw new InvalidDataException("Unsupported world version");
            var current=ReadPair(entry,out backup);
            string path=index.Payload(entry.Id);
            if(backup)
            {
                if(File.Exists(path))index.Preserve(path);
                AtomicFileStore.Write(path,File.ReadAllBytes(path+".bak"));
                if(Read(path,entry.Id)?.Revision!=current.Revision)throw new IOException("World recovery failed");
            }
            if(!backup&&!File.Exists(path+".bak"))AtomicFileStore.Write(path+".bak",File.ReadAllBytes(path));
            if(backup)index.Publish(entry,current.Id,"","",Progress(current));
            else if(repair)index.Repair(entry);
            return current;
        }
        if(!startNew&&repair)throw new InvalidDataException("World index unavailable");
        backup=false;
        var save=startNew?null:Legacy(out backup);
        if(save==null)
        {
            save=new WorldSave{Id=Guid.NewGuid().ToString("N"),Owner=owner,Journey=journey.Id};
            save.Heroes.Add(new WorldHero{Player=owner,Name=display,Hero=journey.Hero,Health=journey.Vitality,Cards=journey.Magic.Initial()});
        }
        if(!Valid(save))throw new InvalidDataException("Invalid account snapshot");
        var data=AtomicFileStore.Utf8(JsonConvert.SerializeObject(save));
        var primary=index.Payload(save.Id);
        if(File.Exists(primary)&&AtomicFileStore.Fingerprint(primary)!=AtomicFileStore.Digest(data))
            throw new IOException("World identity already exists");
        AtomicFileStore.Write(primary,data);
        AtomicFileStore.Write(primary+".bak",data);
        var verified=Read(primary,save.Id)??throw new InvalidDataException("Account readback failed");
        if(Read(primary+".bak",save.Id)==null)throw new InvalidDataException("Account backup failed");
        index.Publish(entry,save.Id,"","",Progress(save));
        return verified;
    }


    private bool Valid(WorldSave w)
    {
        bool Place(string s)=>journey.Sites.Any(x=>x.Id==s);
        bool town=journey.Sites.Any(x=>x.Id==w.Site&&x.Kind==WorldSiteKind.Town);
        return w.Format==2&&Guid.TryParseExact(w.Id,"N",out _)&&w.Owner==owner&&w.Journey==journey.Id&&w.Revision>=0&&w.Hour>=0&&w.Wins>=0&&
            (w.Site==""||Place(w.Site))&&w.Visited.All(Place)&&w.Visited.Distinct().Count()==w.Visited.Count&&
            w.Heroes.Count>0&&w.Find(owner)!=null&&w.Heroes.Select(p=>p.Player).Distinct().Count()==w.Heroes.Count&&
            w.Heroes.All(p=>ValidId(p.Player)&&PlayerName(p.Name)&&p.Hero==journey.Hero&&p.Health>=0&&p.Health<=journey.Vitality&&p.Experience>=0&&
                (p.Health>0||w.Fighters.Contains(p.Player))&&p.X is >=0 and <=1000&&p.Y is >=0 and <=1000&&
                (p.Room==""||town&&p.Room=="inside"))&&
            w.Fighters.All(x=>w.Find(x)!=null)&&w.Fighters.Distinct().Count()==w.Fighters.Count&&
            w.Journal.Valid(journey,w)&&w.Pulse.Valid(journey,w)&&
            (w.Round==0?w.Enemy==0&&w.Fighters.Count==0:
                w.Round>0&&w.Enemy>0&&w.Fighters.Count is >=1 and <=4&&w.Fighters.Contains(owner)&&
                journey.Sites.Any(s=>s.Id==w.Site&&s.Kind==WorldSiteKind.Encounter));
    }
    private WorldSave? Read(string path,string? id=null)
    {
        if(!File.Exists(path))return null;
        try
        {
            var bytes=File.ReadAllBytes(path);
            var doc=JsonConvert.DeserializeObject<WorldSave>(AtomicFileStore.ReadUtf8(bytes),new JsonSerializerSettings{MaxDepth=12});
            if(doc==null)return null;
            if(doc.Format>index.Schema)throw new UnsupportedWorld();
            // Positions and the two already submitted starter spells survive a pre-book save.
            if(doc.Format==1)
            {
                foreach(var hero in doc.Heroes)if(hero.Cards.Length==0)hero.Cards=journey.Magic.Initial();
                if(doc.Played.Count>0&&doc.Pulse.Order.Count==0&&!doc.Pulse.Running)
                    doc.Pulse.Order.AddRange(doc.Fighters.Where(doc.Played.ContainsKey));
                doc.Format=2;
            }
            return (id==null||doc.Id==id)&&Valid(doc)?doc:null;
        }
        catch(Exception ex) when(ex is JsonException or ArgumentException or NullReferenceException){return null;}
    }
    WorldSave ReadPair(AdventureSaveIndex.Entry entry,out bool backup)
    {
        var path=index.Payload(entry.Id);
        var result=Read(path,entry.Id);
        backup=result==null;
        return result??Read(path+".bak",entry.Id)??throw new InvalidDataException("Account world and backup unavailable");
    }
    internal WorldSave Load(out bool backup)
    {
        var entry=index.Current(out _)??throw new InvalidDataException("Missing world");
        if(entry.Schema>index.Schema)throw new InvalidDataException("Unsupported world version");
        return ReadPair(entry,out backup);
    }
    internal void Write(WorldSave save)
    {
        using var lease=index.Writer();
        var entry=index.Current(out bool repair)??throw new IOException("Account world removed");
        if(entry.Id!=save.Id||entry.Schema>index.Schema)throw new IOException("Account world changed");
        string path=index.Payload(entry.Id),backup=path+".bak";
        if(!Valid(save))throw new InvalidDataException("Invalid world snapshot");
        var data=AtomicFileStore.Utf8(JsonConvert.SerializeObject(save));
        var current=ReadPair(entry,out var recovered);
        if(!recovered&&save.Revision==current.Revision&&File.ReadAllBytes(path).SequenceEqual(data))
        {
            if(!File.Exists(backup))AtomicFileStore.Write(backup,data);
            if(repair||entry.Progress!=Progress(save))index.Publish(entry,save.Id,"","",Progress(save));
            return;
        }
        if(save.Revision!=current.Revision+1)throw new IOException("World revision changed");
        if(recovered&&File.Exists(path))index.Preserve(path);
        if(!recovered)AtomicFileStore.Write(backup,File.ReadAllBytes(path));
        AtomicFileStore.Write(path,data);
        if(Read(path,save.Id)?.Revision!=save.Revision)throw new IOException("World readback failed");
        index.Publish(entry,save.Id,"","",Progress(save));
    }
}
