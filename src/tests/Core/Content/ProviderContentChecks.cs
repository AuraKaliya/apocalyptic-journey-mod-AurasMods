using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Content;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal static class ProviderContentChecks
{
    private static T Take<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidDataException(result.Error.Message);
    private static void Check(bool ok,string why){if(!ok)throw new InvalidDataException(why);}
    private static RoundServices World(ModuleRound round)=>(RoundServices)typeof(ModuleRound)
        .GetField("services",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(round)!;

    internal static void Packages(ModuleRound round,bool theme,bool tools)
    {
        var world=World(round);
        var probe=world.Bind("Consumer","Observe");
        var workshop=Take(probe.GetService<IWorkshopApi>());
        var examples=(IWorkshopExamples)workshop;
        var emoji=Take(workshop.ListAvailable(WorkKind.PixelEmoji));
        var templates=Take(examples.ListCardTemplates());
        Check(Take(workshop.ListDrafts(WorkKind.PixelEmoji)).Count==0&&Take(workshop.ListFavoriteEmojis()).Count==0&&
            Take(workshop.ListAvailable(WorkKind.Card)).Count==0,"Provider content created personal entries or pool cards");
        var resources=Take(probe.GetService<IResourceApi>());
        var published=Take(resources.GetPublishedManifest(world.Scopes.Root)).Entries;
        var media=published.Where(x=>x.Descriptor.PackagePath.StartsWith("Resources/Media/",StringComparison.Ordinal)).ToArray();
        Check(media.All(i=>i.Identity.Id.Provider.Value!="AuraTools"),"A tool module published theme material");
        Check(emoji.Count==(theme?20:0)&&templates.Count==(theme?12:0),"Incorrect active workshop examples");
        if(!theme)return;
        Check(media.Any(i=>i.Identity.Id.ToString()=="Terrias/Scene.Presets")&&
            media.Any(i=>i.Identity.Id.ToString()=="Terrias/Bundled.Skin.WunaSummer")&&
            media.Any(i=>i.Identity.Id.ToString()=="Terrias/CardMaterial.Common"),"Theme package requires the tools");
        var groups=emoji.GroupBy(r=>r.Id.LocalId.Split('.')[1]).ToArray();
        Check(groups.Select(g=>g.Key).OrderBy(x=>x).SequenceEqual(new[]{"Columbina","Loneer","Olimya","Wuna"})&&
            groups.All(g=>g.Count()==5),"Incorrect character coverage");
        int total=0;
        foreach(var id in emoji)
        {
            var release=Take(workshop.ReadRelease(id));
            var art=release.Content.Art!;
            var item=Take(resources.ResolveResource(id.Id,world.Scopes.Root));
            Check(id.Id.Provider.Value=="Terrias"&&item.Identity.Equals(id)&&release.ProviderExample&&release.CanCopy&&
                !release.Policy.InPool&&item.Descriptor.Policy==ResourceSyncPolicy.SyncFromHost&&
                art.Width==64&&art.Height==64&&art.Frames.Count is >1 and <=24&&
                art.Frames.Sum(f=>f.DurationMs)<=2000&&art.Frames.All(f=>f.Rgba.Length==64*64*4&&f.DurationMs>=40),
                "Invalid animated example "+id);
            total+=art.Frames.Count;
        }
        Check(total==408,"Lost frames");
        foreach(var template in templates)
        {
            var card=Take(examples.CopyExample(template.Reference));
            Check(card.Content.Blueprint!=null&&card.Content.Name==template.Name&&card.Revision.Value==0&&
                !workshop.ReadRelease(template.Reference).IsSuccess,"Template accidentally became a published card");
        }
        if(!tools)return;
        var tool=world.Bind("AuraTools","ConsumerChecks");
        var client=Take(tool.GetService<IWorkshopApi>());
        var original=emoji.First();
        var copy=Take(((IWorkshopExamples)client).CopyExample(original));
        var pixel=copy.Content.Art!.Frames[0].Rgba[0];
        copy.Content.Art.Frames[0].Rgba[0]^=255;
        var saved=Take(client.SaveDraft(copy));
        Take(client.SetFavoriteEmoji(original,true));
        Check(saved.Resource.Provider.Value=="AuraTools"&&Take(client.ReadRelease(original)).Content.Art!.Frames[0].Rgba[0]==pixel&&
            Take(client.ListFavoriteEmojis()).Single().Equals(original),"Copied draft changed provider data");
        var player=world.Scopes.LocalPlayer;
        world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"SecondAuthor");world.RecoverProfile();
        Check(!client.OpenDraft(copy.Kind,copy.LocalId).IsSuccess&&Take(client.ListFavoriteEmojis()).Count==0&&
            !client.SaveDraft(saved).IsSuccess,"Cross-profile drafts or favorites");
        world.Scopes.LocalPlayer=player;world.RecoverProfile();
        Check(Take(client.OpenDraft(copy.Kind,copy.LocalId)).Content.Art!.Frames[0].Rgba[0]!=pixel&&
            Take(client.ListFavoriteEmojis()).Single().Equals(original),"Draft or exact favorite lost after profile reload");
        Console.WriteLine("Verified 20 animations, 408 frames, 12 templates and separate author profiles.");
    }

    internal static PublishedResourceRef Register(RoundServices world,string folder,string provider,bool copy,out SessionAccess access)
    {
        var bytes=AtomicFileStore.Utf8(new JObject
        {
            ["schema"]=4,["provider"]=provider,["id"]="Example",["kind"]="PixelEmoji",["version"]="1.0.0",["copy"]=copy,
            ["content"]=new JObject{["name"]="乌娜 · 交给我吧",["art"]=new JObject
            {
                ["width"]=1,["height"]=1,["frames"]=new JArray(new JObject{["rgba"]="/////w==",["durationMs"]=160})
            }}
        }.ToString(Newtonsoft.Json.Formatting.None));
        var d=WorkshopExamples.Describe("Example",WorkKind.PixelEmoji,new Version(1,0,0),AtomicFileStore.Digest(bytes));
        var path=Path.Combine(folder,d.PackagePath);
        AtomicFileStore.Write(path,bytes);
        world.Content.AddPackage(provider,d.Version,folder,new Dictionary<string,PublishedFile>
        { [d.PackagePath]=new PublishedFile(path,"resource",bytes.Length,d.Sha256) });
        access=new SessionAccess(world.Scopes,provider,"Examples",Console.WriteLine);
        var api=world.Content.BindResources(access);
        Take(api.RegisterResource(d));Take(api.RegisterResource(d));
        return new PublishedResourceRef(new ResourceId(access.Provider,d.LocalId),d.Version,d.Sha256);
    }

    private static void RegistrationAuthority(RoundServices world)
    {
        var tools=world.Bind("AuraTools","Runtime");
        var parent=world.Bind("Root","Cards");
        var child=world.Bind("Root_Sub","Cards");
        var collection=Take(tools.GetService<ICompanionCollectionApi>());
        var rejected=collection.RegisterCollection(new CompanionCollectionDefinition("Pets",10));
        Check(!rejected.IsSuccess&&rejected.Error.Code==CoreErrorCode.NotAuthorized,"Tool registered a content collection");
        var source=Take(child.GetService<ICompanionBattleApi>());
        var other=Take(parent.GetService<ICompanionBattleApi>());
        var entry=CompanionCardEffect.ProjectRole("Root_Sub_card","role","Root_Sub_action");
        world.Projections.OwnsCombatRow=(provider,id,status)=>!status&&provider=="Root_Sub"&&id is "Root_Sub_card" or "Root_Sub_action" or "Root_Sub_second";
        Check(!other.RegisterCardEffect(entry).IsSuccess&&!other.RegisterCardEffect(
            CompanionCardEffect.ProjectRole("Root_placeholder","role","Root_Sub_action")).IsSuccess,
            "Prefix similarity authorized another provider's projection");
        Take(source.RegisterCardEffect(entry));
        Check(!source.RegisterCardEffect(CompanionCardEffect.ProjectRole("Root_Sub_second","role","Root_Sub_missing")).IsSuccess,"Missing action accepted");
        world.Projections.OwnsCombatRow=null;
        Check(!other.RegisterCardEffect(entry).IsSuccess,"Another provider joined an existing effect");
        parent.Close();child.Close();tools.Close();
    }

    private static void Handover(string root)
    {
        var world=new RoundServices("transfer",1,root,Console.WriteLine);
        try
        {
            world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"listener");
            world.Settings.RefreshProfile();
            var scope=world.Scopes.Root;
            var tools=world.Bind("AuraTools","Runtime");
            var settings=Take(tools.GetService<ISettingsApi>());
            var ops=Take(tools.GetService<IOperationApi>());
            var media=Take(tools.GetService<IPresentationApi>());
            var materials=(ICardMaterialApi)media;
            var key=Take(settings.RegisterSetting(new SettingSpec("Saved","材质",SettingValueKind.Text,"\"\"")));
            Take(((ICardMaterialPresetBinding)media).BindMaterialPreset(key));
            var version=new Version(1,0,0);
            PresentationChoices Choices()=>Take(media.GetPresentationChoices(scope,PresentationSlot.BattleMusic,"*"));
            PublishedResourceRef Original(string provider,string id)=>new(new ResourceId(new ProviderId(provider),id),version,
                AtomicFileStore.Digest(AtomicFileStore.Utf8(id)));
            ModuleSession Install(string provider)
            {
                var folder=Path.Combine(root,provider);
                var files=new Dictionary<string,PublishedFile>();
                string PathOf(string id)=>"Resources/Media/"+id+".bin";
                foreach(string id in new[]{"Tune","Bundle","Foil"})
                {
                    string path=Path.Combine(folder,PathOf(id));
                    var bytes=AtomicFileStore.Utf8(id);
                    AtomicFileStore.Write(path,bytes);
                    files.Add(PathOf(id),new PublishedFile(path,"resource",bytes.Length,Original(provider,id).Sha256));
                }
                world.Content.AddPackage(provider,version,folder,files);
                var session=world.Bind(provider,"Gallery");
                var assets=Take(session.GetService<IResourceApi>());
                var view=Take(session.GetService<IPresentationApi>());
                const ResourceSyncPolicy sync=ResourceSyncPolicy.SyncFromHost;
                var bundle=Original(provider,"Bundle");
                Take(assets.RegisterResource(new ResourceDescriptor("Tune",ResourceKind.Audio,version,PathOf("Tune"),
                    Original(provider,"Tune").Sha256,sync).WithUsage(ResourceUse.BattleMusic,"*",ResourceVisibility.Creator)));
                Take(assets.RegisterResource(new ResourceDescriptor("Bundle",ResourceKind.Other,version,PathOf("Bundle"),bundle.Sha256,sync)));
                Take(assets.RegisterResource(new ResourceDescriptor("Foil",ResourceKind.Image,version,PathOf("Foil"),
                    Original(provider,"Foil").Sha256,sync,new[]{bundle}).WithUsage(ResourceUse.CardMaterial,"*",ResourceVisibility.Internal)));
                Take(view.RegisterPresentation(new PresentationDefinition("Tune","同名音乐",PresentationSlot.BattleMusic,"*",provider+"/Tune")));
                Take(view.RegisterPresentation(new PresentationDefinition("Foil","特效",PresentationSlot.CardMaterial,"*",provider+"/Foil",true)
                    .WithCardMaterial(new CardMaterialStyle(bundle,CardMaterialLayer.Frame,"ui.mat","mesh.mat","_Noise",
                        new Dictionary<string,float>{{"_Light",0.5f}},new Dictionary<string,string>(),
                        new[]{new CardMaterialParameter("_Light","亮度",0,1,0.1f)}))));
                return session;
            }
            var old=Install("OldStudio");
            string Prefix(string id)=>Take(materials.GetCardMaterialValues(scope,"*",id+"/Foil")).PresetPrefix;
            string Preset()=>Take(settings.GetEffectiveSetting(key,scope)).PlayerJson!;
            string Expected(string provider)=>"\""+Prefix(provider)+"0.75\"";
            string before=Expected("OldStudio");
            var tx=Take(ops.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),world.Scopes.LocalPlayer,"SelectStyle"))).Transaction!;
            Take(media.SetPreference(tx,Choices(),"OldStudio/Tune"));
            Take(settings.SetPlayerOverride(tx,key,Take(settings.GetEffectiveSetting(key,scope)).Revision,before));
            Check(Take(ops.Commit(tx)).Status==OperationStatus.Committed,"Could not store old preferences");
            old.Close();
            void Recover()=>world.MediaSignals.RecoverPreferences("OldStudio","NewGallery");
            Recover();
            Check(Choices().Selection=="OldStudio/Tune"&&Preset()==before,"Missing provider cleared choices");
            Install("NewGallery");
            var duplicate=Install("GalleryTwo");
            Recover();
            Check(Choices().Selection=="OldStudio/Tune"&&Preset()==before,"Ambiguous declarations rewrote choices");
            duplicate.Close();
            Recover();
            var next=Choices();
            Check(next.Selection=="NewGallery/Tune"&&next.Effective==next.Selection&&Preset()==Expected("NewGallery"),
                "Unique signed originals did not transfer preferences and preset");
            Recover();
            var resources=Take(tools.GetService<IResourceApi>());
            var prior=Original("OldStudio","Tune");
            Check(Choices().Revision.Value==next.Revision.Value&&!resources.ResolveResource(prior.Id,scope).IsSuccess&&
                Take(resources.ResolveResource(prior,scope)).Identity.Equals(prior),"Preference transfer changed archived identity or repeated");
        }
        finally{world.Close();}
    }

    internal static void Lifecycle(string root)
    {
        Handover(Path.Combine(root,"Transfer"));
        var world=new RoundServices("examples",1,root,Console.WriteLine);
        RegistrationAuthority(world);
        var consumer=world.Bind("AuraTools","Runtime");
        var api=Take(consumer.GetService<IWorkshopApi>());
        var examples=(IWorkshopExamples)api;
        int changes=0;
        using var watch=Take(api.ObserveAvailable(()=>changes++));
        var a=Register(world,Path.Combine(root,"One"),"Nebula",true,out var first);
        var b=Register(world,Path.Combine(root,"Two"),"Seashell",false,out var second);
        var scope=world.Scopes.Root;
        var resources=Take(consumer.GetService<IResourceApi>());
        var item=Take(resources.ResolveResource(a.Id,scope));
        Check(changes==2&&Take(api.ListAvailable(WorkKind.PixelEmoji)).Count==2&&
            !examples.CopyExample(b).IsSuccess&&Take(api.ReadRelease(a)).Content.Name==Take(api.ReadRelease(b)).Content.Name,
            "Same display name merged grants or duplicate registration notified twice");
        Check(!resources.RegisterResource(item.Descriptor).IsSuccess,"Tool published an example");
        var own=Take(api.SaveDraft(Take(examples.CopyExample(a))));
        Take(api.SetFavoriteEmoji(a,true));
        world.Content.SetRoomResources(Array.Empty<PublishedResource>());
        Check(Take(api.ListAvailable(WorkKind.PixelEmoji)).Count==0&&!examples.CopyExample(a).IsSuccess&&
            !api.ReadRelease(a).IsSuccess,"Room withdrawal ignored");
        world.Content.SetRoomResources(new[]{item});
        first.Close();
        Check(Take(api.ReadRelease(a)).ProviderExample&&!examples.CopyExample(a).IsSuccess,
            "Remote availability granted local editing");
        world.Content.SetRoomResources(null);
        Check(!api.ReadRelease(a).IsSuccess&&!api.SetFavoriteEmoji(a,true).IsSuccess&&
            Take(api.ListFavoriteEmojis()).Single().Equals(a)&&Take(api.OpenDraft(own.Kind,own.LocalId)).Content.Art!=null,
            "Stale cache restored a withdrawn source or removed personal work");
        second.Close();world.Close();
        var reboot=new RoundServices("examples",2,root,Console.WriteLine);
        try
        {
            var tools=Take(reboot.Bind("AuraTools","Runtime").GetService<IWorkshopApi>());
            Check(Take(tools.ListAvailable(WorkKind.PixelEmoji)).Count==0&&!tools.ReadRelease(a).IsSuccess&&
                Take(tools.ListFavoriteEmojis()).Single().Equals(a)&&tools.OpenDraft(own.Kind,own.LocalId).IsSuccess,
                "Tool-only restart used a cached provider or lost personal data");
            var same=Register(reboot,Path.Combine(root,"One"),"Nebula",true,out var restored);
            Check(same.Equals(a)&&Take(tools.ListAvailable(WorkKind.PixelEmoji)).Single().Equals(a),"Reinstall changed identity");
            var blob=Path.Combine(root,"Cache","Resources","Blobs",a.Sha256+".json");
            var queued=reboot.Content.ResourceStore.CapturePresentation(a);
            File.WriteAllText(blob,"changed");
            Check(!tools.ReadRelease(a).IsSuccess&&!((IWorkshopExamples)tools).CopyExample(a).IsSuccess&&
                Take(tools.ListAvailable(WorkKind.PixelEmoji)).Count==0,"Damaged cache was used");
            bool rejected=false;
            try{queued.Read();}catch(InvalidDataException){rejected=true;}
            Check(rejected,"Queued read bypassed the managed store");
            restored.Close();
        }
        finally{reboot.Close();}
    }
}
