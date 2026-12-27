using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation.Media;
using Aura.Foundation.Storage;

namespace Aura.Content.Tests;

internal static class StarlakeChecks
{
    private const string Career="Terrias_loneer_loneer",Skin="Terrias/Skin.Loneer.Starlake";
    private static void Check(bool value,string reason)
    {
        if(!value)throw new InvalidOperationException("Starlake: "+reason);
    }

    internal static void Run(RoundServices world,SessionAccess access,bool battle)
    {
        var media=world.MediaSignals;
        var presentation=media.Bind(access);
        var api=(ICharacterAppearanceApi)presentation;
        PresentationChoices Choices()=>presentation.GetPresentationChoices(access.Runtime,PresentationSlot.RoleSkin,Career).Value;
        var choice=Choices().Options.Single(o=>o.Id==Skin);
        var request=new CharacterAppearance(Career,ResourceUse.CareerPortrait,AppearanceMotion.Live2D);
        var spec=media.PortraitFor(Career,Skin)!.Spec;
        Check(choice.Available&&choice.HasLivePortrait&&choice.Title=="湖中晨星"&&
            !media.CanShareOption(access.Runtime,PresentationSlot.RoleSkin,Skin)&&
            media.PortraitFor(Career,null)==null&&media.PortraitFor("Terrias_wuna_wuna",Skin)==null,
            "local named portrait only");
        var preview=media.TryOn(access.Runtime,request,choice);
        Check(preview.Portrait(0,out bool live)?.Spec==spec&&live&&Choices().Selection==null,
            "preview has no side effects");
        Check(media.Wear(access.Runtime,Choices(),Skin).IsSuccess&&Choices().Effective==Skin,"apply");
        string Resolve(ResourceUse use,AppearanceMotion motion=AppearanceMotion.Still)=>
            api.ResolveAppearance(access.Runtime,new CharacterAppearance(Career,use,motion)).Value.Image!;
        Check(Resolve(ResourceUse.CareerPortrait,AppearanceMotion.Live2D)==Skin+".Poster"&&
            Resolve(ResourceUse.CharacterPortrait)==Skin+".Status"&&Resolve(ResourceUse.Avatar)==Skin+".Avatar"&&
            Resolve(ResourceUse.ChoiceIcon)==Skin+".ChoiceIcon"&&
            Resolve(ResourceUse.CharacterPortrait,AppearanceMotion.Frames)==Skin+".Idle.001"&&
            Resolve(ResourceUse.BattlePortrait,AppearanceMotion.Frames)==Skin+".Idle.001"&&
            Resolve(ResourceUse.DialoguePortrait)=="Terrias/Appearance.Loneer.Dialogue","outfit projections");
        if(battle)
        {
            var view=media.LoadPortrait(spec,e=>throw e);
            var files=view.ReadModel(CancellationToken.None).GetAwaiter().GetResult();
            Check(files.Count==5&&files["Portrait/Loneer.moc3"].Length>0&&
                files.ContainsKey("Portrait/Textures/Texture00.png")&&files.ContainsKey("Portrait/Motions/StarlakeIdle.motion3.json")&&
                view.Poster[0]==137,"one atlas and all private model files");
            var gaze=spec.CreateGaze!();
            var frame=new PortraitFrame(view.Layout,1792,1008);
            Check(gaze.LeftEyeDrawable=="ArtMeshLayer4"&&gaze.RightEyeDrawable=="ArtMeshLayer8"&&
                frame.Gaze(.5f,.6f,.5f,.6f).Inside&&!frame.Gaze(.1f,.7f,.5f,.6f).Inside,"gaze identity and region");
            var trip=world.Scopes.Open(ScopeKind.Adventure,access.Runtime,OwnerRef.System,"starlake-trip");
            var fight=world.Scopes.Open(ScopeKind.Battle,trip,OwnerRef.System,"starlake-fight");
            try
            {
                var selected=media.BattleRoleAssets(fight,access.LocalPlayer.Id,Career,true).Single();
                var all=media.RoleFrames(fight,selected).Value;
                Check(all.Frames.Count==76&&all.Tracks.Select(t=>t.State).SequenceEqual(new[]{"Idle","Attack","Skill","Defend","Hit"})&&
                    all.Tracks.All(t=>t.FacesRight)&&all.Tracks[0].Loop&&all.Tracks[0].Frames.Count==72&&
                    Math.Abs(all.Tracks[0].FrameSeconds*72-6)<1e-8&&all.Tracks.Skip(1).All(t=>t.Frames.Count==1),
                    "frame order and idle timing");
                Check(media.BuffFrames(trip,all,Career)==null&&media.BuffFrames(fight,all,"Terrias_wuna_wuna")==null&&
                    media.BuffFrames(fight,media.RoleFrames(fight,selected,"Idle").Value,Career)==null&&
                    media.BattleRoleAssets(fight,"peer",Career,false).Length==0,"no clock on map, preview, peer or wrong career");
                var plan=media.BuffFrames(fight,all,Career)!;
                var rebuilt=all.Tracks.Select(t=>new RoleAnimationTrack(t.State,t.FrameSeconds,t.Loop,t.FacesRight,t.Frames)).ToArray();
                Check(all.SameTracks(rebuilt)&&!all.SameTracks(rebuilt.Reverse().ToArray()),"equal revisions can reuse the exact track order");
                Check(plan.Rule.Buff=="Terrias_terrias_miracle_clock"&&plan.Poses.Count==0,"level-driven appearance");
                var sequence=RoleFrameTransition.Load(plan.File,plan.Rule.IdleTransition.Sha256,76);
                var playback=new RoleLevelPlayback(plan.Rule.Levels!);
                Check(sequence.Width==384&&sequence.Height==384&&sequence.Steps==66&&sequence.Steps==playback.Steps,"all dial steps");
                CheckTileValidation();
                CheckOpening(plan.Rule.Levels!);
                var pixels=new byte[sequence.PixelBytes];
                var hashes=new HashSet<string>();
                for(int i=0;i<76;i++)
                {
                    sequence.Draw(i,36,pixels);
                    Check(hashes.Add(AtomicFileStore.Digest(pixels)),"duplicate clock pose");
                    var lower=pixels.Take(384*4*145).ToArray();
                    for(int step=1;step<=sequence.Steps;step++)
                    {
                        sequence.Draw(i,step,pixels);
                        Check(pixels.AsSpan(0,lower.Length).SequenceEqual(lower),"feet or costume drifted between levels");
                        if(step<=36&&step%3==0)CheckDial(pixels,step/3,i==0);
                        if(step==66)Check(pixels[((383-123)*384+60)*4+3]>100,"closing arc lost the dial");
                    }
                }
                CheckRefill(playback);
            }
            finally {world.Scopes.Close(fight);world.Scopes.Close(trip);}
        }
        Check(media.Wear(access.Runtime,Choices(),null).IsSuccess&&Choices().Selection==null&&
            Resolve(ResourceUse.CareerPortrait,AppearanceMotion.Live2D)=="Terrias/Appearance.Loneer.Character"&&
            Resolve(ResourceUse.Avatar)=="Terrias/Appearance.Loneer.Avatar","restore original");
    }

