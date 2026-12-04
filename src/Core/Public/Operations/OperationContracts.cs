using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Api.Operations
{
    public readonly struct OperationId : IEquatable<OperationId>
    {
        public string Value { get; }
        public OperationId(string value) => Value = value ?? throw new ArgumentNullException(nameof(value));
        public bool Equals(OperationId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object? obj) => obj is OperationId other && Equals(other);
        public override int GetHashCode() => Value?.GetHashCode() ?? 0;
        public override string ToString() => Value ?? string.Empty;
    }

    public readonly struct StepId : IEquatable<StepId>
    {
        public string Value { get; }
        public StepId(string value) => Value = value ?? throw new ArgumentNullException(nameof(value));
        public bool Equals(StepId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object? obj) => obj is StepId other && Equals(other);
        public override int GetHashCode() => Value?.GetHashCode() ?? 0;
        public override string ToString() => Value ?? string.Empty;
    }

    public readonly struct Revision : IEquatable<Revision>
    {
        public long Value { get; }
        public Revision(long value) => Value = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        public bool Equals(Revision other) => Value == other.Value;
        public override bool Equals(object? obj) => obj is Revision other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public override string ToString() => Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    public interface IStagingContext
    {
        OperationId Operation { get; }
        ScopeRef Scope { get; }
    }

    public interface IWriteTransaction : IStagingContext { }

    public class OperationRequest
    {
        public ScopeRef Scope { get; }
        public string IntentId { get; }
        public OwnerRef Actor { get; }
        public string Kind { get; }
        public string PayloadJson { get; }
        public IReadOnlyDictionary<string, long> ExpectedRevisions { get; }
        public OperationId? Parent { get; }

        public OperationRequest(ScopeRef scope, string intentId, OwnerRef actor, string kind, string payloadJson = "{}",
            IReadOnlyDictionary<string, long>? expectedRevisions = null, OperationId? parent = null)
        {
            Scope = scope;
            IntentId = intentId;
            Actor = actor;
            Kind = kind;
            PayloadJson = payloadJson;
            var revisions = new SortedDictionary<string, long>(StringComparer.Ordinal);
            if (expectedRevisions != null)
                foreach (var revision in expectedRevisions) revisions.Add(revision.Key, revision.Value);
            ExpectedRevisions = new ReadOnlyDictionary<string, long>(revisions);
            Parent = parent;
        }
    }

    public sealed class ActionRequest<TPayload>
    {
        public ScopeRef Scope { get; }
        public string IntentId { get; }
        public OwnerRef Actor { get; }
        public string Kind { get; }
        public TPayload Payload { get; }
        public int Version { get; }
        public string? Target { get; }
        public IReadOnlyDictionary<string, long>? ExpectedRevisions { get; }

        public ActionRequest(ScopeRef scope, string intentId, OwnerRef actor, string kind, TPayload payload,
            IReadOnlyDictionary<string, long>? expectedRevisions = null, int version = 1, string? target = null)
        {
            Scope = scope;
            IntentId = intentId;
            Actor = actor;
            Kind = kind;
            Payload = payload;
            Version = version;
            Target = target;
            ExpectedRevisions = expectedRevisions == null ? null :
                new OperationRequest(scope, intentId, actor, kind, "{}", expectedRevisions).ExpectedRevisions;
        }
    }

    public sealed class OperationStart
    {
        public OperationId Operation { get; }
        public IWriteTransaction? Transaction { get; }
        public bool IsNew => Transaction != null;
        public OperationStart(OperationId operation, IWriteTransaction? transaction)
        {
            Operation = operation;
            Transaction = transaction;
        }
    }

    public enum OperationStatus { Accepted, Committed, Rejected, Cancelled, NeedsReconciliation }
    public enum CancelReason { Requested, ScopeEnded, PrerequisiteLost }

    public sealed class StepReceipt
    {
        public StepId Step { get; }
        public string Target { get; }
        public string Before { get; }
        public string After { get; }
        public bool Applied { get; }
        public string ObjectId { get; }
        public long? BeforeRevision { get; }
        public long? AfterRevision { get; }
        public StepReceipt(StepId step, string target, string before, string after, bool applied,
            string? objectId = null, long? beforeRevision = null, long? afterRevision = null)
        {
            Step = step;
            Target = target;
            Before = before;
            After = after;
            Applied = applied;
            ObjectId = objectId ?? target;
            BeforeRevision = beforeRevision;
            AfterRevision = afterRevision;
        }
    }

    public sealed class Receipt
    {
        public OperationId Operation { get; }
        public OperationId? Parent { get; }
        public OperationStatus Status { get; }
        public string Reason { get; }
        public IReadOnlyList<StepReceipt> Steps { get; }
        public Receipt(OperationId operation, OperationId? parent, OperationStatus status, string reason, IEnumerable<StepReceipt> steps)
        {
            Operation = operation;
            Parent = parent;
            Status = status;
            Reason = reason;
            Steps = new List<StepReceipt>(steps).AsReadOnly();
        }
    }

    public interface IOperationApi
    {
        Result<LocalActionRegistration> RegisterLocalAction<TPayload>(LocalActionSpec declaration, Func<IStagingContext, ActionRequest<TPayload>, Result<Unit>> stage);
        Result<Unit> UnregisterLocalAction(LocalActionRegistration registration);
        Result<OperationStart> BeginOperation(OperationRequest request);
        Result<OperationId> SubmitAction<TPayload>(ActionRequest<TPayload> request);
        Result<Receipt> GetOperationResult(OperationId operation);
        Result<Receipt> Commit(IWriteTransaction transaction);
        Result<Receipt> Cancel(IWriteTransaction transaction, CancelReason reason);
    }
}
