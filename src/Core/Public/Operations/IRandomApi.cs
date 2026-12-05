using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Api.Operations
{
    public readonly struct RandomStreamRef
    {
        public ProviderId Provider { get; }
        public string Id { get; }
        public ScopeRef Scope { get; }
        public OwnerRef Owner { get; }
        public RandomStreamRef(ProviderId provider, string id, ScopeRef scope, OwnerRef owner)
        { Provider = provider; Id = id; Scope = scope; Owner = owner; }
    }

    public readonly struct RandomCandidate
    {
        public string Id { get; }
        public uint Weight { get; }
        public RandomCandidate(string id, uint weight = 1) { Id = id; Weight = weight; }
    }

    public sealed class RandomDrawRequest
    {
        public RandomStreamRef Stream { get; }
        public Revision PoolRevision { get; }
        public int Count { get; }
        public bool WithReplacement { get; }
        public RandomDrawRequest(RandomStreamRef stream, Revision poolRevision, int count, bool withReplacement)
        { Stream = stream; PoolRevision = poolRevision; Count = count; WithReplacement = withReplacement; }
    }

    public sealed class RandomStreamState
    {
        public ulong Cursor { get; }
        public int? Remaining { get; }
        public Revision PoolRevision { get; }
        internal RandomStreamState(ulong cursor, int? remaining, long revision)
        { Cursor = cursor; Remaining = remaining; PoolRevision = new Revision(revision); }
    }

    public sealed class DrawReceipt
    {
        public OperationId? Operation { get; }
        public RandomStreamRef Stream { get; }
        public ulong CursorBefore { get; }
        public ulong CursorAfter { get; }
        public int ChargedUses { get; }
        public CoreError? Failure { get; }
        public IReadOnlyList<string> Candidates { get; }
        public IReadOnlyList<ulong> Samples { get; }
        internal DrawReceipt(OperationId? operation, RandomStreamRef stream, ulong before, ulong after,
            int charged, CoreError? failure, IEnumerable<string> selected, IEnumerable<ulong>? samples=null)
        {
            Operation = operation; Stream = stream; CursorBefore = before; CursorAfter = after;
            ChargedUses = charged; Failure = failure; Candidates = Array.AsReadOnly(selected.ToArray());
            Samples=Array.AsReadOnly(samples?.ToArray()??Array.Empty<ulong>());
        }
    }

    /// <summary>The draw is staged. Its charge, cursor and receipt become visible together on commit.</summary>
    public interface IRandomApi
    {
        Result<RandomStreamRef> OpenStream(ScopeRef scope, OwnerRef owner, string id, ulong seed, int? uses);
        Result<Revision> SetPool(RandomStreamRef stream, Revision expected, IReadOnlyList<RandomCandidate> candidates);
        Result<RandomStreamState> Read(RandomStreamRef stream);
        Result<DrawReceipt> Preview(RandomDrawRequest request);
        Result<DrawReceipt> Draw(IStagingContext write, RandomDrawRequest request);
        Result<DrawReceipt> GetReceipt(RandomStreamRef stream, OperationId operation);
    }
}
