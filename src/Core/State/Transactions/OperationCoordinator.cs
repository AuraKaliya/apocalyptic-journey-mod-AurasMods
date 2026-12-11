using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.State.Transactions
{
    internal sealed partial class OperationCoordinator
    {
        private readonly object gate = new object();
        private readonly OperationJournal journal;
        private readonly Action<string> log;
        private readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Dictionary<string, OperationRecord> transientReceipts = new Dictionary<string, OperationRecord>(StringComparer.Ordinal);
        private readonly HashSet<SessionAccess> bound = new HashSet<SessionAccess>();
        private readonly Dictionary<string, ActionHandler> actions = new Dictionary<string, ActionHandler>(StringComparer.Ordinal);

        internal OperationCoordinator(string dataRoot, Action<string> log, Action<OperationId, int>? afterDurableWrite = null)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            journal = new OperationJournal(dataRoot, log, afterDurableWrite);
        }

        internal void RecoverAuthorized(SessionAccess access)
        {
            if (!access.IsProfileReady || !access.CheckControl().IsSuccess) return;
            lock (gate) journal.Recover(record => Owns(access, record) &&
                access.CanWrite(new OwnerRef(record.ActorKind, record.Actor), record.ActorKind == OwnerKind.Team) &&
                (record.ScopeOwnerKind != OwnerKind.Team || (access.CanRecoverShared && access.CanWrite(new OwnerRef(record.ScopeOwnerKind, record.ScopeOwner), true))) &&
                record.Steps.All(s => (s.OwnerKind == OwnerKind.Player || access.CanRecoverShared) &&
                    access.CanWrite(new OwnerRef(s.OwnerKind,s.Owner), s.OwnerKind == OwnerKind.Team)));
        }

        internal (int Active, int TransientReceipts, long PayloadBytes) CacheUsage
        {
            get { lock (gate) return (entries.Count, transientReceipts.Count, entries.Values.SelectMany(e => e.Record.Steps)
                .Concat(transientReceipts.Values.SelectMany(r => r.Steps)).Sum(s => s.Contents?.LongLength ?? 0L)); }
        }

        internal bool FilePending(string relative)
        {
            lock (gate) return journal.HasReservations(new[] {relative},string.Empty);
        }

        private sealed class Entry
        {
            internal readonly OperationRecord Record;
            internal readonly SessionAccess Owner;
            internal readonly ScopeRef Scope;
            internal readonly List<MemoryStep> Memory = new List<MemoryStep>();
            internal readonly List<Func<Result<Unit>>> FileChecks = new List<Func<Result<Unit>>>();
            internal readonly List<Action> Completed = new List<Action>();
            internal readonly List<Action> Cleanup = new List<Action>();
            internal bool Open = true;
            internal CoreError? Invalid;
            internal readonly Dictionary<string, Func<long>> Revisions = new Dictionary<string, Func<long>>(StringComparer.Ordinal);
            internal Entry(OperationRecord record, SessionAccess owner, ScopeRef scope) { Record = record; Owner = owner; Scope = scope; }
        }

        private sealed class MemoryStep
        {
            internal readonly JournalStep Receipt;
            internal readonly Func<Result<Unit>> Check;
            internal readonly Action Apply;
            internal MemoryStep(JournalStep receipt, Func<Result<Unit>> check, Action apply)
            { Receipt = receipt; Check = check; Apply = apply; }
        }

        private class Token : IStagingContext
        {
            internal readonly OperationCoordinator Coordinator;
            internal readonly Entry Entry;
            internal readonly SessionAccess Access;
            internal bool Open = true;
            public OperationId Operation => new OperationId(Entry.Record.Id);
            public ScopeRef Scope => Entry.Scope;
            internal Token(OperationCoordinator coordinator, Entry entry, SessionAccess access)
            { Coordinator = coordinator; Entry = entry; Access = access; }
        }

        private sealed class WriteToken : Token, IWriteTransaction
        {
            internal WriteToken(OperationCoordinator owner, Entry entry, SessionAccess access) : base(owner, entry, access) { }
        }

        internal IOperationApi Bind(SessionAccess access)
        {
            lock (gate) if (!bound.Add(access)) return new Api(this, access);
            RecoverAuthorized(access);
            access.OnClose(() => EndSession(access));
            access.Observe(change =>
            {
                if (change.Kind == ScopeChangeKind.Closed) EndSession(access, change.Scope);
            });
            return new Api(this, access);
        }

        private sealed class Api : IOperationApi
        {
            private readonly OperationCoordinator owner;
            private readonly SessionAccess access;
            internal Api(OperationCoordinator owner, SessionAccess access) { this.owner = owner; this.access = access; }
            public Result<OperationStart> BeginOperation(OperationRequest request) => owner.Begin(access, request);
            public Result<LocalActionRegistration> RegisterLocalAction<T>(LocalActionSpec spec, Func<IStagingContext, ActionRequest<T>, Result<Unit>> stage) =>
                owner.Register(access, spec, stage);
            public Result<Unit> UnregisterLocalAction(LocalActionRegistration registration) => owner.Unregister(access, registration);
            public Result<OperationId> SubmitAction<T>(ActionRequest<T> request) => owner.Submit(access, request);
            public Result<Receipt> GetOperationResult(OperationId operation) => owner.Get(access, operation);
            public Result<Receipt> Commit(IWriteTransaction transaction) => owner.Commit(access, transaction);
            public Result<Receipt> Cancel(IWriteTransaction transaction, CancelReason reason) => owner.Cancel(access, transaction, reason);
        }

        private Result<OperationStart> Begin(SessionAccess access, OperationRequest request, bool hostChild = false)
        {
            var control = access.CheckControl();
            if (!control.IsSuccess) return Result<OperationStart>.Failure(control.Error);
            if (request == null || string.IsNullOrWhiteSpace(request.IntentId) || string.IsNullOrWhiteSpace(request.Kind)
                || string.IsNullOrWhiteSpace(request.Actor.Id) || string.IsNullOrWhiteSpace(request.Scope.InstanceId))
                return Result<OperationStart>.Failure(CoreErrorCode.InvalidInput, "Intent, actor, kind and scope are required.");
            if (!access.CanWrite(request.Actor, request.Actor.Kind == OwnerKind.Team))
                return Result<OperationStart>.Failure(CoreErrorCode.NotAuthorized, "The session cannot act as the requested owner.");
            if (request.ExpectedRevisions.Any(r => string.IsNullOrWhiteSpace(r.Key) || r.Value < 0))
                return Result<OperationStart>.Failure(CoreErrorCode.InvalidInput, "Invalid expected revision.");
            try
            {
                string id = OperationJournal.Identify(request);
                string hash = OperationJournal.Fingerprint(access.Provider.Value, hostChild ? "" : access.Module.Value, request);
                lock (gate)
                {
                    OperationRecord? previous;
                    try { previous = Lookup(id); }
                    catch (Exception ex) when (ex is JsonException || ex is InvalidDataException)
                    { return Result<OperationStart>.Failure(CoreErrorCode.NeedsReconciliation, "Cannot read the original operation: " + ex.Message); }
                    if (previous != null)
                    {
                        bool mayReplay = hostChild && previous.HostChild && previous.Provider == access.Provider.Value &&
                            previous.Parent == request.Parent?.Value && access.CanRead(new OwnerRef(previous.ActorKind,previous.Actor));
                        if (!mayReplay && !Owns(access, previous)) return Result<OperationStart>.Failure(CoreErrorCode.NotAuthorized, "Intent belongs to another module.");
                        if (previous.Fingerprint != hash) return Result<OperationStart>.Failure(CoreErrorCode.Conflict, "This intent already has another request: " + id);
                        Diag.For(log,"operation.reused")?.Write(("operation",id),("provider",previous.Provider),
                            ("module",previous.Module),("scope",request.Scope.InstanceId),("status",previous.Status));
                        return Result<OperationStart>.Success(new OperationStart(new OperationId(id), null));
                    }
                    var write = access.CheckWrite(request.Scope);
                    if (!write.IsSuccess) return Result<OperationStart>.Failure(write.Error);
                    if (request.Scope.Owner.Kind == OwnerKind.Team && !access.CanWrite(request.Scope.Owner, true))
                        return Result<OperationStart>.Failure(CoreErrorCode.NotAuthorized, "Only the authority may write this shared scope.");
                    if (request.Parent.HasValue)
                    {
                        var parent = Lookup(request.Parent.Value.Value);
                        if (parent == null || parent.Status != OperationStatus.Committed)
                            return Result<OperationStart>.Failure(CoreErrorCode.InvalidInput, "A child operation requires a committed parent.");
                        if (!hostChild && !Owns(access, parent))
                            return Result<OperationStart>.Failure(CoreErrorCode.NotAuthorized, "Parent belongs to another caller.");
                    }
                    var record = new OperationRecord
                    {
                        Id = id, Parent = request.Parent?.Value, HostChild = hostChild, Actor = request.Actor.Id, ActorKind = request.Actor.Kind,
                        Provider = access.Provider.Value, Module = access.Module.Value, Scope = OperationJournal.ScopeKey(request.Scope),
                        Intent = request.IntentId, Kind = request.Kind, Fingerprint = hash,
                        ScopeOwner = request.Scope.Owner.Id, ScopeOwnerKind = request.Scope.Owner.Kind
                    };
                    foreach (var item in request.ExpectedRevisions) record.ExpectedRevisions.Add(item.Key, item.Value);
                    var entry = new Entry(record, access, request.Scope);
                    entries.Add(id, entry);
                    Diag.For(log, "operation.accepted")?.Write(
                        ("operation", id), ("parent", record.Parent), ("provider", record.Provider),
                        ("scope", request.Scope.InstanceId), ("scopeKind",request.Scope.Kind), ("module",record.Module), ("actor",record.Actor), ("kind",record.Kind));
                    return Result<OperationStart>.Success(new OperationStart(new OperationId(id), new WriteToken(this, entry, access)));
                }
            }
            catch (Exception ex) when (ex is JsonException || ex is InvalidDataException || ex is ArgumentException)
            { return Result<OperationStart>.Failure(CoreErrorCode.InvalidInput, ex.Message); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            { return Result<OperationStart>.Failure(CoreErrorCode.NeedsReconciliation, ex.Message); }
        }

        private static bool Owns(SessionAccess access, OperationRecord record) =>
            access.Provider.Value == record.Provider && access.Module.Value == record.Module &&
            access.CanRead(new OwnerRef(record.ActorKind, record.Actor));

        private OperationRecord? Lookup(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            if (entries.TryGetValue(id, out var entry)) return entry.Record;
            if (transientReceipts.TryGetValue(id, out var transient)) return transient;
            return journal.Read(id);
        }

        private Result<Receipt> Get(SessionAccess access, OperationId id)
        {
            var health = access.CheckRead(access.Runtime);
            if (!health.IsSuccess) return Result<Receipt>.Failure(health.Error);
            lock (gate)
            {
                try
                {
                    var record = Lookup(id.Value);
                    if (record == null) return Result<Receipt>.Failure(CoreErrorCode.SourceUnavailable, "Unknown operation: " + id);
                    if (!Owns(access, record)) return Result<Receipt>.Failure(CoreErrorCode.NotAuthorized, "Operation belongs to another caller.");
                    return Result<Receipt>.Success(record.ToReceipt());
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException)
                { return Result<Receipt>.Failure(CoreErrorCode.NeedsReconciliation, ex.Message); }
            }
        }

        internal Result<ScopeRef> ValidateStaging(SessionAccess access, IStagingContext write)
        {
            var guard = ExecutionGuard.CheckStaging(access, write);
            if (!guard.IsSuccess) return Result<ScopeRef>.Failure(guard.Error);
            lock (gate)
            {
                if (!(write is Token token) || token.Coordinator != this || token.Access != access)
                    return Result<ScopeRef>.Failure(CoreErrorCode.NotAuthorized, "This staging handle does not belong to the caller.");
                if (!token.Open || !token.Entry.Open)
                    return Result<ScopeRef>.Failure(CoreErrorCode.ScopeClosed, "This staging window has ended.");
                var scope = access.CheckRead(token.Scope);
                if (!scope.IsSuccess) return Result<ScopeRef>.Failure(scope.Error);
                return Result<ScopeRef>.Success(token.Scope);
            }
        }

        internal Result<IStagingContext> CreateStaging(IWriteTransaction transaction, SessionAccess contributor)
        {
            lock (gate)
            {
                if (!(transaction is WriteToken token) || token.Coordinator != this || !token.Open || !token.Entry.Open)
                    return Result<IStagingContext>.Failure(CoreErrorCode.ScopeClosed, "Transaction is no longer active.");
                var scope = contributor.CheckRead(token.Scope);
                if (!scope.IsSuccess) return Result<IStagingContext>.Failure(scope.Error);
                return Result<IStagingContext>.Success(new Token(this, token.Entry, contributor));
            }
        }

        internal void CloseStaging(IStagingContext staging)
        {
            lock (gate) { if (staging is Token token && !(token is WriteToken) && token.Coordinator == this) token.Open = false; }
        }

        internal Result<StepId> StageMemory(SessionAccess access, IStagingContext write, string target, Func<Result<Unit>> validate,
            Action apply, Action? afterCommit = null, Action? onFinish = null, Func<long>? currentRevision = null)
        {
            lock (gate)
            {
                var check = ValidateStaging(access, write);
                if (!check.IsSuccess) return Result<StepId>.Failure(check.Error);
                var entry = ((Token)write).Entry;
                if (validate == null || apply == null || string.IsNullOrWhiteSpace(target))
                    return Result<StepId>.Failure(CoreErrorCode.InvalidInput, "A memory step requires a target, validation and apply action.");
                if (entry.Record.Steps.Any(s => s.Target == target)) return Result<StepId>.Failure(CoreErrorCode.Conflict, "Target already staged: " + target);
                if (entry.Record.Steps.Any(s => s.Contents != null))
                    return Unsupported(entry);
                var step = AddStep(entry, target, afterCommit, onFinish);
                if (currentRevision != null) entry.Revisions.Add(target, currentRevision);
                entry.Memory.Add(new MemoryStep(step, validate, apply));
                return Result<StepId>.Success(new StepId(step.Step));
            }
        }

        internal Result<StepId> StageFile(SessionAccess access, IStagingContext write, string relative, string expectedHash, byte[] bytes,
            SystemFileId file, long beforeRevision, long afterRevision, Func<long> currentRevision, Func<Result<Unit>> validate, Action onCommit, Action onFinish)
        {
            lock (gate)
            {
                var check = ValidateStaging(access, write);
                if (!check.IsSuccess) return Result<StepId>.Failure(check.Error);
                var entry = ((Token)write).Entry;
                if (entry.Memory.Count > 0) return Unsupported(entry);
                if (entry.Record.Steps.Any(s => s.Target == relative))
                    return Result<StepId>.Failure(CoreErrorCode.Conflict, "Document already staged for this operation.");
                var step = AddStep(entry, relative, onCommit, onFinish);
                step.Before = expectedHash;
                step.After = AtomicFileStore.Digest(bytes);
                step.Contents = bytes;
                step.ObjectId = OperationTargets.File(access.Provider, file);
                step.Provider = access.Provider.Value;
                step.FileKind = file.Kind;
                step.Document = file.Document;
                step.Owner = file.Owner.Id;
                step.OwnerKind = file.Owner.Kind;
                entry.Revisions.Add(step.ObjectId, currentRevision);
                step.BeforeRevision = beforeRevision;
                step.AfterRevision = afterRevision;
                entry.FileChecks.Add(validate);
                return Result<StepId>.Success(new StepId(step.Step));
            }
        }

        private static Result<StepId> Unsupported(Entry entry)
        {
            entry.Invalid = new CoreError(CoreErrorCode.UnsupportedBoundary, "A volatile mutation cannot join a recoverable file transaction.");
            return Result<StepId>.Failure(entry.Invalid);
        }

        private static JournalStep AddStep(Entry entry, string target, Action? afterCommit, Action? onFinish)
        {
            var step = new JournalStep { Step = entry.Record.Id + "/" + entry.Record.Steps.Count, Target = target };
            entry.Record.Steps.Add(step);
            if (afterCommit != null) entry.Completed.Add(afterCommit);
            if (onFinish != null) entry.Cleanup.Add(onFinish);
            return step;
        }
    }
}
