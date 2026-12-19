#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation.Media;
using Aura.Foundation.Storage;
using Aura.Tests;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal static class MediaCandidateChecks
{
    private static void Check(bool condition,string reason)
    { if(!condition)throw new InvalidOperationException(reason); }
    private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);

    internal static void Run(string root)
    {
        var world=new RoundServices("presentation",1,root,_=>{});
        var artist=world.Bind("Art","Panel");
        try
        {
            world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"local");
            world.Settings.RefreshProfile();
            var scope=world.Scopes.Root;
            var media=Ok(artist.GetService<IPresentationApi>());
            var resources=Ok(artist.GetService<IResourceApi>());
            var settings=Ok(artist.GetService<ISettingsApi>());
            var ops=Ok(artist.GetService<IOperationApi>());
            var version=new Version(1,0,0);
            var files=new Dictionary<string,PublishedFile>();
            var releases=new List<ResourceDescriptor>();
            foreach(string id in new[]{"Art","Thumbnail","Private","Creative","Other","Named","Updated"})
            {
                string path="Resources/"+id+".bin",file=Path.Combine(root,path);
                var bytes=AtomicFileStore.Utf8(id);
                AtomicFileStore.Write(file,bytes);
                files.Add(path,new PublishedFile(file,"resource",bytes.Length,AtomicFileStore.Digest(bytes)));
                var asset=new ResourceDescriptor(id,ResourceKind.Image,id=="Updated"?new Version(2,0,0):version,path,files[path].Digest,ResourceSyncPolicy.SyncFromHost);
                releases.Add(id switch
                {
                    "Thumbnail"=>asset.WithUsage(ResourceUse.Avatar,"hero"),
                    "Private"=>asset,
                    "Creative"=>asset.WithUsage(ResourceUse.CardArtwork,"hero",ResourceVisibility.Creator),
                    "Other"=>asset.WithUsage(ResourceUse.CardArtwork,"guest"),
                    _=>asset.WithUsage(ResourceUse.CardArtwork,"hero")
                });
            }
            world.Content.AddPackage("Art",version,root,files);
            var handles=releases.Take(6).Select(a=>Ok(resources.RegisterResource(a))).ToArray();
            const PresentationSlot slot=PresentationSlot.CardArtwork;
            var choice=new PresentationDefinition("Choice","画面",slot,"hero","Art/Named");
            Ok(media.RegisterPresentation(choice));
            var original=Ok(media.GetPresentationChoices(scope,slot,"hero"));
            Check(original.Options.Select(o=>o.Id).OrderBy(id=>id,StringComparer.Ordinal).SequenceEqual(new[]{"Art/Choice",VisualScope.Original,VisualScope.Recommended,"resource:Art/Art"})&&
                Ok(media.GetPresentationChoices(scope,slot,"guest")).Options.Select(o=>o.Id).OrderBy(id=>id,StringComparer.Ordinal).SequenceEqual(new[]{VisualScope.Original,VisualScope.Recommended,"resource:Art/Other"})&&
                Ok(media.GetPresentationChoices(scope,slot,"*")).Options.Select(o=>o.Id).SequenceEqual(new[]{VisualScope.Original,VisualScope.Recommended})&&
                Ok(media.GetPresentationChoices(scope,PresentationSlot.RoleSkin,"hero")).Options.Single().Id==VisualScope.Original,
                "A hidden, duplicate or unrelated image escaped into the presentation picker.");
            bool Allowed(string subject,string id)
            {
                string address="resource:Art/"+id;
                var data=subject=="*"?address:new JObject{[subject]=address}.ToString(Formatting.None);
                var change=new PresetChange(subject=="*"?"Core/Media.CardArtwork":"Core/Media.Subjects.CardArtwork",JsonConvert.SerializeObject(data));
                using var plan=Ok(settings.PlanPresetImport(new PresetData(new[]{change}),scope));
                return plan.Rows.Single().Blocked==null;
            }
            Check(Allowed("hero","Art")&&!Allowed("*","Art")&&!Allowed("other","Art")&&
                new[]{"Thumbnail","Private","Creative","Other"}.All(id=>!Allowed("hero",id)),
                "Import bypassed the live media candidate filter.");
            var subjects=Ok(((IRegisteredPresentationSubjects)media).ListSubjects(scope,slot));
            Check(subjects.ContainsKey("guest")&&!media.GetPresentationChoices(scope,slot,"guest","Art/Private").IsSuccess,
                "An explicit subject was undiscoverable, or a private published image was relabelled native.");
            var foreign=world.Bind("Visitor","Disguise");
            var facade=Ok(foreign.GetService<IPresentationApi>());
            Ok(facade.RegisterPresentation(new PresentationDefinition("Overlay","其他图案",slot,"guest","Art/Private")));
            Check(!Ok(media.GetPresentationChoices(scope,slot,"guest")).Options.Any(o=>o.Id=="Visitor/Overlay"&&o.Available),
                "A foreign declaration offered a private dependency as a player choice.");
            foreign.Close();
            IWriteTransaction Begin()=>Ok(ops.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),world.Scopes.LocalPlayer,"Media"))).Transaction!;
            const string key="Core/Media.Subjects.CardArtwork";
            var mapping=new JObject{["hero"]="resource:Art/Art"};
            using var saved=Ok(settings.PlanPresetImport(new PresetData(new[]{new PresetChange(key,JsonConvert.SerializeObject(mapping.ToString(Formatting.None)))}),scope));
            var pending=Begin();
            Ok(media.SetPreference(pending,original,"resource:Art/Art"));
            var updated=releases.Last();
            Ok(resources.UpdateResource(handles[0],handles[0].Revision,
                new ResourceDescriptor("Art",updated.Kind,updated.Version,updated.PackagePath,updated.Sha256,updated.Policy)
                    .WithUsage(ResourceUse.CardArtwork,"hero")));
            var commit=ops.Commit(pending);
            Check(!commit.IsSuccess&&commit.Error.Code==CoreErrorCode.StaleRevision,"A committed media override escaped revision checks.");
            var applying=Begin();
            var stalePreset=settings.ApplyPreset(applying,saved.Ref,new PresetGroupSelection(SettingWriter.Personal,new[]{key}));
            Check(!stalePreset.IsSuccess&&stalePreset.Error.Code==CoreErrorCode.StaleRevision,"Direct preset import did not pin changed media.");
            Ok(ops.Cancel(applying,CancelReason.Requested));
            var tx=Begin();
            var stale=media.SetPreference(tx,original,"resource:Art/Art");
            Check(!stale.IsSuccess&&stale.Error.Code==CoreErrorCode.StaleRevision,"A changed release was accepted from an earlier preview.");
            Ok(ops.Cancel(tx,CancelReason.Requested));
            void Select(string subject,string? value)
            {
                var stage=Begin();
                Ok(media.SetPreference(stage,Ok(media.GetPresentationChoices(scope,slot,subject)),value));
                var receipt=Ok(ops.Commit(stage));
                Check(receipt.Status==OperationStatus.Committed,"Media choice was not committed. "+receipt.Reason);
            }
            Check(!world.MediaSignals.HasPresentation(slot,"guest",scope),"Publishing an option alone activated a native trigger.");
            Select(VisualScope.BackArt("hero"),"resource:Art/Art");
            Check(world.MediaSignals.PersonalAssets(scope,slot,VisualScope.BackArt("hero")).Single().Resource=="Art/Art"&&
                !world.MediaSignals.PersonalAssets(scope,slot,"hero").Any(),"A reverse face changed the front, or ignored its scope.");
            Select(VisualScope.BackArt("hero"),null);
            Select("guest","resource:Art/Other");
            Check(world.MediaSignals.HasPresentation(slot,"guest",scope)&&world.MediaSignals.Preferred(scope,slot,"guest")?.Resource=="Art/Other",
                "An explicitly selected raw image never reached its native presentation.");
            Ok(resources.Unregister(handles[4],handles[4].Revision));
            Select("hero","resource:Art/Art");
            Select("hero",null);
            Check(Ok(media.GetPresentationChoices(scope,slot,"guest")).Selection=="resource:Art/Other"&&
                Ok(((IRegisteredPresentationSubjects)media).ListSubjects(scope,slot)).ContainsKey("guest"),
                "An unrelated edit erased a missing override or its reset action.");
            Select("guest",null);
            Ok(media.RegisterPresentation(new PresentationDefinition("DefaultMeal","通用美餐",PresentationSlot.MealScene,"*","Art/Named",true)));
            var game=new ContentTableFixture();
            game.Careers.Add("career_2","奈奈");
            game.Careers.Add("career_4","灾厄化身");
            world.Content.AttachNative(game);
            foreach(var id in game.Careers.Keys)
                Ok(media.RegisterPresentation(new PresentationDefinition("Meal."+id,"奈奈 - 美餐",PresentationSlot.MealScene,PresentationSubjects.Meal(id),"Art/Named",true)));
            var diners=Ok(((IRegisteredPresentationSubjects)media).ListSubjects(scope,PresentationSlot.MealScene));
            Check(game.Careers.All(role=>diners[PresentationSubjects.Meal(role.Key)]==role.Value),
                "Sharing an image must not replace the subject name with the name of another career.");
            string diner=PresentationSubjects.Meal("hero");
            Check(world.MediaSignals.HasPresentation(PresentationSlot.MealScene,diner,scope)&&
                !world.MediaSignals.HasPresentation(PresentationSlot.MealScene,diner,scope,exact:true),
                "A general meal would suppress a food-specific preference.");
            Ok(media.RegisterPresentation(new PresentationDefinition("SpecificMeal","角色美餐",PresentationSlot.MealScene,diner,"Art/Named",true)));
            Check(world.MediaSignals.HasPresentation(PresentationSlot.MealScene,diner,scope,exact:true),"Missing exact meal subject.");
            var scene=new PresentationDefinition("Scene","动画",PresentationSlot.SkillScene,"hero","Art/Clip").WithFallbacks("Art/Still");
            var voice=new PresentationDefinition("Voice","录音",PresentationSlot.Voice,"hero","Art/First").WithAlternatives("Art/Second");
            var pair=new[]{new MediaService.Asset{Id="Scene",OrderedFallbacks=true},new MediaService.Asset{Id="Scene"},
                new MediaService.Asset{Id="Other"}};
            var ready=new[]{true,true,true};
            Check(MediaService.NextFallback(pair,ready,0,PresentationAudience.Personal,false)==1&&
                MediaService.NextFallback(pair,ready,0,PresentationAudience.Personal,true)<0&&
                MediaService.NextFallback(pair,ready,0,PresentationAudience.Unified,false)<0&&
                MediaService.NextFallback(pair,new[]{true,false,true},0,PresentationAudience.Personal,false)<0,
                "Only a ready fallback for the same personal performance may replace a failed first frame.");
            var ids=Enumerable.Range(0,32).Select(n=>n.ToString()).ToArray();
            Check(ids.All(id=>MediaService.PlaybackOrder(scene,id,"Art/Scene").SequenceEqual(new[]{"Art/Clip","Art/Still"}))&&
                ids.Select(id=>MediaService.PlaybackOrder(voice,id,"Art/Voice").First()).Distinct().Count()==2,
                "Ordered clip recovery and interchangeable voice takes must use different playback orders.");
        }
        finally{artist.Close();world.Close();}
    }
}
