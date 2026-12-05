using System;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Companions;

internal static class SpiritIntents
{
    private const string Collection="Terrias/Spirits",Table="Companion.SpiritIntents";
    private const string Sha="ad9beb96ad20f610ef7711ee43414257bf8d25e541fc84e34e17102f01fc3f8b";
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
        var file=assets.Value.RegisterResource(new ResourceDescriptor(Table,ResourceKind.Text,version,"Resources/Companions/spirit-intents.json",Sha,ResourceSyncPolicy.SyncFromHost));
        if(!file.IsSuccess)return Result<Unit>.Failure(file.Error);
        var reg=api.Value.RegisterCatalog(new CompanionIntentCatalog("SpiritIntents",Collection,new PublishedResourceRef(new ResourceId(session.Provider,Table),version,Sha)));
        if(!reg.IsSuccess)return Result<Unit>.Failure(reg.Error);
        var training=session.GetService<ICompanionTrainingApi>();if(!training.IsSuccess)return Result<Unit>.Failure(training.Error);
        var definitions=new[]{("Companion.SpiritTraining","spirit-training","6a6c0f6bc521bde93ca14cb4e942b155ce5e44246b03f0a77d56e52a618f6d9c"),
            ("Companion.SpiritElements","spirit-elements","0246e2d104aa2bbbcafd13dc19ca417d376bb544da3d0499f6f6efcf05d0972e")};
        var sources=new PublishedResourceRef[definitions.Length];
        for(int i=0;i<definitions.Length;i++)
        {
            var (key,path,hash)=definitions[i];var published=assets.Value.RegisterResource(new ResourceDescriptor(key,ResourceKind.Text,version,
                "Resources/Companions/"+path+".json",hash,ResourceSyncPolicy.SyncFromHost));
            if(!published.IsSuccess)return Result<Unit>.Failure(published.Error);
            sources[i]=new PublishedResourceRef(new ResourceId(session.Provider,key),version,hash);
        }
        const string reactions="Companion.SpiritReactions",checksum="98107c23f2180e757a178ecf7d55a7cfc3ed84a44322caef8e4788d35532b215";
        var program=assets.Value.RegisterResource(new ResourceDescriptor(reactions,ResourceKind.Text,version,
            "Resources/Companions/spirit-reactions.json",checksum,ResourceSyncPolicy.SyncFromHost));
        if(!program.IsSuccess)return Result<Unit>.Failure(program.Error);
        var ready=training.Value.RegisterTraining(new CompanionTrainingCatalog("SpiritTraining",Collection,sources[0],sources[1])
            .WithElementReactions(new PublishedResourceRef(new ResourceId(session.Provider,reactions),version,checksum)));
        return ready.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(ready.Error);
    }
}
