#nullable enable
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Content;
using Aura.Core.Presentation.Media;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Combat.Careers;
using Aura.Core.Hosting.Modules;

namespace Aura.Content.Tests;

internal static partial class MediaRestorationChecks
{
    private static void CheckSkillCompletionOrder()
    {
        var direct=new CareerRuleService.SkillCompletion();
        Check(direct.Return(true,true)&&!direct.Return(true,true),"synchronous evidence was lost or duplicated");
        foreach(bool first in new[]{true,false})
        foreach(bool success in new[]{true,false})
        foreach(bool returned in new[]{true,false})
        {
            var proof=new CareerRuleService.SkillCompletion();
            Check(proof.Defer()&&!proof.Defer(),"two effect owners");
            bool early=first?proof.Settle(success):proof.Return(returned,true);
            bool final=first?proof.Return(returned,true):proof.Settle(success);
            Check(!early&&final==(success&&returned)&&!proof.Settle(true)&&!proof.Return(true,true),
                "pending, failed, thrown or duplicate skill result triggered playback");
        }
    }

    private static void CheckSkillFilms(RoundServices world,ScopeRef scope,ISettingsApi settings,IOperationApi ops,IPresentationApi media)
    {
        var film=new PresentationDefinition("Film","技能演出",PresentationSlot.SkillScene,"film","ShowMod/FilmFull",true,10,2)
            .WithReducedMotion("ShowMod/FilmSoft").WithFallbacks("ShowMod/FilmStill").WithSyncPolicy(PresentationSyncPolicy.Shareable);
        Ok(media.RegisterPresentation(film));
        Fail(media.RegisterPresentation(film.WithReducedMotion("ShowMod/FilmFull")),CoreErrorCode.InvalidInput);
        Fail(media.RegisterPresentation(film.WithReducedMotion("ShowMod/FilmStill")),CoreErrorCode.InvalidInput);
        Fail(media.RegisterPresentation(film.WithReducedMotion(GameMedia.Sprite("CareerImage/HeroBeta"))),CoreErrorCode.InvalidInput);
        var old=world.MediaSignals.PersonalAssets(scope,PresentationSlot.SkillScene,"film");
        Check(old.Select(a=>a.Resource).SequenceEqual(new[]{"ShowMod/FilmFull","ShowMod/FilmStill"})&&old.All(a=>a.SkillFilm),"full skill order");
        SetBoolean(settings,ops,scope,world.Scopes.LocalPlayer,"Core/Media.SkillScene.ReducedMotion",true);
        var quiet=world.MediaSignals.PersonalAssets(scope,PresentationSlot.SkillScene,"film");
        Check(quiet.Select(a=>a.Resource).SequenceEqual(new[]{"ShowMod/FilmSoft","ShowMod/FilmStill"})&&old[0].Resource=="ShowMod/FilmFull",
            "motion preference leaked full motion or changed an admitted action");
        Check(Ok(media.GetPresentationChoices(scope,PresentationSlot.SkillScene,"film")).Options.Single(o=>o.Id=="ShowMod/Film").Resource=="ShowMod/FilmSoft",
            "settings preview did not follow the motion preference");
        var picks=Ok(media.GetPresentationChoices(scope,PresentationSlot.SkillScene,"film"));
        var tx=BeginTx(ops,scope,world.Scopes.LocalPlayer);
        Ok(media.SetPreference(tx,picks,"ShowMod/Film"));
        Check(Ok(ops.Commit(tx)).Status==OperationStatus.Committed&&
            Ok(media.GetPresentationChoices(scope,PresentationSlot.SkillScene,"film")).Selection=="ShowMod/Film",
            "saving a reduced skill re-entered the pending settings file");
        var offered=new[]{old[0],quiet[0],old[1]};
        bool Vote(MediaService.Asset asset)=>world.MediaSignals.AcceptsOffer(scope,PresentationSlot.SkillScene,"film",asset,true);
        var missing=new MediaService.Asset{Id="ShowMod/Gone",Resource=old[0].Resource,Version=old[0].Version,Digest=old[0].Digest,Kind=old[0].Kind,Seconds=2};
        MediaService.Asset[] Received()=>world.MediaSignals.VerifyRemoteCandidates(scope,PresentationSlot.SkillScene,"film",offered.Append(missing).ToArray());
        Check(!Vote(missing)&&!Vote(old[0])&&Vote(quiet[0])&&Vote(old[1])&&
            !world.MediaSignals.AcceptsOffer(scope,PresentationSlot.SkillScene,"other",quiet[0],true),"unified motion/object validation");
        Check(Received().Select(a=>a.Resource).SequenceEqual(quiet.Select(a=>a.Resource))&&Received().All(a=>a.SkillFilm),
            "shared skill bypassed local reduced motion or accepted a withdrawn declaration");
        Ok(media.RegisterPresentation(new PresentationDefinition("Absent","缺失",PresentationSlot.SkillScene,"absent","ShowMod/FilmFull",true)
            .WithFallbacks("ShowMod/FilmStill").WithReducedMotion("ShowMod/Missing")));
        Check(world.MediaSignals.PersonalAssets(scope,PresentationSlot.SkillScene,"absent").Single().Resource=="ShowMod/FilmStill","missing soft take must use the still");
        SetBoolean(settings,ops,scope,world.Scopes.LocalPlayer,"Core/Media.SkillScene.ReducedMotion",false);
        Check(Vote(old[0])&&Vote(quiet[0])&&!Vote(missing)&&Received().Select(a=>a.Resource).SequenceEqual(old.Select(a=>a.Resource)),
            "full motion must allow a unified reduced vote and keep the full personal cut");
    }
}
