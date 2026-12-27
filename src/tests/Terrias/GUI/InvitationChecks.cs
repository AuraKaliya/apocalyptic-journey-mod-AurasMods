using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation.Media;
using Aura.Foundation.Storage;

namespace Aura.Content.Tests;

internal static class InvitationChecks
{
    private const string Career="Terrias_olimya_olimya",Skin="Terrias/Skin.Olimya.Invitation";
    private static void Check(bool value,string reason)
    {
        if(!value)throw new InvalidOperationException("Gilded Invitation: "+reason);
    }

    internal static void Run(RoundServices world,SessionAccess access,bool battle)
    {
        var media=world.MediaSignals;
        var service=media.Bind(access);
        var api=(ICharacterAppearanceApi)service;
        PresentationChoices Choices()=>service.GetPresentationChoices(access.Runtime,PresentationSlot.RoleSkin,Career).Value;
        var choice=Choices().Options.Single(o=>o.Id==Skin);
        var request=new CharacterAppearance(Career,ResourceUse.CareerPortrait,AppearanceMotion.Live2D);
        var spec=media.PortraitFor(Career,Skin)!.Spec;
        string Image(ResourceUse use,AppearanceMotion motion=AppearanceMotion.Still)=>
            api.ResolveAppearance(access.Runtime,new CharacterAppearance(Career,use,motion)).Value.Image!;
        var original=Image(ResourceUse.CareerPortrait,AppearanceMotion.Live2D);
        Check(original=="Terrias/Appearance.Olimya.Career"&&choice.Available&&choice.HasLivePortrait&&
            choice.Title=="鎏金邀约"&&!media.CanShareOption(access.Runtime,PresentationSlot.RoleSkin,Skin)&&
            media.PortraitFor("Terrias_loneer_loneer",Skin)==null,"only available to local Olimya");
        var preview=media.TryOn(access.Runtime,request,choice);
        Check(preview.Portrait(0,out bool live)?.Spec==spec&&live&&Choices().Selection==null&&
            Image(ResourceUse.CareerPortrait,AppearanceMotion.Live2D)==original,"try-on cannot commit");
        Check(media.Wear(access.Runtime,Choices(),Skin).IsSuccess&&Choices().Effective==Skin,"apply named skin");
        Check(Image(ResourceUse.CareerPortrait,AppearanceMotion.Live2D)==Skin+".Poster"&&
            Image(ResourceUse.CharacterPortrait)==Skin+".Status"&&Image(ResourceUse.Avatar)==Skin+".Avatar"&&
            Image(ResourceUse.ChoiceIcon)==Skin+".ChoiceIcon"&&Image(ResourceUse.BattlePortrait,AppearanceMotion.Frames)==Skin+".Idle.001"&&
            Image(ResourceUse.CharacterPortrait,AppearanceMotion.Frames)==Skin+".Idle.001","all outfit uses");
        if(battle)
        {
            var view=media.LoadPortrait(spec,e=>throw e);
            var files=view.ReadModel(CancellationToken.None).GetAwaiter().GetResult();
            Check(files.Count==5&&files["Portrait/Olimya.moc3"].Length>0&&files.ContainsKey("Portrait/Textures/Texture00.png")&&
                files.ContainsKey("Portrait/Motions/GoldenLetterIdle.motion3.json")&&view.Poster[0]==137,"complete private model");
            var gaze=spec.CreateGaze!();
            var frame=new PortraitFrame(view.Layout,2848,1602);
            Check(gaze.LeftEyeDrawable=="ArtMeshLayer5"&&gaze.RightEyeDrawable=="ArtMeshLayer10"&&
                frame.Gaze(.5f,.82f,.5f,.82f).Inside&&!frame.Gaze(.15f,.6f,.5f,.82f).Inside,"face and terrace gaze bounds");
            var trip=world.Scopes.Open(ScopeKind.Adventure,access.Runtime,OwnerRef.System,"invitation-trip");
            var fight=world.Scopes.Open(ScopeKind.Battle,trip,OwnerRef.System,"invitation-fight");
            try
            {
                var selected=media.BattleRoleAssets(fight,access.LocalPlayer.Id,Career,true).Single();
                var set=media.RoleFrames(fight,selected).Value;
                var poses=new[]{"Attack","Skill","Defend","Hit"};
                Check(set.Frames.Count==76&&set.Tracks.First().State=="Idle"&&set.Tracks[0].Frames.Count==72&&
                    set.Tracks[0].Loop&&Math.Abs(set.Tracks[0].FrameSeconds*72-6)<1e-8&&
                    set.Tracks.Skip(1).Select(t=>t.State).SequenceEqual(poses)&&set.Tracks.All(t=>t.FacesRight),"one idle cycle and four poses");
                Check(media.BuffFrames(trip,set,Career)==null&&media.BuffFrames(fight,set,"Terrias_loneer_loneer")==null&&
                    media.BuffFrames(fight,media.RoleFrames(fight,selected,"Idle").Value,Career)==null&&
                    media.BattleRoleAssets(fight,"peer",Career,false).Length==0,"no butterflies on map, preview or peer");
                var plan=media.BuffFrames(fight,set,Career)!;
                Check(plan.Rule.Buff=="Terrias_terrias_false_gold"&&plan.Rule.Levels==null&&plan.Poses.Count==4&&
                    poses.All(p=>plan.Poses.ContainsKey(p)&&plan.Rule.Poses[p].Id.ToString()==Skin+".Butterflies."+p),
                    "false gold only, independent of wallet and target");
                var data=RoleFrameTransition.Load(plan.File,plan.Rule.IdleTransition.Sha256,72);
                Check(data.Width==384&&data.Height==384&&data.Steps==20,"butterfly transition dimensions");
                var pixels=new byte[data.PixelBytes];
                var active=new HashSet<string>();
                for(int i=0;i<72;i++)
                {
                    data.Draw(i,data.Steps,pixels);
                    Check(active.Add(AtomicFileStore.Digest(pixels)),"frozen butterfly idle");
                    var boots=pixels.Take(384*4*108).ToArray();
                    var first=AtomicFileStore.Digest(pixels);
                    for(int step=1;step<=data.Steps;step++)
                    {
                        data.Draw(i,step,pixels);
                        Check(pixels.AsSpan(0,boots.Length).SequenceEqual(boots),"boot drift during gilding");
                        if(step==1)Check(AtomicFileStore.Digest(pixels)!=first,"absent transition");
                    }
                }
                var playback=new RoleBuffPlayback();
                int Advance(bool present,double dt)
                {
                    playback.Advance(present,dt,plan.Rule.EnterSeconds,plan.Rule.ExitSeconds);
                    return playback.Step(data.Steps);
                }
                Check(Advance(false,3)==0&&Advance(true,.56)==10&&Advance(false,.205)==5&&
                    Advance(true,.28)==10&&playback.ShowPose()&&Advance(true,.01)==20&&
                    Advance(false,.82)==0&&!playback.ShowPose(),"reversal, pose handoff and exhausting false gold");
            }
            finally {world.Scopes.Close(fight);world.Scopes.Close(trip);}
        }
        Check(media.Wear(access.Runtime,Choices(),null).IsSuccess&&Choices().Selection==null&&
            Image(ResourceUse.CareerPortrait,AppearanceMotion.Live2D)==original&&
            Image(ResourceUse.Avatar)=="Terrias/Appearance.Olimya.Avatar","restore original");
    }
}
