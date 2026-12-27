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

internal static class MoonTideChecks
{
    private const string Career="Terrias_columbina_columbina",Skin="Terrias/Skin.Columbina.MoonTide";
    private static void Check(bool value,string reason)
    {
        if(!value)throw new InvalidOperationException("Moon Tide: "+reason);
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
        Check(original=="Terrias/Appearance.Columbina.Career"&&choice.Available&&choice.HasLivePortrait&&
            choice.Title=="月归花海"&&!media.CanShareOption(access.Runtime,PresentationSlot.RoleSkin,Skin)&&
            media.PortraitFor("Terrias_loneer_loneer",Skin)==null,"only available to local Columbina");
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
            Check(files.Count==5&&files["Portrait/Columbina-Scene.moc3"].Length>0&&files.ContainsKey("Portrait/Textures/Texture00.png")&&
                files.ContainsKey("Portrait/Motions/MoonTideIdle.motion3.json")&&view.Poster[0]==137,"complete private model");
            Check(spec.CreateGaze==null&&files.ContainsKey("Portrait/Columbina-Scene.cdi3.json"),"closed lashes have no gaze controller");
            var trip=world.Scopes.Open(ScopeKind.Adventure,access.Runtime,OwnerRef.System,"moontide-trip");
            var fight=world.Scopes.Open(ScopeKind.Battle,trip,OwnerRef.System,"moontide-fight");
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
                    media.BattleRoleAssets(fight,"peer",Career,false).Length==0,"no ripples on map, preview or peer");
                var plan=media.BuffFrames(fight,set,Career)!;
                Check(plan.Rule.Buff=="Terrias_terrias_gravity_ripple"&&plan.Rule.Levels==null&&plan.Poses.Count==4&&
                    poses.All(p=>plan.Poses.ContainsKey(p)&&plan.Rule.Poses[p].Id.ToString()==Skin+".Ripples."+p),
                    "gravity ripples only, independent of gravity value and moon domain");
                var originalVersion=new Version(1,0,0);
                var gestureVersion=new Version(1,1,0);
                Check(set.Tracks[0].Frames.All(f=>f.Version==originalVersion)&&
                    plan.Rule.IdleTransition.Version==originalVersion,"unchanged idle and transition versions");
                foreach(var track in set.Tracks.Skip(1))
                {
                    var ordinary=track.Frames.Single();
                    var lit=plan.Rule.Poses[track.State];
                    var expectedVersion=track.State=="Hit"?originalVersion:gestureVersion;
                    Check(ordinary.Version==expectedVersion&&lit.Version==expectedVersion,
                        "unexpected normal or ripple version for "+track.State);
                    Check(ordinary.Id.ToString()==Skin+"."+track.State&&ordinary.Sha256!=lit.Sha256,
                        "matched normal and ripple art for "+track.State);
                }
                var data=RoleFrameTransition.Load(plan.File,plan.Rule.IdleTransition.Sha256,72);
                Check(data.Width==384&&data.Height==384&&data.Steps==20,"ripple transition dimensions");
                var pixels=new byte[data.PixelBytes];
                var active=new HashSet<string>();
                for(int i=0;i<72;i++)
                {
                    data.Draw(i,data.Steps,pixels);
                    Check(active.Add(AtomicFileStore.Digest(pixels)),"frozen tide idle");
                    // Unity orders rows from the bottom. The sealed eyes stay unchanged as the rim and pool light up.
                    const int faceOffset=((383-124)*384+185)*4;
                    var veil=pixels.AsSpan(faceOffset,18*1536+24*4).ToArray();
                    var first=AtomicFileStore.Digest(pixels);
                    for(int step=1;step<=data.Steps;step++)
                    {
                        data.Draw(i,step,pixels);
                        for(int row=0;row<19;row++)
                            Check(pixels.AsSpan(faceOffset+row*1536,24*4).SequenceEqual(veil.AsSpan(row*1536,24*4)),
                                "overlay crosses closed lashes");
                        // FightObject caches the first opaque row for a reused Unity texture.
                        int edge=3;
                        while(edge<pixels.Length&&pixels[edge]<=25)edge+=4;
                        Check(edge/1536==71,"inconsistent ripple reflection baseline");
                        if(step==1)Check(AtomicFileStore.Digest(pixels)!=first,"absent transition");
                    }
                }
                var playback=new RoleBuffPlayback();
                int Advance(bool present,double dt)
                {
                    playback.Advance(present,dt,plan.Rule.EnterSeconds,plan.Rule.ExitSeconds);
                    return playback.Step(data.Steps);
                }
                Check(Advance(false,3)==0&&Advance(true,.525)==10&&Advance(false,.20)==5&&
                    Advance(true,.2625)==10&&playback.ShowPose()&&Advance(true,.01)==20&&
                    Advance(false,.80)==0&&!playback.ShowPose(),"reversal, pose handoff and exhausting ripples");
            }
            finally {world.Scopes.Close(fight);world.Scopes.Close(trip);}
        }
        Check(media.Wear(access.Runtime,Choices(),null).IsSuccess&&Choices().Selection==null&&
            Image(ResourceUse.CareerPortrait,AppearanceMotion.Live2D)==original&&
            Image(ResourceUse.Avatar)=="Terrias/Appearance.Columbina.Avatar","restore original");
    }
}
