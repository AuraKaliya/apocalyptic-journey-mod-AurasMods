using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.State.Transactions
{
    internal sealed partial class OperationCoordinator
    {
        // A private Core file owner can join the originating player's existing transaction. Its token
        // ends with this call. A failed group invalidates partial stages and releases all acquired leases.
        internal Result<T> StagePersonalFiles<T>(SessionAccess caller, IStagingContext write, SessionAccess fileOwner,
            Func<IStagingContext, Result<T>> prepare, Func<Result<Unit>> recheck, Action committed, Action finish)
        {
            lock (gate)
            {
                var allowed = ValidateStaging(caller, write);
                if (!allowed.IsSuccess) return Result<T>.Failure(allowed.Error);
                var entry = ((Token)write).Entry;
                if (!fileOwner.HasLocalPlayer || entry.Record.ActorKind != OwnerKind.Player || entry.Record.Actor != fileOwner.LocalPlayer.Id)
                    return Result<T>.Failure(CoreErrorCode.NotAuthorized, "Only the current author can stage their personal files.");
                var delegated = new Token(this, entry, fileOwner);
                int previous = entry.Record.Steps.Count;
                bool keep = false;
                try
                {
                    Result<T> prepared;
                    using (ExecutionGuard.Restrict(fileOwner, delegated)) prepared = prepare(delegated);
                    if (entry.Record.Steps.Count == previous) return prepared;
                    keep = true; entry.Cleanup.Add(finish);
                    if (!prepared.IsSuccess) entry.Invalid = prepared.Error;
                    else { entry.FileChecks.Add(recheck); entry.Completed.Add(committed); }
                    return prepared;
                }
                catch
                {
                    if (entry.Record.Steps.Count != previous)
                    {
                        entry.Invalid = new CoreError(CoreErrorCode.Conflict, "Preparation of a personal file group failed.");
                        keep = true; entry.Cleanup.Add(finish);
                    }
                    throw;
                }
                finally { delegated.Open = false; if (!keep) finish(); }
            }
        }
    }
}
