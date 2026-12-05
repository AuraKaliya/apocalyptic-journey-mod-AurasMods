using System;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.State.Transactions
{
    internal sealed partial class OperationCoordinator
    {
        // A game action can open another native window or write through an independent save boundary.
        internal Result<StepId> StageNativeStep(SessionAccess owner, IStagingContext write, string target, Func<Result<Unit>> check,
            Action apply, Action? committed = null, Action? finish = null, Func<long>? version = null)
        {
            var valid = ValidateStaging(owner, write);
            if (!valid.IsSuccess) return Result<StepId>.Failure(valid.Error);
            var entry = ((Token)write).Entry;
            if (entry.Record.Steps.Count != 0)
                return Result<StepId>.Failure(CoreErrorCode.UnsupportedBoundary, "Commit this native action in its own operation.");
            return StageMemory(owner, write, target, () => entry.Record.Steps.Count == 1 ? check() :
                Result<Unit>.Failure(CoreErrorCode.UnsupportedBoundary, "A native action cannot roll back other staged writes."),
                apply, committed, finish, version);
        }
    }
}
