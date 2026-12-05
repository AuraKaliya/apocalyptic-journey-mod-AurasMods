using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private sealed partial class Api : IHistoricalAdventureJournalApi
    {
        public Result<HistoricalJournalPage<HistoricalAdventure>> ListHistoricalAdventures(int skip=0,int count=12)=>
            Query(owner=>OriginalJournal.List(owner,skip,count));

        public Result<HistoricalJournalPage<HistoricalJournalLine>> ReadHistoricalEvents(string recordId,int skip=0,int count=12)=>
            Query(owner=>OriginalJournal.Lines(owner,recordId,false,skip,count));

        public Result<HistoricalJournalPage<HistoricalJournalLine>> ReadHistoricalSnapshots(string recordId,int skip=0,int count=4)=>
            Query(owner=>OriginalJournal.Lines(owner,recordId,true,skip,count));
    }
}

internal static class OriginalJournal
{
    private const string Header="adventure_archives";
    private const string Events="adventure_archive_events";
    private const string Snapshots="adventure_archive_snapshots";
    private const string Owner="perspective_player_id";
    private static readonly JsonLoadSettings Strict=new(){DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error};

    private static ReadOnlySqlite Open(string owner,int skip,int count)
    {
        if(string.IsNullOrWhiteSpace(owner)||owner=="single-player")throw new InvalidOperationException("原档需要可核实的本人身份。");
        if(skip<0 || count<1 || count>32)throw new ArgumentException("旧历程每页可读 1 到 32 项，起点须为非负数。");
        string folder=LegacyRecordPaths.OriginalDirectory(UnityEngine.Application.dataPath);
        string path=AtomicFileStore.Resolve(folder,"MatchRecords.sqlite3");
        if(!File.Exists(path))throw new FileNotFoundException("尚未找到旧版冒险历程数据库。");
        return new ReadOnlySqlite(path);
    }

    private static HashSet<string> Fields(ReadOnlySqlite db,string table)
    {
        var names=new HashSet<string>(StringComparer.Ordinal);
        using var q=db.Query("SELECT name FROM pragma_table_info(?)",table);
        while(q.Next())names.Add(q.Text(0,160));
        return names;
    }

    private static string Column(HashSet<string> fields,string column,string fallback="''")=>fields.Contains(column)?column:fallback;
    private static HistoricalJournalPage<T> Page<T>(List<T> items,int count,string notice="")=>new(){
        Items=items.Take(count).ToArray(),HasMore=items.Count>count,Notice=notice};

    internal static HistoricalJournalPage<HistoricalAdventure> List(string owner,int skip,int count)
    {
        using var db=Open(owner,skip,count);
        var items=new List<HistoricalAdventure>();
        var fields=Fields(db,Header);
        if(!fields.Contains(Owner))return Page(items,count,fields.Count==0?"原库没有冒险历程表。":"原库缺少记录者身份，无法核实这些记录归谁。");
        // All column names here originate in the original on-disk schema. Only values are bound.
        string sql="SELECT adventure_id,started_utc,COALESCE(NULLIF("+Column(fields,"role_name")+",''),role_id),"+
            "COALESCE(NULLIF("+Column(fields,"mode_name")+",''),mode_id),result,latest_stage,status,"+
            Column(fields,"schema_version","1")+","+Column(fields,"elapsed_ms","-1")+","+Column(fields,"duration_state")+
            " FROM adventure_archives WHERE perspective_player_id=? ORDER BY started_utc DESC,adventure_id LIMIT ? OFFSET ?";
        using var q=db.Query(sql,owner,count+1,skip);
        while(q.Next())
        {
            long schema=q.Integer(7),duration=q.Integer(8);
            string evidence=q.Text(9,40);
            var item=new HistoricalAdventure{Id=q.Text(0,512),StartedUtc=q.Text(1,128),Role=q.Text(2,512),Mode=q.Text(3,512),
                Result=q.Text(4,1024),Stage=q.Text(5,512),Status=q.Text(6,128),Schema=checked((int)schema)};
            if(schema==4 && duration>=0 && duration<=TimeSpan.MaxValue.Ticks/TimeSpan.TicksPerMillisecond && evidence is "recorded" or "partial")
            {item.PlayedMilliseconds=duration;item.PartialDuration=evidence=="partial";}
            items.Add(item);
        }
        return Page(items,count);
    }