    private static void CheckDial(byte[] pixels,int level,bool checkHand)
    {
        // Read back the actual packed RGBA after pose occlusion. The hand may
        // be behind the casting arm, but the twelve markers must always be clear.
        for(int slot=1;slot<=12;slot++)
        {
            double a=-Math.PI/2-(12.5-slot)*13*Math.PI/180;
            int Light(int radius)
            {
                int x=(int)(141+radius*Math.Cos(a)),y=(int)(123+radius*Math.Sin(a));
                int p=((383-y)*384+x)*4;
                return Math.Min(pixels[p],pixels[p+1])*pixels[p+3]/255;
            }
            Check((Light(92)>180)==(slot<=level),"one visible outer star per level");
            if(checkHand)Check((Light(65)>130)==(slot==level),"pointer centred on the last active star");
        }
    }

    private static void CheckOpening(RoleBuffLevels levels)
    {
        var player=new RoleLevelPlayback(levels,true);
        object buff=new();
        int Tick(int level,double delta,bool revive=false)
        {player.Tick(level<0?null:buff,level,revive,delta,.18);return player.Step;}
        Check(Tick(-1,1)==0&&Tick(12,.2)==49,"delayed opening grant starts at pocket watch");
        Check(Tick(11,.45)==58&&Tick(10,.44)==66&&Tick(10,.02)==30,"opening ends on latest observed level");
        Check(Tick(-1,.1)==0&&Tick(9,.1)==27,"subsequent grant cannot replay opening");
        player=new RoleLevelPlayback(levels,true);
        Check(Tick(12,0)==49&&Tick(12,.1,true)==36,"revival cancels opening");
        player=new RoleLevelPlayback(levels,true);
        Check(Tick(1,0)==49,"start entry at partial capacity");
        player.Observe(buff,0);player.Observe(buff,6);
        Check(Tick(6,.1)==37&&Tick(5,.61)==15,"a reset supersedes opening and keeps further losses");
        player=new RoleLevelPlayback(levels,true);
        Check(Tick(9,0)==49&&Tick(-1,.1)==0&&Tick(6,.1)==18,"removal interrupts entry");
        player=new RoleLevelPlayback(new RoleBuffLevels(12,3,8,.56),true);
        Check(Tick(11,0)==33&&player.Steps==44,"level appearance without opening");
    }

