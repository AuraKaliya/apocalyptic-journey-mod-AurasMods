using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Hosting.Modules
{
    internal sealed partial class RuntimeDiagnostics
    {
        private const int Capacity=768;
        private static readonly Regex Fields=new Regex(@"(?:^|\s)(event|provider|module|operation|reason|result|status|code|cause|level|severity)=([^\s]+)");
        private readonly object gate=new object();
        private readonly Queue<DiagnosticEntry> events=new Queue<DiagnosticEntry>();
        private readonly Queue<(long Id,string Json)> pending=new();
        private long gapCount;
        private readonly Dictionary<(string Provider,string Module),ModuleHealthRow> health=new Dictionary<(string,string),ModuleHealthRow>();
        private readonly string path;
        private readonly Action<string> output;
        private readonly int generation;
        private bool inventoryKnown;
        private long sequence,gapFirst,gapLast;
        private readonly string runtimeId;
        private DateTime due=DateTime.MinValue;
        private (string Path,byte[] Bytes)? retryBatch;
        private string journal="等待写入";
        internal RuntimeDiagnostics(string dataRoot,string runtime,int generation,Action<string> output)
        {
            runtimeId=runtime;this.generation=generation;this.output=output;
            detailRoot = AtomicFileStore.Resolve(dataRoot, "Diagnostics/Files");
            path=Path.Combine(dataRoot,"Core","Diagnostics",AtomicFileStore.Key(runtime).Substring(0,16)+"-"+generation.ToString(CultureInfo.InvariantCulture));
        }
        private static bool PublicKey(string value,int limit)=>value.Length>0&&value.Length<=limit&&value.All(c=>c<=127&&(char.IsLetterOrDigit(c)||c=='.'||c=='_'||c=='-'));
        internal void Write(string message)
        {
            emitting++;
            try{output(message);}catch(Exception e){lock(gate)journal="宿主日志写入失败 "+e.GetType().Name;}
            finally { emitting--; }
            var fields=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(Match match in Fields.Matches(message??""))
                if(!fields.ContainsKey(match.Groups[1].Value))fields[match.Groups[1].Value]=match.Groups[2].Value;
            string Get(string key)=>fields.TryGetValue(key,out var value)?value:"";
            string name=Get("event");if(!PublicKey(name,120))return;
            string provider=Get("provider"),rawOperation=Get("operation");
            string operation=rawOperation.Length==0?"":AtomicFileStore.Key(rawOperation).Substring(0,20);
            string result=new[]{"code","status","result","reason"}.Select(Get).FirstOrDefault(x=>x.Length>0)??"";
            if(!AllowedResult(result))result=Get("reason").Length>0?"已记录原因":"";
            lock(gate)
            {
                var row=new DiagnosticEntry(++sequence,DateTime.UtcNow,name,PublicKey(provider,100)?provider:"",operation,result);
                if(events.Count==Capacity)events.Dequeue();events.Enqueue(row);
                var severity=EventLevel(name, Get("level").Length == 0 ? Get("severity") : Get("level"), Get("reason").Length > 0);
                if (!options.Enabled || severity < options.Minimum) return;
                pending.Enqueue((row.Sequence,JsonConvert.SerializeObject(new{generation,sequence=row.Sequence,utc=row.TimeUtc,kind=name,row.Provider,row.Operation,row.Result})));
                if (options.Owner.Length > 0) PrivateEntry("Core",severity,provider,message ?? "", "");
                TrimQueue();
            }
        }
        private void TrimQueue()
        {
            while(pending.Count > options.Capacity)
            {
                long dropped = pending.Dequeue().Id;
                if(gapFirst==0)gapFirst=dropped;
                gapLast=dropped;gapCount++;journal="写盘队列已截断";
            }
            TrimPrivate();
        }
        private static bool AllowedResult(string value)=>Enum.TryParse<CoreErrorCode>(value,false,out var error)&&error.ToString()==value||
            Enum.TryParse<OperationStatus>(value,false,out var status)&&status.ToString()==value||
            value=="DuplicateProvider"||value=="DependencyCycle"||value=="MissingDependency"||value=="RestartRequired";
        internal void Flush()
        {
            ObservePreferences();
            Save(false);
        }
        internal void Close()
        {
            DetachNativeLogs();
            lock (gate) options.Performance = false;
            Save(true);
        }
        private void Save(bool force)
        {
            lock(gate)
            {
                var now=DateTime.UtcNow;
                if(!force && now<due)return;
                due=now.AddMilliseconds(options.Interval);
                do
                {
                    SavePrivate();
                } while (force && (detailQueue.Any(line => !detailRetries.ContainsKey(line.Path)) ||
                    detailGaps.Keys.Any(file => !detailRetries.ContainsKey(file))));
                if(pending.Count==0&&!retryBatch.HasValue)return;
                try
                {
                    do
                    {
                        if(!retryBatch.HasValue)
                        {
                            long first=pending.Peek().Id; long last=pending.Last().Id;
                            string gap=gapFirst==0?"":JsonConvert.SerializeObject(new{generation,kind="journal-gap",from=gapFirst,through=gapLast,count=gapCount})+"\n";
                            retryBatch=(Path.Combine(path,first.ToString("D12",CultureInfo.InvariantCulture)+"-"+last.ToString("D12",CultureInfo.InvariantCulture)+".jsonl"),
                                AtomicFileStore.Utf8(gap+string.Join("\n",pending.Select(p=>p.Json))+"\n"));pending.Clear();gapFirst=gapLast=gapCount=0;
                        }
                        var batch=retryBatch.Value;
                        if(!File.Exists(batch.Path))AtomicFileStore.Write(batch.Path,batch.Bytes);
                        if(AtomicFileStore.Fingerprint(batch.Path)!=AtomicFileStore.Digest(batch.Bytes))throw new IOException("Journal readback differs.");
                        retryBatch=null;journal="已写入本机日志";
                    }while(force&&pending.Count>0);
                }
                catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException){journal="本机日志写入失败 "+ex.GetType().Name;}
            }
        }
        internal void Module(string provider,string module,ModuleHealth state,string detail="")
        {lock(gate)health[(provider,module)]=new ModuleHealthRow(provider,module,state,detail);}
        internal void Installed(string id,bool enabled)
        {
            lock(gate)
            {
                if(!enabled){Module(id,"",ModuleHealth.Disabled,"玩家已在原生 MOD 管理中停用");return;}
                if(!health.ContainsKey((id,"")))Module(id,"",ModuleHealth.Unobserved,"原生清单已启用，未声明 Core 模块状态");
            }
        }
        internal void InventoryReady(){lock(gate)inventoryKnown=true;}
        internal IRuntimeDiagnosticsApi Bind(SessionAccess access,RoundServices world)=>new Bound(this,access,world);
        private sealed class Bound:IRuntimeDiagnosticsApi
        {
            private readonly RuntimeDiagnostics log;
            private readonly SessionAccess access;
            private readonly RoundServices world;
            internal Bound(RuntimeDiagnostics log,SessionAccess access,RoundServices world){this.log=log;this.access=access;this.world=world;}
            public Result<IReadOnlyList<ModuleHealthRow>> GetHealth(ScopeRef scope,string? provider=null)
            {
                var read=access.CheckRead(scope);if(!read.IsSuccess)return Result<IReadOnlyList<ModuleHealthRow>>.Failure(read.Error);
                lock(log.gate)
                {
                    var rows=log.health.Values.Where(x=>provider==null||x.Provider==provider).Concat(world.Content.DiagnosticDependencies(provider)).ToList();
                    if(rows.Count==0&&provider!=null)rows.Add(new ModuleHealthRow(provider,"",log.inventoryKnown?ModuleHealth.Missing:ModuleHealth.Unobserved,
                        log.inventoryKnown?"未在本机已查安装中发现":"原生安装清单尚未就绪"));
                    return Result<IReadOnlyList<ModuleHealthRow>>.Success(rows.OrderBy(r=>r.Provider,StringComparer.Ordinal).ThenBy(r=>r.Module,StringComparer.Ordinal).ToArray());
                }
            }
            public Result<DiagnosticPage> QueryDiagnostics(ScopeRef scope,DiagnosticCursor? after=null,string? filter=null,int limit=40)
            {
                var read=access.CheckRead(scope);if(!read.IsSuccess)return Result<DiagnosticPage>.Failure(read.Error);
                if(after!=null&&(after.Generation!=log.generation||after.Runtime!=log.runtimeId))
                    return Result<DiagnosticPage>.Failure(CoreErrorCode.StaleRevision,"日志游标属于另一段运行。");
                long cursor=after?.Sequence??0;
                if(cursor<0||limit<1||limit>128||filter?.Length>120)return Result<DiagnosticPage>.Failure(CoreErrorCode.InvalidInput,"无效的日志游标、筛选或页长。");
                lock(log.gate)
                {
                    if(cursor>log.sequence)return Result<DiagnosticPage>.Failure(CoreErrorCode.StaleRevision,"游标不属于当前运行。");
                    bool gap=log.events.Count>0&&cursor<log.events.Peek().Sequence-1;
                    var rows=log.events.Where(r=>r.Sequence>cursor&&(string.IsNullOrEmpty(filter)||r.Event.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0||
                        r.Provider.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0||r.Operation==filter)).Take(limit).ToArray();
                    return Result<DiagnosticPage>.Success(new DiagnosticPage(rows,new DiagnosticCursor(log.runtimeId,log.generation,rows.Length==limit?rows[rows.Length-1].Sequence:log.sequence),gap,string.Join(" · ",new[]{log.journal,log.privateIssue,log.preferenceIssue}.Where(s=>s.Length>0))));
                }
            }
            public Result<IReadOnlyList<ViewInspection>> InspectView(ScopeRef scope)
            {
                var read=access.CheckRead(scope);if(!read.IsSuccess)return Result<IReadOnlyList<ViewInspection>>.Failure(read.Error);
                var rows=world.Views.Inspect(access,scope).Concat(world.Content.InspectNative(scope)).OrderBy(v=>v.Surface,StringComparer.Ordinal)
                    .ThenBy(v=>v.Name,StringComparer.Ordinal).ThenBy(v=>v.Binding,StringComparer.Ordinal).ToArray();
                return Result<IReadOnlyList<ViewInspection>>.Success(rows);
            }
        }
    }
}
