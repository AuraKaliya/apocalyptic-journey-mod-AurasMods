using System;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Companions;

internal static class SpiritIntents
{
    private const string Collection="Terrias/Spirits",Table="Companion.SpiritIntents";
    private const string Sha=RegisteredJson.SpiritIntentsSha256;
    internal static PublishedResourceRef ReactionProgram(ICoreSession session)=>
        new(new ResourceId(session.Provider,"Companion.SpiritReactions"),new Version(1,0,0),RegisteredJson.SpiritReactionsSha256);
    internal static Result<Unit> Register(ICoreSession session,ScopeRef scope)
    {
        var content=session.GetService<IContentApi>();if(!content.IsSuccess)return Result<Unit>.Failure(content.Error);
        var assets=session.GetService<IResourceApi>();if(!assets.IsSuccess)return Result<Unit>.Failure(assets.Error);
        var api=session.GetService<ICompanionIntentApi>();if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        string[] rows={"intent_adapter","common_probing_strike","common_temporary_ward","common_emergency_heal","common_focused_chant",
            "common_weakening_mark","common_breaking_strike","common_guardian_ward","common_life_stream","common_magic_reflow","common_armor_break_mark",
            "common_swift_pierce","common_astral_veil","common_life_echo","common_overflow_conversion","common_lockdown_seal"};
        foreach(var row in rows)
        {
            var declared=content.Value.RegisterContent(new ContentDefinition("Spirit.Intent."+row,ContentKind.EnemyIntent,packageRow:new NativeTableRow("terrias","enemycard_spirit_"+row)));
            if(declared.IsSuccess)continue;
            var native=content.Value.GetCardTable(new ContentQuery(scope,ContentKind.EnemyIntent));
            if(declared.Error.Code==CoreErrorCode.SourceUnavailable&&native.IsSuccess&&native.Value.Rows.Count==0)break;
            return Result<Unit>.Failure(declared.Error);
        }
        var version=new Version(1,0,0);
        var file=assets.Value.RegisterResource(new ResourceDescriptor(Table,ResourceKind.Text,version,RegisteredJson.SpiritIntentsPath,Sha,ResourceSyncPolicy.SyncFromHost));
        if(!file.IsSuccess)return Result<Unit>.Failure(file.Error);
        var reg=api.Value.RegisterCatalog(new CompanionIntentCatalog("SpiritIntents",Collection,new PublishedResourceRef(new ResourceId(session.Provider,Table),version,Sha)));
        if(!reg.IsSuccess)return Result<Unit>.Failure(reg.Error);
        var training=session.GetService<ICompanionTrainingApi>();if(!training.IsSuccess)return Result<Unit>.Failure(training.Error);
        var definitions=new[]{("Companion.SpiritTraining",RegisteredJson.SpiritTrainingPath,RegisteredJson.SpiritTrainingSha256),
            ("Companion.SpiritElements",RegisteredJson.SpiritElementsPath,RegisteredJson.SpiritElementsSha256)};
        var sources=new PublishedResourceRef[definitions.Length];
        for(int i=0;i<definitions.Length;i++)
        {
            var (key,path,hash)=definitions[i];var published=assets.Value.RegisterResource(new ResourceDescriptor(key,ResourceKind.Text,version,
                path,hash,ResourceSyncPolicy.SyncFromHost));
            if(!published.IsSuccess)return Result<Unit>.Failure(published.Error);
            sources[i]=new PublishedResourceRef(new ResourceId(session.Provider,key),version,hash);
        }
        const string reactions="Companion.SpiritReactions",checksum=RegisteredJson.SpiritReactionsSha256;
        var program=assets.Value.RegisterResource(new ResourceDescriptor(reactions,ResourceKind.Text,version,
            RegisteredJson.SpiritReactionsPath,checksum,ResourceSyncPolicy.SyncFromHost));
        if(!program.IsSuccess)return Result<Unit>.Failure(program.Error);
        var ready=training.Value.RegisterTraining(new CompanionTrainingCatalog("SpiritTraining",Collection,sources[0],sources[1])
            .WithElementReactions(ReactionProgram(session)));
        return ready.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(ready.Error);
    }
}
