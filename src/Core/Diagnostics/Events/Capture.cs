using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Aura.Core.Api.Diagnostics;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;

namespace Aura.Core.Hosting.Modules;

internal sealed partial class RuntimeDiagnostics
{
    private readonly Dictionary<string, string> traces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Repeat> repeated = new(StringComparer.Ordinal);
    private sealed class Repeat
    {
        internal DateTime Until;
        internal int Suppressed;
        internal LogVisibility Visibility;
        internal Severity Level;
        internal string Name = "", Provider = "", Object = "";
    }
    private static readonly Regex Secrets = new(
        @"(?i)(?:[a-z]:[\\/]|[/\\]{2}|/(?:home|users|tmp)/)[^\r\n]*|\b\d{15,}\b|(?:password|nonce|token|payload|credential|authorization|steamid|secret)\s*[:=]\s*[^\r\n]*",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(25));
    private static string Clean(string? text, int length = 384)
    {
        if (string.IsNullOrEmpty(text)) return "";
        string s = text.Length > length ? text.Substring(0, length) : text;
        if(s.IndexOf('{')>=0)return "[structured content omitted]";
        try { return Secrets.Replace(s, "[redacted]").Replace('\r',' ').Replace('\n',' '); }
        catch (RegexMatchTimeoutException) { return "[redacted]"; }
    }
    private static bool Identifier(string? value, int limit = 96) => !string.IsNullOrEmpty(value) && value.Length <= limit &&
        value.All(c => c <= 127 && (char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-' || c == '/')) &&
        !value.Contains("..") && !value.StartsWith("/", StringComparison.Ordinal);
    private static string SafeTag(string? tag) => Identifier(tag) ? Clean(tag) : "";
    internal static string Token(string? id) => string.IsNullOrEmpty(id) ? "" : AtomicFileStore.Key(id).Substring(0, 20);
    private static string Value(object? x) => x is Exception ex ? ex.GetType().Name : x?.ToString() ?? "";
    private static object? SafeValue(string key, object? value)
    {
        if (value == null) return null;
        if (value is Exception ex) return ex.GetType().Name;
        if (value is Revision rev) return rev.Value;
        if (value is Enum) return value.ToString();
        if (key is "binding" && value is string lease) return Token(lease);
        if (key is "inputTrace" or "window" or "batch" or "player" or "owner" or "actor" or "member" or "receiver" or "sender" or "client" or "room" or "host"
            or "target" or "path" or "root" or "save" or "ticket" or "intent" or "trace" or "scope" or "adventure"
            or "battle" or "operation" or "parent" or "parentStep" or "step" or "run" or "instance" or "executor" or "unit"
            or "key" or "original" or "user" or "token" or "document" or "sourcePlayer" or "order") return Token(Value(value));
        if (value is bool or int or long or short or byte or uint or ulong or ushort or sbyte or decimal) return value;
        if (value is double d) return double.IsFinite(d) ? d : 0;
        if (value is float f) return float.IsFinite(f) ? f : 0;
        string text = Value(value);
        if (key is "metrics" or "writerSession") return Clean(text,4096);
        if (key is "reason" or "error" or "detail" or "message" or "exception")
        {
            string code=SafeCode(text);
            return code.Length!=0 ? code : Token(text);
        }
        if (key is "data" or "json" or "payload" or "input" or "text" or "wire" or "body" or "value" or "values") return Token(text);
        return Identifier(text, 120) ? Clean(text) : Token(text);
    }

    private string ambientTrace = "";
    internal string CurrentTrace => ambientTrace;
    internal IDisposable ResumeTrace(string value)
    {
        string old=ambientTrace;
        ambientTrace=value;
        return new ReleaseAction(()=>ambientTrace=old);
    }
    internal IDisposable Correlate(string? key)
    {
        string old = ambientTrace;
        if (!string.IsNullOrEmpty(key)) ambientTrace = Token(key);
        return new ReleaseAction(() => ambientTrace = old);
    }

    internal bool Wants(string name)
    {
        if (closed) return false;
        if (echoEvents) return true;
        var d = EventCatalog.Resolve(name);
        return d.Level >= Severity.Info || MayTrace(d, name);
    }
    internal void Capture(string name, (string Key, object? Value)[] fields,
        Definition? custom = null, LogContext? context = null, SessionAccess? access = null,
        LogVisibility visibility = LogVisibility.Public, bool hostReported = false)
    {
        if (closed) return;
        if (echoEvents && custom == null) Game(Diag.Text(name, fields));
        var spec = custom ?? EventCatalog.Resolve(name);
        if (spec.Level < Severity.Info && !MayTrace(spec, name)) return;
        string Read(string key)
        {
            foreach (var item in fields) if (item.Key == key) return Value(item.Value);
            return "";
        }
        string provider = SafeTag(access?.Provider.Value ?? Read("provider"));
        if (provider.Length == 0) provider = "Core";
        string module = SafeTag(access?.Module.Value ?? Read("module"));
        string operation = Token(context?.Operation?.Value ?? Read("operation"));
        string parent = Token(context?.Parent?.Value ?? Read("parent"));
        string step = Token(context?.Step?.Value ?? Read("step"));
        string intent = Token(Read("intent")), ticket = Token(Read("ticket"));
        string scope = context?.Scope.InstanceId ?? Read("scope");
        string kind = context?.Scope.Kind.ToString() ?? Read("scopeKind");
        if (scope.StartsWith("[",StringComparison.Ordinal))
        {
            // OperationJournal.ScopeKey is an existing canonical tuple. Never publish its owner string.
            try { var parts = Newtonsoft.Json.Linq.JArray.Parse(scope); scope = (string?)parts[1] ?? ""; kind = ((ScopeKind)(int)parts[0]!).ToString(); }
            catch (Exception) { scope = ""; }
        }
        if (kind.Length == 0 && name is "scope.opened" or "scope.closed") kind = Read("kind");
        if (scope.Length == 0) scope = currentBattle ?? currentAdventure ?? runtimeId;
        if (kind.Length == 0) kind = scope == currentBattle ? "Battle" : scope == currentAdventure ? "Adventure" : scope == runtimeId ? "Runtime" : "";
        string trace = context?.Trace ?? ambientTrace;
        if (ticket.Length > 0 && name.StartsWith("network.",StringComparison.Ordinal)) trace = ticket;
        else if (intent.Length > 0 && name.StartsWith("network.",StringComparison.Ordinal)) trace = intent;
        if (trace.Length == 0 && intent.Length > 0) trace = intent;
        if (trace.Length == 0 && Read("batch").Length > 0) trace = Token(Read("batch"));
        if (trace.Length == 0 && operation.Length > 0 && traces.TryGetValue(operation,out var known)) trace = known;
        if (trace.Length == 0 && parent.Length > 0 && traces.TryGetValue(parent,out var inherited)) trace = inherited;
        if (trace.Length == 0) trace = parent.Length != 0 ? parent : operation;
        if (operation.Length > 0 && trace.Length > 0)
        {
            if (traces.Count >= 4096) traces.Clear();
            traces[operation] = trace;
        }
        if (spec.Level < Severity.Info && !TraceMatches(spec,name,provider,module,operation,trace,scope)) return;
        string result = Read("code");
        if (result.Length == 0) result = Read("status");
        if (result.Length == 0) result = Read("result");
        if (result.Length == 0) result = Read("reason");
        string safeResult = SafeCode(result);
        string targetId = Read("id");
        if (targetId.Length == 0) targetId = Read("target");
        if (targetId.Length == 0) targetId = Read("resource");
        if (targetId.Length == 0) targetId = Read("view");
        if (targetId.Length == 0) targetId = Read("page");
        if (targetId.Length == 0) targetId = Read("registration");
        if (targetId.Length == 0) targetId = Read("key");
        if (targetId.Length == 0) targetId = operation;
        if (spec.Aggregate && Suppress(name,provider,module,scope,targetId,result,visibility,spec.Level)) return;

        if (!activated && visibility==LogVisibility.Public && spec.Level >= Severity.Error) startupErrors++;
        else if (!activated && visibility==LogVisibility.Public && spec.Level == Severity.Warning) startupWarnings++;
        var data = new Dictionary<string,object?>(StringComparer.Ordinal);
        Exception? localError = null;
        foreach (var item in fields)
        {
            data[item.Key] = SafeValue(item.Key,item.Value);
            if (item.Value is Exception ex)
            {
                data["exceptionType"] = ex.GetType().FullName;
                localError = ex;
            }
        }
        string battle = Read("battle"), adventure = Read("adventure");
        if (battle.Length == 0) battle = currentBattle ?? "";
        if (adventure.Length == 0) adventure = currentAdventure ?? "";
        string actor = Read("actor");
        if (actor.Length == 0) actor = Read("player");
        if (actor.Length == 0) actor = options.Owner;
        var row = new DiagnosticEntry(System.Threading.Interlocked.Increment(ref sequence), DateTime.UtcNow, name, provider, operation, safeResult)
        {
            Level = spec.Level, Category = spec.Category, Module = module, System = spec.System, Trace = trace,
            SystemAlias = spec.SystemAlias,
            Scope = Token(scope), ScopeKind = SafeTag(kind), ParentOperation = parent, Step = step,
            Battle = Token(battle), Adventure = Token(adventure), Actor = Token(actor), Role = role,
            Intent = intent, Ticket = ticket, Revision = context?.Revision ?? (long.TryParse(Read("revision"), out long rev) ? rev : (long?)null)
        };
        if (visibility == LogVisibility.Public)
        {
            lock (gate) { if (events.Count == Capacity) discardedThrough = events.Dequeue().Sequence; events.Enqueue(row); }
            if (!hostReported && !echoEvents && (spec.Level >= options.Game || spec.Level == Severity.Critical))
                Game("[" + spec.Level + "][" + provider + (module == "" ? "" : "/" + module) + "] event=" + name +
                    (safeResult.Length == 0 ? "" : " " + safeResult) + (operation.Length > 0 ? " operation=" + operation : ""));
        }
        bool perf = spec.Category == LogCategory.Performance;
        if (!options.Enabled || (!perf && spec.Level >= Severity.Info && spec.Level < options.Minimum)) return;
        string channel = visibility != LogVisibility.Public ? "Personal" :
            perf ? "Performance" : spec.Level < Severity.Info ? "Trace" : "Runtime";
        if (channel == "Personal" && options.PrivateFile.Length == 0) return;
        if (localError != null && options.PrivateFile.Length > 0 && options.Owner.Length > 0)
        {
            // Exception messages originate outside Core and may contain paths, private input or protocol payloads.
            bool withStack = options.Stack == "All" || options.Stack == "ErrorsOnly" && spec.Level >= Severity.Error;
            Enqueue(row.Sequence,spec.Level,"Personal",new { schema=1, generation, sequence=row.Sequence, utc=row.TimeUtc,
                source="Exception", @event=name, provider, module, trace, operation,
                type=localError.GetType().FullName, message=Clean(localError.Message),
                stack=withStack?Clean(localError.StackTrace,4096):"" });
        }
        Enqueue(row.Sequence, spec.Level, channel, new { schema = 1, generation, sequence = row.Sequence,
            utc = row.TimeUtc, level = row.Level.ToString(), category = row.Category.ToString(), provider,
            module, system = row.System, @event = name, result = row.Result,
            context = new { runtime = Token(runtimeId), scope = row.Scope, kind = row.ScopeKind,
                adventure = row.Adventure, battle = row.Battle, actor = row.Actor, role, trace, operation, parent, step,
                revision = row.Revision, intent, ticket }, data });
    }

    private static string SafeCode(string code)
    {
        if (Enum.TryParse<CoreErrorCode>(code, out var e) && e.ToString() == code ||
            Enum.TryParse<OperationStatus>(code, out var s) && s.ToString() == code) return code;
        if (code.EndsWith("Exception",StringComparison.Ordinal) && Identifier(code) ||
            code is "DuplicateProvider" or "DependencyCycle" or "MissingDependency" or "RestartRequired") return code;
        return "";
    }
    private void Game(string message)
    {
        if (emitting != 0) return;
        emitting++;
        try { output(message); }
        catch (Exception e) { journal = "宿主日志写入失败 " + e.GetType().Name; }
        finally { emitting--; }
    }
    private bool Suppress(string name,string provider,string module,string scope,string target,string result,LogVisibility visibility,Severity level)
    {
        string key = string.Join("|",name,provider,module,scope,target,result,visibility,level);
        var now = DateTime.UtcNow;
        if (repeated.TryGetValue(key,out var group))
        {
            if (now < group.Until) { group.Suppressed++; return true; }
            ReportRepeat(group);
        }
        if (repeated.Count >= 512) FlushRepeats(true);
        repeated[key] = new Repeat { Name = name, Provider = provider, Visibility = visibility, Level = level, Until = now.AddSeconds(10), Object = Token(target) };
        return false;
    }
    private DateTime sweepAt;
    private void FlushRepeats(bool all)
    {
        var now = DateTime.UtcNow;
        if (!all && (repeated.Count == 0 || now < sweepAt)) return;
        sweepAt = now.AddSeconds(1);
        foreach (var key in repeated.Where(p => all || p.Value.Until <= now).Select(p => p.Key).ToArray())
        {
            var group = repeated[key];
            repeated.Remove(key);
            ReportRepeat(group);
        }
    }
    private void ReportRepeat(Repeat group)
    {
        if (group.Suppressed == 0) return;
        if (group.Visibility==LogVisibility.Public && !echoEvents && group.Level >= options.Game) Game("[汇总] " + group.Name + " 重复 " + group.Suppressed + " 次");
        Capture("diagnostics.repeat", new (string,object?)[]{ ("provider",group.Provider), ("originalEvent",group.Name),
            ("object",group.Object), ("count",group.Suppressed) }, new Definition(LogCategory.Lifecycle, group.Level<Severity.Info?Severity.Info:group.Level, "Core.Diagnostics"), visibility:group.Visibility,hostReported:true);
    }
}
