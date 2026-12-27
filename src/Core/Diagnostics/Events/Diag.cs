global using Aura.Core.Diagnostics;
global using Severity = Aura.Core.Api.Diagnostics.LogLevel;
using System;
using System.Linq;
using Aura.Core.Api.Diagnostics;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Diagnostics;

// A nullable value-type receiver keeps disabled field expressions off the call path.
// Existing host callbacks remain a text-only compatibility boundary for standalone consumers.
internal static class Diag
{
    internal static Emitter? For(Action<string>? sink, string name)
    {
        if (sink == null) return null;
        var target = sink.Target as RuntimeDiagnostics;
        if (target != null && !target.Wants(name)) return null;
        return new Emitter(sink, target, name);
    }
    internal readonly struct Emitter
    {
        private readonly Action<string> sink;
        private readonly RuntimeDiagnostics? target;
        private readonly string name;
        internal Emitter(Action<string> sink, RuntimeDiagnostics? target, string name)
        { this.sink = sink; this.target = target; this.name = name; }
        internal void Write(params (string Key, object? Value)[] fields)
        {
            try
            {
                if (target != null) target.Capture(name, fields);
                else sink(Text(name, fields));
            }
            catch (Exception) { /* A diagnostic failure cannot change a game result. */ }
        }
    }
    internal static string Text(string name, (string Key, object? Value)[] fields) =>
        ("event=" + name + string.Concat(fields.Select(f => " " + f.Key + "=" +
            (f.Value is Exception ex ? ex.Message : f.Value)))).Replace("\r", "\\r").Replace("\n", "\\n");
    internal static RuntimeDiagnostics? Owner(Action<string>? sink) => sink?.Target as RuntimeDiagnostics;

    // Do not allocate a timer, infer a player identity or format a message on the frame thread.
    internal static Sample Time(Action<string>? sink,string metric)=>
        Owner(sink) is {MetricsEnabled:true} owner?new Sample(owner,metric):default;
    internal readonly struct Sample : IDisposable
    {
        private readonly RuntimeDiagnostics? owner;
        private readonly string metric;
        private readonly long start;
        internal Sample(RuntimeDiagnostics owner,string metric)
        {this.owner=owner;this.metric=metric;start=System.Diagnostics.Stopwatch.GetTimestamp();}
        public void Dispose()=>owner?.Measure(metric,1,Hosting.FrameWork.Elapsed(start));
    }
}

internal readonly struct Definition
{
    internal readonly LogCategory Category;
    internal readonly Severity Level;
    internal readonly string System;
    internal readonly bool Aggregate;
    internal readonly string SystemAlias;
    internal Definition(LogCategory category, Severity level, string system, bool aggregate = false, string alias = "")
    { Category = category; Level = level; System = system; Aggregate = aggregate; SystemAlias=alias; }
}
