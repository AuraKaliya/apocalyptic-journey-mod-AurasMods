using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Terrias.Adventure;
using UnityEngine;
using Aura.Core.Presentation;
using Aura.Core.Api.Adventure.Worlds;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            // Track a landmark on the mesh actually sent to the canvas. This includes the
            // distortion of the skin, the actor pivot and the vertical travel of the sprite.
            sealed class StrideAudit
            {
                readonly Dictionary<Texture,WorldClip> runs=new();
                readonly Dictionary<WorldClip,HashSet<int>> poses=new();
                Texture last;
                float previous,peak;
                int pairs;
                public StrideAudit(TravelWorldView.Sheets sheets)
                {
                    for(var id=WorldClip.RunFront;id<=WorldClip.RunBack;id++)
                    {
                        runs.Add(sheets.For(id),id);
                        poses.Add(id,new HashSet<int>());
                    }
                }
                public static Vector2 Target(float t)=>t<.15f?new Vector2(.5f,.45f):
                    t<.95f?new Vector2(.5f,.975f):t<2.1f?new Vector2(.5f,.025f):
                    t<3.25f?new Vector2(.5f,.96f):t<4.15f?new Vector2(.64f,.325f):
                    t<5.04f?new Vector2(.467f,.946f):t<5.94f?new Vector2(.285f,.37f):
                    t<6.32f?new Vector2(.383f,.37f):t<6.65f?new Vector2(.175f,.37f):
                    t<7.32f?new Vector2(.32f,.37f):new Vector2(.32f,.14f);
                public void Read(TravelWorldView.Walker actor)
                {
                    var figure=actor.Figure;
                    if(actor.InFlight||!runs.TryGetValue(figure.texture,out var id)){last=null;return;}
                    var track=TerriusWalker.Wuna.Clips[id];
                    int left=Mathf.FloorToInt(figure.uvRect.xMin*track.Width+.01f);
                    int top=Mathf.FloorToInt((1-figure.uvRect.yMax)*track.Height+.01f);
                    int key=Enumerable.Range(0,track.Frames.Count).Single(k=>
                        track.Frames[k].Left==left&&track.Frames[k].Top==top);
                    poses[id].Add(key);
                    var f=track.Frames[key];
                    var mark=new Vector2((left+f.Center)/(float)track.Width,1-(top+track.Steps[key].HairY)/(float)track.Height);
                    var mesh=figure.canvasRenderer.GetMesh();
                    var uv=mesh.uv;var vertices=mesh.vertices;var indices=mesh.triangles;
                    float Cross(Vector2 u,Vector2 v)=>u.x*v.y-u.y*v.x;
                    for(int i=0;i<indices.Length;i+=3)
                    {
                        int a=indices[i],b=indices[i+1],c=indices[i+2];
                        var x=uv[b]-uv[a];var y=uv[c]-uv[a];var z=mark-uv[a];
                        float area=Cross(x,y);
                        if(Mathf.Abs(area)<1e-9f)continue;
                        float s=Cross(z,y)/area,t=Cross(x,z)/area;
                        if(s<-.001f||t<-.001f||s+t>1.001f)continue;
                        var point=vertices[a]*(1-s-t)+vertices[b]*s+vertices[c]*t;
                        float height=actor.Body.InverseTransformPoint(figure.rectTransform.TransformPoint(point)).y;
                        if(last==figure.texture)
                        {
                            peak=Mathf.Max(peak,Mathf.Abs(height-previous));pairs++;
                        }
                        last=figure.texture;previous=height;
                        return;
                    }
                    throw new InvalidDataException("Lost head landmark on "+id+" frame "+key);
                }
                public void Verify()
                {
                    var summary=string.Join(", ",poses.Select(p=>p.Key+" "+p.Value.Count));
                    Debug.Log($"[Terrius] Sprint study: {summary}, {pairs} adjacent samples, maximum local head step {peak:F2}");
                    if(pairs<160||poses.Any(p=>p.Value.Count<5)||peak>8)
                        throw new InvalidDataException($"Discontinuous sprint: {summary} / {pairs} pairs, {peak:F2}");
                }
            }
            static void SunfallFilm(TravelWorldView view,Camera camera,Canvas canvas,TMPro.TMP_Text counter,
                RectTransform bar,Func<Vector2[][],TravelWorldView> nextRound)
            {
                var args=Environment.GetCommandLineArgs();
                int flag=Array.IndexOf(args,"-auraWorldEncoder");
                if(flag<0)return;
                using var encoder=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(args[flag+1],
                    "-nostdin -loglevel error -y -f rawvideo -pix_fmt rgb24 -s 1280x720 -framerate 30 -i pipe:0 -vf vflip -an -c:v libx264 -threads 4 -preset veryfast -crf 15 -pix_fmt yuv420p -movflags +faststart Terrius-Sunfall.mp4")
                    {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,WorkingDirectory=Output});
                var buffer=new byte[1280*720*3];
                var hero=view.Walkers["霁月"];var guard=view.Walkers["夏枝"];
                var motor=new TravelMotor();
                var paths=new[]{new Vector2[25],new Vector2[25]};int sample=0;
                int layered=0;
                try
                {
                    using var mix=new FieldMix(view,"Sunfall",4,.23f);
                    const float dt=1f/30;
                    for(int i=0;i<120;i++)
                    {
                        float t=mix.Now=i*dt;
                        float p=Mathf.Clamp01(t/3.6f);
                        var goal=t<1.9f?new Vector2(.635f,.36f):new Vector2(.175f,.22f);
                        if(i<108)
                        {
                            var point=motor.Advance(hero.At,Vector2.zero,goal,null,dt);
                            hero.Pose(point,dt,t);guard.Pose(guard.At,dt,t);
                            while(sample<24&&sample*108<=i*24)
                            {
                                paths[0][sample]=point;paths[1][sample]=guard.At;sample++;
                            }
                            view.Pan(point);view.Arrange(t);view.AnimateRite(t,dt,p,true);
                            if(hero.MobileCast&&hero.Facing==WorldFacing.Left&&hero.Hand.x>hero.Body.anchoredPosition.x)layered++;
                            bar.localScale=new Vector3(1-p,1,1);
                            counter.text="镜光落下    "+((1-p)*3.6f).ToString("0.0")+" s";
                        }
                        else
                        {
                            if(i==108)
                            {
                                paths[0][24]=hero.At;paths[1][24]=guard.At;
                                view.Play(WorldCue.Strike,.73f,new TravelWorldView.Blow(WorldArt.Nova,false).Pitch,.31f);
                                new TravelWorldView.MirrorAttack(1).Sound(view.Sound);
                                var previous=hero;
                                view=nextRound(paths);
                                hero=view.Walkers["霁月"];guard=view.Walkers["夏枝"];
                                hero.BeginRecovery(previous.GestureFrame,previous.Casting,previous.CastLeft);
                                guard.React(WorldReaction.Guard,-1);
                            }
                            view.Idle(t,dt);view.AnimateRite(t,dt,0,false);view.Settle(t-3.6f);
                        }
                        if(i==111&&(hero.GestureFrame!=7||hero.Casting!=WorldArt.Nova||hero.MobileCast))
                            throw new InvalidDataException("Sunfall lifted a second time after release");
                        if(i==110&&view.Root.GetComponentsInChildren<UnityEngine.UI.Text>().Count(label=>
                            (label.text=="落日  −2"||label.text=="−10"||label.text=="6 / 12")&&label.transform.lossyScale.x>.1f)!=3)
                            throw new InvalidDataException("Missing Sunfall cost, health or damage during recovery");
                        Render(camera,canvas,i==87?"Terrius-RunCast":i==94?"Terrius-Sun":i==110?"Terrius-Guard":"",1280,720,frame=>{
                            frame.GetRawTextureData<byte>().CopyTo(buffer);encoder.StandardInput.BaseStream.Write(buffer,0,buffer.Length);
                        });
                    }
                }
                finally
                {
                    encoder.StandardInput.Close();
                    if(!encoder.WaitForExit(30000)||encoder.ExitCode!=0)throw new IOException("Sunfall film failed");
                }
                if(layered<7||hero.MobileCast)throw new InvalidDataException("Lost mobile spell or release");
                hero.BeginRecovery(6,WorldArt.Nova,true);
                view.Settle(.09f);
                if(hero.GestureFrame!=7||hero.Hand.x>=hero.Body.anchoredPosition.x)
                    throw new InvalidDataException("Recovery changed the direction of the spell");
                hero.Pose(hero.At+Vector2.left*.004f,1f/60,4);
                if(hero.GestureFrame!=-1||hero.MobileCast)throw new InvalidDataException("Recovery blocked movement");
                Debug.Log("[Terrius] Sunfall: "+layered+" reversed stride frames, followed by guard");
            }
            // Sample the existing combat view, including a second pass through the same instant.
            // Inspect the submitted meshes so a missing Graphic or a stale final frame can't pass.
            static void SpellFilm(TravelWorldView view,Camera camera,Canvas canvas,string name,TMPro.TMP_Text counter,
                RectTransform bar,Func<Vector2[][],TravelWorldView> nextRound)
            {
                var layers=view.Root.GetComponentsInChildren<UnityEngine.UI.Graphic>()
                    .Where(g=>g.name=="Spell"||g.name=="Refraction"||g.name=="Echo path"||g.name=="Weather"||
                        g.name=="Battle light"||g.name=="Mirror weapons").ToArray();
                var casts=layers.Where(g=>g.name=="Spell").ToArray();
                if(casts.Length!=(name=="Quartet"?4:2)||layers.Any(g=>g.raycastTarget))
                    throw new InvalidDataException("Spell layer missing or blocking input: "+name);
                int count=view.Root.GetComponentsInChildren<Transform>(true).Length;
                int peak=0,total=0;
                int Vertices(UnityEngine.UI.Graphic g)=>g.canvasRenderer.GetMesh()?.vertexCount??0;
                void Sample(float p,bool running)
                {
                    float t=p*3.6f;
                    view.Arrange(t);view.AnimateRite(t,0,p,running);
                    if(counter!=null)
                    {
                        bar.localScale=new Vector3(1-p,1,1);
                        counter.text="镜光落下    "+((1-p)*3.6f).ToString("0.0")+" s";
                    }
                    Canvas.ForceUpdateCanvases();
                    peak=Math.Max(peak,layers.Max(Vertices));
                    total=Math.Max(total,layers.Sum(Vertices));
                }
                var danger=view.Root.GetComponentsInChildren<TravelDecor>().Single(x=>x.Form==TravelDecor.Style.Threat);
                view.AnimateRite(6,0,.883f,true);
                float strength=danger.color.a;
                view.AnimateRite(12905,0,.883f,true);
                if(!Mathf.Approximately(strength,danger.color.a))
                    throw new InvalidDataException("Warning phase changed at the same round time");
                float sample=name=="Quartet"?.916f:.86f;
                Sample(sample,true);
                if(casts.Any(g=>Vertices(g)==0))throw new InvalidDataException("Invisible spell in "+name);
                var previous=casts.Select(g=>g.canvasRenderer.GetMesh().vertices).ToArray();
                Sample(.7f,true);Sample(sample,true);
                for(int i=0;i<casts.Length;i++)
                {
                    var now=casts[i].canvasRenderer.GetMesh().vertices;
                    if(now.Length!=previous[i].Length||now.Where((v,n)=>(v-previous[i][n]).sqrMagnitude>.0001f).Any())
                        throw new InvalidDataException("Spell drift on playback: "+name+" "+i);
                }
                Sample(0,false);
                if(casts.Any(g=>Vertices(g)!=0))throw new InvalidDataException("Spell survived reset");
                int flag=Array.IndexOf(Environment.GetCommandLineArgs(),"-auraWorldEncoder");
                if(flag<0)return;
                using var encoder=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.GetCommandLineArgs()[flag+1],
                    $"-nostdin -loglevel error -y -f rawvideo -pix_fmt rgb24 -s 1280x720 -framerate 60 -i pipe:0 -vf vflip -an -c:v libx264 -threads 4 -preset veryfast -crf 15 -pix_fmt yuv420p -movflags +faststart Terrius-{name}.mp4")
                    {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,WorkingDirectory=Output});
                var buffer=new byte[1280*720*3];
                try
                {
                    using var mix=new FieldMix(view,name,name=="Quartet"?3:2,.25f);
                    for(int i=0;i<120;i++)
                    {
                        mix.Now=i/60f;
                        Sample((1.6f+mix.Now)/3.6f,true);
                        Render(camera,canvas,name=="Quartet"&&i==95?"Terrius-Crossfire":"",1280,720,frame=>{
                            frame.GetRawTextureData<byte>().CopyTo(buffer);
                            encoder.StandardInput.BaseStream.Write(buffer,0,buffer.Length);
                        });
                    }
                    if(peak>=65535||count!=view.Root.GetComponentsInChildren<Transform>(true).Length)
                        throw new InvalidDataException("Unbounded spell geometry or objects: "+name);
                    if(name=="Quartet")
                    {
                        string[] ids={"霁月","夏枝","灯里","北辰"};
                        var paths=ids.Select(id=>Enumerable.Repeat(view.Walkers[id].At,25).ToArray()).ToArray();
                        mix.Now=2;
                        view.Play(WorldCue.Strike,.73f,new TravelWorldView.Blow(WorldArt.Nova,true).Pitch,.31f);
                        new TravelWorldView.MirrorAttack(1).Sound(view.Sound);
                        view.Play(WorldCue.Bell,.28f,1.52f);
                        var next=nextRound(paths);
                        for(int j=0;j<ids.Length;j++)
                        {
                            var prior=view.Walkers[ids[j]];
                            var actor=next.Walkers[ids[j]];
                            actor.BeginRecovery(prior.GestureFrame,prior.Casting,prior.CastLeft);
                            if(j==1||j==3)actor.React(WorldReaction.Guard,j);
                        }
                        for(int i=0;i<60;i++)
                        {
                            float age=i/60f;
                            mix.Now=2+age;
                            next.Idle(3.6f+age,1f/60);
                            next.AnimateRite(3.6f+age,1f/60,0,false);next.Settle(age);
                            if(i==0&&(view.Walkers[ids[3]].Caption.anchoredPosition-next.Walkers[ids[3]].Caption.anchoredPosition).magnitude>3)
                                throw new InvalidDataException("Name jumped on settlement");
                            if(i==6)
                            {
                                var enemy=(RectTransform)next.Root.Find("CelestialMirror/Mirror");
                                var before=enemy.anchoredPosition;
                                next.Settle(age);
                                if(enemy.anchoredPosition!=before)throw new InvalidDataException("Recoil accumulated on redraw");
                            }
                            if(i==11&&next.Walkers.Values.Count(w=>w.ReceivingEcho)!=2)
                                throw new InvalidDataException("Quartet lost the two echo contacts");
                            string capture=i==6?"Terrius-QuartetHit":i==14?"Terrius-QuartetJoin":i==52?"Terrius-QuartetRest":"";
                            Render(camera,canvas,capture,1280,720,frame=>{
                                frame.GetRawTextureData<byte>().CopyTo(buffer);
                                encoder.StandardInput.BaseStream.Write(buffer,0,buffer.Length);
                            });
                        }
                        Debug.Log("[Terrius] Quartet impact, two echo contacts and recovery, 60 post-settlement frames");
                    }
                }
                finally
                {
                    encoder.StandardInput.Close();
                    if(!encoder.WaitForExit(30000)||encoder.ExitCode!=0)throw new IOException(name+" film failed");
                }
                Debug.Log($"[Terrius] {name}: seek, reset and 120 samples, peak vertices {peak} per layer, {total} across {layers.Length} effects, no hierarchy growth");
            }

            // The batch-mode editor has no listener. The same cue events mix into a stereo reference track.
            sealed class FieldMix:IDisposable
            {
                public float Now;
                const int Rate=WorldSound.Rate;
                TravelWorldView view;
                readonly string name;
                readonly float[] stereo;
                readonly Dictionary<(WorldCue,float),float> recent=new();
                readonly Dictionary<WorldCue,float[]> bank=new();
                int steps,charges;
                public FieldMix(TravelWorldView view,string name,int seconds,float air)
                {
                    this.view=view;this.name=name;view.Sound=Add;
                    stereo=new float[2*seconds*Rate];
                    string root=Path.GetFullPath(Path.Combine(Application.dataPath,"../../Terrias/audio/Terrius"));
                    foreach(WorldCue cue in Enum.GetValues(typeof(WorldCue)))
                        bank.Add(cue,WorldSound.Decode(File.ReadAllBytes(Path.Combine(root,cue+".wav"))));
                    Add(WorldCue.Wind,air,1,0);
                }
                public void Attach(TravelWorldView next)
                {
                    view.Sound=null;view=next;view.Sound=Add;
                }
                void Add(WorldCue cue,float gain,float pitch,float pan)
                {
                    var key=(cue,cue==WorldCue.Chime||cue==WorldCue.Bell?pitch:0);
                    if(recent.TryGetValue(key,out var t)&&Now-t<.065f)return;
                    recent[key]=Now;
                    if(cue==WorldCue.Charge)charges++;
                    if(cue>=WorldCue.StoneA&&cue<=WorldCue.WaterB)steps++;
                    var pcm=bank[cue];
                    float x=0;
                    for(int i=2*Mathf.RoundToInt(Now*Rate);i<stereo.Length;i+=2,x+=pitch)
                    {
                        if(x>=pcm.Length-1)
                        {
                            if(cue!=WorldCue.Wind)break;
                            x-=pcm.Length-1;
                        }
                        int k=(int)x;
                        float sample=Mathf.Lerp(pcm[k],pcm[k+1],x-k)*gain;
                        stereo[i]+=sample*(1-Mathf.Max(0,pan));stereo[i+1]+=sample*(1+Mathf.Min(pan,0));
                    }
                }
                public void Dispose()
                {
                    view.Sound=null;
                    if((name=="Spring"||name=="Quartet"||name=="Echo"||name=="Sunfall")&&charges!=1)
                        throw new InvalidDataException(name+" must have one charge cue, got "+charges);
                    if(name=="Counter"&&charges!=3)throw new InvalidDataException("Expected three warnings, got "+charges);
                    if(name=="Walk"&&steps<12)throw new InvalidDataException("Footfall events missing");
                    using var writer=new BinaryWriter(File.Create(Path.Combine(Output,"Terrius-"+name+".wav")));
                    writer.Write(0x46464952);writer.Write(36+stereo.Length*2);writer.Write(0x45564157);writer.Write(0x20746d66);
                    writer.Write(16);writer.Write(0x00020001);writer.Write(Rate);writer.Write(4*Rate);writer.Write(0x00100004);
                    writer.Write(0x61746164);writer.Write(stereo.Length*2);
                    for(int i=0;i<stereo.Length;i++)
                    {
                        float fade=Mathf.Min(1,(stereo.Length-i)/(Rate*.12f));
                        writer.Write((short)(Mathf.Clamp(stereo[i]*fade,-1,1)*32766));
                    }
                    Debug.Log("[Terrius] "+name+" cue types "+recent.Count+", steps "+steps);
                }
            }
            static void SelectionFilm(TravelWorldView view,TravelWorldView.Carousel carousel,Camera camera,Canvas canvas)
            {
                var args=Environment.GetCommandLineArgs();
                int flag=Array.IndexOf(args,"-auraWorldEncoder");
                if(flag<0)return;
                using var encoder=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(args[flag+1],
                    "-nostdin -loglevel error -y -f rawvideo -pix_fmt rgb24 -s 1280x720 -framerate 30 -i pipe:0 -vf vflip -an -c:v libx264 -threads 4 -preset veryfast -crf 15 -pix_fmt yuv420p -movflags +faststart Terrius-Vesper.mp4")
                    {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,WorkingDirectory=Output});
                var buffer=new byte[1280*720*3];
                try
                {
                    using var mix=new FieldMix(view,"Vesper",10,.23f);
                    for(int i=0;i<300;i++)
                    {
                        mix.Now=i/30f;
                        if(i==54||i==110||i==168||i==224)carousel.Step(1);
                        carousel.Tick(1f/30);
                        Render(camera,canvas,"",1280,720,frame=>{
                            frame.GetRawTextureData<byte>().CopyTo(buffer);encoder.StandardInput.BaseStream.Write(buffer,0,buffer.Length);
                        });
                    }
                    if(carousel.Current!=1||carousel.Playing)throw new InvalidDataException("Manual selection lost");
                    carousel.Toggle();
                }
                finally
                {
                    encoder.StandardInput.Close();
                    if(!encoder.WaitForExit(30000)||encoder.ExitCode!=0)throw new IOException("Role reel failed");
                }
            }
            static void MirrorFilm(TravelWorldView view,Camera camera,Canvas canvas)
            {
                var args=Environment.GetCommandLineArgs();
                int flag=Array.IndexOf(args,"-auraWorldEncoder");
                if(flag<0)return;
                var actor=view.Walkers["霁月"];
                var notice=view.Root.Find("Moment").GetComponent<CanvasGroup>();
                var lens=view.Root.Find("Path/Entrance/Object") as RectTransform;
                var prompt=view.Root.Find("Prompt").GetComponentsInChildren<TMPro.TMP_Text>(true)[1];
                var center=view.Root.Find("Path").TransformPoint(new Vector3(548,261,0));
                if(lens==null||!lens.rect.Contains(lens.InverseTransformPoint(center))||lens.GetComponent<TravelPointer>()?.End==null)
                    throw new InvalidDataException("The center of the mirror must be clickable");
                var motor=new TravelMotor();
                using var encoder=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(args[flag+1],
                    "-nostdin -loglevel error -y -f rawvideo -pix_fmt rgb24 -s 1280x720 -framerate 30 -i pipe:0 -vf vflip -an -c:v libx264 -threads 4 -preset veryfast -crf 15 -pix_fmt yuv420p -movflags +faststart Terrius-Mirror.mp4")
                    {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,WorkingDirectory=Output});
                var buffer=new byte[1280*720*3];
                try
                {
                    using var mix=new FieldMix(view,"Mirror",6,.42f);
                    var target=new Vector2(.788f,.84f);
                    for(int i=0;i<180;i++)
                    {
                        float t=mix.Now=i/30f;
                        if(i==12)view.Play(WorldCue.Chime,.25f,1.47f);
                        if(i==80)
                        {
                            prompt.text="边境驿站   ›";
                            var labels=view.Root.Find("Time").GetComponentsInChildren<TMPro.TMP_Text>(true);
                            labels[1].text="第 1 日   11:00";
                            view.Play(WorldCue.Charge,.54f,1.29f);view.Play(WorldCue.Bell,.66f,1.28f);
                        }
                        if(i>16)
                        {
                            var at=motor.Advance(actor.At,Vector2.zero,target,null,1/30f);
                            actor.Pose(at,1/30f,t,at==target?WorldFacing.Back:(WorldFacing?)null);
                        }
                        if(i==80&&actor.At!=target)throw new InvalidDataException("Calibration before arrival");
                        view.Guide(i>=12&&i<80?target:(Vector2?)null);
                        if(i>=80)
                        {
                            view.Illuminate(t-80/30f);
                            TravelWorldView.NoticeTime(notice,t-80/30f-1.14f,1);
                        }
                        view.Pan(actor.At,1/30f);view.Arrange(t);
                        if(i==95&&(actor.Facing!=WorldFacing.Back||actor.GestureFrame>=0||actor.At!=target))
                            throw new InvalidDataException("Touch changed the actor's stance");
                        Render(camera,canvas,i==89?"Terrius-Invoke":i==95?"Terrius-Touch":i==116?"Terrius-Align":i==146?"Terrius-Frontier":"",1280,720,frame=>{
                            frame.GetRawTextureData<byte>().CopyTo(buffer);
                            encoder.StandardInput.BaseStream.Write(buffer,0,buffer.Length);
                        });
                    }
                }
                finally
                {
                    encoder.StandardInput.Close();
                    if(!encoder.WaitForExit(30000)||encoder.ExitCode!=0)throw new IOException("Mirror film failed");
                }
            }
            static void GateFilm(TravelWorldView view,Camera camera,Canvas canvas)
            {
                var args=Environment.GetCommandLineArgs();
                int flag=Array.IndexOf(args,"-auraWorldEncoder");
                if(flag<0)return;
                using var encoder=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(args[flag+1],
                    "-nostdin -loglevel error -y -f rawvideo -pix_fmt rgb24 -s 1280x720 -framerate 30 -i pipe:0 -vf vflip -an -c:v libx264 -threads 4 -preset veryfast -crf 15 -pix_fmt yuv420p -movflags +faststart Terrius-Gate.mp4")
                    {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,WorkingDirectory=Output});
                var buffer=new byte[1280*720*3];
                try
                {
                    using var mix=new FieldMix(view,"Gate",5,.24f);
                    view.Play(WorldCue.Gate,.65f,.79f);
                    for(int i=0;i<150;i++)
                    {
                        mix.Now=i/30f;
                        if(i==29)view.Play(WorldCue.Bell,.51f,.94f);
                        view.GateTime(mix.Now,Mathf.Clamp01(mix.Now/4.6f));
                        Render(camera,canvas,"",1280,720,frame=>{
                            frame.GetRawTextureData<byte>().CopyTo(buffer);
                            encoder.StandardInput.BaseStream.Write(buffer,0,buffer.Length);
                        });
                    }
                }
                finally
                {
                    encoder.StandardInput.Close();
                    if(!encoder.WaitForExit(30000)||encoder.ExitCode!=0)throw new IOException("Opening film failed");
                }
            }
        }
    }
}
