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

internal static partial class MediaRestorationChecks
{
    private static void CheckPaidCardScenes()
    {
        Check(CardSceneHistory.Active(FightType.Player)&&CardSceneHistory.Active(FightType.OtherTurn)&&
            !new[]{FightType.None,FightType.Win,FightType.Loss,FightType.Escape}.Any(CardSceneHistory.Active),
            "A late card CG started while the fight was settling.");
        var history=new CardSceneHistory();
        var self=new OwnerRef(OwnerKind.Player,"a");
        var other=new OwnerRef(OwnerKind.Player,"b");
        Check(!history.Observe(self,"charge",0,true,self)&&!history.Observe(self,"charge",0,true,self),
            "Payment or failed effects must not start or consume a card scene.");
        Check(history.Observe(self,"charge",1,true,self)&&!history.Observe(self,"charge",2,true,self)&&
            !history.Observe(self,"charge",1,true,self),"Only the first successful step of the same play may trigger.");
        Check(!history.Observe(self,"past",1,false,null)&&!history.Observe(self,"past",1,true,self),
            "A historical snapshot replayed.");
        Check(!history.Observe(other,"peer",1,true,self),"A peer payment was also played locally.");
        Check(history.Observe(other,"charge",1,true,null),"Play ids must be scoped to their owners.");
        history.Clear();
        Check(history.Observe(self,"past",1,true,self),"A new battle inherited the old scene history.");
    }

    private static void Check(bool condition,string reason)
    {
        if(!condition)throw new InvalidOperationException(reason);
    }

