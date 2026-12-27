using System;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Companions;

internal static class ProjectionIntents
{
    private const string Resource="Companion.ProjectionIntents";
    private const string Digest=RegisteredJson.ProjectionIntentsSha256;
    private static readonly string[] Rows={"staff_tap","staff_combo","shield_blessing","magic_interference","you_are_enhanced","charge","holy_heal","wait"};

    internal static Result<Unit> Register(ICoreSession session,ScopeRef scope,CompanionCollectionRegistration collection)
    {
        var content=session.GetService<IContentApi>();if(!content.IsSuccess)return Result<Unit>.Failure(content.Error);
        var files=session.GetService<IResourceApi>();if(!files.IsSuccess)return Result<Unit>.Failure(files.Error);
        var actions=session.GetService<ICompanionIntentApi>();if(!actions.IsSuccess)return Result<Unit>.Failure(actions.Error);
        foreach(var id in Rows)
        {
            var row=content.Value.RegisterContent(new ContentDefinition("Companion.Intent."+id,ContentKind.EnemyIntent,
                packageRow:new NativeTableRow("terrias","enemycard_projection_"+id)));
            if(row.IsSuccess)continue;
            var natives=content.Value.GetCardTable(new ContentQuery(scope,ContentKind.EnemyIntent));
            if(row.Error.Code==CoreErrorCode.SourceUnavailable&&natives.IsSuccess&&natives.Value.Rows.Count==0)break;
            return Result<Unit>.Failure(row.Error);
        }
        var version=new Version(1,0,0);
        var declared=files.Value.RegisterResource(new ResourceDescriptor(Resource,ResourceKind.Text,version,
            RegisteredJson.ProjectionIntentsPath,Digest,ResourceSyncPolicy.SyncFromHost));
        if(!declared.IsSuccess)return Result<Unit>.Failure(declared.Error);
        var source=new PublishedResourceRef(new ResourceId(session.Provider,Resource),version,Digest);
        var rule=actions.Value.RegisterCatalog(new CompanionIntentCatalog("ProjectionIntents",collection.Collection,source));
        if(!rule.IsSuccess)return Result<Unit>.Failure(rule.Error);
        var strategies=session.GetService<ITacticalKnowledgeApi>();
        return strategies.IsSuccess?strategies.Value.RegisterProjection(collection):Result<Unit>.Failure(strategies.Error);
    }
}
