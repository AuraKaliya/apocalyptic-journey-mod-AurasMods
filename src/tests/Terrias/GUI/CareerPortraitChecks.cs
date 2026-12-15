using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Aura.Core.Api.Content;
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
    private const string Summer = "AuraTools/Bundled.Skin.WunaSummer";

    private static void Check(bool pass, string reason)
    {
        if (!pass) throw new InvalidOperationException("Career portrait: " + reason);
    }

    internal static void Run(ModuleRound round)
    {
        var world = (RoundServices)typeof(ModuleRound).GetField("services", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(round)!;
        var media = world.MediaSignals;
        var original = media.PortraitFor(Career, null) ?? throw new Exception("Missing default Wuna model.");
        var spec = original.Spec;
        var clock = new PortraitClock(1234.5, 12);
        Check(clock.Sample(1235.5) == 1 && clock.Sample(1250.25) == 3.75f, "offscreen time advances across loop");
        using (var cache = new PortraitCache<CachedView>())
        {
            int loads = 0;
            CachedView Load() { loads++; return new CachedView(); }
            var scope = world.Scopes.Root;
            var resources = media.SceneryResourceRevision;
            var view = cache.Acquire(42, scope, "one", original, resources, Load);
            for (int visit = 0; visit < 10; visit++)
            {
                cache.Invalidate(media, "one");
                Check(cache.Acquire(42, scope, "one", original, resources, Load) == view, "return to original model");
            }
            Check(loads == 1 && view.Releases == 0, "unnecessary reload");
            var rebound = cache.Acquire(43, scope, "one", original, resources, Load);
            Check(loads == 2 && view.Releases == 1, "different native page");
            cache.Invalidate(media, "two");
            Check(cache.Value == null && rebound.Releases == 1, "profile change");
            var stale = cache.Acquire(43, scope, "two", original, resources + 1, Load);
            cache.Invalidate(media, "two");
            Check(cache.Value == null && stale.Releases == 1, "resource revision changed");
            var last = cache.Acquire(43, scope, "two", original, resources, Load);
            cache.CloseScope(scope);
            cache.CloseScope(scope);
            Check(cache.Value == null && last.Releases == 1, "release on scope close");
        }
        Check(spec.Mode == PortraitMode.Live2D && spec.Skin == null && spec.CreateGaze != null, "default definition");
        Check(new CareerPortraitDefinition("career_1").Mode == PortraitMode.Image &&
            media.PortraitFor("career_1", null) == null && media.PortraitFor(Career, Summer) == null, "image default");
        var access = new SessionAccess(world.Scopes, "AtlasA", "PortraitChecks", Console.WriteLine);
        try
        {
            var presentation = media.Bind(access);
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
                Resolve(career).Value.Model!.Value.Equals(spec.Model),"separate face, still and live sources");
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
                Check(choices.Options.Any(o => o.Id == Summer && o.Available) &&
                      !choices.Options.Any(o => o.Id.Contains("Portrait.Wuna.")), "available skin options");
                var tx = operations.BeginOperation(new OperationRequest(access.Runtime, Guid.NewGuid().ToString("N"),
                    access.LocalPlayer, "PortraitChecks.Skin")).Value.Transaction!;
                _ = presentation.SetPreference(tx, choices, option).Value;
                Check(operations.Commit(tx).Value.Status == OperationStatus.Committed, "skin preference commit");
                var active = media.PersonalAssets(access.Runtime, PresentationSlot.RoleSkin, Career).FirstOrDefault()?.Id;
                Check(active == option && media.PortraitFor(Career, active) == (option == null ? original : null), "skin priority");
                var resolved=Resolve(career).Value;
                Check(resolved.Skin==option && (resolved.Model!=null)==(option==null) &&
                    Resolve(archive).Value.Image=="Terrias/Archive.WunaPortrait" && Resolve(archive).Value.Skin==null &&
                    Resolve(avatar).Value.Image=="Terrias/Archive.WunaAvatar","personal outfit cannot change archive art");
            }
            Check(media.PersonalAssets(access.Runtime, PresentationSlot.RoleSkin, Career).Length == 0, "initial outfit");
            Change(Summer);
            Change(null);
            CheckRoomPortraits(world,access,spec,career,archive);

            var other = (ICareerPortraitApi)presentation;
            Check(!other.RegisterCareerPortrait(new CareerPortraitDefinition(Career)).IsSuccess &&
                  !other.RegisterCareerPortrait(spec).IsSuccess &&
                  !other.WithdrawCareerPortrait(Career, null, original.Revision).IsSuccess, "owner isolation");
            var api = (ICareerPortraitApi)media.Bind(original.Owner);
            Check(api.RegisterCareerPortrait(spec).Value.Equals(original.Revision), "duplicate registration");
            using (ExecutionGuard.Restrict(original.Owner))
                Check(api.WithdrawCareerPortrait(Career, null, original.Revision).Error.Code == CoreErrorCode.NotAuthorized,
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
            world.Content.SetRoomResources(new[]{poster});
            PosterOnly();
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
            Check(!Resolve(career).IsSuccess && media.PortraitFor(Career,null)==null,
                "a live model cannot mount without its poster canvas");
            world.Content.SetRoomResources(new[]{original});
            Check(Resolve(career).Value.Image==original.Identity.Id.ToString() && Resolve(career).Value.Model==null &&
                !Resolve(archive).IsSuccess,"the native career image cannot replace an unavailable archive illustration");
            var wrong=ResourceCatalog.Encode(poster);
            wrong["uses"]![0]!["use"]=ResourceUse.ArchivePortrait.ToString();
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
