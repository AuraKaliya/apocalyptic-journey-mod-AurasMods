using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Diagnostics;

namespace Aura.Core.Api.Hosting
{
    public enum ModuleHealth { Available, Degraded, Disabled, Missing, Rejected, Unobserved }
    public sealed class ModuleHealthRow
    {
        public string Provider {get;}
        public string Module {get;}
        public ModuleHealth State {get;}
        public string Detail {get;}
        internal ModuleHealthRow(string provider,string module,ModuleHealth state,string detail)
        {Provider=provider;Module=module;State=state;Detail=detail;}
    }
    public sealed class DiagnosticEntry
    {
        public long Sequence {get;}
        public DateTime TimeUtc {get;}
        public string Event {get;}
        public string Provider {get;}
        public string Operation {get;}
        public string Result {get;}
        public LogLevel Level { get; internal set; }
        public LogCategory Category { get; internal set; }
        public string System { get; internal set; } = "";
        internal string SystemAlias { get; set; } = "";
        public string Module { get; internal set; } = "";
        public string Trace { get; internal set; } = "";
        public string ParentOperation { get; internal set; } = "";
        public string Step { get; internal set; } = "";
        public string Scope { get; internal set; } = "";
        public string ScopeKind { get; internal set; } = "";
        public string Adventure { get; internal set; } = "";
        public string Battle { get; internal set; } = "";
        public string Role { get; internal set; } = "";
        public string Actor { get; internal set; } = "";
        public string Ticket { get; internal set; } = "";
        public string Intent { get; internal set; } = "";
        public long? Revision { get; internal set; }
        internal DiagnosticEntry(long sequence,DateTime time,string name,string provider,string operation,string result)
        {Sequence=sequence;TimeUtc=time;Event=name;Provider=provider;Operation=operation;Result=result;}
    }
    public sealed class DiagnosticCursor
    {
        public string Runtime {get;}
        public int Generation {get;}
        public long Sequence {get;}
        internal DiagnosticCursor(string runtime,int generation,long sequence){Runtime=runtime;Generation=generation;Sequence=sequence;}
    }
    public sealed class DiagnosticPage
    {
        public IReadOnlyList<DiagnosticEntry> Entries {get;}
        public DiagnosticCursor Cursor {get;}
        public bool EarlierDiscarded {get;}
        public bool HasMore {get;}
        public string JournalStatus {get;}
        internal DiagnosticPage(IReadOnlyList<DiagnosticEntry> rows,DiagnosticCursor cursor,bool lost,string journal,bool hasMore)
        {Entries=rows;Cursor=cursor;EarlierDiscarded=lost;JournalStatus=journal;HasMore=hasMore;}
    }
    public sealed class ViewInspection
    {
        public string Provider {get;}
        public string Name {get;}
        public string Surface {get;}
        public string Binding {get;}
        public long Generation {get;}
        public long SourceRevision {get;}
        internal ViewInspection(string provider,string name,string surface,string binding,long generation,long sourceRevision)
        {Provider=provider;Name=name;Surface=surface;Binding=binding;Generation=generation;SourceRevision=sourceRevision;}
    }
    /// <summary>Read-only, local diagnostics. A positive cursor resumes within this runtime generation.</summary>
    public interface IRuntimeDiagnosticsApi
    {
        Result<IReadOnlyList<ModuleHealthRow>> GetHealth(ScopeRef scope,string? provider=null);
        Result<DiagnosticPage> QueryDiagnostics(ScopeRef scope,DiagnosticCursor? after=null,string? filter=null,int limit=40);
        Result<IReadOnlyList<ViewInspection>> InspectView(ScopeRef scope);
    }
}
