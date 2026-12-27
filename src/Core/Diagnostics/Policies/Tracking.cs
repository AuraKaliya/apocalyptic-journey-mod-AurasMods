using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Aura.Core.Api.Diagnostics;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Hosting.Modules;

internal sealed partial class RuntimeDiagnostics
{
    private string role = "Solo";
    private string? currentBattle, currentAdventure, latestView, tracked;
    private readonly List<string> visibleViews = new();
    private bool stopped, waiting;
    private TraceWindow window;
    private long deadline;
    private DiagnosticFilter? oneOff;
    private string[] providers = Array.Empty<string>(), categories = Array.Empty<string>(), systems = Array.Empty<string>();
    internal bool MetricsEnabled => options.Metrics;
    internal void SetRole(string value) => role = value;
    private static string[] Tags(string list)=>TraceFilters.Parse(list).Take(TraceFilters.Capacity).ToArray();
    private static bool Has(string value, string part) => value.IndexOf(part,StringComparison.OrdinalIgnoreCase)>=0;

    private void ResetTracking()
    {
        oneOff = null; tracked = null; stopped = false; waiting = false; deadline = 0;
        providers = categories = systems = Array.Empty<string>();
        traces.Clear(); repeated.Clear(); metrics.Clear();
        visibleViews.Clear(); latestView = null; window = TraceWindow.Manual;
    }
    private void AdoptTracking(JournalOptions next)
    {
        if (next.Mode == options.Mode && next.Window == options.Window && next.Providers == options.Providers &&
            next.Categories == options.Categories && next.Systems == options.Systems && next.Operation == options.Operation &&
            next.Minimum == options.Minimum && next.Owner == options.Owner) return;
        providers = Tags(next.Providers); categories = Tags(next.Categories); systems = Tags(next.Systems);
        Arm(next.Window switch { "五分钟"=>TraceWindow.FiveMinutes, "下一场战斗"=>TraceWindow.NextBattle,
            "本次冒险"=>TraceWindow.Adventure, "当前界面"=>TraceWindow.View, _=>TraceWindow.Manual },null);
    }
    private void Arm(TraceWindow kind, DiagnosticFilter? filter)
    {
        window = kind; oneOff = filter; stopped = false; waiting = kind == TraceWindow.NextBattle;
        deadline = kind == TraceWindow.FiveMinutes ? Stopwatch.GetTimestamp()+Stopwatch.Frequency*300L : 0;
        tracked = kind == TraceWindow.Adventure ? currentAdventure : kind == TraceWindow.View ? latestView : null;
        if ((kind == TraceWindow.Adventure || kind == TraceWindow.View) && tracked == null) stopped = true;
    }
    private void EndTrace()
    {
        if (stopped) return;
        stopped = true; oneOff = null; waiting = false; deadline = 0; tracked = null;
        Diag.For(Write,"diagnostics.trace-ended")?.Write(("window",window));
    }
    internal void ViewChanged(string id, bool opened)
    {
        visibleViews.Remove(id);
        if (opened) { visibleViews.Add(id); latestView = id; }
        else
        {
            if (window == TraceWindow.View && tracked == id) EndTrace();
            if (id == latestView) latestView = visibleViews.LastOrDefault();
        }
    }
    internal void ScopeChanged(ScopeChange change)
    {
        var scope = change.Scope;
        bool open = change.Kind == ScopeChangeKind.Opened;
        if (scope.Kind == ScopeKind.Battle)
        {
            if (open)
            {
                currentBattle = scope.InstanceId;
                if (waiting && !stopped) { tracked = currentBattle; waiting = false; }
            }
            else if (scope.InstanceId == currentBattle) { EndMetrics(); currentBattle = null; }
        }
        if (scope.Kind == ScopeKind.Adventure)
        {
            if (open) currentAdventure = scope.InstanceId;
            else if (scope.InstanceId == currentAdventure) currentAdventure = null;
        }
        if (!open && tracked == scope.InstanceId) EndTrace();
    }
    private void UpdateTracking()
    {
        if (deadline != 0 && Stopwatch.GetTimestamp() >= deadline) EndTrace();
        if (metrics.Count != 0 && Stopwatch.GetTimestamp() >= nextMetrics) EndMetrics();
    }
    private bool MayTrace(Definition spec,string name)
    {
        if (stopped || waiting || deadline != 0 && Stopwatch.GetTimestamp() >= deadline) return false;
        var filter = oneOff;
        if (filter != null)
            return spec.Level >= (filter.Minimum ?? Severity.Debug) && (filter.Category == null || spec.Category == filter.Category)
                && (string.IsNullOrEmpty(filter.Event) || filter.Event == name);
        bool active = options.Mode == "开发" || spec.Level >= Severity.Debug && options.Mode == "诊断" ||
            options.Minimum < Severity.Info && options.Minimum <= spec.Level;
        if(!active || categories.Length==0)return active;
        string category=spec.Category.ToString();
        foreach(string wanted in categories)if(wanted.Equals(category,StringComparison.OrdinalIgnoreCase))return true;
        return false;
    }
    private bool ProviderMatches(Definition spec,string name,string provider,string module)
    {
        bool SystemMatches(string x) => Has(spec.System,x)||Has(name,x)||Has(module,x)||
            Has(spec.SystemAlias,x);
        if(oneOff!=null)return (string.IsNullOrEmpty(oneOff.Provider)||oneOff.Provider==provider)
            && (string.IsNullOrEmpty(oneOff.System)||SystemMatches(oneOff.System));
        return (providers.Length==0||providers.Contains(provider,StringComparer.OrdinalIgnoreCase))&&
            (systems.Length==0||systems.Any(SystemMatches));
    }
    private bool TraceMatches(Definition spec,string name,string provider,string module,string op,string trace,string scope)
    {
        if ((window == TraceWindow.Adventure || window == TraceWindow.NextBattle) &&
            tracked != scope && tracked != currentBattle && tracked != currentAdventure) return false;
        if(!ProviderMatches(spec,name,provider,module))return false;
        if(oneOff!=null)return (string.IsNullOrEmpty(oneOff.Trace)||oneOff.Trace==trace)
            && (string.IsNullOrEmpty(oneOff.Operation)||oneOff.Operation==op);
        return options.Operation.Length==0 || options.Operation==op || Token(options.Operation)==op;
    }

