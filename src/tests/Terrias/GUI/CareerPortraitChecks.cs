using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Content.Resources;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation.Media;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal static class CareerPortraitChecks
{
    private sealed class CachedView : IDisposable
    {
        internal int Releases;
        public void Dispose() => Releases++;
    }

    private const string Career = "Terrias_wuna_wuna";
    private const string Summer = "Terrias/Bundled.Skin.WunaSummer";
    private const string WhiteSun = "Terrias/Skin.Wuna.WhiteSun";
    private const string WhiteSunTitle = "碎镜烛火";
    private const string OriginalArt = "Terrias/Appearance.Wuna.Career";

    private static void Check(bool pass, string reason)
    {
        if (!pass) throw new InvalidOperationException("Career portrait: " + reason);
    }

    private static RoundServices World(ModuleRound round) =>
        (RoundServices)typeof(ModuleRound).GetField("services", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(round)!;

    private static void CheckTravel(RoundServices world,bool open)
    {
        var media=world.MediaSignals;
        var targets=new[]{
            ("Terrias/DimensionMarket","Olimya"), ("Partner_10001","Raven"), ("Partner_10002","ChestCat"),
            ("Partner_10003","Nightmare"), ("Partner_10004","MageCat"), ("Partner_10005","Krisna"),
            ("Terrias_terrias_dusk","Dusk"), ("Terrias_terrias_star_clay_doll","ClayDoll"),
            ("Terrias_terrias_sandrone_cat","SandroneCat")
        };
        foreach(var (id,actor) in targets)
        {
            var shop=actor=="Olimya";
            var role=media.ScenePortraitFor(shop?ScenePortraitSlot.MarketHost:ScenePortraitSlot.Familiar,id);
            Check(role!=null&&role.Rule.Spec.Model.Id.ToString()=="Terrias/Travel."+actor+".Model.model3.json"&&
                role.Use==(shop?ResourceUse.DialoguePortrait:ResourceUse.FamiliarPortrait)&&
                (role.Selected==null)==shop,"exact scene subject "+id);
            var spec=role!.Rule.Spec;
            Check(media.PortraitFor(spec.Career,null)==null,"scene portrait is not a wardrobe item");
            if(!open)continue;
            var data=new MediaService.PortraitFiles(world.Content.ResourceStore,media.Resources,spec,e=>throw e,role.Use);
            var files=data.ReadModel(CancellationToken.None).GetAwaiter().GetResult();
            Check(files.Count==4&&files.ContainsKey("Portrait/Rig.moc3")&&files.ContainsKey("Portrait/Atlas.png")&&
                files.ContainsKey("Portrait/Idle.motion3.json")&&data.Poster[0]==137,"complete scene portrait "+id);
        }
        Check(media.ScenePortraitFor(ScenePortraitSlot.MarketHost,"Core/DimensionMarket")==null&&
            media.ScenePortraitFor(ScenePortraitSlot.Familiar,"*10002")==null,"native unlock markers and foreign markets");
    }

    internal static void Standalone(ModuleRound round)
    {
        var world=World(round);
        var media=world.MediaSignals;
        var access=new SessionAccess(world.Scopes,"Terrias","PortraitChecks",Console.WriteLine);
        try
        {
            Check(!NativeMediaSignals.IsOtherRole("","self")&&!NativeMediaSignals.IsOtherRole("self","self")&&
                NativeMediaSignals.IsOtherRole("peer","self"),"dressing preview and lobby members");
            bool Show(IStatusManager.AnimatedState state)=>NativeMediaSignals.SkillPoseActive(state,IStatusManager.State.Default,.5f);
            Check(Show(IStatusManager.AnimatedState.Idle)&&!Show(IStatusManager.AnimatedState.Attack)&&!Show(IStatusManager.AnimatedState.Skill)&&
                !Show(IStatusManager.AnimatedState.Hit)&&!Show(IStatusManager.AnimatedState.Defend)&&
                !NativeMediaSignals.SkillPoseActive(IStatusManager.AnimatedState.Idle,IStatusManager.State.Default,0)&&
                !NativeMediaSignals.SkillPoseActive(IStatusManager.AnimatedState.Idle,IStatusManager.State.Dead,.5f),
                "confirmed skill poses yield to native actions, expiry and death");
            var api=media.Bind(access);
            StarlakeChecks.Run(world,access,false);
            InvitationChecks.Run(world,access,false);
            CheckTravel(world,false);
            MoonTideChecks.Run(world,access,false);
            PresentationChoices Choices()=>api.GetPresentationChoices(access.Runtime,PresentationSlot.RoleSkin,Career).Value;
            var first=Choices();
            var skin=first.Options.Single(o=>o.Id==WhiteSun);
            Check(media.CanDress&&media.ManageSkin==null&&first.Selection==null&&skin.Title==WhiteSunTitle&&
                skin.Available&&skin.HasLivePortrait&&
                first.Options.Any(o=>o.Id==Summer&&o.Available)&&first.Options.All(o=>o.Id==WhiteSun||o.Id==Summer||o.Id==VisualScope.Original),"Terrias-only wardrobe");
            var sheet=SceneSheet.Dressing(skin.Title,"试穿中",true,true,canManage:false);
            Check(sheet.Parts.All(p=>p.Key!="Manage")&&sheet.Parts.Single(p=>p.Key=="Reset").W==328&&
                SceneSheet.Dressing(skin.Title,"使用中",true,false).Parts.Any(p=>p.Key=="Manage"),"optional manager");
            var request=new CharacterAppearance(Career,ResourceUse.CareerPortrait,AppearanceMotion.Live2D);
            var trial=media.TryOn(access.Runtime,request,skin);
            Check(trial.Portrait(0,out bool live)!=null&&live&&Choices().Selection==null&&
                media.TryOn(access.Runtime,request,null).Choices.Length==0,"preview and cancel without saving");
            Check(media.Wear(access.Runtime,first,WhiteSun).IsSuccess&&Choices().Effective==WhiteSun&&
                media.ResolveOutfit(access.Runtime,request).Portrait(0,out live)!=null&&live,"apply in standalone");
            Check(media.Wear(access.Runtime,Choices(),null).IsSuccess&&Choices().Selection==null&&
                ((ICharacterAppearanceApi)api).ResolveAppearance(access.Runtime,request).Value.Image==OriginalArt,"reset standalone");
        }
        finally { access.Close(); }
    }

    internal static void Run(ModuleRound round)
    {
        Check(NativeMediaSignals.FormCaption("阿黎","哥伦比娅","哥伦比娅",true)=="阿黎 · 哥伦比娅"&&
            NativeMediaSignals.FormCaption("阿黎","乌娜","乌娜",false)=="阿黎"&&
            NativeMediaSignals.FormCaption("乌娜","Wuna","乌娜",false)=="Wuna",
            "a borrowed form keeps its player nickname and resolves names on language changes");
        Check(!NativeMediaSignals.SameAvatarMember("B","A")&&NativeMediaSignals.SameAvatarMember("B","B"),
            "a late backpack response must not write into another member's recycled status item");
        var world = World(round);
        var media = world.MediaSignals;
        var whiteSun = media.PortraitFor(Career, WhiteSun) ?? throw new Exception("Missing White Sun costume.");
        var spec = whiteSun.Spec;
        var clock = new PortraitClock(1234.5, 12);
        Check(clock.Sample(1235.5) == 1 && clock.Sample(1250.25) == 3.75f, "offscreen time advances across loop");
        using (var cache = new PortraitCache<CachedView>())
        {
            int loads = 0;
            CachedView Load() { loads++; return new CachedView(); }
            var scope = world.Scopes.Root;
            var resources = media.SceneryResourceRevision;
            var view = cache.Acquire(42, scope, "one", whiteSun, resources, Load);
            for (int visit = 0; visit < 10; visit++)
            {
                cache.Invalidate(media, "one");
                Check(cache.Acquire(42, scope, "one", whiteSun, resources, Load) == view, "return to original model");
            }
            Check(loads == 1 && view.Releases == 0, "unnecessary reload");
            var rebound = cache.Acquire(43, scope, "one", whiteSun, resources, Load);
            Check(loads == 2 && view.Releases == 1, "different native page");
            cache.Invalidate(media, "two");
            Check(cache.Value == null && rebound.Releases == 1, "profile change");
            var stale = cache.Acquire(43, scope, "two", whiteSun, resources + 1, Load);
            cache.Invalidate(media, "two");
            Check(cache.Value == null && stale.Releases == 1, "resource revision changed");
            var last = cache.Acquire(43, scope, "two", whiteSun, resources, Load);
            cache.CloseScope(scope);
            cache.CloseScope(scope);
            Check(cache.Value == null && last.Releases == 1, "release on scope close");
        }
        Check(spec.Mode == PortraitMode.Live2D && spec.Skin == WhiteSun && spec.CreateGaze != null &&
            media.PortraitFor(Career,null)==null,"only the named skin has a dynamic portrait");
        Check(new CareerPortraitDefinition("career_1").Mode == PortraitMode.Image &&
            media.PortraitFor("career_1", null) == null && media.PortraitFor(Career, Summer) == null, "image default");
        var access = new SessionAccess(world.Scopes, "AtlasA", "PortraitChecks", Console.WriteLine);
        try
        {
            var presentation = media.Bind(access);
            StarlakeChecks.Run(world,access,true);
            InvitationChecks.Run(world,access,true);
            CheckTravel(world,true);
            MoonTideChecks.Run(world,access,true);
            var operations = world.Operations.Bind(access);
            string Take(string subject)=>media.PersonalAssets(access.Runtime,PresentationSlot.Voice,subject).First().Resource;
            string selection=PresentationSubjects.Selection(Career);
            var others=new[]{PresentationSubjects.LowHealth(Career),PresentationSubjects.SkillVoice(Career+"_grave_song"),
                PresentationSubjects.Victory(Career),PresentationSubjects.Selection("Terrias_columbina_columbina")};
            Check(Take(selection)=="Terrias/WunaSelection" && others.Select(Take).SequenceEqual(new[]{
                "Terrias/Voice.Wuna.LowHealth.1","Terrias/Voice.Wuna.GraveSong.1",
                "Terrias/Voice.Wuna.BattleWin.1","Terrias/Voice.Columbina.CareerSelected.1"}),
                "selection, skill, low HP, victory and other speakers retain their own recordings");
            Check(!presentation.GetPresentationChoices(access.Runtime,PresentationSlot.Voice,selection).Value.Options
                .Any(o=>others.Select(Take).Contains(o.Resource)),"unrelated events are not selection voice choices");

            var appearances=(ICharacterAppearanceApi)presentation;
            Result<ResolvedAppearance> Resolve(CharacterAppearance query)=>appearances.ResolveAppearance(access.Runtime,query);
            var career=new CharacterAppearance(Career,ResourceUse.CareerPortrait,AppearanceMotion.Live2D);
            var rows=world.Views.Archives.Pages["Terrias/Characters"].Open().Value("",0,0);
            var wuna=rows.Single(r=>r.Avatar?.Subject==Career);
            var avatar=wuna.Avatar!;
            var archive=wuna.Portrait!;
            Check(rows.Count==4 && rows.All(row=>row.Avatar?.Use==ResourceUse.ChoiceIcon &&
                row.Portrait?.Use==ResourceUse.ArchivePortrait &&
                Resolve(row.Avatar!).IsSuccess && Resolve(row.Portrait!).IsSuccess),"actual archive artwork and subjects");
            Check(Resolve(avatar).Value.Image=="Terrias/Archive.WunaAvatar" &&
                Resolve(archive).Value.Image=="Terrias/Archive.WunaPortrait" &&
                Resolve(career).Value.Image==OriginalArt&&Resolve(career).Value.Model==null,"separate face, archive and static default");
            Check(Resolve(new CharacterAppearance(Career,ResourceUse.Avatar)).Value.Image=="Terrias/Appearance.Wuna.Avatar" &&
                Resolve(new CharacterAppearance(Career,ResourceUse.ChoiceIcon)).Value.Image==Resolve(avatar).Value.Image &&
                Resolve(new CharacterAppearance(Career,ResourceUse.DialoguePortrait)).Value.Image=="Terrias/Appearance.Wuna.Dialogue" &&
                Resolve(new CharacterAppearance(Career,ResourceUse.CharacterPortrait)).Value.Image=="Terrias/Appearance.Wuna.Character" &&
                !Resolve(new CharacterAppearance("Terrias_columbina_columbina",ResourceUse.DialoguePortrait)).IsSuccess,
                "CSV fields use their own published image, an absent dialogue never borrows the character");
            Check(!Resolve(new CharacterAppearance("Terrias_*_wuna",ResourceUse.SpiritAvatar,animation:"Poses/Second")).IsSuccess,
                "a subject cannot contain a wildcard");
            var summer=world.Content.GetPublishedResource(access,Summer,access.Runtime)!.Identity;
            var pinnedSkin=Resolve(new CharacterAppearance(Career,ResourceUse.RoleSkin,published:summer)).Value;
            Check(pinnedSkin.Image==Summer && pinnedSkin.Skin==Summer && pinnedSkin.Model==null &&
                !Resolve(new CharacterAppearance(Career,ResourceUse.ArchivePortrait,published:summer)).IsSuccess &&
                !Resolve(new CharacterAppearance("Terrias_loneer_loneer",ResourceUse.RoleSkin,published:summer)).IsSuccess,
                "a pinned skin keeps its own identity and requires both its explicit use and subject");
            Check(!Resolve(new CharacterAppearance(Career,ResourceUse.ArchivePortrait,published:avatar.Published)).IsSuccess &&
                !Resolve(new CharacterAppearance("Terrias_loneer_loneer",ResourceUse.ArchivePortrait,published:archive.Published)).IsSuccess,
                "reject wrong use and wrong subject");
            var pinned=archive.Published!.Value;
            var staleRef=new PublishedResourceRef(pinned.Id,new Version(999,0),pinned.Sha256);
            Check(!Resolve(new CharacterAppearance(Career,ResourceUse.ArchivePortrait,published:staleRef)).IsSuccess,
                "a pinned release cannot be silently replaced");
            foreach(var (enemy,folder) in new[]{("Terrias_terrias_boss_second_sun_last_day","SecondSunWeel_e"),("Terrias_terrias_boss_saint_wuna","WuNa_e")})
            {
                string path="Mods/Terrias/ModResource/AnimationLib/"+folder;
                var picture=Resolve(new CharacterAppearance(enemy,ResourceUse.SpiritPortrait,AppearanceMotion.Frames,animation:path));
                var icon=Resolve(new CharacterAppearance(enemy,ResourceUse.SpiritAvatar));
                Check(picture.IsSuccess&&picture.Value.FrameFolders.SequenceEqual(new[]{path+"/Idle",path+"/Dict"})&&
                    icon.IsSuccess&&icon.Value.FrameFolders.SequenceEqual(new[]{path+"/Dict",path+"/Idle"})&&
                    !Resolve(new CharacterAppearance(enemy,ResourceUse.SpiritPortrait,animation:path+"/Other")).IsSuccess&&
                    !Resolve(new CharacterAppearance("Terrias_terrias_boss_orbit_mirror_array",ResourceUse.SpiritAvatar,animation:path)).IsSuccess,
                    "wrong package animation or enemy binding "+folder);
            }
            var face=new CharacterAppearance("enemy",ResourceUse.SpiritAvatar,form:"phase2",animation:"Poses/Second");
            var pose=new CharacterAppearance("enemy",ResourceUse.SpiritPortrait,AppearanceMotion.Frames,
                "phase2","Poses/Second",framing:new AppearanceFraming(.85f,.1f,-.05f));
            Check(Resolve(face).Value.FrameFolders.SequenceEqual(new[]{"Poses/Second/Dict","Poses/Second/Idle"}) &&
                Resolve(pose).Value.FrameFolders.SequenceEqual(new[]{"Poses/Second/Idle","Poses/Second/Dict"}) &&
                Resolve(pose).Value.Request.Framing!.Scale==.85f,"pose-specific fallback and framing");
            Check(!Resolve(new CharacterAppearance("enemy",ResourceUse.SpiritPortrait,animation:"../Other")).IsSuccess,
                "invalid native pose source");
            void Change(string? option)
            {
                var choices = presentation.GetPresentationChoices(access.Runtime, PresentationSlot.RoleSkin, Career).Value;
                var skin=choices.Options.Single(o=>o.Id==WhiteSun);
                Check(skin.Title==WhiteSunTitle&&skin.Available&&!skin.CareerPortraitOnly&&skin.HasLivePortrait&&skin.LocalArtwork!=null&&
                      skin.SyncPolicy==PresentationSyncPolicy.Local&&skin.Tracks.Count==5&&skin.Resource==spec.Poster.Id.ToString()&&
                      Resolve(new CharacterAppearance(Career,ResourceUse.RoleSkin,published:spec.Poster)).Value.Image==skin.Resource,
                      "one local skin includes the P07 poster and adventure tracks");
                Check(choices.Options.Any(o => o.Id == Summer && o.Available) &&
                      !choices.Options.Any(o => o.Id.Contains("Portrait.Wuna.")), "available skin options");
                var tx = operations.BeginOperation(new OperationRequest(access.Runtime, Guid.NewGuid().ToString("N"),
                    access.LocalPlayer, "PortraitChecks.Skin")).Value.Transaction!;
                _ = presentation.SetPreference(tx, choices, option).Value;
                Check(operations.Commit(tx).Value.Status == OperationStatus.Committed, "skin preference commit");
                var active = media.PersonalAssets(access.Runtime, PresentationSlot.RoleSkin, Career).FirstOrDefault()?.Id;
                string? expected=option==VisualScope.Original?null:option;
                Check(active == expected && media.PortraitFor(Career, active) == (expected == WhiteSun ? whiteSun : null), "skin priority");
                var resolved=Resolve(career).Value;
                Check(resolved.Skin==expected && (resolved.Model!=null)==(expected==WhiteSun) &&
                    (expected!=null||resolved.Image==OriginalArt) &&
                    Resolve(new CharacterAppearance(Career,ResourceUse.CareerPortrait,AppearanceMotion.Live2D,original:true)).Value.Image==OriginalArt &&
                    Resolve(archive).Value.Image=="Terrias/Archive.WunaPortrait" && Resolve(archive).Value.Skin==null &&
                    Resolve(avatar).Value.Image=="Terrias/Archive.WunaAvatar","personal outfit cannot change archive art");
                var status=new CharacterAppearance(Career,ResourceUse.CharacterPortrait);
                var map=new CharacterAppearance(Career,ResourceUse.CharacterPortrait,AppearanceMotion.Frames);
                var fight=new CharacterAppearance(Career,ResourceUse.BattlePortrait,AppearanceMotion.Frames);
                Check(Resolve(new CharacterAppearance(Career,ResourceUse.Avatar)).Value.Image==
                        (expected==WhiteSun?WhiteSun+".Avatar":"Terrias/Appearance.Wuna.Avatar")&&
                    Resolve(new CharacterAppearance(Career,ResourceUse.ChoiceIcon)).Value.Image==
                        (expected==WhiteSun?WhiteSun+".ChoiceIcon":"Terrias/Archive.WunaAvatar")&&
                    Resolve(new CharacterAppearance(Career,ResourceUse.DialoguePortrait)).Value.Image=="Terrias/Appearance.Wuna.Dialogue",
                    "own avatar and career choice are independent of dialogue and pinned archive");
                if(expected==WhiteSun)
                {
                    Check(resolved.Model!.Value.Equals(spec.Model)&&resolved.Image==skin.Resource&&
                        Resolve(status).Value.Image==WhiteSun+".Status"&&Resolve(map).Value.Image==WhiteSun+".Idle.001"&&
                        Resolve(fight).Value.Image==WhiteSun+".Idle.001"&&
                        Resolve(new CharacterAppearance(Career,ResourceUse.CharacterPortrait,original:true)).Value.Image=="Terrias/Appearance.Wuna.Character",
                        "separate status, map, battle and original images");
                    var set=media.RoleFrames(access.Runtime,media.ResolveOutfit(access.Runtime,fight).Choices.Single()).Value;
                    var idle=set.Tracks.Single(t=>t.State=="Idle");
                    Check(set.Frames.Count==76&&idle.Frames.Count==72&&idle.Loop&&idle.FacesRight&&
                        Math.Abs(idle.FrameSeconds*72-6)<.00001&&idle.Frames.Select(f=>f.Id.ToString()).SequenceEqual(
                            Enumerable.Range(1,72).Select(i=>WhiteSun+".Idle."+i.ToString("D3"))),"P02 six-second idle cycle");
                    foreach(var state in new[]{"Attack","Skill","Defend","Hit"})
                    {
                        var action=set.Tracks.Single(t=>t.State==state);
                        Check(action.Frames.Single().Id.ToString()==WhiteSun+"."+state&&action.FacesRight&&
                            action.Loop==(state=="Attack"||state=="Skill")&&action.FrameSeconds==.06,"native pose "+state);
                    }
                    Check(!Resolve(new CharacterAppearance(Career,ResourceUse.Avatar,published:skin.LocalArtwork!.Status)).IsSuccess,
                        "a status image is never a substitute avatar");
                }
                if(expected==null)
                    Check(Resolve(status).Value.Image=="Terrias/Appearance.Wuna.Character"&&media.ResolveOutfit(access.Runtime,map).Choices.Length==0&&
                        media.ResolveOutfit(access.Runtime,fight).Choices.Length==0&&
                        media.TryOn(access.Runtime,status,skin).Choices.Single().Resource==WhiteSun+".Status"&&
                        media.TryOn(access.Runtime,map,skin).Choices.Single().Id==WhiteSun&&
                        media.TryOn(access.Runtime,map,null).Choices.Length==0,"preview, cancel and restore original graphics");
            }
            Check(media.PersonalAssets(access.Runtime, PresentationSlot.RoleSkin, Career).Length == 0, "initial outfit");
            var settings=world.Settings.Bind(access);
            const string syncKey="Core/Media.RoleSkin.Sync";
            var syncState=settings.GetEffectiveSetting(syncKey,access.Runtime).Value;
            var syncTx=operations.BeginOperation(new OperationRequest(access.Runtime,Guid.NewGuid().ToString("N"),
                access.LocalPlayer,"PortraitChecks.Share")).Value.Transaction!;
            _=settings.SetPlayerOverride(syncTx,syncKey,syncState.Revision,"\"Shareable\"").Value;
            Check(operations.Commit(syncTx).Value.Status==OperationStatus.Committed&&
                !media.CanShareOption(access.Runtime,PresentationSlot.RoleSkin,WhiteSun)&&
                media.CanShareOption(access.Runtime,PresentationSlot.RoleSkin,Summer),"local costume survives an explicit share override");
            Change(WhiteSun);
            // FightInit creates and measures the body before ReadyToStart and the formal battle scope.
            var entrance=world.Scopes.Open(ScopeKind.Adventure,access.Runtime,OwnerRef.System,"outfit-entry");
            try
            {
                var member=access.LocalPlayer.Id;
                var selected=media.BattleRoleAssets(entrance,member,Career,true).Single();
                var opening=media.RoleFrames(entrance,selected,"Idle").Value;
                Check(opening.FirstIdle?.Resource==WhiteSun+".Idle.001"&&opening.Frames.Count==72&&
                    media.BattleRoleAssets(entrance,"peer",Career,true).Length==0&&
                    media.BattleRoleAssets(entrance,"peer",Career,false).Length==0&&
                    media.BattleRoleAssets(entrance,member,Career,false).Length==0,
                    "entry chooses the owner's idle only, without sending it to a second Wuna");
                var fightScope=world.Scopes.Open(ScopeKind.Battle,entrance,OwnerRef.System,"outfit-battle");
                try
                {
                    var live=media.BattleRoleAssets(fightScope,member,Career,true).Single();
                    var all=media.RoleFrames(fightScope,live).Value;
                    CheckCrown(media,fightScope,all);
                    Check(media.BuffFrames(entrance,all,Career)==null&&media.BuffFrames(fightScope,opening,Career)==null&&
                        media.BuffFrames(fightScope,all,"Terrias_loneer_loneer")==null,"no crown on a chest, an idle-only preview or a different role");
                    var damaged=all.Frames[all.Tracks.Single(t=>t.State=="Defend").Frames[0]];
                    var playable=all.Playable(new HashSet<MediaService.Asset>{damaged}).Select(t=>t.State).ToArray();
                    Check(playable.Length==4&&playable.Contains("Idle")&&!playable.Contains("Defend"),
                        "a decode failure affects only that action, without rewriting the authorized plan");
                    Check(live.Id==selected.Id&&all.FirstIdle!.Identity==opening.FirstIdle!.Identity&&all.Tracks.Count==5&&
                        opening.SameFrames(media.RoleFrames(fightScope,live,"Idle").Value)&&
                        all.SameFrames(media.RoleFrames(entrance,selected).Value),
                        "first visible frame and battle share the selected idle");
                }
                finally {world.Scopes.Close(fightScope);}
                Check(media.BattleRoleAssets(fightScope,member,Career,true).Length==0,"closed battle cannot lease an idle");
                var chest=media.BattleRoleAssets(entrance,member,Career,true).Single();
                Check(chest.Id==selected.Id&&opening.SameFrames(media.RoleFrames(entrance,chest,"Idle").Value)&&
                    media.BattleRoleAssets(entrance,member,"Terrias_columbina_columbina",true).All(asset=>asset.Id!=selected.Id),
                    "the adventure can keep the correct owner's frame after combat without leaking it to a borrowed career");
            }
            finally {world.Scopes.Close(entrance);}
            Check(media.BattleRoleAssets(entrance,access.LocalPlayer.Id,Career,true).Length==0,"closing the adventure also ends chest presentation");
            var local=media.PersonalAssets(access.Runtime,PresentationSlot.RoleSkin,Career).Single();
            Check(!media.AcceptsOffer(access.Runtime,PresentationSlot.RoleSkin,Career,local,true)&&
                media.VerifyRemoteCandidates(access.Runtime,PresentationSlot.RoleSkin,Career,new[]{local}).Length==0,
                "a local costume cannot enter a room or a unified performance");
            CheckRoomPortraits(world,access,spec,career,archive);
            Change(VisualScope.Original);
            Check(media.BattleRoleAssets(access.Runtime,access.LocalPlayer.Id,Career,true).Length==0,"original keeps native first frame");
            Change(Summer);
            var summerEntry=media.BattleRoleAssets(access.Runtime,access.LocalPlayer.Id,Career,true).First();
            Check(summerEntry.Id==Summer&&media.RoleFrames(access.Runtime,summerEntry,"Idle").Value.FirstIdle!=null,
                "ordinary published motion skins use the same entry path");
            var summerAsset=media.PersonalAssets(access.Runtime,PresentationSlot.RoleSkin,Career).First();
            Check(media.VerifyRemoteCandidates(access.Runtime,PresentationSlot.RoleSkin,Career,new[]{summerAsset}).Length==1,
                "an ordinary action skin can still be shared");
            local.Id=Summer;
            Check(media.VerifyRemoteCandidates(access.Runtime,PresentationSlot.RoleSkin,Career,new[]{local}).Length==0,
                "a different name cannot authorize a private poster");
            Change(WhiteSun);
            Change(null);

            var other = (ICareerPortraitApi)presentation;
            Check(!other.RegisterCareerPortrait(new CareerPortraitDefinition(Career)).IsSuccess &&
                  !other.RegisterCareerPortrait(spec).IsSuccess &&
                  !other.WithdrawCareerPortrait(Career, WhiteSun, whiteSun.Revision).IsSuccess, "owner isolation");
            var api = (ICareerPortraitApi)media.Bind(whiteSun.Owner);
            Check(api.RegisterCareerPortrait(spec).Value.Equals(whiteSun.Revision), "duplicate registration");
            using (ExecutionGuard.Restrict(whiteSun.Owner))
                Check(api.WithdrawCareerPortrait(Career, WhiteSun, whiteSun.Revision).Error.Code == CoreErrorCode.NotAuthorized,
                    "read-only gaze callback");
            Check(!api.RegisterCareerPortrait(new CareerPortraitDefinition("Terrias_portrait_test",mode:PortraitMode.Live2D,
                model:spec.Model,poster:spec.Poster)).IsSuccess,"dynamic model restricted to its career");
            var preview = new CareerPortraitDefinition(Career,skin:"Terrias/PortraitChecks.Skin", mode: PortraitMode.Live2D,
                model: spec.Model, poster: spec.Poster);
            var revision = api.RegisterCareerPortrait(preview).Value;
            var image = new CareerPortraitDefinition(preview.Career,preview.Skin);
            Check(api.RegisterCareerPortrait(image).Error.Code == CoreErrorCode.Conflict, "implicit overwrite");
            var next = api.RegisterCareerPortrait(image, revision).Value;
            Check(media.PortraitFor(image.Career, image.Skin) == null &&
                api.WithdrawCareerPortrait(image.Career, image.Skin, revision).Error.Code == CoreErrorCode.StaleRevision,
                "explicit image and stale revision");
            _ = api.WithdrawCareerPortrait(image.Career, image.Skin, next).Value;
            var before=presentation.GetPresentationChoices(access.Runtime,PresentationSlot.RoleSkin,Career).Value;
            var changed=api.RegisterCareerPortrait(new CareerPortraitDefinition(Career,WhiteSun,PortraitMode.Live2D,
                spec.Model,spec.Poster,spec.Layout),whiteSun.Revision).Value;
            var stale=before.Options.Single(x=>x.Id==WhiteSun);
            Check(media.TryOn(access.Runtime,career,stale).Choices.Length==0,"a new declaration invalidates a trial with the same poster");
            var tx=operations.BeginOperation(new OperationRequest(access.Runtime,Guid.NewGuid().ToString("N"),
                access.LocalPlayer,"PortraitChecks.Stale")).Value.Transaction!;
            Check(presentation.SetPreference(tx,before,WhiteSun).Error.Code==CoreErrorCode.StaleRevision,"recheck the named portrait on apply");
            operations.Cancel(tx,CancelReason.Requested);
            _=api.RegisterCareerPortrait(spec,changed).Value;
        }
        finally { access.Close(); }

        var bundle = media.LoadPortrait(spec, error => throw error);
        var files = bundle.ReadModel(CancellationToken.None).GetAwaiter().GetResult();
        var root = JObject.Parse(AtomicFileStore.ReadUtf8(files[MediaService.PortraitFiles.ModelPath]))["FileReferences"]!;
        byte[] FileFor(JToken path) => files["Portrait/" + (string)path!];
        Check(files.Count == 6 && FileFor(root["Moc"]!).Take(4).SequenceEqual(new byte[]{77,79,67,51}) &&
            root["Textures"]!.Count() == 2 && root["Textures"]!.All(t => FileFor(t)[0] == 137) && FileFor(root["DisplayInfo"]!).Length > 0 &&
            bundle.Poster[0] == 137, "published model, atlas, display info and poster");
        var motion = JObject.Parse(AtomicFileStore.ReadUtf8(FileFor(root["Motions"]!["Idle"]![0]!["File"]!)));
        var ids = motion["Curves"]!.Select(c => (string)c["Id"]!).ToArray();
        Check((bool)motion["Meta"]!["Loop"]! && (float)motion["Meta"]!["Duration"]! == 12 &&
            ids.Length == 184 && ids.Contains("ParamEyeBallX") && ids.Contains("ParamEyeBallY") &&
            ids.Contains("ParamGlass20") && ids.Contains("ParamFog") && ids.Count(i => i.EndsWith("Blend", StringComparison.Ordinal)) == 37 &&
            new[] { "ParamRUpperBlend", "ParamRForeBlend", "ParamRShoulderBlend", "ParamFallLBlend", "ParamWaistBlend" }
                .All(axis => ids.Contains(axis)),
            "idle motion, background and separated blend parameters");
        Check(bundle.Layout.Scale > 0 && bundle.Layout.ReferenceWidth == 1920, "layout");
        var frame = new PortraitFrame(bundle.Layout, 2400, 1350);
        Check(frame.Width == 1920 && frame.Height == 1080 && frame.Left == 380 && frame.Bottom == 265 &&
            frame.OffsetX == 0 && frame.OffsetY == 0, "poster and model crop");
        var aim = frame.Gaze(820f / 1920, 780f / 1080, 820f / 1920, 780f / 1080);
        Check(aim == (true, 0f, 0f) && !frame.Gaze(.9f, .6f, .4f, .6f).Inside &&
            !frame.Gaze(.1f, .6f, .4f, .6f).Inside, "gaze excludes background");
        var legacy = new PortraitFrame(new PortraitLayout(), 832, 1248);
        Check(legacy.Width == 832 && legacy.Height == 1248 && legacy.Gaze(.5f, .5f, .25f, .75f) == (true, .25f, -.25f),
            "uncropped portrait");
        foreach (var bad in new[] { "{\"Scale\":0}", "{\"ReferenceWidth\":-1}", "{\"OffsetX\":99999}", "{\"GazeArea\":{\"Width\":0}}" })
        {
            try { PortraitLayout.Parse(bad); throw new Exception("Invalid layout accepted."); }
            catch (InvalidDataException) { }
        }
        var missing = new PublishedResourceRef(spec.Model.Id, new Version(9, 9, 9), spec.Model.Sha256);
        int warnings = 0;
        var broken = media.LoadPortrait(new CareerPortraitDefinition(Career, mode: PortraitMode.Live2D,
            model: missing, poster: spec.Poster, layout: missing), _ => warnings++);
        Check(warnings == 1 && broken.Layout.Scale == 1 && broken.Poster.SequenceEqual(bundle.Poster), "poster fallback");
        try { broken.ReadModel(CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Missing model accepted."); }
        catch (InvalidDataException) { }

        var gaze = spec.CreateGaze!();
        const float dt = 1f / 60;
        var first = gaze.Evaluate(false, 0, 0, -.3f, .2f, dt);
        Check(first == (-.3f, .2f), "idle gaze");
        for (int i = 0; i < 100; i++) first = gaze.Evaluate(true, .8f, -.8f, 0, 0, dt);
        Check(first.X > .6f && first.Y < -.6f && first.X*first.X + first.Y*first.Y <= 1.00001f, "bounded tracking");
        Check(spec.CreateGaze().Evaluate(false, 0, 0, 0, 0, dt) == (0, 0), "fresh view");
        for (int i = 0; i < 160; i++) first = gaze.Evaluate(false, 0, 0, -.4f, .3f, dt);
        Check(first == (-.4f, .3f), "return to current idle");
        Console.WriteLine("PASS Wuna career portrait, skin transitions, package, layout, fallback and gaze");
    }

    private static void CheckCrown(MediaService media,ScopeRef scope,MediaService.RoleSet set)
    {
        var plan=media.BuffFrames(scope,set,Career)??throw new Exception("Missing native battle appearance.");
        var rule=plan.Rule;
        Check(rule.Buff=="Terrias_terrias_solar_crown"&&rule.EnterSeconds==1.32&&rule.ExitSeconds==.83&&
            rule.IdleTransition.Id.ToString()==WhiteSun+".Crown.Idle"&&plan.Poses.Count==4&&
            new[]{"Attack","Skill","Defend","Hit"}.All(state=>plan.Poses[state].Resource==WhiteSun+".Crown."+state&&
                AtomicFileStore.Digest(File.ReadAllBytes(plan.Poses[state].Path))==rule.Poses[state].Sha256),
            "positive crown stacks use four distinct pinned poses");
        var clock=new RoleBuffPlayback();
        void Move(int stacks,double elapsed)=>clock.Advance(stacks>0,elapsed,rule.EnterSeconds,rule.ExitSeconds);
        Move(1,.66);Check(clock.Step(32)==16&&clock.Active,"enter");
        Move(2,.66);Move(1,.5);Check(clock.Step(32)==32,"refresh or lose one stack without replay");
        Move(0,.415);Check(clock.Step(32)==16&&!clock.Active,"early clearing reverses");
        Move(1,.33);Check(clock.Step(32)==24,"reacquire during release");
        Move(0,.83);Check(clock.Step(32)==0,"restore original");
        clock.Snap(true);Check(clock.Step(32)==32&&clock.Active,"late binding or revival");
        clock.Snap(false);Check(clock.Step(32)==0&&!clock.Active,"release");
        Move(2,.4);Check(clock.ShowPose()&&clock.Step(32)==32,"no rewind to fragments after a crowned hit");
        Move(0,.25);Check(!clock.ShowPose()&&clock.Step(32)==0,"no return to a fading crown after normal defense");
        var frames=RoleFrameTransition.Load(plan.File,rule.IdleTransition.Sha256,72);
        Check(frames.Width==384&&frames.Height==384&&frames.Steps==32,"transition footprint");
        var buffer=new byte[frames.PixelBytes];
        var seen=new HashSet<string>();
        for(int i=0;i<frames.Count;i++)
        {
            frames.Draw(i,frames.Steps,buffer);
            var digest=AtomicFileStore.Digest(buffer);
            Check(seen.Add(digest),"frozen crowned idle");
            if(i==47)Check(digest=="e60d92194a14cef66e60d7869f9c15cdd7f440aaad80f42a6f8f2001ddc35985","rear hair and crown alignment");
            int offset=204*384*4;
            var lower=buffer.Take(offset).ToArray();
            for(int j=1;j<frames.Steps;j++)
            {
                frames.Draw(i,j,buffer);
                Check(buffer.AsSpan(0,offset).SequenceEqual(lower),"transition changed lower body");
            }
            frames.Draw(i,frames.Steps,buffer);
            Check(AtomicFileStore.Digest(buffer)==digest,"random access carries no earlier frame");
        }
        using var stream=File.OpenRead(plan.File);
        try{_=new RoleFrameTransition(stream,71);throw new Exception("Incompatible idle accepted.");}
        catch(InvalidDataException){}
        try{_=RoleFrameTransition.Load(plan.File,rule.Poses["Attack"].Sha256,72);throw new Exception("Mismatched transition accepted.");}
        catch(InvalidDataException){}
    }

    private static void CheckRoomPortraits(RoundServices world,SessionAccess access,CareerPortraitDefinition spec,
        CharacterAppearance career,CharacterAppearance archive)
    {
        var media=world.MediaSignals;
        var appearances=(ICharacterAppearanceApi)media.Bind(access);
        Result<ResolvedAppearance> Resolve(CharacterAppearance request)=>appearances.ResolveAppearance(access.Runtime,request);
        PublishedResource Find(string id)=>world.Content.GetPublishedResource(access,id,access.Runtime)!;
        var model=Find(spec.Model.Id.ToString());
        var poster=Find(spec.Poster.Id.ToString());
        var original=Find("Terrias/Appearance.Wuna.Career");
        var status=Find(WhiteSun+".Status");
        var nativeStatus=Find("Terrias/Appearance.Wuna.Character");
        var statusRequest=new CharacterAppearance(Career,ResourceUse.CharacterPortrait);
        var mapRequest=new CharacterAppearance(Career,ResourceUse.CharacterPortrait,AppearanceMotion.Frames);
        var battleRequest=new CharacterAppearance(Career,ResourceUse.BattlePortrait,AppearanceMotion.Frames);
        var tracks=media.Bind(access).GetPresentationChoices(access.Runtime,PresentationSlot.RoleSkin,Career).Value.Options.Single(o=>o.Id==WhiteSun).Tracks;
        var frames=tracks.SelectMany(t=>t.Frames).Select(f=>Find(f.Id.ToString())).ToArray();
        var crown=new[]{"Idle","Attack","Skill","Defend","Hit"}.Select(state=>Find(WhiteSun+".Crown."+state)).ToArray();
        Check(crown.All(f=>!f.Descriptor.Creative)&&crown[0].Descriptor.HasUsage(ResourceUse.RoleFrameTransition,Career)&&
            crown.Skip(1).All(f=>f.Descriptor.HasUsage(ResourceUse.RoleAnimationFrame,Career)),"internal battle appearance parts");
        Check(frames.All(f=>!f.Descriptor.Creative&&f.Descriptor.HasUsage(ResourceUse.RoleAnimationFrame,Career))&&
            !status.Descriptor.Creative,"skin parts are scoped internal dependencies");
        var sidecars=model.Descriptor.Dependencies.Select(file=>Find(file.Id.ToString())).ToArray();
        var still=new CharacterAppearance(Career,ResourceUse.CareerPortrait);
        Check(poster.Descriptor.Kind==ResourceKind.Image && poster.Descriptor.HasUsage(ResourceUse.CareerPortrait,Career) &&
            !poster.Descriptor.Creative && Resolve(still).Value.Model==null &&
            Resolve(still).Value.Image==poster.Identity.Id.ToString(),"a still surface receives the private image only");
        void PosterOnly()
        {
            var chosen=Resolve(career).Value;
            var files=media.LoadPortrait(spec,_=>{});
            Check(chosen.Model==null && chosen.Image==spec.Poster.Id.ToString() && !files.Animated && files.Poster[0]==137,
                "the reader and the actual loader agree on poster-only availability");
        }
        try
        {
            var adventure=world.Scopes.Open(ScopeKind.Adventure,access.Runtime,OwnerRef.System,"crown-entry");
            try
            {
                var battle=world.Scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,"crown-battle");
                try
                {
                    var full=frames.Concat(crown).Append(poster).Append(status).ToArray();
                    world.Content.SetRoomResources(full);
                    var selected=media.BattleRoleAssets(battle,access.LocalPlayer.Id,Career,true).Single();
                    var set=media.RoleFrames(battle,selected).Value;
                    Check(media.BuffFrames(battle,set,Career)!=null,"full room supplies the local binding");
                    foreach(var missing in crown)
                    {
                        world.Content.SetRoomResources(full.Where(f=>f!=missing).ToArray());
                        Check(media.BuffFrames(battle,set,Career)==null&&media.RoleFrames(battle,selected).Value.SameFrames(set),
                            "missing crown component retains the normal appearance");
                    }
                }
                finally{world.Scopes.Close(battle);}
            }
            finally{world.Scopes.Close(adventure);}
            world.Content.SetRoomResources(new[]{poster});
            PosterOnly();
            world.Content.SetRoomResources(new[]{poster,nativeStatus});
            Check(Resolve(statusRequest).Value.Image==nativeStatus.Identity.Id.ToString()&&
                Resolve(battleRequest).Value.Image==nativeStatus.Identity.Id.ToString()&&Resolve(battleRequest).Value.Skin==null,
                "missing assets resolve to the published native image, never the cover or cached sprites");
            var reclassified=ResourceCatalog.Encode(status);
            reclassified["uses"]![0]!["subject"]="Terrias_loneer_loneer";
            world.Content.SetRoomResources(new[]{poster,nativeStatus,ResourceCatalog.Decode(reclassified.ToString())});
            Check(Resolve(statusRequest).Value.Image==nativeStatus.Identity.Id.ToString(),"wrong career status falls back");
            var withoutDefense=frames.Where(f=>f.Identity.Id.ToString()!=WhiteSun+".Defend").Append(status).ToArray();
            world.Content.SetRoomResources(withoutDefense);
            Check(!Resolve(career).IsSuccess&&Resolve(statusRequest).Value.Image==status.Identity.Id.ToString()&&
                Resolve(mapRequest).Value.Image==WhiteSun+".Idle.001","independent status and idle survive loss of poster and defense");
            var primary=media.ResolveOutfit(access.Runtime,battleRequest).Choices.Single();
            var missingCover=media.Bind(access).GetPresentationChoices(access.Runtime,PresentationSlot.RoleSkin,Career).Value;
            var worn=missingCover.Options.Single(o=>o.Id==WhiteSun);
            Check(missingCover.Selection==WhiteSun&&!worn.Available&&worn.LocalArtwork!=null&&worn.Tracks.Count==4&&
                media.PreviewFrames(access.Runtime,new VisualPose(PresentationSlot.RoleSkin,Career,worn,"Idle")).Frames.Length==72,
                "held costume without a cover can still inspect valid actions");
            var partial=media.RoleFrames(access.Runtime,primary).Value;
            Check(partial.Frames.Count==75&&partial.Tracks.All(t=>t.State!="Defend")&&
                media.RoleFrames(access.Runtime,primary,"Idle").Value.Frames.Count==72&&
                !media.RoleFrames(access.Runtime,primary,"Defend").IsSuccess,"partial battle, only affected state uses native fallback");
            world.Content.SetRoomResources(withoutDefense.Append(nativeStatus).ToArray());
            var stillChosen=media.BattleRoleAssets(access.Runtime,access.LocalPlayer.Id,Career,true).Single();
            Check(partial.SameFrames(media.RoleFrames(access.Runtime,stillChosen).Value),
                "an unrelated room resource does not invalidate the player's motion");
            world.Content.SetRoomResources(withoutDefense.Where(f=>f.Identity.Id.ToString()!=WhiteSun+".Idle.039").ToArray());
            Check(!partial.SameFrames(media.RoleFrames(access.Runtime,primary).Value),"a missing middle frame invalidates the held motion");
            Check(!Resolve(mapRequest).IsSuccess&&media.RoleFrames(access.Runtime,primary).Value.FirstIdle==null&&
                media.RoleFrames(access.Runtime,primary).Value.Frames.Count==3&&
                media.RoleFrames(access.Runtime,primary,"Attack").Value.Frames.Count==1,"never play an incomplete idle track");
            world.Content.SetRoomResources(withoutDefense.Where(f=>f.Identity.Id.ToString()!=WhiteSun+".Idle.039").Append(poster).ToArray());
            var partialOption=media.Bind(access).GetPresentationChoices(access.Runtime,PresentationSlot.RoleSkin,Career).Value.Options.Single(o=>o.Id==WhiteSun);
            Check(partialOption.Available&&partialOption.Tracks.Select(t=>t.State).SequenceEqual(new[]{"Attack","Skill","Hit"})&&
                media.PreviewFrames(access.Runtime,new VisualPose(PresentationSlot.RoleSkin,Career,partialOption,"Attack")).Frames.Single().Resource==WhiteSun+".Attack",
                "manager only lists complete tracks and can preview the approved attack without idle or defense");
            world.Content.SetRoomResources(new[]{model,poster}); // No model sidecars in this room.
            PosterOnly();
            var other=ResourceCatalog.Encode(model);
            other["uses"]![0]!["subject"]="Terrias_loneer_loneer";
            world.Content.SetRoomResources(sidecars.Append(ResourceCatalog.Decode(other.ToString())).Append(poster).ToArray());
            PosterOnly();
            var changed=ResourceCatalog.Encode(model);
            changed["version"]="900.0.0";
            var newer=ResourceCatalog.Decode(changed.ToString());
            world.Content.SetRoomResources(sidecars.Append(model).Append(newer).Append(poster).ToArray());
            PosterOnly();
            world.Content.SetRoomResources(sidecars.Append(model).ToArray());
            Check(!Resolve(career).IsSuccess && media.PortraitFor(Career,WhiteSun)==null,
                "a live model cannot mount without its poster canvas");
            world.Content.SetRoomResources(new[]{original});
            Check(Resolve(career).Value.Image==original.Identity.Id.ToString() && Resolve(career).Value.Model==null &&
                !Resolve(archive).IsSuccess,"the native career image cannot replace an unavailable archive illustration");
            var wrong=ResourceCatalog.Encode(poster);
            wrong["uses"]!.Single(x=>(string?)x["use"]==nameof(ResourceUse.CareerPortrait))["use"]=ResourceUse.ArchivePortrait.ToString();
            world.Content.SetRoomResources(sidecars.Append(model).Append(ResourceCatalog.Decode(wrong.ToString())).ToArray());
            Check(!Resolve(career).IsSuccess,"a poster reclassified by the current room cannot use the local role");
            world.Content.SetRoomResources(Array.Empty<PublishedResource>());
            Check(!Resolve(career).IsSuccess && !Resolve(archive).IsSuccess,"an empty room cannot see local role images");
        }
        finally { world.Content.SetRoomResources(null); }
        Check(Resolve(career).Value.Model!.Value.Equals(spec.Model) && Resolve(archive).IsSuccess,
            "leaving the room re-resolves the local model and archive");
    }
}
