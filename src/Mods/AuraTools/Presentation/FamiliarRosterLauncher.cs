using System;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace AuraTools.Presentation;

internal static class FamiliarRosterLauncher
{
    internal static Result<Unit> Register(ICoreSession session)
    {
        var views=session.GetService<IViewApi>();if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
        var training=session.GetService<IFamiliarTrainingApi>();if(!training.IsSuccess)return Result<Unit>.Failure(training.Error);
        var handle=views.Value.RegisterView(new ViewDefinition("FamiliarTrainingSources","1",ScopeKind.Runtime,new MountSpec(ViewSurface.Settings,new ViewRect(.67f,.18f,.96f,.33f))),ctx=>
        {
            var plans=training.Value.ListPlans();
            if(!plans.IsSuccess||plans.Value.Count==0)return new ViewComponent("Hidden",ComponentKind.Hidden);
            return new ViewComponent("Sources",ComponentKind.Column,children:plans.Value.Select(id=>new ViewComponent("Source."+id,ComponentKind.Button,"使魔培养　"+id)));
        },(ctx,action)=>action.Key.StartsWith("Source.",StringComparison.Ordinal)?training.Value.OpenManagement(ctx.Scope,action.Key.Substring(7)):Result<Unit>.Failure(CoreErrorCode.InvalidInput,"未知养成来源。"));
        return handle.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(handle.Error);
    }
}
