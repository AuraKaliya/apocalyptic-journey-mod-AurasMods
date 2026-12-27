using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Adventure.Modes;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

// The game still owns SaveInfo, the serializer, validation, backup format and resume rules.
// Never call SaveInfo.Load during inspection: it can replace a damaged original implicitly.
internal sealed class AdventureRunStore
{
    internal sealed class Observation
    {
        internal AdventureSaveSummary Summary=null!;
        internal SaveInfo? Save;
        internal string Json="",Source="";
        internal AdventureSaveIndex.Entry? Entry;
    }
    readonly AdventureSaveIndex index;
    readonly ModePlan plan;
    readonly string originalDirectory;
    internal string Owner=>index.Owner;
    internal string Mode=>plan.ModeId;
    static readonly Action<SaveInfo> Defaults=(Action<SaveInfo>)typeof(SaveInfo)
        .GetMethod("EnsureGameVarsDefaults",BindingFlags.NonPublic|BindingFlags.Instance)!
        .CreateDelegate(typeof(Action<SaveInfo>));
    static readonly Func<JsonSerializerSettings> Settings=(Func<JsonSerializerSettings>)typeof(GameRuntimeData)
        .GetMethod("CreateSaveSerializerSettings",BindingFlags.NonPublic|BindingFlags.Static)!
        .CreateDelegate(typeof(Func<JsonSerializerSettings>));
    internal AdventureRunStore(string root,string originalDirectory,ModePlan plan,string owner)
    {
        this.plan=plan;this.originalDirectory=originalDirectory;
        index=new AdventureSaveIndex(root,plan.Provider,owner,plan.Spec.LocalId,AdventureSaveKind.Adventure,1);
    }
    internal static bool Matches(string name,string mode)=>name!=null&&name.Length>mode.Length&&
        name.StartsWith(mode,StringComparison.Ordinal)&&name.Skip(mode.Length).All(c=>c is >= '0' and <= '9');
    static string Progress(SaveInfo save)=>save.Level.ToString(System.Globalization.CultureInfo.InvariantCulture);
    // An older release could retain the native base filename while persisting a
    // provider marker. A base filename alone never grants a claim to that slot.
    internal static string? WrapperMarker(string path)
    {
        foreach(string file in new[]{path,path+".bak"})
        {
            if(!File.Exists(file))continue;
            try
            {
                var doc=JObject.Parse(SaveFileStorage.ReadJson(file));
                if(doc["GameVars"] is JObject vars&&vars[AdventureModeService.Marker]?.Type==JTokenType.String)
                    return (string?)vars[AdventureModeService.Marker];
                return null;
            }
            catch(Exception e) when(e is JsonException or SaveCorruptedException or FormatException or
                System.Security.Cryptography.CryptographicException or InvalidDataException or ArgumentException){}
        }
        return null;
    }
    bool Candidate(string path)
    {
        string name=Path.GetFileNameWithoutExtension(path);
        return Matches(name,Mode)||Matches(name,plan.Spec.BaseMode)&&WrapperMarker(path)==Mode;
    }
    bool Belongs(SaveInfo save)=>!string.IsNullOrEmpty(save.CreatedTime)&&
        (Matches(save.Name,Mode)||Matches(save.Name,plan.Spec.BaseMode)&&
            save.GameVars?.TryGetValue(AdventureModeService.Marker,out string marker)==true&&marker==Mode)&&
        NativeModes.Identify(save.Name,save.modeType,save.GameVars,new[]{plan}).FitsSlot(Mode)&&
        save.ItemOpers?.PlayerId==Owner;
    internal bool Playable(SaveInfo save)=>Belongs(save)&&save.roleTable?.ContainsKey(Owner)==true&&
        save.roleTable.All(pair=>pair.Value!=null&&pair.Value.Id==pair.Key&&pair.Value.cardList!=null&&pair.Value.UnCardList!=null)&&
        ModeChoiceUI.CheckSave(save);
    static SaveInfo Materialize(string json)
    {
        // Use the host's run settings even if a different module has changed JSON defaults.
        using var input=new JsonTextReader(new StringReader(json)){MaxDepth=null};
        var save=JsonSerializer.Create(Settings()).Deserialize<SaveInfo>(input)
            ??throw new InvalidDataException("Missing adventure snapshot");
        Defaults(save);
        return save;
    }
    AdventureSaveStatus Decode(string path,string name,string? created,Observation result)
    {
        if(!File.Exists(path))return AdventureSaveStatus.Unreadable;
        try
        {
            var json=SaveFileStorage.ReadJson(path);
            NativeAdventureSave.Validate(json,name);
            var save=Materialize(json);
            if(!Belongs(save)||created!=null&&save.CreatedTime!=created)return AdventureSaveStatus.Conflict;
            if(save.roleTable.Count==0)return AdventureSaveStatus.Incomplete;
            if(!Playable(save))return AdventureSaveStatus.Incompatible;
            result.Save=save;result.Json=json;result.Source=path;
            return AdventureSaveStatus.Ready;
        }
        catch(Exception e) when(e is not (OutOfMemoryException or UnauthorizedAccessException or PathTooLongException))
        {return AdventureSaveStatus.Unreadable;}
    }
    AdventureSaveStatus Pair(string path,string name,string? created,Observation result)
    {
        var state=Decode(path,name,created,result);
        if(state is AdventureSaveStatus.Ready or AdventureSaveStatus.Conflict)return state;
        return Decode(path+".bak",name,created,result)==AdventureSaveStatus.Ready?AdventureSaveStatus.Backup:state;
    }
    internal Observation Inspect(bool rebuild=false)
    {
        using var lease=rebuild?index.Writer():null;
        var entry=index.Current(out bool repair);
        var result=new Observation{Entry=entry};
        var state=AdventureSaveStatus.Empty;
        string evidence="";
        if(entry==null)
        {
            if(repair)state=AdventureSaveStatus.Unreadable;
            else
            {
                string[] names=SaveFileStorage.GetSavePaths(originalDirectory).Where(Candidate)
                    .Select(p=>Path.GetFileNameWithoutExtension(p)).Distinct(StringComparer.Ordinal).OrderBy(n=>n,StringComparer.Ordinal).ToArray();
                foreach(var name in names)
                {
                    string path=AtomicFileStore.Resolve(originalDirectory,name+".sav");
                    evidence+=name+"/"+AdventureSaveIndex.PairStamp(path)+";";
                    if(names.Length==1)state=Pair(path,name,null,result);
                }
                if(names.Length>1)state=AdventureSaveStatus.Conflict;
            }
        }
        else if(!entry.Ended)
        {
            if(entry.Schema>index.Schema)state=AdventureSaveStatus.Incompatible;
            else state=Pair(index.Payload(entry.Id),entry.Name,entry.Created,result);
        }
        if(rebuild&&entry!=null&&(result.Save!=null||entry.Ended))index.Repair(entry);
        result.Summary=index.Summary(entry,state,index.Stamp(entry,evidence),result.Save==null?null:Progress(result.Save));
        return result;
    }
    internal Observation Continue(AdventureSaveSummary expected)
    {
        using var lease=index.Writer();
        var live=Inspect();
        if(expected.Stamp!=live.Summary.Stamp||live.Save==null)throw new IOException("Adventure changed");
        if(live.Entry==null)
        {
            // Import only a unique, playable save with a matching host. Retain both source files.
            string id=Guid.NewGuid().ToString("N");
            Commit(live,id,live.Save,live.Json);
        }
        else
        {
            if(live.Summary.Status==AdventureSaveStatus.Backup)
            {
                Restore(live);
                index.Publish(live.Entry,live.Entry.Id,live.Save.Name,live.Save.CreatedTime,Progress(live.Save));
            }
            else if(index.Current(out bool repair)!=null&&repair)index.Repair(live.Entry);
        }
        var confirmed=Inspect();
        if(confirmed.Save==null||confirmed.Save.Name!=live.Save.Name||confirmed.Save.CreatedTime!=live.Save.CreatedTime||
            confirmed.Json!=live.Json)throw new IOException("Resume readback failed");
        return confirmed;
    }
    void Restore(Observation live)
    {
        string path=index.Payload(live.Entry!.Id);
        if(File.Exists(path))index.Preserve(path);
        AtomicFileStore.Write(path,File.ReadAllBytes(live.Source));
        if(SaveFileStorage.ReadJson(path)!=live.Json)throw new IOException("Backup recovery failed");
    }
    internal string ReadPath(SaveInfo save)
    {
        var disk=Inspect();
        if(disk.Entry==null||disk.Save?.Name!=save.Name||disk.Save.CreatedTime!=save.CreatedTime)
            throw new InvalidDataException("Unverified adventure receipt");
        return disk.Source;
    }
    AdventureSaveIndex.Entry Commit(Observation before,string id,SaveInfo save,string json)
    {
        // Reject an unreadable serialization before rotating either file. Store then
        // validates the native format and compares the exact string read back from disk.
        SaveInfo proposed;
        try{proposed=Materialize(json);}
        catch(JsonException error){throw new InvalidDataException("Invalid adventure serialization",error);}
        if(proposed.Name!=save.Name||proposed.CreatedTime!=save.CreatedTime||!Playable(proposed))
            throw new InvalidDataException("Serialized adventure cannot be resumed");
        string path=index.Payload(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        NativeAdventureSave.Store(path,save.Name,json);
        if(before.Entry?.Id!=id&&SaveFileStorage.ReadJson(path+".bak")!=json)
            throw new InvalidDataException("Initial adventure backup cannot be read");
        return index.Publish(before.Entry,id,save.Name,save.CreatedTime,Progress(proposed));
    }
    internal string Write(SaveInfo save,string json,string id,string expected,bool first=false)
    {
        if(!Playable(save))throw new InvalidDataException("The host role is not ready to save");
        using var lease=index.Writer();
        var live=Inspect();
        if(live.Entry?.Id!=id)
        {
            if(!first||expected!=live.Summary.Stamp)throw new IOException("Adventure changed before first save");
        }
        else
        {
            if(live.Save?.Name!=save.Name||live.Save.CreatedTime!=save.CreatedTime)
                throw new IOException("Adventure closed or changed");
            if(expected!=live.Summary.Stamp&&live.Json!=json)throw new IOException("Adventure revision changed");
            if(live.Summary.Status==AdventureSaveStatus.Backup)Restore(live);
            if(live.Json==json)
            {
                if(live.Entry.Progress!=Progress(save))
                    return index.Stamp(index.Publish(live.Entry,id,save.Name,save.CreatedTime,Progress(save)));
                if(index.Current(out bool repair)!=null&&repair)index.Repair(live.Entry);
                return index.Stamp(live.Entry);
            }
        }
        return index.Stamp(Commit(live,id,save,json));
    }
    internal void End(SaveInfo save,string id,string expected)
    {
        using var lease=index.Writer();
        var live=Inspect();
        if(live.Entry?.Id!=id||live.Save?.Name!=save.Name||live.Save.CreatedTime!=save.CreatedTime||live.Summary.Stamp!=expected)
            throw new IOException("Cannot finish a different adventure");
        index.Publish(live.Entry,id,save.Name,save.CreatedTime,"",true);
    }
}
