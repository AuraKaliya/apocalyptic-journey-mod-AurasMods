using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;

namespace AuraTools.Presentation;

// The editor and the pixel library edit the same personal overrides as the directory.
internal static class MediaPreference
{
    internal static Result<Unit> Save(ISettingsApi settings,IOperationApi operations,OwnerRef owner,
        ScopeRef scope,SettingSnapshot shown,string? value)
    {
        var read=settings.GetEffectiveSetting(shown.Key,scope);
        if(!read.IsSuccess)return Result<Unit>.Failure(read.Error);
        var current=read.Value;
        if(current.TargetId!=shown.TargetId||!current.Revision.Equals(shown.Revision)||
            !current.DeclarationRevision.Equals(shown.DeclarationRevision))
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"设置已更新，请重新确认。");
        if(!current.CanWrite||!current.DeclarationAvailable||current.Writer==SettingWriter.Host)
            return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"此设置暂时无法修改。");
        var start=operations.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),owner,"AuraTools.MediaSetting"));
        if(!start.IsSuccess)return Result<Unit>.Failure(start.Error);
        var tx=start.Value.Transaction!;
        var staged=value==null?settings.ClearPlayerOverride(tx,shown.Key,shown.Revision):
            settings.SetPlayerOverride(tx,shown.Key,shown.Revision,value);
        if(!staged.IsSuccess){operations.Cancel(tx,CancelReason.Requested);return Result<Unit>.Failure(staged.Error);}
        var done=operations.Commit(tx);
        if(!done.IsSuccess)return Result<Unit>.Failure(done.Error);
        return done.Value.Status==OperationStatus.Committed?Result<Unit>.Success(Unit.Value):
            Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,done.Value.Reason);
    }
}