    private static bool Includes(ScopeRef scope,DiagnosticEntry row)
    {
        if (scope.Kind==ScopeKind.Runtime) return true;
        string id = Token(scope.InstanceId);
        return row.Scope == id || scope.Kind==ScopeKind.Adventure && row.Adventure==id ||
            scope.Kind==ScopeKind.Battle && row.Battle==id;
    }
    private static bool Matches(DiagnosticEntry row, DiagnosticFilter? f) => f == null ||
        (f.Minimum == null || row.Level >= f.Minimum) && (f.Category == null || row.Category == f.Category)
        && (string.IsNullOrEmpty(f.Provider) || f.Provider == row.Provider) && (string.IsNullOrEmpty(f.System) || Has(row.System,f.System)||Has(row.SystemAlias,f.System))
        && (string.IsNullOrEmpty(f.Event) || f.Event == row.Event) && (string.IsNullOrEmpty(f.Trace) || f.Trace == row.Trace)
        && (string.IsNullOrEmpty(f.Operation) || f.Operation == row.Operation);

    private readonly Dictionary<(string Provider,string Module,string Metric,string Scope),(long Count,double Ms,long Bytes,double MaxMs)> metrics = new();
    private long nextMetrics;
    internal void Measure(string metric,long count,double ms,long bytes=0,string provider="Core",string module="",string? scope=null)
    {
        if (!MetricsEnabled || closed) return;
        var key = (provider,module,metric,scope ?? currentBattle ?? currentAdventure ?? runtimeId);
        if (metrics.Count >= 512 && !metrics.ContainsKey(key)) return;
        if (metrics.Count == 0) nextMetrics = Stopwatch.GetTimestamp()+Stopwatch.Frequency*30L;
        metrics.TryGetValue(key,out var prev);
        metrics[key] = (prev.Count+count,prev.Ms+ms,prev.Bytes+bytes,Math.Max(prev.MaxMs,ms));
    }
    private void EndMetrics()
    {
        foreach (var pair in metrics)
            Diag.For(Write,"diagnostics.metric")?.Write(("provider",pair.Key.Provider),("module",pair.Key.Module),
                ("metric",pair.Key.Metric),("scope",pair.Key.Scope),("count",pair.Value.Count),
                ("ms",pair.Value.Ms),("maxSampleMs",pair.Value.MaxMs),("bytes",pair.Value.Bytes));
        metrics.Clear();
    }
}