    internal static HistoricalJournalPage<HistoricalJournalLine> Lines(string owner,string id,bool snapshots,int skip,int count)
    {
        using var db=Open(owner,skip,count);
        if(string.IsNullOrWhiteSpace(id)||id.Length>512)throw new ArgumentException("旧历程身份无效。");
        var fields=Fields(db,Header);
        if(!fields.Contains(Owner))throw new InvalidDataException("原库没有可核实的记录者身份。");
        using(var who=db.Query("SELECT "+Column(fields,"schema_version","1")+" FROM adventure_archives WHERE perspective_player_id=? AND adventure_id=?",owner,id))
        {
            if(!who.Next())throw new FileNotFoundException("未找到本人的这份旧历程。");
            long version=who.Integer(0);
            if(version<1||version>4)throw new InvalidDataException("尚不支持旧历程结构版本 "+version+"。");
        }
        var items=new List<HistoricalJournalLine>();
        string table=snapshots?Snapshots:Events;
        var columns=Fields(db,table);
        if(columns.Count==0)return Page(items,count,snapshots?"原档没有保存资产快照表。":"原档没有保存事件表。");
        string selection=snapshots?"reason,stage,role_id,cards_json,relics_json,state_json,"+Column(columns,"blessings_json","'[]'"):
            "kind,title,detail,"+Column(columns,"payload_json","'{}'");
        using var q=db.Query("SELECT sequence,occurred_utc,"+selection+" FROM "+table+" WHERE adventure_id=? ORDER BY sequence DESC LIMIT ? OFFSET ?",id,count+1,skip);
        while(q.Next())
        {
            var row=new HistoricalJournalLine{Sequence=q.Integer(0)};
            try
            {
                row.TimeUtc=q.Text(1,128);
                if(snapshots)ReadSnapshot(q,row);
                else{row.Kind=q.Text(2,128);row.Title=q.Text(3,4096);row.Detail=q.Text(4,65536);row.PayloadJson=q.Text(5,1048576);}
            }
            catch(Exception e)when(e is InvalidDataException or JsonException or FormatException or OverflowException)
            {row.Notice="这一项的原数据无法完整读取。"+e.GetBaseException().Message;}
            items.Add(row);
        }
        return Page(items,count);
    }

    private static void ReadSnapshot(ReadOnlySqlite.Statement q,HistoricalJournalLine row)
    {
        row.Kind="Snapshot";row.Title=q.Text(2,1024);row.Detail=q.Text(3,1024)+"　"+q.Text(4,512);
        row.PayloadJson=q.Text(7,1048576);
        var notices=new List<string>();
        try
        {
            var state=JObject.Parse(row.PayloadJson,Strict);
            foreach(var field in new[]{("money","金币"),("sanity","理智"),("maximumSanity","理智上限"),("level","层数"),("nodeName","节点")})
                if(state[field.Item1] is JValue value && value.Type!=JTokenType.Null)row.Detail+="　"+field.Item2+" "+value;
        }
        catch(JsonException){notices.Add("原状态快照格式损坏。");}
        var assets=new List<HistoricalJournalItem>();
        foreach(var part in new[]{(5,"卡牌"),(6,"遗物"),(8,"祝福")})
        {
            try
            {
                var array=JArray.Parse(q.Text(part.Item1,1048576),Strict);int invalid=0;
                foreach(var token in array)
                {
                    var objectItem=token as JObject;
                    string? id=token.Type==JTokenType.String?(string?)token:objectItem?["id"]?.Type==JTokenType.String?(string?)objectItem["id"]:null;
                    var amount=objectItem?["count"];
                    int quantity=1;
                    if(string.IsNullOrWhiteSpace(id) || amount!=null && (amount.Type!=JTokenType.Integer || !int.TryParse(amount.ToString(),out quantity) || quantity<1))
                    {invalid++;continue;}
                    assets.Add(new HistoricalJournalItem{Definition=id!,Count=quantity,
                        Name=objectItem?.Value<string>("displayName")??"",Container=objectItem?.Value<string>("zone")??part.Item2,Provider=objectItem?.Value<string>("ownerModId")??""});
                }
                if(invalid!=0)notices.Add(part.Item2+"有 "+invalid+" 项缺少可读身份或数量。");
            }
            catch(Exception e)when(e is JsonException or InvalidDataException or InvalidCastException or FormatException){notices.Add(part.Item2+"快照格式损坏。");}
        }
        row.Inventory=assets;row.Notice=string.Join(" ",notices);
    }
}
