using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Presentation;

public sealed class TravelPortraits : ICoreModule
{
    private static readonly (string Actor,string Target)[] Cast =
    {
        ("Olimya","DimensionMarket"), ("Raven","Partner_10001"), ("ChestCat","Partner_10002"), ("Nightmare","Partner_10003"),
        ("MageCat","Partner_10004"), ("Krisna","Partner_10005"), ("Dusk","Terrias_terrias_dusk"),
        ("ClayDoll","Terrias_terrias_star_clay_doll"), ("SandroneCat","Terrias_terrias_sandrone_cat")
    };

    public void Deactivate(ModuleStopReason reason) { }

    public Result<Unit> Activate(ICoreSession session)
    {
        var media=session.GetService<IPresentationApi>();
        var resources=session.GetService<IResourceApi>();
        var companions=session.GetService<IFamiliarSelectionApi>();
        if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        if(!companions.IsSuccess)return Result<Unit>.Failure(companions.Error);
        if(!media.IsSuccess||media.Value is not IScenePresentationApi scenes)
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"缺少场景立绘接口。");
        string? Selected(ScopeRef run)
        {
            var choice=companions.Value.GetOwnChoice(run);
            return choice.IsSuccess&&choice.Value.SourceAvailable?choice.Value.Partner:null;
        }
        foreach(var (actor,target) in Cast)
        {
            var slot=actor=="Olimya"?ScenePortraitSlot.MarketHost:ScenePortraitSlot.Familiar;
            string subject=session.Provider.Value+"."+slot+"."+target;
            var refs=new Dictionary<string,PublishedResourceRef>();
            var version=new Version(1,0,0);
            for(int i=0;i<TravelAssets.Files.Length;i++)
            {
                string file=TravelAssets.Files[i], digest=TravelAssets.Digests[actor][i];
                string id="Travel."+actor+"."+file;
                bool poster=file=="Poster.png", model=file=="Model.model3.json";
                var descriptor=new ResourceDescriptor(id,poster?ResourceKind.Image:ResourceKind.Other,version,
                    "Resources/Travel/"+actor+"/"+file,digest,ResourceSyncPolicy.SyncFromHost,
                    model?refs.Where(r=>r.Key!="Poster.png").Select(r=>r.Value).ToArray():null);
                var use=slot==ScenePortraitSlot.Familiar?ResourceUse.FamiliarPortrait:ResourceUse.DialoguePortrait;
                if(model||poster)descriptor=descriptor.WithUsage(model?ResourceUse.DynamicPortrait:use,
                    subject,ResourceVisibility.Internal);
                var added=resources.Value.RegisterResource(descriptor);
                if(!added.IsSuccess)return Result<Unit>.Failure(added.Error);
                refs.Add(file,new PublishedResourceRef(new ResourceId(session.Provider,id),version,digest));
            }
            var result=scenes.RegisterScenePortrait(slot,target,refs["Model.model3.json"],refs["Poster.png"],
                slot==ScenePortraitSlot.Familiar?Selected:null);
            if(!result.IsSuccess)return result;
        }
        return Result<Unit>.Success(Unit.Value);
    }
}
