using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.State.Transactions
{
    internal sealed partial class OperationCoordinator
    {
        private Result<Receipt> Commit(SessionAccess access, IWriteTransaction transaction)
        {
            var control = access.CheckControl();
            if (!control.IsSuccess) return Result<Receipt>.Failure(control.Error);
            lock (gate)
            {
                if (!(transaction is WriteToken token) || token.Coordinator != this || token.Access != access)
                    return Result<Receipt>.Failure(CoreErrorCode.NotAuthorized, "Commit requires the coordinator's own write handle.");
                var entry = token.Entry;
                if (!entry.Open) return Get(access, token.Operation);
                var permission = access.CheckWrite(entry.Scope);
                if (!permission.IsSuccess) return Reject(entry, permission.Error);
                if (!access.CanWrite(new OwnerRef(entry.Record.ActorKind,entry.Record.Actor), entry.Record.ActorKind == OwnerKind.Team)
                    || (entry.Scope.Owner.Kind == OwnerKind.Team && !access.CanWrite(entry.Scope.Owner,true)))
                    return Reject(entry, new CoreError(CoreErrorCode.NotAuthorized, "Write authority changed before commit."));
                if (entry.Invalid != null) return Reject(entry, entry.Invalid);
                // Freeze the plan before callbacks, including any recursive use of the same handle.
                entry.Open = false;
                bool journalPrepared = false, memoryApplyStarted = false;
                try
                {
                    if (entry.Record.Steps.Any(s => s.Contents != null))
                    {
                        foreach (var validate in entry.FileChecks)
                        {
                            var check = validate();
                            if (!check.IsSuccess) return Reject(entry, check.Error);
                        }
                        using var writer = journal.Acquire();
                        var resident = journal.Read(entry.Record.Id);
                        if (resident != null)
                        {
                            if (resident.Fingerprint != entry.Record.Fingerprint)
                                return Reject(entry, new CoreError(CoreErrorCode.Conflict, "Persistent intent has another payload."));
                            // A process which independently staged other draft bytes must not mark them as saved.
                            if (!resident.Steps.Select(s=>(s.Target,s.After)).SequenceEqual(entry.Record.Steps.Select(s=>(s.Target,s.After))))
                                entry.Completed.Clear();
                            CopyOutcome(resident, entry.Record);
                        }
                        else
                        {
                            var revisions = CheckExpected(entry);
                            if (!revisions.IsSuccess) return Reject(entry, revisions.Error);
                            if (journal.HasReservations(entry.Record.Steps.Select(s => s.Target), entry.Record.Id))
                                return Reject(entry, new CoreError(CoreErrorCode.NeedsReconciliation, "Another unfinished operation reserves a document."));
                            if (!journal.AllAtBase(entry.Record))
                                return Reject(entry, new CoreError(CoreErrorCode.StaleRevision, "A document changed since opening."));
                            Diag.For(log,"operation.staged")?.Write(("operation",entry.Record.Id),("count",entry.Record.Steps.Count),
                                ("provider",entry.Record.Provider),("module",entry.Record.Module));
                            journal.Save(entry.Record);
                            Diag.For(log,"operation.prepared")?.Write(("operation",entry.Record.Id),("count",entry.Record.Steps.Count));
                            journalPrepared = true;
                            journal.Apply(entry.Record,() => access.IsActive && access.IsProfileReady &&
                                access.CanWrite(new OwnerRef(entry.Record.ActorKind,entry.Record.Actor),entry.Record.ActorKind==OwnerKind.Team) &&
                                entry.FileChecks.All(check=>check().IsSuccess));
                        }
                    }
                    else
                    {
                        var revisions = CheckExpected(entry);
                        if (!revisions.IsSuccess) return Reject(entry, revisions.Error);
                        foreach (var step in entry.Memory)
                        {
                            var check = step.Check();
                            if (!check.IsSuccess) return Reject(entry, check.Error);
                        }
                        foreach (var step in entry.Memory)
                        {
                            memoryApplyStarted = true;
                            step.Apply();
                            step.Receipt.Applied = true;
                        }
                        entry.Record.Status = OperationStatus.Committed;
                    }
                }
                catch (Exception ex)
                {
                    if (!journalPrepared && !memoryApplyStarted)
                        return Reject(entry, new CoreError(CoreErrorCode.Conflict, ex.GetBaseException().Message));
                    entry.Record.Status = OperationStatus.NeedsReconciliation;
                    entry.Record.Reason = ex.GetBaseException().Message;
                }
                return Finish(entry);
            }
        }

        private static Result<Unit> CheckExpected(Entry entry)
        {
            foreach (var expected in entry.Record.ExpectedRevisions)
            {
                if (!entry.Revisions.TryGetValue(expected.Key, out var current))
                    return Result<Unit>.Failure(new CoreError(CoreErrorCode.InvalidInput,
                        "This operation does not stage the requested revision target.", "expectedRevisions", null, new[] { expected.Key }));
                long actual = current();
                if (actual != expected.Value) return Result<Unit>.Failure(new CoreError(CoreErrorCode.StaleRevision,
                    "Expected target revision differs.", "expectedRevisions", actual, new[] { expected.Key }));
            }
            return Result<Unit>.Success(Unit.Value);
        }

        private static void CopyOutcome(OperationRecord source, OperationRecord destination)
        {
            destination.Status = source.Status;
            destination.Reason = source.Reason;
            destination.Steps = source.Steps;
            destination.Persisted = source.Persisted;
        }

        private Result<Receipt> Cancel(SessionAccess access, IWriteTransaction transaction, CancelReason reason)
        {
            var control = access.CheckControl();
            if (!control.IsSuccess) return Result<Receipt>.Failure(control.Error);
            lock (gate)
            {
                if (!(transaction is WriteToken token) || token.Coordinator != this || token.Access != access)
                    return Result<Receipt>.Failure(CoreErrorCode.NotAuthorized, "Cancel requires the coordinator's own write handle.");
                if (!token.Entry.Open) return Get(access, token.Operation);
                token.Entry.Record.Status = OperationStatus.Cancelled;
                token.Entry.Record.Reason = reason.ToString();
                return Finish(token.Entry);
            }
        }

        private void EndSession(SessionAccess access, ScopeRef? scope = null)
        {
            lock (gate)
            {
                foreach (var entry in entries.Values.Where(e => e.Open && e.Owner == access && (!scope.HasValue || scope.Value.Equals(e.Scope))).ToArray())
                {
                    entry.Record.Status = OperationStatus.Cancelled;
                    entry.Record.Reason = CancelReason.ScopeEnded.ToString();
                    Finish(entry);
                }
                if (!scope.HasValue)
                {
                    bound.Remove(access);
                    foreach (var registered in actions.ToArray())
                    {
                        registered.Value.Holders.Remove(access);
                        if (registered.Value.Holders.Count==0) actions.Remove(registered.Key);
                    }
                }
                string? scopeKey = scope.HasValue ? OperationJournal.ScopeKey(scope.Value) : null;
                foreach (var record in transientReceipts.Values.Where(r => scopeKey != null ? r.Scope == scopeKey :
                    bound.Count == 0 || (!r.HostChild && r.Provider == access.Provider.Value && r.Module == access.Module.Value)).ToArray())
                    transientReceipts.Remove(record.Id);
            }
        }

        // Preserve the original decision when a complete domain command fails during staging.
        // No native step has run. Repeated intents read this same rejected receipt.
        internal Result<Receipt> RejectStaging(SessionAccess access,IWriteTransaction transaction,CoreError error)
        {
            var control=access.CheckControl();
            if(!control.IsSuccess)return Result<Receipt>.Failure(control.Error);
            lock(gate)
            {
                if(transaction is not WriteToken token || token.Coordinator!=this || token.Access!=access)
                    return Result<Receipt>.Failure(CoreErrorCode.NotAuthorized,"Foreign transaction.");
                if(token.Entry.Open)Reject(token.Entry,error);
                return Get(access,token.Operation);
            }
        }

        private Result<Receipt> Reject(Entry entry, CoreError error)
        {
            Diag.For(log,"operation.rejected")?.Write(("operation",entry.Record.Id),("code",error.Code),
                ("provider",entry.Record.Provider),("revision",error.CurrentRevision));
            entry.Record.Status = OperationStatus.Rejected;
            entry.Record.Reason = error.Code + ": " + error.Message;
            Finish(entry);
            return Result<Receipt>.Failure(error);
        }

        private Result<Receipt> Finish(Entry entry)
        {
            entry.Open = false;
            entries.Remove(entry.Record.Id);
            foreach (var step in entry.Record.Steps) step.Contents = null;
            if (!entry.Record.Persisted) transientReceipts[entry.Record.Id] = entry.Record;
            if (entry.Record.Status == OperationStatus.Committed)
                foreach (var callback in entry.Completed.ToArray()) Notify(callback);
            foreach (var callback in entry.Cleanup.ToArray()) Notify(callback);
            entry.Completed.Clear();
            entry.Cleanup.Clear();
            entry.Memory.Clear();
            entry.FileChecks.Clear();
            entry.Revisions.Clear();
            Diag.For(log, "operation.finished")?.Write(
                ("operation",entry.Record.Id), ("parent",entry.Record.Parent), ("provider",entry.Record.Provider),
                ("module",entry.Record.Module), ("actor",entry.Record.Actor), ("kind",entry.Record.Kind),
                ("scope",entry.Scope.InstanceId), ("scopeKind",entry.Scope.Kind), ("durable",entry.Record.Persisted),
                ("status", entry.Record.Status), ("reason", entry.Record.Reason));
            return Result<Receipt>.Success(entry.Record.ToReceipt());
        }

        private void Notify(Action callback)
        {
            try { callback(); }
            catch (Exception ex) { Diag.For(log, "operation.observer-failed")?.Write(("reason", ex.GetBaseException())); }
        }

        internal Result<Receipt> RunChild(SessionAccess contributor, OperationId parent, ScopeRef scope, string stepKey, string payloadJson,
            Func<IStagingContext, Result<Unit>> handler)
        {
            if (string.IsNullOrWhiteSpace(stepKey) || handler == null)
                return Result<Receipt>.Failure(CoreErrorCode.InvalidInput, "A child step requires an identity and handler.");
            var actor = scope.Owner.Kind == OwnerKind.Player ? scope.Owner : contributor.LocalPlayer;
            var request = new OperationRequest(scope, parent.Value + "/" + contributor.Provider.Value + "/" + stepKey,
                actor, stepKey, payloadJson, parent: parent);
            var start = Begin(contributor, request, true);
            if (!start.IsSuccess) return Result<Receipt>.Failure(start.Error);
            if (!start.Value.IsNew)
            {
                // Begin verified the frozen provider/parent/step/fingerprint. Public receipt queries remain bound to the original module.
                lock (gate) return Result<Receipt>.Success(Lookup(start.Value.Operation.Value)!.ToReceipt());
            }
            return Execute(contributor, start.Value, handler);
        }

        private Result<Receipt> Execute(SessionAccess access, OperationStart start, Func<IStagingContext, Result<Unit>> handler, SessionAccess? executor = null,
            Action<CoreError>? rejected = null)
        {
            if (!start.IsNew) return Get(access, start.Operation);
            var transaction = (WriteToken)start.Transaction!;
            executor ??= access;
            var staging = CreateStaging(transaction, executor);
            if (!staging.IsSuccess)
            {
                lock (gate) return Reject(transaction.Entry, staging.Error);
            }
            Result<Unit> result;
            try
            {
                using var guard = ExecutionGuard.Restrict(executor, staging.Value);
                result = handler(staging.Value) ?? Result<Unit>.Failure(CoreErrorCode.InvalidInput, "A handler returned no result.");
            }
            catch (Exception ex) { result = Result<Unit>.Failure(CoreErrorCode.InvalidInput, ex.GetBaseException().Message); }
            finally { CloseStaging(staging.Value); }
            if (!result.IsSuccess)
            {
                lock (gate)
                {
                    Reject(transaction.Entry, result.Error);
                    rejected?.Invoke(result.Error);
                    return Result<Receipt>.Success(transaction.Entry.Record.ToReceipt());
                }
            }
            var committed = Commit(access, transaction);
            if (!committed.IsSuccess) rejected?.Invoke(committed.Error);
            return committed.IsSuccess ? committed : Get(access, start.Operation);
        }

        private sealed class ActionHandler
        {
            internal readonly Type Payload;
            internal readonly LocalActionSpec Spec;
            internal readonly LocalActionRegistration Registration;
            internal readonly Dictionary<SessionAccess,Func<IStagingContext,object,Result<Unit>>> Holders =
                new Dictionary<SessionAccess,Func<IStagingContext,object,Result<Unit>>>();
            internal ActionHandler(Type payload, LocalActionSpec spec, LocalActionRegistration registration)
            { Payload = payload; Spec = spec; Registration = registration; }
        }

        private Result<LocalActionRegistration> Register<T>(SessionAccess access, LocalActionSpec spec, Func<IStagingContext, ActionRequest<T>, Result<Unit>> stage)
        {
            var control = access.CheckControl();
            if (!control.IsSuccess) return Result<LocalActionRegistration>.Failure(control.Error);
            if (spec == null || stage == null || string.IsNullOrWhiteSpace(spec.LocalId) || spec.LocalId.Contains("/") ||
                spec.Version < 1 || string.IsNullOrWhiteSpace(spec.HandlerId) || !Enum.IsDefined(typeof(ScopeKind),spec.ScopeKind))
                return Result<LocalActionRegistration>.Failure(CoreErrorCode.InvalidInput, "Invalid local action declaration.");
            string kind = access.Provider.Value + "/" + spec.LocalId;
            lock (gate)
            {
                if (actions.TryGetValue(kind, out var old))
                {
                    if (old.Payload != typeof(T) || old.Spec.Version != spec.Version || old.Spec.ScopeKind != spec.ScopeKind ||
                        old.Spec.Target != spec.Target || old.Spec.HandlerId != spec.HandlerId)
                        return Result<LocalActionRegistration>.Failure(CoreErrorCode.Conflict, "Local action already registered with another declaration.");
                }
                else
                {
                    old = new ActionHandler(typeof(T),spec,new LocalActionRegistration(kind,spec.Version));
                    actions.Add(kind,old);
                }
                old.Holders.TryAdd(access,(write,item) => stage(write,(ActionRequest<T>)item));
                return Result<LocalActionRegistration>.Success(old.Registration);
            }
        }

        private Result<Unit> Unregister(SessionAccess access, LocalActionRegistration registration)
        {
            var control = access.CheckControl();
            if (!control.IsSuccess) return control;
            lock (gate)
            {
                if (registration == null || !actions.TryGetValue(registration.Kind,out var active) ||
                    active.Registration != registration || !active.Holders.Remove(access))
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Foreign or stale local action registration.");
                if (active.Holders.Count==0) actions.Remove(registration.Kind);
                return Result<Unit>.Success(Unit.Value);
            }
        }

        private Result<OperationId> Submit<T>(SessionAccess access, ActionRequest<T> request)
        {
            var control = access.CheckControl();
            if (!control.IsSuccess) return Result<OperationId>.Failure(control.Error);
            if (request == null || string.IsNullOrWhiteSpace(request.Kind))
                return Result<OperationId>.Failure(CoreErrorCode.InvalidInput, "Missing action.");
            string kind = request.Kind.Contains("/") ? request.Kind : access.Provider.Value + "/" + request.Kind;
            string payload;
            try
            {
                using var guard=ExecutionGuard.Restrict(access);
                payload = JsonConvert.SerializeObject(new { request.Version, request.Target, request.Payload });
            }
            catch (Exception ex) { return Result<OperationId>.Failure(CoreErrorCode.InvalidInput, ex.Message); }
            var op = new OperationRequest(request.Scope, request.IntentId, request.Actor, kind, payload, request.ExpectedRevisions);
            ActionHandler? handler;
            lock (gate)
            {
                try
                {
                    if (Lookup(OperationJournal.Identify(op)) != null)
                    {
                        var original = Begin(access,op);
                        return original.IsSuccess ? Result<OperationId>.Success(original.Value.Operation) : Result<OperationId>.Failure(original.Error);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is JsonException || ex is UnauthorizedAccessException)
                { return Result<OperationId>.Failure(CoreErrorCode.NeedsReconciliation, ex.Message); }
                actions.TryGetValue(kind, out handler);
            }
            if (handler == null) return Result<OperationId>.Failure(CoreErrorCode.CapabilityUnavailable, "Unknown local action: " + kind);
            if (handler.Payload != typeof(T) || handler.Spec.Version != request.Version)
                return Result<OperationId>.Failure(CoreErrorCode.UnsupportedVersion, "Local action payload or version differs from its declaration.");
            if (handler.Spec.ScopeKind != request.Scope.Kind || (handler.Spec.Target != null && handler.Spec.Target != request.Target))
                return Result<OperationId>.Failure(CoreErrorCode.InvalidInput, "Local action has the wrong scope or target.");
            var start = Begin(access, op);
            if (!start.IsSuccess) return Result<OperationId>.Failure(start.Error);
            var active = handler.Holders.OrderBy(h => h.Key.Module.Value,StringComparer.Ordinal).First();
            var receipt = Execute(access, start.Value, staging => active.Value(staging, request), active.Key);
            return receipt.IsSuccess ? Result<OperationId>.Success(start.Value.Operation) : Result<OperationId>.Failure(receipt.Error);
        }
    }
}
