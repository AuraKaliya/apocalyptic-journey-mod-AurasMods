using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Tactics;

// Personal diagnostic evidence, never sent to the model, the party or the public log.
// Only immutable JSON crosses to the writer. A retired request keeps its original journal.
internal sealed class DecisionJournal:IDisposable
{
    private readonly object gate=new();
    private readonly Queue<string> queue=new();
    private readonly string directory,name;
    private bool closed;
    private long sequence,bytes;
    private Task? drain;
    private volatile string fault="";
    internal string Status=>fault;
    internal readonly bool Full;
    internal readonly string Battle;
    internal DecisionJournal(string folder,string battle,bool full)
    {
        directory=folder;Battle=battle;Full=full;
        name="Battle-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N")+".jsonl";
        Record("start",0,new{schema=1,full,core=typeof(DecisionJournal).Assembly.GetName().Version?.ToString()});
    }

    // Scrub text before JSON escaping. Requests can themselves contain an encoded input object.
    private static readonly Regex secrets=new(
        @"(?i)(?:(?:api[-_]?key|authorization|password|access_token)[\\\x22'\s]*[:=][\\\x22'\s]*(?:(?:bearer|basic)\s+)?|bearer\s+|sk-)[^\s\x22',\\}]+",
        RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150));
    internal static string Redact(string text)=>secrets.Replace(text,"[已隐藏]");
    private static Newtonsoft.Json.Linq.JToken SafeContent(object value)
    {
        var data=Newtonsoft.Json.Linq.JToken.FromObject(value);
        void Clean(Newtonsoft.Json.Linq.JToken token)
        {
            if(token is Newtonsoft.Json.Linq.JValue str&&str.Value is string text)str.Value=Redact(text);
            else if(token is Newtonsoft.Json.Linq.JProperty prop&&Regex.IsMatch(prop.Name,@"^(?:api[-_]?key|authorization|password|access_token)$",RegexOptions.IgnoreCase))
                prop.Value="[已隐藏]";
            else foreach(var item in token.Children())Clean(item);
        }
        Clean(data);return data;
    }
    internal void Record(string kind,long plan,object meta,object? content=null,int request=0)
    {
        lock(gate)
        {
            if(closed||fault!="")return;
            try
            {
                var data=Full&&content!=null?SafeContent(content):null;
                bool truncated=data?.ToString(Formatting.None).Length>262144;
                var line=JsonConvert.SerializeObject(new{battle=Battle,id=++sequence,utc=DateTime.UtcNow,kind,plan,request,meta,
                    detail=truncated?null:data,truncated})+"\n";
                bytes+=Encoding.UTF8.GetByteCount(line);
                if(bytes>8*1024*1024||queue.Count>=128)
                {
                    fault="追踪容量已满，后续记录已停止。";
                    line=JsonConvert.SerializeObject(new{battle=Battle,id=sequence,kind="gap",plan,reason="capacity"})+"\n";
                }
                queue.Enqueue(line);
                if(drain==null)drain=Task.Run(Flush);
            }
            catch(Exception){fault="本场追踪记录失败，战斗仍可继续。";}
        }
    }
    private void Flush()
    {
        try
        {
            Directory.CreateDirectory(directory);
            var path=AtomicFileStore.Resolve(directory,name);
            if(!File.Exists(path))
            {
                // Only prune this writer's previous, well-formed session files for this profile.
                foreach(var old in new DirectoryInfo(directory).EnumerateFiles("Battle-*.jsonl")
                    .Where(x=>Regex.IsMatch(x.Name,@"^Battle-\d{8}-\d{6}-[a-f0-9]{32}\.jsonl$")&&
                        (x.Attributes&FileAttributes.ReparsePoint)==0).OrderByDescending(x=>x.LastWriteTimeUtc).Skip(19))
                    File.Delete(AtomicFileStore.Resolve(directory,old.Name));
            }
            while(true)
            {
                string batch;
                lock(gate)
                {
                    if(queue.Count==0){drain=null;return;}
                    batch=string.Concat(queue);queue.Clear();
                }
                File.AppendAllText(path,batch,new UTF8Encoding(false));
            }
        }
        catch(Exception){lock(gate){fault="追踪写入失败，请检查目录权限和空间。";queue.Clear();drain=null;}}
    }
    internal void Plan(TacticalPlanner planner,long version,RouteStep[] steps,string origin,string reason)
    {
        var f=planner.Frame;
        Record("plan",version,new{turn=f.Round,origin,steps=steps.Length,candidates=planner.Choices.Count,blocked=planner.Blocked.Count,
            gaps=planner.Choices.Count(m=>m.Gap!=""),unknown=f.UnknownEligibility},Full?new{
            reason,board=TacticalService.Summary(f),route=planner.DescribePath(steps),
            candidates=planner.Choices.Concat(planner.Blocked).Select(m=>new{token=planner.Alias(m),m.ActionTitle,m.Priority,m.Score,m.AgentReasons,m.Blocked,m.Gap,m.Caveat,m.Preview})}:null);
    }
    public void Dispose()
    {
        lock(gate){if(closed)return;Record("close",0,new{});closed=true;}
    }
    internal Task Completion {get{lock(gate)return drain??Task.CompletedTask;}}
}