    private static T Ok<T>(Result<T> result)=>
        result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);

    private static void Fail<T>(Result<T> result,CoreErrorCode code)=>
        Check(!result.IsSuccess&&result.Error.Code==code,"Expected "+code+", got "+(result.IsSuccess?"success":result.Error.Code+" "+result.Error.Message));

    private static void InstallPackage(RoundServices world,string root,string provider,
        params (string Id,ResourceKind Kind,ResourceUse Use,string Subject,string Content)[] specs)=>
        InstallVisiblePackage(world,root,provider,ResourceVisibility.Player,specs);

    private static void InstallVisiblePackage(RoundServices world,string root,string provider,ResourceVisibility visibility,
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
                .WithUsage(spec.Use,spec.Subject,visibility));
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
                ("FilmFull",ResourceKind.Video,ResourceUse.SkillScene,"film","regular"),
                ("FilmSoft",ResourceKind.Video,ResourceUse.SkillScene,"film","quiet"),
                ("FilmStill",ResourceKind.Image,ResourceUse.SkillScene,"film","poster"),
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

            CheckSkillFilms(world,scope,settings,ops,media);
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
                    ("CardCgShare",ResourceKind.Video,ResourceUse.CardScene,"card_a","card-cg-share"),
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
                Ok(m.RegisterPresentation(new PresentationDefinition("CardCgShare","卡牌CG共享",PresentationSlot.CardScene,"card_a","SyncMod/CardCgShare",true,30,2)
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
            guest.NetworkActions.Hello();
            Check(host.NetworkActions.CurrentBattleToken(hBat).Length>0&&host.NetworkActions.CurrentBattleToken(hBat)==guest.NetworkActions.CurrentBattleToken(gBat),
                "The two players must bind the same battle before sharing a skill.");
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

            const PresentationSlot card=PresentationSlot.CardScene;
            string token=host.NetworkActions.CurrentBattleToken(hBat);
            foreach(var signal in new[]{card,PresentationSlot.CardSound,PresentationSlot.SkillScene})
                Check(guest.MediaSignals.CurrentSignal(gBat,signal,token)&&!guest.MediaSignals.CurrentSignal(gBat,signal,"")&&
                    !guest.MediaSignals.CurrentSignal(gBat,signal,token+"-old")&&!guest.MediaSignals.CurrentSignal(gAdv,signal,token),
                    "Combat audio and cinematics require the live receiving battle.");
            var single=host.MediaSignals.PersonalAssets(hBat,card,"card_a").Single();
            bool AcceptCard(string subject)=>guest.MediaSignals.VerifyRemoteCandidates(gBat,card,subject,new[]{single}).Length==1;
            Check(single.Kind=="Video"&&single.Seconds==2&&!single.SkillFilm&&AcceptCard("card_a")&&!AcceptCard("card_b"),
                "The published movie must be bound to the declared card.");
            single.Seconds=3;
            Check(!AcceptCard("card_a"),"Wrong card duration was accepted.");
            single.Seconds=2;
            var current=single.Digest;
            single.Digest=new string('0',64);
            Check(!AcceptCard("card_a"),"Old card revision was accepted.");
            single.Digest=current;
            var offer=Ok(gMedia.GetPresentationChoices(gBat,card,"card_a"));
            var cardTx=BeginTx(gOps,guest.Scopes.Root,guest.Scopes.LocalPlayer);
            Ok(gMedia.SetPreference(cardTx,Ok(gMedia.GetPresentationChoices(guest.Scopes.Root,card,"card_a")),single.Id));
            Check(Ok(gOps.Commit(cardTx)).Status==OperationStatus.Committed,"Card scene preference failed.");
            SetBoolean(gSettings,gOps,guest.Scopes.Root,guest.Scopes.LocalPlayer,"Core/Media.SkillScene.ReducedMotion",true);
            var chosen=guest.MediaSignals.PersonalAssets(gBat,card,"card_a").Single();
            Check(chosen.Identity==single.Identity&&Ok(gMedia.GetPresentationChoices(gBat,card,"card_a")).Selection==single.Id&&
                offer.Options.Single(o=>o.Id==single.Id).Resource==chosen.Resource,"Skill preferences changed the card scene.");
            SetBoolean(gSettings,gOps,guest.Scopes.Root,guest.Scopes.LocalPlayer,"Core/Media.CardScene.Enabled",false);
            Check(!AcceptCard("card_a")&&guest.MediaSignals.NativeSignal(gBat,card,"card_a","muted","card-cg")==null,
                "Disabling card scenes did not suppress live triggers.");
            var preview=Ok(gMedia.RequestPresentation(new PresentationRequest(gBat,card,"card_a","preview","card-preview",
                candidates:new[]{single.Id},preview:true)));
            // No Unity decoder in this host. A valid preview reaches device preflight, an invalid one stops earlier.
            var missingPreview=Ok(gMedia.RequestPresentation(new PresentationRequest(gBat,card,"card_b","wrong","card-preview",
                candidates:new[]{single.Id},preview:true)));
            Check(preview.Status==PresentationStatus.Skipped&&preview.Reason.Contains("播放设备")&&preview.StoryReleased&&
                missingPreview.Status==PresentationStatus.Skipped&&missingPreview.Reason.Contains("候选素材")&&
                !Ok(Ok(hMod.GetService<IPresentationApi>()).GetRecent(hBat)).Any(r=>r.Step=="card-preview"),
                "Preview must check the selected source, release immediately and never broadcast.");
            SetBoolean(gSettings,gOps,guest.Scopes.Root,guest.Scopes.LocalPlayer,"Core/Media.CardScene.Enabled",true);
            SetBoolean(gSettings,gOps,guest.Scopes.Root,guest.Scopes.LocalPlayer,"Core/Media.SkillScene.ReducedMotion",false);

            // Voice & CardScene follow declaration (Shareable syncs; Local or Inherit does not sync).
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.Voice,PresentationSubjects.SkillVoice("skill_a"),"op-v1","vocal","HeroA");
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.Voice,PresentationSubjects.Selection("HeroA"),"op-v2","vocal","HeroA");
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.CardScene,"card_a","op-ccg1","card-cg");
            host.MediaSignals.NativeSignal(hBat,PresentationSlot.CardScene,"card_b","op-ccg2","card-cg");
            Check(RemoteCount(PresentationSlot.Voice,"vocal")==1&&RemoteCount(PresentationSlot.CardScene,"card-cg")==1,
                "FollowDeclaration Voice/CardScene failed to follow per-definition Shareable/Local policy.");

            // Exercise the actual connected guest before the digest-mismatch fixture takes its transport.
            host.Scopes.Close(hBat);
            Check(guest.MediaSignals.RemoteRoleSkin(gAdv,"host","HeroA").Length==0,"Closing battle did not clear remote skins.");
            host.MediaSignals.SyncLocalRoleSkin(hAdv,"HeroA");
            Check(guest.MediaSignals.RemoteRoleSkin(gBat,"host","HeroA").Length==0,"A chest offer replaced the active battle appearance.");
            guest.Scopes.Close(gBat);
            Check(guest.MediaSignals.RemoteRoleSkin(gAdv,"host","HeroA").Length==1&&
                guest.MediaSignals.RemoteRoleSkin(gBat,"host","HeroA").Length==0,"Only the live chest may receive the authorized costume.");
            host.MediaSignals.EndChestSkin(hAdv);
            Check(guest.MediaSignals.RemoteRoleSkin(gAdv,"host","HeroA").Length==0,"Reward dismissal did not retire the chest costume.");
            hBat=host.Scopes.Open(ScopeKind.Battle,hAdv,OwnerRef.System,"h-next");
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
            Check(guest.MediaSignals.RemoteRoleSkin(gAdv,"host","HeroA").Length==0,"Closing battle did not clear remote skins.");
        }
        finally{gMod.Close();hAura.Close();hMod.Close();guest.Close();host.Close();}
    }

    internal static void CheckMediaPanel(string root)
    {
        var assembly=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="AuraTools.Runtime");
        var panelType=assembly.GetType("AuraTools.Presentation.MediaPanel",throwOnError:true)!;
        var world=new RoundServices("media-panel-ui",1,root,_=>{});
        var aura=world.Bind("AuraTools","Runtime");
        try
        {
            world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"player1");
            world.Settings.RefreshProfile();
            InstallPackage(world,root,"TestArt",
                ("SkinOne",ResourceKind.Skin,ResourceUse.RoleSkin,"HeroAlpha","s1"),
                ("SkinTwo",ResourceKind.Skin,ResourceUse.RoleSkin,"HeroGamma","s2"),
                ("Score",ResourceKind.Audio,ResourceUse.BattleMusic,"*","music"),
                ("Sound",ResourceKind.Audio,ResourceUse.CardSound,"*","audio"),
                ("Voice",ResourceKind.Audio,ResourceUse.Voice,PresentationSubjects.Victory("HeroBeta"),"victory"),
                ("Dawn",ResourceKind.Image,ResourceUse.CardArtwork,"Sun1","art"),
                ("CardFilm",ResourceKind.Video,ResourceUse.CardScene,"Sun8","impact"),
                ("SkillMain",ResourceKind.Video,ResourceUse.SkillScene,"*","skill"),
                ("SkillSoft",ResourceKind.Video,ResourceUse.SkillScene,"*","soft"),
                ("SkillStill",ResourceKind.Image,ResourceUse.SkillScene,"*","still"),
                ("CardMatTex",ResourceKind.Image,ResourceUse.CardMaterial,"*","mat"));
            // Like BundledRoleSkins, only the owning provider's complete skin is selectable.

            var careers=new Aura.Tests.ContentTableFixture();
            careers.Careers.Add("HeroAlpha","阿米莉娅");
            careers.Careers.Add("HeroBeta","乌娜");
            careers.Careers.Add("HeroGamma","哥伦比娅");
            careers.CareerImages.Add("HeroBeta","CareerImage/HeroBeta");
            VisualRows(careers);
            world.Content.AttachNative(careers);
            var manager=Ok(aura.GetService<IPresentationApi>());
            Check(!manager.RegisterPresentation(new PresentationDefinition("NoTheme","不允许登记",PresentationSlot.RoleSkin,"HeroAlpha","TestArt/SkinOne")).IsSuccess,
                "The tool session was able to publish a theme.");
            var media=Ok(world.Bind("PaletteLab","Visuals").GetService<IPresentationApi>());
            Ok(media.RegisterPresentation(new PresentationDefinition("SkinA","夏日清凉",PresentationSlot.RoleSkin,"HeroAlpha","TestArt/SkinOne",true)));
            Ok(media.RegisterPresentation(new PresentationDefinition("SkinB","复原色彩",PresentationSlot.RoleSkin,"HeroGamma","TestArt/SkinTwo",true)));
            var summer=VisualPackage(world,root,media);
            Ok(media.RegisterPresentation(summer));
            Ok(media.RegisterPresentation(new PresentationDefinition("SkillMovie","技能演出",PresentationSlot.SkillScene,"*","TestArt/SkillMain",true,10,2)
                .WithReducedMotion("TestArt/SkillSoft").WithFallbacks("TestArt/SkillStill")));
            Ok(media.RegisterPresentation(new PresentationDefinition("NoPoster","无静帧技能",PresentationSlot.SkillScene,"*","TestArt/SkillMain",false,0,2)
                .WithReducedMotion("TestArt/SkillSoft").WithFallbacks("TestArt/Absent")));
            Ok(media.RegisterPresentation(new PresentationDefinition("Collapse","王冠破碎",PresentationSlot.CardScene,"Sun8","TestArt/CardFilm",true,30,2)));
            Ok(media.RegisterPresentation(new PresentationDefinition("CardMix","挥牌",PresentationSlot.CardSound,"*","TestArt/Sound",false)));

            Ok(media.RegisterPresentation(new PresentationDefinition("Dawn","晨曦",PresentationSlot.CardArtwork,"Sun1","TestArt/Dawn",false)));
            Ok(media.RegisterPresentation(new PresentationDefinition("Win","凯旋",PresentationSlot.Voice,PresentationSubjects.Victory("HeroBeta"),"TestArt/Voice",true)));
            Check(PresentationAssets.TryNativeMusic(PresentationAssets.NativeMusic("BOSSBGM",0),out var album,out int trackNo)&&
                album=="BOSSBGM"&&trackNo==0&&!PresentationAssets.TryNativeMusic("game:music/BOSSBGM/01",out _,out _)&&
                !PresentationAssets.TryNativeMusic("game:music/../1",out _,out _),"Native score identification disagrees with loading.");
            string[] tracks={"晨曦前的长路","燃烧的圣堂","余烬与回声","风暴将至","萤火之夜","月下独行","重逢","残阳"};
            for(int i=0;i<tracks.Length;i++)
                Ok(media.RegisterPresentation(new PresentationDefinition("Track"+i,tracks[i],PresentationSlot.BattleMusic,"*","TestArt/Score",i==0)));
            for(int i=0;i<9;i++)
                Ok(media.RegisterPresentation(new PresentationDefinition("Hit"+i,"出牌音 "+i,PresentationSlot.CardSound,"Sun"+i,"TestArt/Sound",false)));

            using var panel=(IDisposable)Activator.CreateInstance(panelType,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,new object[]{aura},null)!;
            var registerMethod=panelType.GetMethod("Register",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)!;
            Ok((Result<Unit>)registerMethod.Invoke(panel,null)!);
            // Native offerings attach with the Unity adapter. Offline tests use the independent fixtures above.

            var routes=world.Views.Gui.Routes(GuiArea.Settings).Select(r=>r.Entry.Id).ToArray();
            foreach(string id in new[]{"Media","Media.Skin","Media.Frame","Media.Sound","Media.CardSound","Media.Voice","Media.Scene","Media.CardScene","Media.Scenery"})
                Check(routes.Contains(id),"Missing expected GUI route "+id);

            ViewHost.Instance Current()=>Ok(world.Views.Mount(world.Views.Visible(ViewSurface.SettingsDetail).Single(v=>v.Id.LocalId=="MediaSettings"),world.Scopes.Root));
            void Press(string key,string? value=null)
            {
                var view=Current();
                var result=world.Views.Input(view,key,value);
                if(!result.IsSuccess)
                {
                    string state=view.Components.TryGetValue(key,out var control)?control.Enabled?"enabled":"disabled":"absent";
                    throw new InvalidOperationException($"{key} ({state}) failed with {result.Error.Code} {result.Error.Message}");
                }
            }
            ViewComponent Node(string key)=>Current().Components[key];
            PresentationChoices Beta()=>Ok(media.GetPresentationChoices(world.Scopes.Root,PresentationSlot.RoleSkin,"HeroBeta"));

            // Overview hides internal RouteStory.
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media")));
            Check(!Current().Components.ContainsKey("SlotRouteStory"),"Overview still exposed internal RouteStory.");
            Ok(world.Views.Input(Current(),"SlotRoleSkin"));
            Check(Current().Root.DetailBackKey=="Back","The media catalogue lost its own parent.");
            Ok(world.Views.Input(Current(),"Back"));
            Check(Current().Components.ContainsKey("SlotRoleSkin"),"Back did not restore the media catalogue.");

            // An empty installation still has its personal controls. Populate it afterwards without a game restart.
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Scenery")));
            Check(Current().Components.ContainsKey("NoFields")&&Node("Field/Enabled").Selected,"Empty scenery editor");
            var fields=new[]{("Canopy","灼热天幕"),("Garden","轮回花庭"),("Moon","月之领域")};
            InstallVisiblePackage(world,root,"FieldSamples",ResourceVisibility.Creator,fields.Select(f=>
                (f.Item1,ResourceKind.Image,ResourceUse.BattlefieldBackdrop,f.Item1,f.Item1)).ToArray());
            var source=Ok(world.Bind("FieldSamples","Landscapes").GetService<IPresentationApi>());
            foreach(var item in fields)
            {
                var sample=new PresentationDefinition("Field"+item.Item1,item.Item2,
                    PresentationSlot.BattlefieldBackdrop,item.Item1,"FieldSamples/"+item.Item1,true);
                if(item.Item1=="Moon")sample=sample.WithAtmosphere(new BattlefieldAtmosphere(BattlefieldMotif.Stars,"#CFCFDB","#ABCDEF",15));
                Ok(source.RegisterPresentation(sample));
            }
            void OpenFields()=>Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Scenery")));
            OpenFields();
            var config=Ok(aura.GetService<ISettingsApi>());
            string ReadField(string setting)=>Ok(config.GetEffectiveSetting("Core/Media.Scenery."+setting,world.Scopes.Root)).EffectiveJson!;
            foreach(var item in fields)
            {
                Press("FieldTarget/"+item.Item1);
                Check(Node("FieldPreview").Pose is {} f&&f.Subject==item.Item1&&f.Slot==PresentationSlot.BattlefieldBackdrop&&
                    !Current().Components.ContainsKey("United")&&!Current().Components.ContainsKey("Subject"),"Field preview isolation "+item.Item1);
                CardStudioChecks.Capture(Current().Root,"FieldSettings"+item.Item1);
            }
            foreach(string name in new[]{"Enabled","Background","ReducedMotion"})
            {
                var previous=ReadField(name);
                Press("Field/"+name);
                Check(ReadField(name)!=previous&&Node("FieldTarget/Moon").Selected,"Setting dropped preview "+name);
                Press("Field/"+name);
                Check(ReadField(name)==previous,"Setting did not restore "+name);
            }
            bool NeedsScene()=>MediaService.NeedsScenery(world.MediaSignals.SceneryPreferences(world.Scopes.Root));
            Press("Field/Intensity","0");
            Check(NeedsScene()&&Node("StrengthValue").Text=="0%","Zero intensity must retain an enabled background");
            Press("Field/Background");
            Check(!NeedsScene()&&Node("FieldPreview").Pose?.Subject=="Moon","Badge-only mode acquired artwork or hid the inspector");
            Press("Field/Intensity","0.42");
            Check(NeedsScene(),"Ambient-only scene did not resume");
            Press("Field/Enabled");
            Check(!NeedsScene()&&Node("FieldPreview").Pose?.Subject=="Moon","Disabled field still needs a combat scene");
            Press("Field/Background");
            Check(!NeedsScene(),"Background overrode disabled scenery");
            Press("Field/Enabled");
            Check(NeedsScene(),"Field did not resume after re-enabling");
            Check(ReadField("Intensity")=="0.42"&&Node("StrengthValue").Text=="42%","Field light controls");
            OpenFields();Check(Node("StrengthValue").Text=="42%","Field intensity did not survive reopening");
            Press("Field/Intensity","1.2");Check(ReadField("Intensity")=="0.42","Invalid brightness");
            Press("Field/Restore");Check(ReadField("Intensity")=="0.8","Field intensity restore");
            Ok(source.RegisterPresentation(new PresentationDefinition("FieldAlternate","另一片月色",PresentationSlot.BattlefieldBackdrop,"Moon","FieldSamples/Moon",false)));
            OpenFields();Press("FieldTarget/Moon");
            Press("Pick/FieldSamples/FieldAlternate");
            Check(Node("FieldPreview").Pose?.Option=="FieldSamples/FieldAlternate","Preview did not use pending choice");
            Press("Save");Check(Ok(media.GetPresentationChoices(world.Scopes.Root,PresentationSlot.BattlefieldBackdrop,"Moon")).Selection=="FieldSamples/FieldAlternate","Field selection not saved");
            OpenFields();Press("FieldTarget/Moon");
            Check(Node("FieldPreview").Pose?.Option=="FieldSamples/FieldAlternate","Field choice lost after reopening");
            var moonChoices=world.MediaSignals.PersonalAssets(world.Scopes.Root,PresentationSlot.BattlefieldBackdrop,"Moon");
            Check(moonChoices[0].Id=="FieldSamples/FieldAlternate"&&world.MediaSignals.AmbientSource(moonChoices)?.Id=="FieldSamples/FieldMoon",
                "Plain preferred artwork hid default lighting");
            var plain=world.MediaSignals.PersonalAssets(world.Scopes.Root,PresentationSlot.BattlefieldBackdrop,"Canopy");
            Check(plain.Length==1&&world.MediaSignals.AmbientSource(plain)==null,"Plain image created an empty light-only scene");
            // A prior personal default can coexist with a concrete override. Claiming the same
            // unwrapped resource later invalidates the old preview, even without a file change.
            InstallPackage(world,root,"FieldBase",("Base",ResourceKind.Image,ResourceUse.BattlefieldBackdrop,"*","another sky"));
            const PresentationSlot slotField=PresentationSlot.BattlefieldBackdrop;
            var general=Ok(media.GetPresentationChoices(world.Scopes.Root,slotField,"*"));
            var baseOption=general.Options.Single(o=>o.Resource=="FieldBase/Base");
            var personal=Ok(aura.GetService<IOperationApi>());
            var transaction=BeginTx(personal,world.Scopes.Root,world.Scopes.LocalPlayer);
            Ok(manager.SetPreference(transaction,general,baseOption.Id));
            Check(Ok(personal.Commit(transaction)).Status==OperationStatus.Committed,"Set general field");
            OpenFields();Press("FieldTarget/Canopy");
            var inherited=Node("FieldPreview").Pose!;
            var baseInput=world.MediaSignals.PreviewField(world.Scopes.Root,inherited);
            var guard=world.MediaSignals.FieldGuard(world.Scopes.Root,inherited,baseInput.Sky,baseInput.Sheet);
            Check(inherited.Option==baseOption.Id&&guard(),"General field inheritance");
            Press("FieldTarget/Moon");Press("Field/ClearGlobal");
            Check(Node("FieldPreview").Pose?.Option=="FieldSamples/FieldAlternate"&&!Current().Components.ContainsKey("Field/ClearGlobal")&&
                Ok(media.GetPresentationChoices(world.Scopes.Root,slotField,"*")).Selection==null&&ReadField("Intensity")=="0.8",
                "Removing general field invalidated an individual choice");
            var published=Ok(world.Bind("FieldBase","Theme").GetService<IPresentationApi>());
            Ok(published.RegisterPresentation(new PresentationDefinition("Theme","新的通用外观",slotField,"*","FieldBase/Base",false)));
            Check(!guard(),"Superseded raw field was still presented after declaration");
            Ok(published.WithdrawPresentation("FieldBase/Theme"));
            Press("Reset");Check(Node("FieldPreview").Pose?.Option=="FieldSamples/FieldMoon","Field selection not reset");
            Press("Pick/FieldSamples/FieldAlternate");
            var oldField=Node("FieldPreview").Pose!;
            var rendering=world.MediaSignals;
            var held=rendering.PreviewField(world.Scopes.Root,oldField);
            var live=rendering.FieldGuard(world.Scopes.Root,oldField,held.Sky,held.Sheet);
            Check(live(),"Inactive preview");
            Ok(source.UpdatePresentation("FieldSamples/FieldAlternate",new PresentationDefinition("FieldAlternate","另一片月色",
                PresentationSlot.BattlefieldBackdrop,"Moon","FieldSamples/Moon",false).WithAtmosphere(
                    new BattlefieldAtmosphere(BattlefieldMotif.Stars,"#CFCFDB","#ABCDEF",15))));
            Check(!live(),"Same file, changed field declaration still on screen");
            Press("Save");
            Check(Ok(media.GetPresentationChoices(world.Scopes.Root,PresentationSlot.BattlefieldBackdrop,"Moon")).Selection==null,
                "Changed atmosphere applied without a fresh preview");
            Press("Pick/FieldSamples/FieldAlternate");
            var nextField=Node("FieldPreview").Pose!;
            var second=rendering.FieldGuard(world.Scopes.Root,nextField,held.Sky,held.Sheet);
            Check(second(),"Updated preview missing");
            Ok(source.WithdrawPresentation("FieldSamples/FieldAlternate"));
            Check(!second(),"Withdrawal retained source with unchanged base texture");
            for(int i=0;i<7;i++)Ok(source.RegisterPresentation(new PresentationDefinition("Extra"+i,"月光 "+i,
                PresentationSlot.BattlefieldBackdrop,"Moon","FieldSamples/Moon")));
            OpenFields();Press("FieldTarget/Moon");Press("Pick/FieldSamples/Extra0");
            Check(Node("Save").Enabled,"Selected field did not allow applying.");
            Press("OptionSearch","absent-347");
            Check(Current().Components.ContainsKey("HiddenChoice")&&!Current().Components.ContainsKey("Save"),
                "A field outside the filtered results could be applied.");
            Press("OptionSearch","");
            Check(Node("Save").Enabled,"Clearing the field filter discarded the trial.");
            for(int i=0;i<7;i++)Ok(source.WithdrawPresentation("FieldSamples/Extra"+i));

            // Media.Skin: filter subjects + global (*), switch toggle and sync policy toggle.
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Skin")));
            var skinView=Current();
            CardStudioChecks.Capture(skinView.Root,"RoleOverview");
            Check(skinView.Root.DetailLayout==GuiDetailLayout.Objects&&skinView.Root.DetailBackKey==null&&
                !skinView.Components.ContainsKey("Back")&&Node("RoleGrid").GridColumns==3&&Node("RoleGrid").GridMinimum==340&&
                Node("RoleGrid").Children.Count==3&&Node("RoleImage/HeroAlpha").Resource=="TestArt/SkinOne"&&
                Node("RoleImage/HeroBeta").Resource==GameMedia.Sprite("CareerImage/HeroBeta")&&
                Node("RoleImage/HeroGamma").Resource=="TestArt/SkinTwo",
                "Skin overview needs the active appearance of each role and no unrelated parent.");
            Check(Node("MediaPreferences").Resource=="detail.policy"&&Node("Sharing").Resource=="detail.sync"&&
                Node("RoleSearch").Resource=="detail.filters"&&Node("Subject").Text=="通用外观　原版"&&
                !skinView.Components.ContainsKey("Effective")&&skinView.Components.ContainsKey("SubjectSearch")&&
                skinView.Components.ContainsKey("ToggleEnabled")&&Node("Sync.Shareable").Selected&&skinView.Components.ContainsKey("Sync.Local"),
                "Media.Skin missed subject search, global target, switch or sync controls.");
            Check(Node("RoleGrid").Children.All(c=>c.Resource=="detail.subject"&&c.Children.Count==4&&
                c.Children.Count(n=>n.Kind==ComponentKind.Button)==1&&c.Children[0].Key.StartsWith("Registered/")&&
                c.Children[3].Text=="额外皮肤 1 款")&&Node("RoleSelection/HeroBeta/Title").Text=="当前　原版",
                "The original must not count as an extra skin or add another gallery action.");
            world.Views.DetailCapacity(2,8);
            Check(Node("RoleGrid").Children.Count==2&&Node("SubjectPages").Resource=="detail.pages"&&
                !world.Views.Input(skinView,"Registered/HeroBeta").IsSuccess,"A resize retained a stale binding or lost pagination.");
            Press("SubjectNext");
            var last=Node("RoleGrid").Children.Single().Children[0].Key;
            Press(last);
            world.Views.DetailCapacity(1,4);
            Press("Back");
            Check(Node("RoleOverview").Resource==last&&Node("SubjectPage").Text=="3 / 3",
                "Resizing a role comparison lost the last character on return.");
            Press("SubjectPrev");
            Check(Node("SubjectPage").Text=="2 / 3","Return focus prevented manual paging.");
            world.Views.DetailCapacity(3,12);
            foreach(string role in new[]{"HeroAlpha","HeroGamma"})
            {
                Press("Registered/"+role);
                CardStudioChecks.Capture(Current().Root,"Role"+role);
                Press("Back");
            }
            Press("SubjectSearch","乌娜");
            var filtered=Current();
            Check(filtered.Root.DetailBackKey=="SubjectSearch"&&filtered.Components.ContainsKey("Subject")&&
                Node("RoleGrid").Children.Single().Children[0].Text=="乌娜"&&!filtered.Components.ContainsKey("Registered/HeroAlpha"),
                "Subject search did not filter to HeroBeta while preserving global (*).");
            Ok(world.Views.Input(filtered,"Registered/HeroBeta"));
            var one=Current();
            CardStudioChecks.Capture(one.Root,"RoleInitial");
            Check(one.Components.ContainsKey("Back")&&one.Components.ContainsKey("Close")&&
                one.Components["Compare"].Resource.EndsWith("/-62,-38",StringComparison.Ordinal)&&!one.Components.ContainsKey("SubjectSearch")&&
                Node("MediaTitle").Text.Contains("乌娜")&&Node("OriginalSkin").Kind==ComponentKind.Button&&
                Node("SkinImage/Original").Resource==Node("PreviewImage").Resource&&Node("SkinSource/Original").Text=="游戏本体"&&
                !one.Components.ContainsKey("Pick/PaletteLab/SkinA")&&!Node("Save").Enabled&&!Current().Components.ContainsKey("United"),
                "The role's own editor must keep the larger image and only applicable options.");
            Ok(world.Views.Input(one,"Pick/PaletteLab/Alt"));
            var chosen=Current();
            CardStudioChecks.Capture(chosen.Root,"RoleSelection");
            Check(Node("PreviewImage").Resource=="PaletteLab/Alternate"&&!Current().Components.ContainsKey("ShowOptions")&&
                Node("SkinImage/PaletteLab/Alt").Resource==Node("PreviewImage").Resource&&
                Node("Candidate/PaletteLab/Alt").Resource.Contains("Picked")&&Node("Pick/PaletteLab/Alt").Selected&&
                Node("SkinSource/PaletteLab/Alt").Text=="PaletteLab"&&Node("Pick/PaletteLab/Alt").Text=="夏日清凉"&&
                Node("SkinStatus/Original").Resource=="detail.current"&&Node("SkinStatus/PaletteLab/Alt").Resource=="detail.pending"&&
                Node("SkinInspector").Children.Single().Key=="SkinChoices"&&Node("SelectionActions").Children.Last().Key=="Save"&&
                !chosen.Components.Keys.Any(key=>key.StartsWith("Pick/resource:PaletteLab/",StringComparison.Ordinal))&&
                Node("Save").Enabled&&Ok(media.GetRecent(world.Scopes.Root)).Count==0&&Beta().Selection==null,
                "Inspecting the still must not start playback or apply the pending choice.");
            Check(!chosen.Components.ContainsKey("Feature/Battle"),"Support details crowded the initial preview.");
            Press("Supported");
            Check(Node("Support/Battle").Text.Contains("类动作"),"Skin support summary is no longer reachable.");
            Press("Supported");
            Press("SkinTab/动作");
            Check(Node("Motion").Pose is {State:"Idle",Playing:true}&&!Current().Components.ContainsKey("United"),"Motion is private.");
            CardStudioChecks.Capture(Current().Root,"RoleOptions");
            Check(!Current().Components.ContainsKey("Step")&&!Current().Components.ContainsKey("Move/Attack"),"Advanced controls visible during playback.");
            Press("MoveList");Press("Move/Attack");
            Check(Node("Motion").Pose is {State:"Attack"}&&!Current().Components.ContainsKey("Play"),"Static pose should not expose playback.");
            Press("MoveList");Press("Move/Idle");
            Press("Play");Press("Step");
            Check(Node("Motion").Pose is {Playing:false,Start:1},"Manual motion stepping failed.");
            Press("SkinTab/战斗表现");CardStudioChecks.Capture(Current().Root,"RoleBattle");
            Press("SkinTab/地图形象");CardStudioChecks.Capture(Current().Root,"RoleMap");
            Press("Back");Check(Node("ApplyExit").Enabled&&Beta().Selection==null,"Dirty try-on must wait for confirmation.");
            Press("Abandon");
            Check(Node("RoleOverview").Resource=="Registered/HeroBeta"&&Beta().Selection==null&&
                !world.Views.Input(chosen,"Save").IsSuccess,"Back committed an unconfirmed skin or left a live action.");
            Press("Registered/HeroBeta");Press("Pick/PaletteLab/Alt");
            // Replacement before the next render disables both actions and discards the old still.
            Ok(media.UpdatePresentation("PaletteLab/Alt",new PresentationDefinition("Alt","冬雪",PresentationSlot.RoleSkin,"HeroBeta","PaletteLab/OtherArt")));
            Check(!Node("Save").Enabled&&!Current().Components.ContainsKey("United")&&!Current().Components.ContainsKey("PreviewImage")&&
                !world.Views.Input(Current(),"Save").IsSuccess&&Beta().Selection==null&&Node("ChangedSource").Text.Contains("重新选择")&&
                Node("SkinImage/PaletteLab/Alt").Resource=="PaletteLab/OtherArt","A changed source stayed selected on the new page.");
            // A live action can also arrive between rendering an available item and publishing new bytes.
            Press("Pick/PaletteLab/Alt");
            var pinned=Current();
            Check(pinned.Components["Save"].Enabled&&Node("PreviewImage").Resource=="PaletteLab/OtherArt",
                "Re-selecting the updated skin did not arm it.");
            Ok(media.UpdatePresentation("PaletteLab/Alt",summer));
            Ok(world.Views.Input(pinned,"Save"));
            Check(!Node("Save").Enabled&&!Current().Components.ContainsKey("United")&&Beta().Selection==null&&Node("Notice").Text.Contains("重新选择")&&
                Node("SkinImage/PaletteLab/Alt").Resource==summer.Resource,"A late click silently applied a different source.");
            Press("Back");Press("Abandon");Press("Registered/HeroBeta");Press("Pick/PaletteLab/Alt");
            Check(Node("Save").Enabled,"The original release was not selectable after restoring its declaration.");
            Press("Save");
            Check(Beta().Selection=="PaletteLab/Alt"&&!Current().Components.ContainsKey("NowSelected")&&
                Node("SkinStatus/PaletteLab/Alt").Resource=="detail.current"&&!Node("Save").Enabled&&
                Current().Components.ContainsKey("OriginalSkin")&&Node("Reset").Enabled,
                "Apply failed to commit the specific subject.");
            CardStudioChecks.Capture(Current().Root,"RoleApplied");
            Ok(world.Views.Input(Current(),"Back"));
            Check(Current().Components["RoleOverview"].Resource=="Registered/HeroBeta"&&
                Node("SubjectSearch").Text=="乌娜"&&Node("RoleImage/HeroBeta").Resource=="PaletteLab/Alternate",
                "Returning to the gallery lost the filter or retained the previous skin.");
            Ok(world.Views.Input(Current(),"Subject"));
            Check(Node("MediaTitle").Text=="角色皮肤 · 通用外观"&&!Current().Components.ContainsKey("Pick/PaletteLab/Alt"),
                "General selection leaked the subject-specific skin.");
            CardStudioChecks.Capture(Current().Root,"RoleGeneral");
            Ok(world.Views.Input(Current(),"Back"));
            Check(Node("RoleOverview").Resource=="Subject","The general appearance did not retain its own return target.");
            Press("Registered/HeroBeta");Press("Reset");Check(Beta().Selection!=null,"Reset must be reversible until applied.");Press("Save");
            Check(Beta().Selection==null&&Node("SkinStatus/Original").Resource=="detail.current",
                "Removing the override did not restore the original career reference.");
            Press("Back");Press("SubjectSearch","");
            Press("Registered/HeroAlpha");Press("OriginalSkin");
            Check(!Current().Components.ContainsKey("FilteredSkin")&&Node("Save").Enabled,"Explicit original outfit reported as filtered.");
            Press("Save");Press("Reset");
            Check(Node("PreviewImage").Resource=="TestArt/SkinOne"&&Node("Notice").Text.Contains("恢复后使用")&&
                Ok(media.GetPresentationChoices(world.Scopes.Root,PresentationSlot.RoleSkin,"HeroAlpha")).Selection==VisualScope.Original,
                "Removing an override must preview the inherited skin while preserving the saved original.");
            Press("Save");Press("Back");
            Check(Node("RoleImage/HeroAlpha").Resource=="TestArt/SkinOne","Reset applied a skin other than the preview.");
            Ok(media.RegisterPresentation(new PresentationDefinition("Example","试装",PresentationSlot.RoleSkin,"NoPortrait","PaletteLab/Sample")));
            Press("SubjectSearch","试装");
            Check(Node("RoleSelection/NoPortrait/Title").Text=="当前　原版\n示例　试装"&&
                Node("RoleImage/NoPortrait").Resource=="PaletteLab/Sample"&&Node("RoleSelection/NoPortrait/Hint").Text=="额外皮肤 1 款",
                "A preview fallback was mistaken for an active skin or hid the number of alternatives.");
            Press("SubjectSearch","乌娜");
            filtered=Current();
            Ok(world.Views.Input(filtered,"ToggleEnabled"));
            Check(world.MediaSignals.PersonalAssets(world.Scopes.Root,PresentationSlot.RoleSkin,"HeroAlpha").Length==0,
                "UI toggle in Media.Skin did not turn off consumption.");
            Ok(world.Views.Input(Current(),"ToggleEnabled"));
            Ok(world.Views.Input(Current(),"Sync.Local"));
            Check(Ok(((IPresentationSyncApi)media).GetSyncState(world.Scopes.Root,PresentationSlot.RoleSkin)).EffectivePolicy==PresentationSlotSyncPolicy.Local,
                "UI sync selector did not switch RoleSkin to Local.");
            Press("Registered/HeroBeta");Press("Pick/PaletteLab/Alt");
            Check(!Current().Components.ContainsKey("United")&&!Current().Components.ContainsKey("Backup"),"A skin must never start a group performance.");
            world.Scopes.Authority=()=>false;
            Check(!world.Views.Input(Current(),"United").IsSuccess&&!Current().Components.ContainsKey("ShowOptions")&&Node("Save").Enabled&&
                Ok(media.GetRecent(world.Scopes.Root)).Count==0,"A former host kept group playback or lost personal settings.");
            world.Scopes.Authority=()=>true;

            foreach(string id in new[]{"Media.Sound","Media.CardSound","Media.Voice","Media.CardScene"})
            {
                Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id==id)));
                var detail=Current();
                Check(detail.Root.DetailLayout==GuiDetailLayout.Resources&&!detail.Components.ContainsKey("Back")&&
                    detail.Components.ContainsKey("Candidates")&&detail.Components.ContainsKey("PreviewPane")&&
                    !detail.Components.ContainsKey("United")&&!detail.Components.ContainsKey("SyncPolicy")&&
                    !detail.Components.ContainsKey("SubjectSearch")&&detail.Components.ContainsKey("ToggleEnabled")&&
                    Node("Library").Resource=="detail.media-library"&&Node("PreviewPane").Resource=="detail.media-stage",
                    "Missing independent resource surfaces or exposed room controls in "+id);
                if(id=="Media.Sound")
                {
                    Check(!detail.Components.ContainsKey("Objects")&&Node("Preview").Text=="试听"&&
                        Node("Candidates").Children.All(x=>x.Resource=="detail.selection/Catalog"),"Music should open at a playable list.");
                    CardStudioChecks.Capture(detail.Root,"MediaMusic");
                    Press("Pick/PaletteLab/Track2");
                    Press("OptionSearch","不存在-081");
                    Check(Current().Components.ContainsKey("HiddenChoice")&&!Current().Components.ContainsKey("Save")&&
                        !Current().Components.ContainsKey("Preview")&&Current().Root.DetailBackKey=="OptionSearch","Hidden track actions leaked.");
                    Press("OptionSearch","");
                    Check(Node("NowSelected").Text==tracks[2],"Clearing search lost the pending track.");
                    Press("ShowOptions");
                    Check(Current().Root.DetailBackKey=="ShowOptions"&&Current().Components.ContainsKey("United"),"Inaccessible host controls.");
                    CardStudioChecks.Capture(Current().Root,"MediaOptions");
                    Press("ShowOptions");
                    Check(Node("NowSelected").Text==tracks[2]&&Current().Root.DetailBackKey==null&&
                        Ok(media.GetPresentationChoices(world.Scopes.Root,PresentationSlot.BattleMusic,"*")).Selection==null,
                        "Navigating playback preferences changed the selected music.");
                }
                if(id=="Media.Voice")
                {
                    Check(Node("OnlyTarget").Text=="乌娜 · 胜利"&&Node("NowSelected").Text=="凯旋"&&!detail.Components.ContainsKey("Objects"),"An event-only pack must open at its sole event.");
                    CardStudioChecks.Capture(detail.Root,"MediaVoice");
                    Press("ShowOptions");
                    Check(Current().Components.ContainsKey("AllowedSync"),"No per-clip sync feedback.");
                    CardStudioChecks.Capture(Current().Root,"MediaVoiceSettings");
                }
                if(id=="Media.CardScene")
                {
                    Check(!detail.Components.ContainsKey("Objects"),"One film target should not need a menu.");
                    Press("Pick/PaletteLab/Collapse");
                    Check(Node("Preview").Text=="预览"&&!Current().Components.ContainsKey("PreviewImage")&&
                        !Current().Components.ContainsKey("ToggleSkillMotion")&&Ok(media.GetRecent(world.Scopes.Root)).Count==0,
                        "Selecting one card film must not autoplay, create an image or show a skill switch.");
                    CardStudioChecks.Capture(Current().Root,"MediaCard");
                    Press("ShowOptions");
                    Check(!Current().Components.ContainsKey("Backup")&&Node("United").Text=="全员试演",
                        "A single movie must not offer itself as its own backup.");
                    Press("Save");
                    Check(Ok(media.GetPresentationChoices(world.Scopes.Root,PresentationSlot.CardScene,"Sun8")).Selection=="PaletteLab/Collapse",
                        "Applying the card CG did not persist the card-specific choice.");
                    Press("ToggleEnabled");
                    Press("Pick/PaletteLab/Collapse");
                    Press("Preview");
                    Check(Ok(media.GetRecent(world.Scopes.Root)).Any(p=>p.Slot==PresentationSlot.CardScene&&p.Subject=="Sun8"&&
                        p.Audience==PresentationAudience.Personal&&p.StoryReleased&&p.Reason.Contains("播放设备")),
                        "Disabling battle playback should still allow explicitly previewing the card.");
                    Press("ToggleEnabled");
                }
                if(id=="Media.CardSound")
                {
                    Ok(world.Views.Input(detail,"Pick/PaletteLab/CardMix"));
                    Check(Current().Components["Preview"].Text=="试听"&&Ok(media.GetRecent(world.Scopes.Root)).Count==0&&
                        !Current().Components.ContainsKey("PreviewImage"),"Choosing a sound should only arm the audition.");
                    CardStudioChecks.Capture(Current().Root,"MediaEffects");
                    Press("Objects");
                    CardStudioChecks.Capture(Current().Root,"MediaPicker");
                    Press("Picker/Objects/Query","unmatched-101");
                    Check(Current().Components.ContainsKey("Picker/Objects/Empty")&&!Current().Components.ContainsKey("Registered/Sun1")&&
                        Node("NowSelected").Text=="挥牌","Searching targets changed the current audition.");
                    Press("Picker/Objects/Query","星火");
                    Check(Node("Registered/Sun1").Text=="星火"&&!Current().Components.ContainsKey("Registered/Sun2"),"Search by card, not sound.");
                    Press("Objects");
                    Check(Current().Root.DetailBackKey==null&&Node("NowSelected").Text=="挥牌","Dismissing the selector lost the pending option.");
                    Press("Objects");Press("Registered/Sun1");
                    Check(Node("Objects").Text=="星火"&&!Current().Components.ContainsKey("Picker/Objects/List")&&
                        Ok(media.GetPresentationChoices(world.Scopes.Root,PresentationSlot.CardSound,"Sun1")).Selection==null,
                        "An explicit target switch did not close the popup or wrote a preference.");
                }
            }
            // Mount the accepted unified receipt in the same frame as the selected clip and the personal controls.
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Sound")));
            Press("Pick/PaletteLab/Track2");Press("ShowOptions");Press("United");
            Check(Current().Components.ContainsKey("RoomPlayback")&&Node("TrackInfo").Text.Length!=0&&
                Ok(media.GetRecent(world.Scopes.Root)).Any(p=>p.Audience==PresentationAudience.Unified&&p.Slot==PresentationSlot.BattleMusic),
                "The room receipt hid the selected track or failed to remount.");
            if(Current().Components.ContainsKey("Skip"))Press("Skip");
            Press("ShowOptions");
            Check(Node("NowSelected").Text==tracks[2]&&Node("Preview").Enabled,"Returning from rehearsal lost the audition.");
            Press("Save");
            Press("ToggleEnabled");
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Sound")));
            Check(Node("NowSelected").Text==tracks[2]&&Node("Effective").Text.Contains(tracks[2])&&!Node("ToggleEnabled").Selected,
                "Disabling music forgot the saved track or focused an unrelated resource.");
            Press("ToggleEnabled");
            Check(Node("Effective").Text.Contains(tracks[2])&&!Node("Save").Enabled,"Re-enabling music did not restore the saved choice.");
            Press("Reset");
            for(int i=0;i<8;i++)
                Ok(media.RegisterPresentation(new PresentationDefinition("Variant"+i,"同名变奏",PresentationSlot.BattleMusic,"*","TestArt/Score",false)));
            void OpenMusic()=>Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Sound")));
            OpenMusic();Press("Next");
            var late=Node("Candidates").Children.Last();
            Press(late.Key);
            string caption=Node("NowSelected").Text;
            Press("Prev");
            Check(Current().Components.ContainsKey("HiddenChoice")&&!Current().Components.ContainsKey("Save"),"Off-page track could be saved.");
            Press("Next");Press("Save");OpenMusic();
            Check(Node(late.Key).Selected&&Node("NowSelected").Text==caption&&!Node("Save").Enabled,"Did not return to the saved track's page.");
            Press("Reset");Press("OptionSearch","同名变奏");
            Check(Node("Candidates").Children.Select(c=>c.Text).Distinct().Count()==8,"Indistinguishable variants from a single provider.");
            Press("Pick/PaletteLab/Variant5");
            var beforeRemoval=Current();
            Check(beforeRemoval.Components["Save"].Enabled,"No action bound to the selected variation.");
            Ok(media.WithdrawPresentation("PaletteLab/Variant5"));
            var removed=Current();
            var staleSubmit=world.Views.Input(beforeRemoval,"Save");
            var afterRemoval=Current();
            Check(!afterRemoval.Components.ContainsKey("Pick/PaletteLab/Variant5")&&
                (!staleSubmit.IsSuccess||afterRemoval.Components.ContainsKey("Notice")||!afterRemoval.Components.ContainsKey("Save")),
                "Withdrawal was not refused or explained. Before: "+string.Join(",",removed.Components.Keys)+" After: "+string.Join(",",afterRemoval.Components.Keys));
            Check(Ok(media.GetPresentationChoices(world.Scopes.Root,PresentationSlot.BattleMusic,"*")).Selection==null,
                "A withdrawn track or its replacement was pinned without confirmation.");
            // Media.Frame & Media.Scene sub-tabs.
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Frame")));
            Check(Current().Components.ContainsKey("SubSlot.CardMaterial")&&Current().Components.ContainsKey("SubSlot.CardArtwork"),
                "Media.Frame did not expose CardMaterial and CardArtwork sub-tabs.");
            CheckCardWindow(world,media,Current,Press);
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Scene")));
            Check(!Current().Components.ContainsKey("ToggleSkillMotion"),"Motion control should be grouped with playback settings.");
            Ok(world.Views.Input(Current(),"Pick/PaletteLab/SkillMovie"));
            Check(Node("PreviewImage").Resource=="TestArt/SkillStill","missing validated skill poster");
            CardStudioChecks.Capture(Current().Root,"MediaSkill");
            Press("ShowOptions");
            bool reduced=Current().Components["ToggleSkillMotion"].Selected;
            Ok(world.Views.Input(Current(),"ToggleSkillMotion"));
            Check(Current().Components["ToggleSkillMotion"].Selected!=reduced,"Motion setting not saved.");
            Press("ShowOptions");
            Check(Current().Components.ContainsKey("Preview")&&
                Node("PreviewImage").Resource=="TestArt/SkillStill"&&!Current().Components.ContainsKey("ChangedSource"),
                "Skill motion preference did not preserve the selected poster and preview");
            Ok(world.Views.Input(Current(),"Pick/PaletteLab/NoPoster"));
            Press("ShowOptions");
            Ok(world.Views.Input(Current(),"ToggleSkillMotion"));
            Check(Current().Components.ContainsKey("Preview")&&!Current().Components.ContainsKey("ChangedSource")&&
                !Current().Components.ContainsKey("PreviewImage"),"a missing still prevented switching two valid videos");
            Ok(world.Views.Input(Current(),"SubSlot.LowHealthScene"));
            CardStudioChecks.Capture(Current().Root,"MediaEmpty");
            Press("ShowOptions");
            Check(!Current().Components.ContainsKey("ToggleSkillMotion"),"Skill control leaked to low health");
            var lowView=Current();
            Check(lowView.Components.ContainsKey("ToggleEnabled")&&lowView.Components.ContainsKey("ToggleTriggerEnabled"),
                "Media.Scene LowHealthScene sub-tab missed master or independent trigger switch.");
            Check(!lowView.Components.ContainsKey("Back")&&!lowView.Components.ContainsKey("NowSelected"),
                "A direct CG editor should not grow a category parent or inherit a selection.");
            foreach(string slot in new[]{"LowHealthScene","MealScene","SkillScene"})
            {
                if(slot!="LowHealthScene"){Ok(world.Views.Input(Current(),"SubSlot."+slot));Press("ShowOptions");}
                var state=Current();
                var previous=state.Components["ToggleTriggerEnabled"].Selected;
                var master=state.Components["ToggleEnabled"].Selected;
                Ok(world.Views.Input(state,"ToggleTriggerEnabled"));
                Check(Current().Components["ToggleTriggerEnabled"].Selected!=previous&&
                    Current().Components["ResetTrigger"].Resource=="tool.restore","Missing independent trigger restore for "+slot);
                Ok(world.Views.Input(Current(),"ResetTrigger"));
                Check(!Current().Components.ContainsKey("ResetTrigger")&&Current().Components["ToggleTriggerEnabled"].Selected==previous&&
                    Current().Components["ToggleEnabled"].Selected==master,"Reset changed the wrong trigger in "+slot);
            }
            var choices=Ok(aura.GetService<IChoiceApi>());
            var request=Ok(choices.Request(new ChoiceRequest("Inspect",world.Scopes.Root,"查看设置",new[]{new ChoiceOption("continue","继续")}),
                _=>Result<Unit>.Success(Unit.Value)));
            Ok(world.Views.Gui.Invoke(world.Views.Gui.Routes(GuiArea.Settings).Single(r=>r.Entry.Id=="Media.Skin")));
            Check(Ok(choices.Read(request)).Status==ChoiceStatus.Suspended&&!Node("ToggleEnabled").Enabled&&
                !Node("Sync.Shareable").Enabled,"Inspecting skins did not preserve the pending choice or locked policy.");
            Press("SubjectSearch","乌娜");Press("Registered/HeroBeta");Press("Pick/PaletteLab/Alt");
            Check(Node("PreviewImage").Resource=="PaletteLab/Alternate"&&!Node("Save").Enabled&&!Current().Components.ContainsKey("United")&&
                !Current().Components.ContainsKey("United")&&!Current().Components.ContainsKey("Backup")&&!world.Views.Input(Current(),"Save").IsSuccess&&
                !world.Views.Input(Current(),"United").IsSuccess&&Beta().Selection==null,
                "A read-only inspection lost the still or gained personal or shared write access.");
            OpenMusic();
            Check(!Node("Save").Enabled&&!Node("Preview").Enabled&&!Node("ToggleEnabled").Enabled&&
                !Current().Components.ContainsKey("United")&&!world.Views.Input(Current(),"Preview").IsSuccess&&
                !world.Views.Input(Current(),"Save").IsSuccess,"A read-only music browser could play or persist changes.");
            world.Scopes.CloseOwner(world.Scopes.LocalPlayer);
            // CloseOwner releases owned files, then the host switches the profile.
            world.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"player2");
            world.Settings.RefreshProfile();
            Check(Current().Root.Kind==ComponentKind.Hidden,"Switching local player did not hide MediaPanel.");
        }
        finally{aura.Close();world.Close();}
    }

    internal static void Run(string root)
    {
        string isolated=Path.Combine(root,"MediaRestoration-"+Guid.NewGuid().ToString("N").Substring(0,6));
        Directory.CreateDirectory(isolated);
        CheckBattlePresentation(isolated);
        CheckSkillCompletionOrder();
        CheckPaidCardScenes();
        CheckSettingsAndDeprecation(Path.Combine(isolated,"settings"));
        CheckSwitchesAndRoleCgBoundaries(Path.Combine(isolated,"switches"));
        CheckMultiplayerSyncAndFallback(Path.Combine(isolated,"sync"));
    }
}
