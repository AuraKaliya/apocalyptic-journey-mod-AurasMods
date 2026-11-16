using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace AuraToolsExp.BattleCore;

/// <summary>Opt-in, thread-local inclusive timings. Never part of the simulated clock or state.</summary>
public sealed class RulePerformance : IDisposable
{
    [ThreadStatic] private static RulePerformance? current;
    private readonly Dictionary<string, (long Count, long Ticks)> rows = new(StringComparer.Ordinal);
    public RulePerformance() { if (current != null) throw new InvalidOperationException("A rule profiler is already active."); current = this; }
    public static Scope Measure(string name) => new(current, name);
    public IReadOnlyList<Sample> Samples => rows.Select(p => new Sample(p.Key, p.Value.Count, p.Value.Ticks * 1000d / Stopwatch.Frequency)).OrderByDescending(p => p.Milliseconds).ToArray();
    public sealed class Sample
    {
        internal Sample(string name, long count, double milliseconds) { Name = name; Count = count; Milliseconds = milliseconds; }
        public string Name { get; }
        public long Count { get; }
        public double Milliseconds { get; }
    }
    public readonly struct Scope : IDisposable
    {
        private readonly RulePerformance? owner;
        private readonly string name;
        private readonly long start;
        internal Scope(RulePerformance? owner, string name) { this.owner = owner; this.name = name; start = owner == null ? 0 : Stopwatch.GetTimestamp(); }
        public void Dispose() { if (owner == null) return; owner.rows.TryGetValue(name, out var old); owner.rows[name] = (old.Count + 1, old.Ticks + Stopwatch.GetTimestamp() - start); }
    }
    public void Dispose() { if (current == this) current = null; }
}