internal sealed partial class TacticalService
{
    private string TraceDirectory=>AtomicFileStore.Resolve(root,"Traces/"+AtomicFileStore.Key(profile));
    private void SetTrace(Encounter e)
    {
        e.Trace?.Dispose();e.Trace=null;e.TraceFailure="";
        if(options is not {Advisor:true} cfg||cfg.Trace==DecisionTrace.Off)return;
        try{e.Trace=new DecisionJournal(TraceDirectory,e.TraceBattle,cfg.Trace==DecisionTrace.Full);}
        catch(Exception){e.TraceFailure="无法创建追踪文件，请检查本机目录。";}
    }
    private sealed partial class Encounter
    {
        internal DecisionJournal? Trace;
        internal string TraceFailure="";
        internal readonly string TraceBattle=Guid.NewGuid().ToString("N");
        internal int Requests,PlanRequest;
    }
    private sealed partial class Bound
    {
        public Result<Unit> OpenTraceDirectory()
        {
            var ok=Check(write:true);if(!ok.IsSuccess)return ok;
            try
            {
                string path=service.TraceDirectory;
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo{FileName=path,UseShellExecute=true,Verb="open"})?.Dispose();
                return ok;
            }
            catch(Exception){return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"无法打开本人的追踪目录。");}
        }
        public Result<Unit> ReportProblem(ScopeRef battle,string stateKey,long planVersion,AdviceIssue issue,string note)
        {
            var ok=Check(battle,true);if(!ok.IsSuccess)return ok;
            if(!Enum.IsDefined(typeof(AdviceIssue),issue)||note==null||note.Length>600)
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请检查反馈类别和说明，最多 600 字。");
            if(service.options?.Advisor!=true||service.current is not {} e||!battle.Equals(e.Battle)||
                !service.Self(simulations,e,e.Deep).IsSuccess||stateKey==""||e.LastState!=stateKey||e.PlanVersion!=planVersion)
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"建议已更新，请重新核对后标记。");
            try
            {
                var file=AtomicFileStore.Resolve(service.TraceDirectory,"Feedback-"+Guid.NewGuid().ToString("N")+".json");
                var data=new{battle=e.TraceBattle,plan=planVersion,request=e.PlanRequest,issue=issue.ToString(),
                    utc=DateTime.UtcNow,note=DecisionJournal.Redact(note.Trim()),traced=e.Trace!=null};
                TacticalProfiles.Write(file,data);
                e.Trace?.Record("feedback",planVersion,new{issue=issue.ToString()},request:e.PlanRequest);
                return ok;
            }
            catch(Exception){return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"反馈未能保存，请检查磁盘空间。");}
        }
    }
}
