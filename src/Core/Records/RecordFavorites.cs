#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Records;

/// <summary>Local player's record and battle favorites. One file per profile; unreadable files disable mutation and automatic cleanup.</summary>
internal sealed class RecordFavorites
{
    public const int CurrentFormat=1;
    [JsonIgnore] private bool unavailable;
    internal void RequireReadable()
    {
        if(unavailable)throw new InvalidDataException("收藏信息暂时无法读取，已暂停清理和修改收藏。");
    }
    public int Format=CurrentFormat;
    public string Owner="";
    public List<string> Records=new();
    public Dictionary<string,List<string>> Battles=new(StringComparer.Ordinal);

    internal static bool ValidId(string? id)=>!string.IsNullOrWhiteSpace(id)&&id!.Length<=150&&id.Trim().Length==id.Length;

    internal static RecordFavorites Load(string path,string owner,Action<string> log)
    {
        var empty=new RecordFavorites{Owner=owner};
        try
        {
            if(!RecordStore.Exists(path))return empty;
            var loaded=RecordJson.Decode<RecordFavorites>(AtomicFileStore.ReadUtf8(File.ReadAllBytes(path)));
            if(loaded.Format!=CurrentFormat)throw new InvalidDataException("Unsupported favorite format.");
            if(loaded.Owner!=owner||loaded.Records==null||loaded.Battles==null||
                loaded.Records.Any(id=>!ValidId(id))||loaded.Battles.Any(p=>!ValidId(p.Key)||p.Value==null||p.Value.Any(id=>!ValidId(id))))
                throw new InvalidDataException("Invalid favorite index.");
            var clean=new RecordFavorites{Owner=owner};
            if(loaded.Records!=null)foreach(string id in loaded.Records)
                if(ValidId(id)&&!clean.Records.Contains(id))clean.Records.Add(id);
            if(loaded.Battles!=null)foreach(var pair in loaded.Battles)
            {
                if(!ValidId(pair.Key))continue;
                var battles=new List<string>();
                if(pair.Value!=null)foreach(string battle in pair.Value)
                    if(ValidId(battle)&&!battles.Contains(battle))battles.Add(battle);
                if(battles.Count>0)clean.Battles[pair.Key]=battles;
            }
            clean.Sort();
            return clean;
        }
        catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is JsonException||ex is UnauthorizedAccessException||ex is ArgumentException||ex is NotSupportedException)
        {
            Diag.For(log,"records.favorites-unavailable")?.Write(("reason",ex.GetBaseException()));
            empty.unavailable=true;
            return empty;
        }
    }

    private void Sort()
    {
        Records.Sort(StringComparer.Ordinal);
        var battles=new Dictionary<string,List<string>>(StringComparer.Ordinal);
        foreach(var pair in Battles.OrderBy(p=>p.Key,StringComparer.Ordinal))
        {
            pair.Value.Sort(StringComparer.Ordinal);
            battles[pair.Key]=pair.Value;
        }
        Battles=battles;
    }

    internal bool IsRecordFavorite(string recordId)=>Records.Contains(recordId);
    internal bool IsBattleFavorite(string recordId,string battleId)=>Battles.TryGetValue(recordId,out var list)&&list.Contains(battleId);
    internal bool HasFavorites(string recordId)=>Records.Contains(recordId)||Battles.TryGetValue(recordId,out var list)&&list.Count>0;
    internal IReadOnlyList<string> BattlesFor(string recordId)=>Battles.TryGetValue(recordId,out var list)?list:Array.Empty<string>();

    internal bool SetRecord(string recordId,bool favorite)
    {
        if(!ValidId(recordId))throw new ArgumentException("Invalid record identity.");
        bool changed;
        if(favorite){changed=!Records.Contains(recordId);if(changed)Records.Add(recordId);}
        else changed=Records.Remove(recordId);
        if(changed)Sort();
        return changed;
    }

    internal bool SetBattle(string recordId,string battleId,bool favorite)
    {
        if(!ValidId(recordId))throw new ArgumentException("Invalid record identity.");
        if(!ValidId(battleId))throw new ArgumentException("Invalid battle identity.");
        bool changed;
        if(favorite)
        {
            if(!Battles.TryGetValue(recordId,out var list))Battles[recordId]=list=new List<string>();
            changed=!list.Contains(battleId);
            if(changed)list.Add(battleId);
        }
        else
        {
            if(!Battles.TryGetValue(recordId,out var list))return false;
            changed=list.Remove(battleId);
            if(list.Count==0)Battles.Remove(recordId);
        }
        if(changed)Sort();
        return changed;
    }

    internal bool RemoveRecord(string recordId)
    {
        bool changed=Records.Remove(recordId);
        if(Battles.Remove(recordId))changed=true;
        return changed;
    }

    internal bool Empty=>Records.Count==0&&Battles.Count==0;

    internal void Save(string path)
    {
        RequireReadable();
        Sort();
        AtomicFileStore.Write(path,AtomicFileStore.Utf8(RecordJson.Encode(this)));
    }
}
