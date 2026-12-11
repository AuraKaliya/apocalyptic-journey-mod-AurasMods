using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;

namespace Aura.Core.State.Random
{
    internal sealed class RandomStreams
    {
        private sealed class Stream
        {
            internal readonly ulong Seed;
            internal readonly int? Limit;
            internal int? Remaining;
            internal ulong Cursor;
            internal long Version;
            internal long PoolRevision;
            internal RandomCandidate[] Pool = Array.Empty<RandomCandidate>();
            internal readonly Dictionary<OperationId, (RandomDrawRequest Request, DrawReceipt Receipt)> Committed = new Dictionary<OperationId, (RandomDrawRequest, DrawReceipt)>();
            internal readonly Dictionary<OperationId, (RandomDrawRequest Request, DrawReceipt Receipt)> Pending = new Dictionary<OperationId, (RandomDrawRequest, DrawReceipt)>();
            internal Stream(ulong seed, int? uses) { Seed = seed; Limit = uses; Remaining = uses; }
        }
        private readonly Dictionary<RandomStreamRef, Stream> streams = new Dictionary<RandomStreamRef, Stream>();
        private readonly OperationCoordinator operations;
        private readonly Action<string> log;
        internal event Action<DrawReceipt>? Committed;
        internal RandomStreams(OperationCoordinator operations, Action<string> log) { this.operations = operations; this.log = log; }
        internal IRandomApi Bind(SessionAccess access) => new Service(this, access);
        internal void CloseScope(ScopeRef scope)
        {
            foreach (var key in streams.Keys.Where(s => s.Scope.Equals(scope)).ToArray()) streams.Remove(key);
        }

        private sealed class Service : IRandomApi
        {
            private readonly RandomStreams store;
            private readonly SessionAccess access;
            internal Service(RandomStreams store, SessionAccess access) { this.store = store; this.access = access; }

            public Result<RandomStreamRef> OpenStream(ScopeRef scope, OwnerRef owner, string id, ulong seed, int? uses)
            {
                var valid = access.CheckWrite(scope);
                if (!valid.IsSuccess) return Result<RandomStreamRef>.Failure(valid.Error);
                if (!access.CanWrite(owner, false)) return Result<RandomStreamRef>.Failure(CoreErrorCode.NotAuthorized, "Random stream owner is unavailable.");
                if (string.IsNullOrWhiteSpace(id) || uses < 0) return Result<RandomStreamRef>.Failure(CoreErrorCode.InvalidInput, "Invalid random stream ID or limit.");
                var key = new RandomStreamRef(access.Provider, id, scope, owner);
                if (!store.streams.TryGetValue(key, out var existing)) store.streams.Add(key, new Stream(seed, uses));
                else if (existing.Seed != seed || existing.Limit != uses)
                    return Result<RandomStreamRef>.Failure(CoreErrorCode.Conflict, "The stream already has a different seed or limit.");
                return Result<RandomStreamRef>.Success(key);
            }

            private Result<Stream> Resolve(RandomStreamRef stream, bool writable)
            {
                var valid = access.CheckRead(stream.Scope);
                if (!valid.IsSuccess) return Result<Stream>.Failure(valid.Error);
                if (!access.CanRead(stream.Owner) || (writable && (!stream.Provider.Equals(access.Provider) || !access.CanWrite(stream.Owner, false))))
                    return Result<Stream>.Failure(CoreErrorCode.NotAuthorized, "Random stream access denied.");
                return store.streams.TryGetValue(stream, out var state) ? Result<Stream>.Success(state)
                    : Result<Stream>.Failure(CoreErrorCode.SourceUnavailable, "Unknown random stream.");
            }

            public Result<Revision> SetPool(RandomStreamRef stream, Revision expected, IReadOnlyList<RandomCandidate> candidates)
            {
                var control = access.CheckWrite(stream.Scope);
                if (!control.IsSuccess) return Result<Revision>.Failure(control.Error);
                var resolved = Resolve(stream, true);
                if (!resolved.IsSuccess) return Result<Revision>.Failure(resolved.Error);
                var state = resolved.Value;
                if (state.PoolRevision != expected.Value) return Result<Revision>.Failure(CoreErrorCode.StaleRevision, "Pool revision has changed.");
                if (state.Pending.Count != 0)
                    return Result<Revision>.Failure(CoreErrorCode.Conflict, "A draw is reserved. Retry the pool change after its receipt.");
                if (candidates == null) return Result<Revision>.Failure(CoreErrorCode.InvalidInput, "Missing candidate pool.");
                var copy = candidates.ToArray();
                var ids = new HashSet<string>(StringComparer.Ordinal);
                if (copy.Any(c => string.IsNullOrWhiteSpace(c.Id) || !ids.Add(c.Id))) return Result<Revision>.Failure(CoreErrorCode.InvalidInput, "Candidate IDs must be unique.");
                state.Pool = copy;
                state.Version++;
                return Result<Revision>.Success(new Revision(++state.PoolRevision));
            }

            public Result<RandomStreamState> Read(RandomStreamRef stream)
            {
                var r = Resolve(stream, false);
                return r.IsSuccess ? Result<RandomStreamState>.Success(new RandomStreamState(r.Value.Cursor, r.Value.Remaining, r.Value.PoolRevision))
                    : Result<RandomStreamState>.Failure(r.Error);
            }
            public Result<DrawReceipt> Preview(RandomDrawRequest request)
            {
                if (request == null) return Result<DrawReceipt>.Failure(CoreErrorCode.InvalidInput, "Missing draw request.");
                var r = Resolve(request.Stream, false);
                return r.IsSuccess ? Result<DrawReceipt>.Success(Select(r.Value, request, null, 0)) : Result<DrawReceipt>.Failure(r.Error);
            }

