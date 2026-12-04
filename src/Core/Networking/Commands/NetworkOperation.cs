using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.State.Transactions
{
    internal sealed partial class OperationCoordinator
    {
        // The local host owns the actual transaction. The remote actor, room and intent are frozen in
        // its request; the registered provider gets only a scoped staging token for that transaction.
        internal Result<Receipt> RunNetwork(SessionAccess authority,SessionAccess handler,OperationRequest request,Func<IStagingContext,Result<Unit>> apply,Action<CoreError> rejected)
        {
            var start=Begin(authority,request);
            if(!start.IsSuccess)return Result<Receipt>.Failure(start.Error);
            return start.Value.IsNew?Execute(authority,start.Value,apply,handler,rejected):Get(authority,start.Value.Operation);
        }
    }
}
