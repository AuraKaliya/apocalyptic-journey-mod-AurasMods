using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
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
            var settings=world.Settings.Bind(access);
            string Take(string subject)=>media.PersonalAssets(access.Runtime,PresentationSlot.Voice,subject).First().Resource;
            void SetVoice(string? value)
            {
                const string field="Terrias/Voice";
                var current=settings.GetEffectiveSetting(field,access.Runtime).Value;
                var tx=operations.BeginOperation(new OperationRequest(access.Runtime,Guid.NewGuid().ToString("N"),
                    access.LocalPlayer,"PortraitChecks.Voice")).Value.Transaction!;
                _=(value==null?settings.ClearPlayerOverride(tx,field,current.Revision):
                    settings.SetPlayerOverride(tx,field,current.Revision,new JValue(value).ToString(Newtonsoft.Json.Formatting.None))).Value;
                Check(operations.Commit(tx).Value.Status==OperationStatus.Committed,"voice preference commit");
            }
            string selection=PresentationSubjects.Selection(Career);
            var others=new[]{PresentationSubjects.LowHealth(Career),PresentationSubjects.SkillVoice(Career+"_grave_song"),
                PresentationSubjects.Victory(Career),PresentationSubjects.Selection("Terrias_columbina_columbina")};
            var unchanged=others.Select(Take).ToArray();
            Check(Take(selection)=="Terrias/WunaSelection","original selection voice");
            SetVoice("Terrias/Voice.Wuna.LowHealth.1");
            Check(Take(selection)=="Terrias/Voice.Wuna.LowHealth.1"&&others.Select(Take).SequenceEqual(unchanged),
                "a personal voice should only change the bound event");
            SetVoice(null);
            Check(Take(selection)=="Terrias/WunaSelection","voice reset");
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
            }
            Check(media.PersonalAssets(access.Runtime, PresentationSlot.RoleSkin, Career).Length == 0, "initial outfit");
            Change(Summer);
            Change(null);

            var other = (ICareerPortraitApi)presentation;
            Check(!other.RegisterCareerPortrait(new CareerPortraitDefinition(Career)).IsSuccess &&
                  !other.RegisterCareerPortrait(spec).IsSuccess &&
                  !other.WithdrawCareerPortrait(Career, null, original.Revision).IsSuccess, "owner isolation");
            var api = (ICareerPortraitApi)media.Bind(original.Owner);
            Check(api.RegisterCareerPortrait(spec).Value.Equals(original.Revision), "duplicate registration");
            using (ExecutionGuard.Restrict(original.Owner))
                Check(api.WithdrawCareerPortrait(Career, null, original.Revision).Error.Code == CoreErrorCode.NotAuthorized,
                    "read-only gaze callback");
            var preview = new CareerPortraitDefinition("Terrias_portrait_test", mode: PortraitMode.Live2D,
                model: spec.Model, poster: spec.Poster);
            var revision = api.RegisterCareerPortrait(preview).Value;
            var image = new CareerPortraitDefinition(preview.Career);
            Check(api.RegisterCareerPortrait(image).Error.Code == CoreErrorCode.Conflict, "implicit overwrite");
            var next = api.RegisterCareerPortrait(image, revision).Value;
            Check(media.PortraitFor(image.Career, null) == null &&
                api.WithdrawCareerPortrait(image.Career, null, revision).Error.Code == CoreErrorCode.StaleRevision,
                "explicit image and stale revision");
            _ = api.WithdrawCareerPortrait(image.Career, null, next).Value;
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
            ids.Length == 179 && ids.Contains("ParamEyeBallX") && ids.Contains("ParamEyeBallY") &&
            ids.Contains("ParamGlass20") && ids.Contains("ParamFog") && ids.Count(i => i.EndsWith("Blend", StringComparison.Ordinal)) == 32,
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
}
