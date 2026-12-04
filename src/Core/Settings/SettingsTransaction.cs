using System;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.State.Transactions
{
    internal sealed partial class OperationCoordinator
    {
        internal void TrackSettingRevision(SessionAccess caller,IStagingContext write,string target,Func<long> current)
        {
            lock(gate)
            {
                if(ValidateStaging(caller,write).IsSuccess)((Token)write).Entry.Revisions.TryAdd(target,current);
            }
        }
        // The original caller must present its exact live token; only this Core participant can delegate to its private file session.
        internal Result<StepId> StageSettingsFile(SessionAccess caller,IStagingContext write,SessionAccess system,
            ISystemFileApi files,ISystemFileSession file,Revision revision,JObject body,Func<Result<Unit>> preflight,Action finish,Action committed)
        {
            lock(gate)
            {
                var checkedToken=ValidateStaging(caller,write);
                if(!checkedToken.IsSuccess) return Result<StepId>.Failure(checkedToken.Error);
                var entry=((Token)write).Entry;
                string target=OperationTargets.File(system.Provider,file.File);
                bool first=!entry.Record.Steps.Any(step=>step.ObjectId==target);
                var delegated=new Token(this,entry,system);
                try
                {
                    using var guard=ExecutionGuard.Restrict(system,delegated);
                    var result=SystemFileStore.StageManagedDocument(files,delegated,file,revision,body.ToString(Formatting.None));
                    if(first && result.IsSuccess) { entry.FileChecks.Add(preflight); entry.Cleanup.Add(finish); entry.Completed.Add(committed); }
                    return result;
                }
                finally { delegated.Open=false; }
            }
        }
        internal Result<StepId> ReplaceStagedFile(SessionAccess caller,IStagingContext write,string objectId,byte[] bytes,string digest)
        {
            lock(gate)
            {
                var allowed=ValidateStaging(caller,write);
                if(!allowed.IsSuccess)return Result<StepId>.Failure(allowed.Error);
                var step=((Token)write).Entry.Record.Steps.SingleOrDefault(s=>s.ObjectId==objectId && s.Provider==caller.Provider.Value);
                if(step?.Contents==null)return Result<StepId>.Failure(CoreErrorCode.Conflict,"The file has no staged candidate.");
                step.Contents=bytes;step.After=digest;
                return Result<StepId>.Success(new StepId(step.Step));
            }
        }
    }
}
