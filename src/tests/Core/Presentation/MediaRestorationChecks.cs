#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Presentation;
using Aura.Core.Presentation.Media;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal static class MediaRestorationChecks
{
    private static void Check(bool condition,string reason)
    {
        if(!condition)throw new InvalidOperationException(reason);
    }

    private static T Ok<T>(Result<T> result)=>
        result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);

    private static void Fail<T>(Result<T> result,CoreErrorCode code)=>
        Check(!result.IsSuccess&&result.Error.Code==code,"Expected "+code+", got "+(result.IsSuccess?"success":result.Error.Code+" "+result.Error.Message));

    private static void InstallPackage(RoundServices world,string root,string provider,
        params (string Id,ResourceKind Kind,ResourceUse Use,string Subject,string Content)[] specs)
    {
        var folder=Path.Combine(root,provider+"-"+Guid.NewGuid().ToString("N").Substring(0,6));
        var files=new Dictionary<string,PublishedFile>(StringComparer.OrdinalIgnoreCase);
        var entries=new List<ResourceDescriptor>();
        var version=new Version(1,0,0);
        foreach(var spec in specs)
        {
            string relative="Resources/"+spec.Id+".bin";
            string full=Path.Combine(folder,relative);
            byte[] bytes=AtomicFileStore.Utf8(spec.Content);
            AtomicFileStore.Write(full,bytes);
            string digest=AtomicFileStore.Digest(bytes);
            files.Add(relative,new PublishedFile(full,"resource",bytes.Length,digest));
            entries.Add(new ResourceDescriptor(spec.Id,spec.Kind,version,relative,digest,ResourceSyncPolicy.SyncFromHost)
                .WithDisplayName(spec.Id)
                .WithUsage(spec.Use,spec.Subject,ResourceVisibility.Player));
        }
        world.Content.AddPackage(provider,version,folder,files);
        // Keep the module session alive on world until world.Close() so resource declarations remain active.
        var session=world.Bind(provider,"Assets."+Guid.NewGuid().ToString("N").Substring(0,6));
        var resources=Ok(session.GetService<IResourceApi>());
        foreach(var entry in entries)Ok(resources.RegisterResource(entry));
    }

    private static IWriteTransaction BeginTx(IOperationApi ops,ScopeRef scope,OwnerRef actor,string action="MediaEdit")=>
        Ok(ops.BeginOperation(new OperationRequest(scope,Guid.NewGuid().ToString("N"),actor,action))).Transaction!;

    private static void SetBoolean(ISettingsApi settings,IOperationApi ops,ScopeRef scope,OwnerRef actor,string key,bool value)
    {
        var snap=Ok(settings.GetEffectiveSetting(key,scope));
        var tx=BeginTx(ops,scope,actor);
        Ok(settings.SetPlayerOverride(tx,key,snap.Revision,value?"true":"false"));
        Check(Ok(ops.Commit(tx)).Status==OperationStatus.Committed,"Failed to commit boolean setting "+key);
    }

    private static void SetText(ISettingsApi settings,IOperationApi ops,ScopeRef scope,OwnerRef actor,string key,string value)
    {
        var snap=Ok(settings.GetEffectiveSetting(key,scope));
        var tx=BeginTx(ops,scope,actor);
        Ok(settings.SetPlayerOverride(tx,key,snap.Revision,JsonConvert.SerializeObject(value)));
        Check(Ok(ops.Commit(tx)).Status==OperationStatus.Committed,"Failed to commit text setting "+key);
    }

    private static void CheckSettingsAndDeprecation(string root)
    {
        var world=new RoundServices("media-settings",1,root,_=>{});
        var mod=world.Bind("TestMod","Media");
        var solar=world.Bind("Terrias","SolarMemory");
        try
        {
            world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"p1");
            world.Settings.RefreshProfile();
            var scope=world.Scopes.Root;
            var settings=Ok(mod.GetService<ISettingsApi>());
            var media=Ok(mod.GetService<IPresentationApi>());
            var ops=Ok(mod.GetService<IOperationApi>());
            var syncApi=(IPresentationSyncApi)media;

            foreach(var slot in new[]{
                PresentationSlot.RoleSkin,PresentationSlot.CardFrame,PresentationSlot.BattleMusic,
                PresentationSlot.CardSound,PresentationSlot.Voice,PresentationSlot.SkillScene,
                PresentationSlot.MealScene,PresentationSlot.LowHealthScene,PresentationSlot.CardScene})
            {
                var enabled=Ok(settings.GetEffectiveSetting("Core/Media."+slot+".Enabled",scope));
                Check(enabled.Kind==SettingValueKind.Boolean&&enabled.EffectiveJson=="true",
                    "Missing or unexpected switch default for "+slot);
                var sync=Ok(settings.GetEffectiveSetting("Core/Media."+slot+".Sync",scope));
                Check(sync.Kind==SettingValueKind.Text,"Missing sync setting for "+slot);
            }

            Check(Ok(syncApi.GetSyncState(scope,PresentationSlot.RoleSkin)).EffectivePolicy==PresentationSlotSyncPolicy.Shareable&&
                Ok(syncApi.GetSyncState(scope,PresentationSlot.SkillScene)).EffectivePolicy==PresentationSlotSyncPolicy.Shareable&&
                Ok(syncApi.GetSyncState(scope,PresentationSlot.MealScene)).EffectivePolicy==PresentationSlotSyncPolicy.Shareable&&
                Ok(syncApi.GetSyncState(scope,PresentationSlot.LowHealthScene)).EffectivePolicy==PresentationSlotSyncPolicy.Shareable&&
                Ok(syncApi.GetSyncState(scope,PresentationSlot.CardFrame)).EffectivePolicy==PresentationSlotSyncPolicy.Local&&
                Ok(syncApi.GetSyncState(scope,PresentationSlot.CardMaterial)).EffectivePolicy==PresentationSlotSyncPolicy.Local&&
                Ok(syncApi.GetSyncState(scope,PresentationSlot.CardArtwork)).EffectivePolicy==PresentationSlotSyncPolicy.Local&&
                Ok(syncApi.GetSyncState(scope,PresentationSlot.BattleMusic)).EffectivePolicy==PresentationSlotSyncPolicy.Local&&
                Ok(syncApi.GetSyncState(scope,PresentationSlot.CardSound)).EffectivePolicy==PresentationSlotSyncPolicy.Local&&
                Ok(syncApi.GetSyncState(scope,PresentationSlot.Voice)).EffectivePolicy==PresentationSlotSyncPolicy.FollowDeclaration&&
                Ok(syncApi.GetSyncState(scope,PresentationSlot.CardScene)).EffectivePolicy==PresentationSlotSyncPolicy.FollowDeclaration,
                "Unexpected default sync policy matrix.");

            // Fixed local slots cannot be overridden to Shareable.
            var frameSync=Ok(settings.GetEffectiveSetting("Core/Media.CardFrame.Sync",scope));
            var badTx=BeginTx(ops,scope,world.Scopes.LocalPlayer);
            Fail(settings.SetPlayerOverride(badTx,"Core/Media.CardFrame.Sync",frameSync.Revision,JsonConvert.SerializeObject("Shareable")),
                CoreErrorCode.InvalidInput);
            Ok(ops.Cancel(badTx,CancelReason.Requested));

            // Story routes are not personal settings. Only a registered mode page may trigger them.
            foreach(string key in new[]{"Core/Media.RouteStory","Core/Media.Subjects.RouteStory","Core/Media.RouteStory.Enabled","Core/Media.RouteStory.Sync"})
                Fail(settings.GetEffectiveSetting(key,scope),CoreErrorCode.SourceUnavailable);
            InstallPackage(world,root,"TestMod",("EvtVid",ResourceKind.Image,ResourceUse.RouteStory,"*","evt-img"),
                ("StoryVid",ResourceKind.Image,ResourceUse.RouteStory,"Terrias_terrias_Sub_solar_memory_black_sun_after","story-img"));
            Fail(media.RegisterPresentation(new PresentationDefinition("OrdEvt","普通事件",PresentationSlot.RouteStory,"ordinary_evt","TestMod/EvtVid")),
                CoreErrorCode.InvalidInput);
            Fail(((IRegisteredPresentationSubjects)media).ListSubjects(scope,PresentationSlot.RouteStory),CoreErrorCode.InvalidInput);
            Fail(media.GetPresentationChoices(scope,PresentationSlot.RouteStory,"ordinary_evt"),CoreErrorCode.InvalidInput);
            Fail(media.RequestPresentation(new PresentationRequest(scope,PresentationSlot.RouteStory,"ordinary_evt","evt-1","s1")),
                CoreErrorCode.InvalidInput);
            Check(world.MediaSignals.NativeSignal(scope,PresentationSlot.RouteStory,"ordinary_evt","evt-2","s2")==null,
                "An unrelated event emitted a mode story signal.");

            // SolarMemory forced route story remains supported internally.
            const string storySubject="Terrias_terrias_Sub_solar_memory_black_sun_after";
            var routes=(IRouteStoryPresentation)Ok(solar.GetService<IPresentationApi>());
            Ok(routes.RegisterRouteStory("SolarMemory",storySubject));
            Ok(media.RegisterPresentation(new PresentationDefinition("SolarIntro","日耀剧情",PresentationSlot.RouteStory,storySubject,"TestMod/StoryVid",true,10,1)));
            var adventure=world.Scopes.Open(ScopeKind.Adventure,scope,OwnerRef.System,"solar-adv");
            bool continued=false;
            var gate=world.MediaSignals.EnterRouteStory(adventure,"Terrias","SolarMemory",storySubject,()=>"save-solar",0,0,()=>true);
            Check(gate!=null,"SolarMemory forced route story did not enter.");
            gate!.Continue(()=>continued=true);
            world.NetworkActions.FrameTick();
            Check(continued,"SolarMemory forced route story failed to release when offline/headless.");
            world.Scopes.Close(adventure);
        }
        finally{solar.Close();mod.Close();world.Close();}
    }

    private static void CheckSwitchesAndRoleCgBoundaries(string root)
    {
        var world=new RoundServices("media-switches",1,root,_=>{});
        var mod=world.Bind("ShowMod","Media");
        try
        {
            world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"p1");
            world.Settings.RefreshProfile();
            var scope=world.Scopes.Root;
            var settings=Ok(mod.GetService<ISettingsApi>());
            var media=Ok(mod.GetService<IPresentationApi>());
            var ops=Ok(mod.GetService<IOperationApi>());

            InstallPackage(world,root,"ShowMod",
                ("Frame",ResourceKind.Image,ResourceUse.CardFrame,"card_1","frame"),
                ("Art",ResourceKind.Image,ResourceUse.CardArtwork,"card_1","art"),
                ("SkillImg",ResourceKind.Image,ResourceUse.SkillScene,"skill_1","skill"),
                ("MealImg",ResourceKind.Image,ResourceUse.MealScene,PresentationSubjects.Meal("Hero"),"meal"),
                ("DyingImg",ResourceKind.Image,ResourceUse.LowHealthScene,PresentationSubjects.LowHealthScene("Hero"),"dying"),
                ("LowVoice",ResourceKind.Audio,ResourceUse.Voice,PresentationSubjects.LowHealth("Hero"),"voice"));

            Ok(media.RegisterPresentation(new PresentationDefinition("CardFrame1","卡框",PresentationSlot.CardFrame,"card_1","ShowMod/Frame",true)));
            Ok(media.RegisterPresentation(new PresentationDefinition("CardArt1","卡画",PresentationSlot.CardArtwork,"card_1","ShowMod/Art",true)));
            Ok(media.RegisterPresentation(new PresentationDefinition("Skill1","技能CG",PresentationSlot.SkillScene,"skill_1","ShowMod/SkillImg",true)));
            Ok(media.RegisterPresentation(new PresentationDefinition("Meal1","美餐CG",PresentationSlot.MealScene,PresentationSubjects.Meal("Hero"),"ShowMod/MealImg",true)));
            Ok(media.RegisterPresentation(new PresentationDefinition("Dying1","低血量CG",PresentationSlot.LowHealthScene,PresentationSubjects.LowHealthScene("Hero"),"ShowMod/DyingImg",true)));
            Ok(media.RegisterPresentation(new PresentationDefinition("LowV1","受伤语音",PresentationSlot.Voice,PresentationSubjects.LowHealth("Hero"),"ShowMod/LowVoice",true)));

            var subjects=(IRegisteredPresentationSubjects)media;
            Check(Ok(subjects.ListSubjects(scope,PresentationSlot.LowHealthScene)).ContainsKey(PresentationSubjects.LowHealthScene("Hero")),
                "LowHealthScene subject was not listed.");

            // CardFrame switch is master for CardFrame, CardMaterial and CardArtwork.
            Check(world.MediaSignals.PersonalAssets(scope,PresentationSlot.CardFrame,"card_1").Length==1&&
                world.MediaSignals.PersonalAssets(scope,PresentationSlot.CardArtwork,"card_1").Length==1,
                "Card visual assets should resolve while CardFrame is enabled.");
            SetBoolean(settings,ops,scope,world.Scopes.LocalPlayer,"Core/Media.CardFrame.Enabled",false);
            Check(world.MediaSignals.PersonalAssets(scope,PresentationSlot.CardFrame,"card_1").Length==0&&
                world.MediaSignals.PersonalAssets(scope,PresentationSlot.CardArtwork,"card_1").Length==0&&
                Ok(media.GetPresentationChoices(scope,PresentationSlot.CardMaterial,"*")).Source==PresentationSource.Native,
                "Disabling Core/Media.CardFrame.Enabled did not disable all card visual consumers.");
            SetBoolean(settings,ops,scope,world.Scopes.LocalPlayer,"Core/Media.CardFrame.Enabled",true);
            Check(world.MediaSignals.PersonalAssets(scope,PresentationSlot.CardArtwork,"card_1").Length==1,
                "Re-enabling CardFrame did not restore card visual consumers.");

            // SkillScene is master for Role CG, while SkillScene/MealScene/LowHealthScene keep independent triggers.
            SetBoolean(settings,ops,scope,world.Scopes.LocalPlayer,"Core/Media.SkillScene.Enabled",false);
            Check(world.MediaSignals.PersonalAssets(scope,PresentationSlot.SkillScene,"skill_1").Length==0&&
                world.MediaSignals.PersonalAssets(scope,PresentationSlot.MealScene,PresentationSubjects.Meal("Hero")).Length==0&&
                world.MediaSignals.PersonalAssets(scope,PresentationSlot.LowHealthScene,PresentationSubjects.LowHealthScene("Hero")).Length==0,
                "Disabling master Core/Media.SkillScene.Enabled did not disable all three Role CG triggers.");

            SetBoolean(settings,ops,scope,world.Scopes.LocalPlayer,"Core/Media.SkillScene.Enabled",true);
            SetBoolean(settings,ops,scope,world.Scopes.LocalPlayer,"Core/Media.SkillScene.Trigger",false);
            Check(world.MediaSignals.PersonalAssets(scope,PresentationSlot.SkillScene,"skill_1").Length==0&&
                world.MediaSignals.PersonalAssets(scope,PresentationSlot.MealScene,PresentationSubjects.Meal("Hero")).Length==1&&
                world.MediaSignals.PersonalAssets(scope,PresentationSlot.LowHealthScene,PresentationSubjects.LowHealthScene("Hero")).Length==1,
                "disabling only skill CG also silenced meal or dying CG");
            SetBoolean(settings,ops,scope,world.Scopes.LocalPlayer,"Core/Media.SkillScene.Trigger",true);
            SetBoolean(settings,ops,scope,world.Scopes.LocalPlayer,"Core/Media.MealScene.Enabled",false);
            SetBoolean(settings,ops,scope,world.Scopes.LocalPlayer,"Core/Media.LowHealthScene.Enabled",false);
            Check(world.MediaSignals.PersonalAssets(scope,PresentationSlot.SkillScene,"skill_1").Length==1&&
                world.MediaSignals.PersonalAssets(scope,PresentationSlot.MealScene,PresentationSubjects.Meal("Hero")).Length==0&&
                world.MediaSignals.PersonalAssets(scope,PresentationSlot.LowHealthScene,PresentationSubjects.LowHealthScene("Hero")).Length==0,
                "Sub-switches MealScene/LowHealthScene did not independently gate consumption.");

            // LowHealthScene is independent from LowHealth 35% Voice.
            Check(world.MediaSignals.NativeSignal(scope,PresentationSlot.Voice,PresentationSubjects.LowHealth("Hero"),"hurt-1","low")!=null&&
                world.MediaSignals.NativeSignal(scope,PresentationSlot.LowHealthScene,PresentationSubjects.LowHealthScene("Hero"),"dying-1","dying")==null,
                "LowHealth voice and LowHealthScene should be governed independently.");
        }
        finally{mod.Close();world.Close();}
    }

    private static void CheckMultiplayerSyncAndFallback(string root)
    {
        var host=new RoundServices("sync-host",1,Path.Combine(root,"host"),_=>{});
        var guest=new RoundServices("sync-guest",1,Path.Combine(root,"guest"),_=>{});
        var hMod=host.Bind("SyncMod","Media");
        var hAura=host.Bind("AuraTools","SyncOverride");
        var gMod=guest.Bind("SyncMod","Media");
        try
        {
            host.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"host");
            host.Scopes.Authority=()=>true;
            host.Settings.RefreshProfile();
            guest.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"guest");
            guest.Scopes.Authority=()=>false;
            guest.Settings.RefreshProfile();

            static void SetupAssets(RoundServices w,string r,string skinDigestSuffix)
            {
                InstallPackage(w,r,"SyncMod",
                    ("SkinA",ResourceKind.Skin,ResourceUse.RoleSkin,"HeroA","skin-a-"+skinDigestSuffix),
                    ("SkinB",ResourceKind.Skin,ResourceUse.RoleSkin,"HeroB","skin-b"),
                    ("RoleCg",ResourceKind.Image,ResourceUse.SkillScene,"skill_a","cg-a"),
                    ("LowCg",ResourceKind.Image,ResourceUse.LowHealthScene,PresentationSubjects.LowHealthScene("HeroA"),"low-cg-a"),
                    ("CardSnd",ResourceKind.Audio,ResourceUse.CardSound,"*","card-snd"),
                    ("VoiceShare",ResourceKind.Audio,ResourceUse.Voice,PresentationSubjects.SkillVoice("skill_a"),"voice-share"),
                    ("VoiceLocal",ResourceKind.Audio,ResourceUse.Voice,PresentationSubjects.Selection("HeroA"),"voice-local"),
                    ("CardCgShare",ResourceKind.Image,ResourceUse.CardScene,"card_a","card-cg-share"),
                    ("CardCgDefault",ResourceKind.Image,ResourceUse.CardScene,"card_b","card-cg-default"));
                var m=Ok(w.Bind("SyncMod","Defs").GetService<IPresentationApi>());
                Ok(m.RegisterPresentation(new PresentationDefinition("SkinA","皮肤A",PresentationSlot.RoleSkin,"HeroA","SyncMod/SkinA",true)));
                Ok(m.RegisterPresentation(new PresentationDefinition("SkinB","皮肤B",PresentationSlot.RoleSkin,"HeroB","SyncMod/SkinB",true)));
                Ok(m.RegisterPresentation(new PresentationDefinition("RoleCg","技能CG",PresentationSlot.SkillScene,"skill_a","SyncMod/RoleCg",true)));
                Ok(m.RegisterPresentation(new PresentationDefinition("LowCg","低血CG",PresentationSlot.LowHealthScene,PresentationSubjects.LowHealthScene("HeroA"),"SyncMod/LowCg",true)));
                Ok(m.RegisterPresentation(new PresentationDefinition("CardSnd","出牌音",PresentationSlot.CardSound,"*","SyncMod/CardSnd",true)
                    .WithSyncPolicy(PresentationSyncPolicy.Shareable)));
                Ok(m.RegisterPresentation(new PresentationDefinition("VoiceShare","技能语音",PresentationSlot.Voice,PresentationSubjects.SkillVoice("skill_a"),"SyncMod/VoiceShare",true)
                    .WithSyncPolicy(PresentationSyncPolicy.Shareable)));
                Ok(m.RegisterPresentation(new PresentationDefinition("VoiceLocal","选角语音",PresentationSlot.Voice,PresentationSubjects.Selection("HeroA"),"SyncMod/VoiceLocal",true)
                    .WithSyncPolicy(PresentationSyncPolicy.Local)));
                Ok(m.RegisterPresentation(new PresentationDefinition("CardCgShare","卡牌CG共享",PresentationSlot.CardScene,"card_a","SyncMod/CardCgShare",true)
                    .WithSyncPolicy(PresentationSyncPolicy.Shareable)));
                Ok(m.RegisterPresentation(new PresentationDefinition("CardCgDefault","卡牌CG未声明",PresentationSlot.CardScene,"card_b","SyncMod/CardCgDefault",true)));
            }

            SetupAssets(host,Path.Combine(root,"hpkg"),"same");
            SetupAssets(guest,Path.Combine(root,"gpkg"),"same");

            // Verify declaration policy preserved across fluent builders.
            var chained=new PresentationDefinition("Chain","链式",PresentationSlot.CardScene,"card_a","SyncMod/CardCgShare")
                .WithSyncPolicy(PresentationSyncPolicy.Shareable)
                .WithFallbacks("SyncMod/CardCgDefault");
            Check(chained.SyncPolicy==PresentationSyncPolicy.Shareable&&chained.OrderedFallbacks,
                "Fluent PresentationDefinition builder dropped SyncPolicy or OrderedFallbacks.");

            // Wire connected room between host and guest.
            host.NetworkActions.SetServer(true);
            var sender=new NetworkActionService.Sender("guest",false,()=>true);
            guest.NetworkActions.SetClient(wire=>host.NetworkActions.ReceiveFromClient(sender,wire,reply=>guest.NetworkActions.ReceiveFromHost(reply)));
            guest.NetworkActions.Hello();
            host.NetworkActions.SetMembers("host",new[]{"host","guest"});
            Check(host.MediaSignals.IsConnectedRoom&&guest.MediaSignals.IsConnectedRoom,"Failed to connect host and guest room.");

            var hAdv=host.Scopes.Open(ScopeKind.Adventure,host.Scopes.Root,OwnerRef.System,"h-adv");
            var hBat=host.Scopes.Open(ScopeKind.Battle,hAdv,OwnerRef.System,"h-bat");
            var gAdv=guest.Scopes.Open(ScopeKind.Adventure,guest.Scopes.Root,OwnerRef.System,"g-adv");
            var gBat=guest.Scopes.Open(ScopeKind.Battle,gAdv,OwnerRef.System,"g-bat");
            var gMedia=Ok(gMod.GetService<IPresentationApi>());
            var hAuraSettings=Ok(hAura.GetService<ISettingsApi>());
            var hOps=Ok(hMod.GetService<IOperationApi>());
            var hSettings=Ok(hMod.GetService<ISettingsApi>());

            int RemoteCount(PresentationSlot slot,string step)=>
                Ok(gMedia.GetRecent(gBat)).Count(r=>r.Slot==slot&&r.Step==step&&r.Operation.StartsWith("remote/host/",StringComparison.Ordinal));

            // 1. Default Shareable (RoleSkin, SkillScene, LowHealthScene) sync cleanly.
            host.MediaSignals.SyncLocalRoleSkin(hBat,"HeroA");
            Check(guest.MediaSignals.RemoteRoleSkin(gBat,"host","HeroA").Length==1,
                "Shareable RoleSkin did not sync to teammate.");
            // Character swap fallback: teammate changed to HeroB while sender skin was HeroA.
            Check(guest.MediaSignals.RemoteRoleSkin(gBat,"host","HeroB").Length==0,
                "Mismatched character skin did not fall back to native.");
            host.MediaSignals.SyncLocalRoleSkin(hBat,"HeroB");
            guest.MediaSignals.SetKnownMemberCareer("host","HeroB");
            Check(guest.MediaSignals.RemoteRoleSkin(gBat,"host","HeroA").Length==0,
                "Changing known teammate career did not clear previous remote skin.");

            host.MediaSignals.SyncLocalRoleSkin(hBat,"HeroA");
            guest.MediaSignals.SetKnownMemberCareer("host","HeroA");
            Check(guest.MediaSignals.RemoteRoleSkin(gBat,"host","HeroA").Length==1,"Re-syncing matched RoleSkin failed.");

            // AuraTools field default override stops RoleSkin sharing and falls back to native.
            Ok(hAuraSettings.DeclareDefaultOverride("Core/Media.RoleSkin.Sync",JsonConvert.SerializeObject("Local")));
            Check(guest.MediaSignals.RemoteRoleSkin(gBat,"host","HeroA").Length==0,
                "AuraTools default override to Local did not withdraw shared skin.");
            Ok(hAuraSettings.WithdrawDefaultOverride("Core/Media.RoleSkin.Sync"));
            Check(guest.MediaSignals.RemoteRoleSkin(gBat,"host","HeroA").Length==1,
                "Withdrawing AuraTools override did not restore Shareable skin.");

            // RoleCG defaults Shareable -> broadcasts and accepted.
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.SkillScene,"skill_a","op-skill-1","confirmed-skill","HeroA");
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.LowHealthScene,PresentationSubjects.LowHealthScene("HeroA"),"op-low-1","dying","HeroA");
            Check(RemoteCount(PresentationSlot.SkillScene,"confirmed-skill")==1&&
                RemoteCount(PresentationSlot.LowHealthScene,"dying")==1,
                "Default Shareable Role CG triggers did not sync to guest.");

            // CardSound defaults Local (even if definition marked Shareable) -> does NOT sync until overridden to Shareable.
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.CardSound,"card_1","op-cs-1","paid-card-sound");
            Check(RemoteCount(PresentationSlot.CardSound,"paid-card-sound")==0,
                "CardSound synced despite Local default.");
            SetText(hSettings,hOps,host.Scopes.Root,host.Scopes.LocalPlayer,"Core/Media.CardSound.Sync","Shareable");
            var gSettings=Ok(gMod.GetService<ISettingsApi>());
            var gOps=Ok(gMod.GetService<IOperationApi>());
            SetText(gSettings,gOps,guest.Scopes.Root,guest.Scopes.LocalPlayer,"Core/Media.CardSound.Sync","Shareable");
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.CardSound,"card_1","op-cs-2","paid-card-sound");
            Check(RemoteCount(PresentationSlot.CardSound,"paid-card-sound")==1,
                "Overridden Shareable CardSound failed to sync.");

            // Voice & CardScene follow declaration (Shareable syncs; Local or Inherit does not sync).
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.Voice,PresentationSubjects.SkillVoice("skill_a"),"op-v1","vocal","HeroA");
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.Voice,PresentationSubjects.Selection("HeroA"),"op-v2","vocal","HeroA");
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.CardScene,"card_a","op-ccg1","card-cg");
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.CardScene,"card_b","op-ccg2","card-cg");
            Check(RemoteCount(PresentationSlot.Voice,"vocal")==1&&RemoteCount(PresentationSlot.CardScene,"card-cg")==1,
                "FollowDeclaration Voice/CardScene failed to follow per-definition Shareable/Local policy.");

            // Unavailable / mismatched SHA on receiver falls back cleanly to native.
            var mismatchGuest=new RoundServices("sync-mismatch",1,Path.Combine(root,"mismatch"),_=>{});
            try
            {
                mismatchGuest.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"guest");
                mismatchGuest.Settings.RefreshProfile();
                SetupAssets(mismatchGuest,Path.Combine(root,"mpkg"),"different-digest");
                mismatchGuest.NetworkActions.SetClient(wire=>host.NetworkActions.ReceiveFromClient(sender,wire,reply=>mismatchGuest.NetworkActions.ReceiveFromHost(reply)));
                mismatchGuest.NetworkActions.Hello();
                host.NetworkActions.SetMembers("host",new[]{"host","guest"});
                var mAdv=mismatchGuest.Scopes.Open(ScopeKind.Adventure,mismatchGuest.Scopes.Root,OwnerRef.System,"m-adv");
                var mBat=mismatchGuest.Scopes.Open(ScopeKind.Battle,mAdv,OwnerRef.System,"m-bat");
                host.MediaSignals.SyncLocalRoleSkin(hBat,"HeroA");
                Check(mismatchGuest.MediaSignals.RemoteRoleSkin(mBat,"host","HeroA").Length==0,
                    "Mismatched SHA remote skin was not rejected back to native.");
                mismatchGuest.Scopes.Close(mBat);
                mismatchGuest.Scopes.Close(mAdv);
            }
            finally{mismatchGuest.Close();}

            // Scope exit and profile change clean up state cleanly.
            host.Scopes.Close(hBat);
            guest.Scopes.Close(gBat);
            Check(guest.MediaSignals.RemoteRoleSkin(gAdv,"host","HeroA").Length==0,"Closing battle did not clear remote skins.");
        }
        finally{gMod.Close();hAura.Close();hMod.Close();guest.Close();host.Close();}
    }

    private static void CheckMediaPanelWhenLoaded(string root)
    {
        var assembly=AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a=>a.GetName().Name=="AuraTools.Runtime");
        if(assembly==null)return;
        var panelType=assembly.GetType("AuraTools.Presentation.MediaPanel",throwOnError:false);
        if(panelType==null)return;
        var world=new RoundServices("media-panel-ui",1,root,_=>{});
        var aura=world.Bind("AuraTools","Runtime");
        try
        {
            world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"player1");
            world.Settings.RefreshProfile();
            InstallPackage(world,root,"TestArt",
                ("SkinOne",ResourceKind.Skin,ResourceUse.RoleSkin,"HeroAlpha","s1"),
                ("SkinTwo",ResourceKind.Skin,ResourceUse.RoleSkin,"HeroBeta","s2"),
                ("CardMatTex",ResourceKind.Image,ResourceUse.CardMaterial,"*","mat"));
            var media=Ok(aura.GetService<IPresentationApi>());
            Ok(media.RegisterPresentation(new PresentationDefinition("SkinA","英雄Alpha皮肤",PresentationSlot.RoleSkin,"HeroAlpha","TestArt/SkinOne",true)));
            Ok(media.RegisterPresentation(new PresentationDefinition("SkinB","英雄Beta皮肤",PresentationSlot.RoleSkin,"HeroBeta","TestArt/SkinTwo",false)));

            using var panel=(IDisposable)Activator.CreateInstance(panelType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{aura},null)!;
            var registerMethod=panelType.GetMethod("Register",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)!;
            Ok((Result<Unit>)registerMethod.Invoke(panel,null)!);

            var routes=world.Views.Gui.Routes(GuiArea.Settings).Select(r=>r.Entry.Id).ToArray();
            foreach(string id in new[]{"Media","Media.Skin","Media.Frame","Media.Sound","Media.CardSound","Media.Voice","Media.Scene","Media.CardScene"})
                Check(routes.Contains(id),"Missing expected GUI route "+id);

            ViewHost.Instance Current()=>Ok(world.Views.Mount(world.Views.Visible(ViewSurface.SettingsDetail).Single(v=>v.Id.LocalId=="MediaSettings"),world.Scopes.Root));

            // Overview hides internal RouteStory.
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media")));
            Check(!Current().Components.ContainsKey("SlotRouteStory"),"Overview still exposed internal RouteStory.");

            // Media.Skin: filter subjects + global (*), switch toggle and sync policy toggle.
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Skin")));
            var skinView=Current();
            Check(skinView.Components.ContainsKey("SubjectSearch")&&skinView.Components.ContainsKey("Subject")&&
                skinView.Components.ContainsKey("ToggleEnabled")&&skinView.Components.ContainsKey("Sync.Local"),
                "Media.Skin missed subject search, global target, switch or sync controls.");
            Ok(world.Views.Input(skinView,"SubjectSearch","Beta"));
            var filtered=Current();
            Check(filtered.Components.ContainsKey("Subject")&&
                filtered.Components.Values.Any(c=>c.Key.StartsWith("Registered",StringComparison.Ordinal)&&c.Text.Contains("Beta"))&&
                !filtered.Components.Values.Any(c=>c.Key.StartsWith("Registered",StringComparison.Ordinal)&&c.Text.Contains("Alpha")),
                "Subject search did not filter to HeroBeta while preserving global (*).");
            Ok(world.Views.Input(filtered,"ToggleEnabled"));
            Check(world.MediaSignals.PersonalAssets(world.Scopes.Root,PresentationSlot.RoleSkin,"HeroAlpha").Length==0,
                "UI toggle in Media.Skin did not turn off consumption.");
            Ok(world.Views.Input(Current(),"ToggleEnabled"));
            Ok(world.Views.Input(Current(),"Sync.Local"));
            Check(Ok(((IPresentationSyncApi)media).GetSyncState(world.Scopes.Root,PresentationSlot.RoleSkin)).EffectivePolicy==PresentationSlotSyncPolicy.Local,
                "UI sync selector did not switch RoleSkin to Local.");

            // Media.Frame & Media.Scene sub-tabs.
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Frame")));
            Check(Current().Components.ContainsKey("SubSlot.CardMaterial")&&Current().Components.ContainsKey("SubSlot.CardArtwork"),
                "Media.Frame did not expose CardMaterial and CardArtwork sub-tabs.");
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Scene")));
            Ok(world.Views.Input(Current(),"SubSlot.LowHealthScene"));
            var lowView=Current();
            Check(lowView.Components.ContainsKey("ToggleEnabled")&&lowView.Components.ContainsKey("ToggleTriggerEnabled"),
                "Media.Scene LowHealthScene sub-tab missed master or independent trigger switch.");
            Ok(world.Views.Input(lowView,"Back"));
            world.Scopes.CloseOwner(world.Scopes.LocalPlayer);
            Check(Current().Root.Kind==ComponentKind.Hidden,"Closing local player did not hide MediaPanel.");
        }
        finally{aura.Close();world.Close();}
    }

    internal static void Run(string root)
    {
        string isolated=Path.Combine(root,"MediaRestoration-"+Guid.NewGuid().ToString("N").Substring(0,6));
        Directory.CreateDirectory(isolated);
        CheckSettingsAndDeprecation(Path.Combine(isolated,"settings"));
        CheckSwitchesAndRoleCgBoundaries(Path.Combine(isolated,"switches"));
        CheckMultiplayerSyncAndFallback(Path.Combine(isolated,"sync"));
        CheckMediaPanelWhenLoaded(Path.Combine(isolated,"panel"));
    }
}
