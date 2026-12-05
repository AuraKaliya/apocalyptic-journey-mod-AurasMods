using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Records;
using Aura.Core.Replay.LegacyV17.Contract;
using Aura.Foundation.Storage;

namespace Aura.Core.Replay.LegacyV17;

internal sealed class V17Library
{
    private readonly string dataRoot;
    private readonly string gameData;
    private readonly Dictionary<HistoricalReplay,Func<ReplayDocumentV17>> files=new();
    internal V17Library(string dataRoot,string gameData){this.dataRoot=dataRoot;this.gameData=gameData;}
    internal HistoricalReplayList List(string player)
    {
        var work=new Dictionary<HistoricalReplay,Func<ReplayDocumentV17>>();
        var issues=new HashSet<string>(StringComparer.Ordinal);
        string native=LegacyRecordPaths.OriginalDirectory(gameData);
        var rows=new List<HistoricalReplay>();
        void Add(ReplayDocumentHeaderCoreV17 h,string root,string origin,Func<ReplayDocumentV17> read)
        {
            if(h.PerspectivePlayerId!=player)return;
            var row=new HistoricalReplay(h.RecordId,root,player,V17Original.Title(h),origin,h.GameBuildProvenance??"",h.StartedUtc??"");
            rows.Add(row);work.Add(row,read);
        }
        try
        {
            string database=AtomicFileStore.Resolve(native,"MatchRecords.sqlite3");
            if(File.Exists(database))
            {
                using var db=new ReadOnlyReplayDatabase(native);
                foreach(var item in db.Headers())try
                {
                    V17ReadCancellation.Check();
                    string id=item.Id,root=item.Root;
                    var envelope=ReplayPayloadV17.Decode<ReplayDocumentEnvelopeV17>(item.Header());
                    var h=V17Original.CheckHeader(envelope,id,root);
                    Add(h,root,"旧数据库",()=>{using var stored=new ReadOnlyReplayDatabase(native);return stored.ReadDocument(id,root,player);});
                }
                catch(Exception e)when(Recoverable(e)){issues.Add("一份旧数据库记录无法验证。"+e.GetBaseException().Message);}
            }
        }
        catch(Exception e)when(Recoverable(e)){issues.Add("旧数据库不可读。"+e.GetBaseException().Message);}
        void Scan(string root,string sub,string label)
        {
            try
            {
                string folder=AtomicFileStore.Resolve(root,sub);
                if(!Directory.Exists(folder))return;
                foreach(string file in Directory.EnumerateFiles(folder,"*.aurareplay",SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        V17ReadCancellation.Check();
                        string name=Path.GetFileName(file);
                        string safe=AtomicFileStore.Resolve(root,sub+"/"+name);
                        using var package=new V17Package(safe);
                        var original=package.Header();var h=original.Document.Header;var checksum=original.DeclaredDocumentRoot;
                        Add(h,checksum,label,()=>{using var again=new V17Package(AtomicFileStore.Resolve(root,sub+"/"+name));return again.ReadDocument(player,checksum);});
                    }
                    catch(Exception e)when(Recoverable(e)){issues.Add(label+"中有原包无法验证。"+e.GetBaseException().Message);}
                }
            }
            catch(Exception e)when(Recoverable(e)){issues.Add(label+"不可读。"+e.GetBaseException().Message);}
        }
        Scan(native,"Exports","旧导出目录");Scan(native,"Imports","旧导入目录");Scan(dataRoot,"ReplayImports","当前导入目录");
        files.Clear();foreach(var p in work)files.Add(p.Key,p.Value);
        return new HistoricalReplayList(Array.AsReadOnly(rows.OrderByDescending(x=>x.CreatedUtc,StringComparer.Ordinal)
            .ThenBy(x=>x.RecordId,StringComparer.Ordinal).ThenBy(x=>x.Source,StringComparer.Ordinal).ToArray()),Array.AsReadOnly(issues.OrderBy(x=>x,StringComparer.Ordinal).ToArray()));
    }
    internal ReplayDocumentV17 Read(HistoricalReplay item,string player)
    {
        if(item==null||item.Perspective!=player||!files.TryGetValue(item,out var read))
            throw new UnauthorizedAccessException("旧回放选择已经失效或属于另一位玩家。");
        return read();
    }
    internal static bool Recoverable(Exception e)=>e is IOException or InvalidDataException or UnauthorizedAccessException or
        InvalidOperationException or ArgumentException or OverflowException or FormatException or Newtonsoft.Json.JsonException or DllNotFoundException or EntryPointNotFoundException;
}
