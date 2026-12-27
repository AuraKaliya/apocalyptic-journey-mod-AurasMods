using System;
using Aura.Core.Api.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;

namespace Aura.Core.Hosting.Modules
{
    internal sealed partial class RuntimeDiagnostics
    {
        private const int Capacity = 768;
        private readonly object gate = new();
        private readonly Queue<DiagnosticEntry> events = new();
        private readonly Dictionary<(string Provider,string Module),ModuleHealthRow> health = new();
        private readonly Action<string> output;
        private readonly int generation;
        private readonly string runtimeId;
        private readonly bool echoEvents;
        private bool inventoryKnown, closed;
        private long sequence, discardedThrough;
        private string preferenceIssue = "";
        private volatile string journal = "等待写入";
        internal RuntimeDiagnostics(string dataRoot, string runtime, int generation, Action<string> output, bool echoEvents = false)
        {
            runtimeId = runtime;
            this.generation = generation;
            this.output = output;
            this.echoEvents = echoEvents;
            detailRoot = AtomicFileStore.Resolve(dataRoot, "Core/Diagnostics/Players");
            files = new Aura.Foundation.Logging.SessionLog(AtomicFileStore.Resolve(dataRoot, "Core/Diagnostics/Sessions"));
        }
        // Backward-compatible callback for existing consumers of Action<string>. Never forwards arbitrary text to Unity.
        internal void Write(string message)
        {
            if (echoEvents) { try { output(message); } catch { } return; }
            if (Wants("diagnostics.legacy"))
                Capture("diagnostics.legacy", new (string,object?)[] { ("message", message) });
        }
        internal void Flush()
        {
            if (closed) return;
            ObservePreferences();
            UpdateNativeCapture();
            UpdateTracking();
            FlushRepeats(false);
            DrainWarnings();
        }
        internal void Close()
        {
            if (closed) return;
            DetachNativeLogs();
            EndMetrics();
            FlushRepeats(true);
            Diag.For((Action<string>)Write, "diagnostics.shutdown")?.Write(("queued", writer?.Pending ?? 0));
            lock (gate) closed = true;
            if (writer != null && !writer.Close(1500)) journal = "日志仍在后台提交";
            DrainWarnings();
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
        private sealed partial class Bound : IRuntimeDiagnosticsApi, ILoggingApi, IModuleLogger, ILogEventRegistry, ITraceApi, IPerformanceApi, IDiagnosticQueryApi, IDiagnosticSettingsApi
        {
            private readonly RuntimeDiagnostics log;
            private readonly SessionAccess access;
            private readonly RoundServices world;
            internal Bound(RuntimeDiagnostics log,SessionAccess access,RoundServices world){this.log=log;this.access=access;this.world=world;access.OnClose(ReleaseRegistrations);}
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
                => ReadPage(scope,after,filter,limit,null);
            public Result<DiagnosticPage> Query(ScopeRef scope,DiagnosticFilter filter,DiagnosticCursor? after=null,int limit=40)
                => ReadPage(scope,after,null,limit,filter);
            private Result<DiagnosticPage> ReadPage(ScopeRef scope,DiagnosticCursor? after,string? filter,int limit,DiagnosticFilter? criteria)
            {
                var read=access.CheckRead(scope);if(!read.IsSuccess)return Result<DiagnosticPage>.Failure(read.Error);
                if(after!=null&&(after.Generation!=log.generation||after.Runtime!=log.runtimeId))
                    return Result<DiagnosticPage>.Failure(CoreErrorCode.StaleRevision,"日志游标属于另一段运行。");
                long cursor=after?.Sequence??0;
                if(cursor<0||limit<1||limit>128||filter?.Length>120)return Result<DiagnosticPage>.Failure(CoreErrorCode.InvalidInput,"无效的日志游标、筛选或页长。");
                lock(log.gate)
                {
                    if(cursor>log.sequence)return Result<DiagnosticPage>.Failure(CoreErrorCode.StaleRevision,"游标不属于当前运行。");
                    bool gap=cursor<log.discardedThrough;
                    var rows=log.events.Where(r=>r.Sequence>cursor && Matches(r,criteria) && Includes(scope,r) && (string.IsNullOrEmpty(filter)||r.Event.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0||
                        r.Provider.IndexOf(filter,StringComparison.OrdinalIgnoreCase)>=0||r.Operation==filter||r.Trace==filter||
                        r.Ticket==filter||r.Intent==filter||r.Step==filter||r.ParentOperation==filter||Has(r.Module,filter)||
                        Has(r.System,filter)||Has(r.SystemAlias,filter)||Has(r.Level.ToString(),filter)||Has(r.Category.ToString(),filter))).Take(limit+1).ToArray();
                    bool more=rows.Length>limit;
                    if(more)Array.Resize(ref rows,limit);
                    return Result<DiagnosticPage>.Success(new DiagnosticPage(rows,new DiagnosticCursor(log.runtimeId,log.generation,rows.Length==limit?rows[rows.Length-1].Sequence:log.sequence),gap,string.Join(" · ",new[]{log.journal,log.preferenceIssue}.Where(s=>s.Length>0)),more));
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