            public Result<DrawReceipt> Draw(IStagingContext write, RandomDrawRequest request)
            {
                if (request == null) return Result<DrawReceipt>.Failure(CoreErrorCode.InvalidInput, "Missing draw request.");
                var scope = store.operations.ValidateStaging(access, write);
                if (!scope.IsSuccess) return Result<DrawReceipt>.Failure(scope.Error);
                if (!scope.Value.Equals(request.Stream.Scope)) return Result<DrawReceipt>.Failure(CoreErrorCode.NotAuthorized, "Transaction scope mismatch.");
                var r = Resolve(request.Stream, true);
                if (!r.IsSuccess) return Result<DrawReceipt>.Failure(r.Error);
                var state = r.Value;
                if (state.Committed.TryGetValue(write.Operation, out var old) || state.Pending.TryGetValue(write.Operation, out old))
                    return Equivalent(old.Request, request) ? Result<DrawReceipt>.Success(old.Receipt) :
                        Result<DrawReceipt>.Failure(CoreErrorCode.Conflict, "Draw payload differs for the same operation.");
                if (state.Pending.Count != 0)
                    return Result<DrawReceipt>.Failure(CoreErrorCode.Conflict, "Another operation already reserved this stream.");
                if (state.Remaining == 0) return Result<DrawReceipt>.Failure(CoreErrorCode.Conflict, "No draw uses remain.");
                long version = state.Version;
                var receipt = Select(state, request, write.Operation, state.Remaining.HasValue ? 1 : 0);
                var step = store.operations.StageMemory(access, write, OperationTargets.RandomPool(request.Stream),
                    () => state.Version != version || !store.streams.ContainsKey(request.Stream) ? Result<Unit>.Failure(CoreErrorCode.StaleRevision, "Random state changed before commit.")
                        : !access.CanWrite(request.Stream.Owner, false) ? Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Random authority changed.") : Result<Unit>.Success(Unit.Value),
                    () => { state.Cursor = receipt.CursorAfter; state.Remaining -= receipt.ChargedUses; state.Version++; state.Committed.Add(write.Operation, (request, receipt)); },
                    () => {
                        Diag.For(store.log, "random.committed")?.Write(
                            ("provider", access.Provider), ("stream", request.Stream.Id), ("scope", scope.Value.InstanceId),
                            ("operation", write.Operation), ("cursorBefore", receipt.CursorBefore), ("cursorAfter", receipt.CursorAfter),
                            ("uses", receipt.ChargedUses), ("result", receipt.Failure?.Code.ToString() ?? "drawn"), ("reason", receipt.Failure?.Message));
                        store.Committed?.Invoke(receipt);
                    },
                    () => state.Pending.Remove(write.Operation), currentRevision: () => state.PoolRevision);
                if (!step.IsSuccess) return Result<DrawReceipt>.Failure(step.Error);
                state.Pending.Add(write.Operation, (request, receipt));
                return Result<DrawReceipt>.Success(receipt);
            }
            public Result<DrawReceipt> GetReceipt(RandomStreamRef stream, OperationId operation)
            {
                var r = Resolve(stream, false);
                if (!r.IsSuccess) return Result<DrawReceipt>.Failure(r.Error);
                return r.Value.Committed.TryGetValue(operation, out var old) ? Result<DrawReceipt>.Success(old.Receipt) :
                    Result<DrawReceipt>.Failure(CoreErrorCode.SourceUnavailable, "No committed draw for this operation.");
            }
        }

        private static bool Equivalent(RandomDrawRequest a, RandomDrawRequest b) => a.Stream.Equals(b.Stream) &&
            a.PoolRevision.Value == b.PoolRevision.Value && a.Count == b.Count && a.WithReplacement == b.WithReplacement;

        private static DrawReceipt Select(Stream state, RandomDrawRequest request, OperationId? op, int charge)
        {
            var pool = state.Pool.Where(c => c.Weight != 0).ToList();
            ulong cursor = state.Cursor;
            CoreError? error = null;
            if (request.PoolRevision.Value != state.PoolRevision)
                error = new CoreError(CoreErrorCode.StaleRevision, "Candidate pool has changed.", "poolRevision", state.PoolRevision, null);
            else if (request.Count < 1 || pool.Count == 0 || (!request.WithReplacement && request.Count > pool.Count))
                error = new CoreError(CoreErrorCode.InvalidInput, "The weighted pool cannot supply the requested draw count.");
            var selected = new List<string>();
            var samples = new List<ulong>();
            for (int i = 0; error == null && i < request.Count; i++)
            {
                ulong total = 0;
                foreach (var c in pool) total += c.Weight;
                ulong choice = Bounded(state.Seed, ref cursor, total);
                samples.Add(choice);
                for (int j = 0; j < pool.Count; j++)
                {
                    if (choice >= pool[j].Weight) { choice -= pool[j].Weight; continue; }
                    selected.Add(pool[j].Id);
                    if (!request.WithReplacement) pool.RemoveAt(j);
                    break;
                }
            }
            return new DrawReceipt(op, request.Stream, state.Cursor, cursor, charge, error, selected,samples);
        }

        // SplitMix64 maps a seed and cursor to a portable sample. Rejection keeps weighted draws unbiased.
        private static ulong Bounded(ulong seed, ref ulong cursor, ulong bound)
        {
            unchecked
            {
                ulong threshold = (0UL - bound) % bound;
                while (true)
                {
                    ulong value = seed + 0x9e3779b97f4a7c15UL * ++cursor;
                    value = (value ^ (value >> 30)) * 0xbf58476d1ce4e5b9UL;
                    value = (value ^ (value >> 27)) * 0x94d049bb133111ebUL;
                    value ^= value >> 31;
                    if (value >= threshold) return value % bound;
                }
            }
        }
    }
}