    private static void CheckTileValidation()
    {
        static RoleFrameTransition Load(int width=16,int cell=1,int tile=1,int cells=1,bool extra=false,bool transparent=false)
        {
            using var file=new MemoryStream();
            using(var output=new BinaryWriter(new DeflateStream(file,CompressionLevel.Fastest,true)))
            {
                foreach(int n in new[]{0x32414652,width,16,1,2,1,cells})output.Write(n);
                output.Write(transparent?new byte[64]:Enumerable.Repeat((byte)255,64).ToArray());
                output.Write(cell);output.Write(new byte[60]);
                output.Write((ushort)tile);output.Write((ushort)1);
                if(extra)output.Write((byte)1);
            }
            file.Position=0;
            return new RoleFrameTransition(file,1);
        }
        static void Reject(Func<RoleFrameTransition> invalid)
        {
            try{invalid();throw new Exception("Invalid tile stream accepted.");}
            catch(InvalidDataException){}
        }
        var frame=Load();
        var pixels=new byte[frame.PixelBytes];
        frame.Draw(0,2,pixels);
        Check(pixels[0]==255&&pixels[16]==0&&pixels[192]==255&&pixels[256]==0,"tile order and transparent cells");
        Reject(()=>Load(width:15));
        Reject(()=>Load(transparent:true));
        Reject(()=>Load(cell:0));
        Reject(()=>Load(cell:2));
        Reject(()=>Load(tile:2));
        Reject(()=>Load(tile:0));
        Reject(()=>Load(cells:int.MaxValue));
        Reject(()=>Load(extra:true));
    }

    private static void CheckRefill(RoleLevelPlayback player)
    {
        object buff=new(),other=new();
        int Tick(int n,double seconds=0,bool revive=false)
        {player.Tick(buff,n,revive,seconds,.18);return player.Step;}
        Check(Tick(12)==36&&Tick(11,.06)==35&&Tick(11,.12)==33,"track the actual number of stacks");
        player.Observe(other,0);player.Observe(other,11);
        Check(Tick(11)==33&&Tick(1,2)==3,"foreign zero is ignored");
        player.Observe(buff,0);player.Observe(buff,11);player.Observe(buff,11);
        Check(Tick(11)==37&&Tick(11,.30)==43&&Tick(11,.31)==33,"same-frame refill plays exactly once");
        Check(Tick(11,.3)==33&&Tick(6,1)==18,"reduced capacity is not a percentage");
        player.Observe(buff,0);player.Observe(buff,6);
        Check(Tick(6,0,true)==18,"revive snaps without replay");
        player.Observe(buff,0);player.Observe(buff,11);buff=new object();
        Check(Tick(9)==27,"a replacement buff cannot inherit a pending flash");
        player.Tick(null,0,false,0,.18);
        Check(player.Step==0&&Tick(6)==18,"clear and reapply");
    }
}
