using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Diagnostics;

/// <summary>Trace scopes are bounded. Command inclusion and exclusion use a separate policy.</summary>
public static class TraceFilters
{
    public const int Capacity=64;
    public static string[] Parse(string text)=>text.Split(new[]{',','，','|'},StringSplitOptions.RemoveEmptyEntries)
        .Select(value=>value.Trim()).Where(value=>value.Length>0).ToArray();
}

public enum LogLevel { Trace, Debug, Info, Warning, Error, Critical }
public enum LogCategory { Bootstrap, Lifecycle, Registration, Business, Data, Network, Resource, GUI, Performance }
public enum LogFieldType { Count, Number, Flag, Identifier, Code }
public enum LogVisibility { Public, Personal, Developer }
public enum TraceWindow { Manual, FiveMinutes, NextBattle, Adventure, View }

/// <summary>Identifiers are pseudonymised by Core. Code accepts only members of the declared vocabulary.</summary>
public sealed class LogField
{
    public string Name { get; }
    public LogFieldType Type { get; }
    public IReadOnlyList<string> Values { get; }
    public LogField(string name, LogFieldType type, params string[] values)
    { Name = name; Type = type; Values = Array.AsReadOnly((string[])values.Clone()); }
}

public sealed class LogEventSpec
{
    public string Id { get; }
    public string System { get; }
    public LogLevel Level { get; }
    public LogCategory Category { get; }
    public LogVisibility Visibility { get; }
    public IReadOnlyList<LogField> Fields { get; }
    public bool Aggregate { get; }
    /// <summary>Optional provider-supplied search label. It does not change the event or system ID.</summary>
    public string SystemAlias { get; private set; } = "";
    public LogEventSpec WithSystemAlias(string alias) =>
        new LogEventSpec(Id,System,Category,Level,Fields,Visibility,Aggregate){SystemAlias=alias?.Trim()??""};
    public LogEventSpec(string id, string system, LogCategory category, LogLevel level,
        IEnumerable<LogField> fields, LogVisibility visibility = LogVisibility.Public, bool aggregate = false)
    {
        Id = id; System = system; Level = level; Category = category; Visibility = visibility;
        Fields = Array.AsReadOnly(fields.ToArray()); Aggregate = aggregate;
    }
}

/// <summary>Correlations never confer access. Core binds the provider, module, owner and live scope.</summary>
public readonly struct LogContext
{
    public ScopeRef Scope { get; }
    public OperationId? Operation { get; }
    public OperationId? Parent { get; }
    public StepId? Step { get; }
    public string? Trace { get; }
    public long? Revision { get; }
    public LogContext(ScopeRef scope, OperationId? operation = null, OperationId? parent = null,
        StepId? step = null, string? trace = null, long? revision = null)
    { Scope = scope; Operation = operation; Parent = parent; Step = step; Trace = trace; Revision = revision; }
}

public interface ILoggingApi { IModuleLogger Logger { get; } }
public interface IModuleLogger
{
    bool IsEnabled(string id);
    Result<Unit> Emit(string id, LogContext context, params (string Key, object Value)[] fields);
}
public interface ILogEventRegistry
{
    /// <summary>Same provider, local id and declaration reuse one definition. Conflicting declarations fail.</summary>
    Result<Unit> Register(LogEventSpec spec);
    Result<Unit> Update(LogEventSpec spec);
    Result<Unit> Unregister(string id);
}
public interface ITraceApi
{
    /// <summary>Obtain an opaque local correlation token. Pass it through LogContext across continuations.</summary>
    Result<string> BeginTrace(ScopeRef scope);
}
public interface IPerformanceApi
{
    bool Enabled { get; }
    Result<Unit> Measure(ScopeRef scope, string metric, long count, double milliseconds, long bytes = 0);
}

public sealed class DiagnosticFilter
{
    public LogLevel? Minimum { get; set; }
    public LogCategory? Category { get; set; }
    public string? System { get; set; }
    public string? Provider { get; set; }
    public string? Event { get; set; }
    public string? Operation { get; set; }
    public string? Trace { get; set; }
}
public interface IDiagnosticQueryApi
{
    /// <summary>Only public metadata. A stale cursor fails rather than reading another generation.</summary>
    Result<DiagnosticPage> Query(ScopeRef scope, DiagnosticFilter filter, DiagnosticCursor? after = null, int limit = 40);
}
public interface IDiagnosticSettingsApi
{
    /// <summary>Local tracking only. Persistent preferences remain owned by the settings service.</summary>
    Result<Unit> StartTrace(ScopeRef scope, TraceWindow window, DiagnosticFilter filter);
    Result<Unit> StopTrace();
}
