using System;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;
using Attack=Aura.Core.Presentation.TravelWorldView.MirrorAttack;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            // One encounter across three real execution clocks. Only the editor supplies
            // the party snapshots. The world-journey check replays the same choices on the host.
            void CounterFilm(Canvas canvas,Camera camera,Func<string,Texture> art,Func<string,Texture> layer,
                Texture portrait,TravelWorldView.Sheets sheets)
            {
                var args=Environment.GetCommandLineArgs();
                int flag=Array.IndexOf(args,"-auraWorldEncoder");
                if(flag<0)return;
                const int rate=60,frames=5*rate,contact=216;
                const float dt=1f/rate;
                var ids=new[]{"霁月","夏枝"};
                var foe=new[]{56,48,40,29};
                var hp=new[]{12,12,7,3};
                var ally=new[]{12,8,8,4};
                var names=new[]{"弧刃","棱枪","日蚀"};
                var clips=new[]{"Crescent","Lances","Eclipse"};
                var path=new[]{new Vector2(.865f,.84f),new Vector2(.44f,.84f),
                    new Vector2(.215f,.81f),new Vector2(.41f,.24f)};
                var second=new Vector2(.644f,.23f);
                var seal=art("HeliosSeal");var cards=art("Arcana");
                var previous=Array.Empty<Vector2>();
                using var encoder=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(args[flag+1],
                    "-nostdin -loglevel error -y -f rawvideo -pix_fmt rgb24 -s 1280x720 -framerate 60 -i pipe:0 -vf vflip -an -c:v libx264 -threads 4 -preset veryfast -crf 15 -pix_fmt yuv420p -movflags +faststart Terrius-Counter.mp4")
                    {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,WorkingDirectory=Output});
                var buffer=new byte[1280*720*3];
                var oldScale=canvas.scaleFactor;
                canvas.scaleFactor=2f/3;
                var holder=Box(canvas.transform,"Assault",0,0,1920,1080);
                var stage=new TravelWorldView(holder,null);
                int peak=0;
                try
                {
                    using var mix=new FieldMix(stage,"Counter",15,.22f);
                    for(int band=0;band<3;band++)
                    {
                        bool heavy=band==2;
                        var spell=new Attack(band,shatter:heavy);
                        var trail=new Vector2[25];
                        var motor=new TravelMotor();
                        var blow=new TravelWorldView.Blow(WorldArt.Strike,heavy,reply:spell);
                        for(int step=0;step<2;step++)
                        {
                            bool run=step==0;
                            int index=band+step;
                            int warning=index%3;
                            var page=Box(holder,"Round",0,0,1920,1080);
                            page.gameObject.SetActive(false);
                            using var skin=new ShopSkin(this);
                            var view=new TravelWorldView(page,null);
                            view.Vesper(layer);view.BindControls(layer("Controls"));
                            view.Scene(art("Border"),null,false,null,160,true);
                            view.Atmosphere(TravelLight.Weather.Fire);
                            view.Ground();
                            var hero=view.AddWalker(ids[0],sheets,ids[0],true,0,path[index],WorldFacing.Right);
                            var friend=view.AddWalker(ids[1],sheets,ids[1],false,1,second,WorldFacing.Right);
                            view.Arena(art("WildMirror"),seal,null,run?spell:new Attack(warning));
                            if(index>0)view.Echo(sheets,seal,run?previous:trail,0,155,"回响  +4");
                            if(run)
                            {
                                view.Channel(hero,1,0xffc270,WorldArt.Strike,WorldArt.Strike);
                                var card=heavy?WorldArt.Frost:WorldArt.Strike;
                                view.Channel(friend,0,heavy?0x91f5ff:0xffc270,card,card);
                            }
                            view.Veil();
                            view.Waymark("第 "+(index+1)+" 轮",run?"行动中":"规划中",seal);
                            string tip=warning==0?"近侧弧刃   ·   4 伤害":warning==1?"远侧棱枪   ·   5 伤害":
                                run?"全场日蚀   ·   8 → 4 伤害":"全场日蚀   ·   8 伤害";
                            view.BossStrip("失控的环日镜",foe[index],56,tip,"");
                            view.Vitals(portrait,"乌娜",hp[index],12,"历练 1");
                            view.Squad(0,ids[0],run?hp[index]+" / 12":"选牌",hp[index],12);
                            view.Squad(1,ids[1],run?ally[index]+" / 12":"选牌",ally[index],12);
                            view.BookShortcut("魔女书卷",-795,341,()=>{});
                            var timer=run?view.Countdown():null;
                            var count=run?view.Text(view.Root,"",0,-415,940,50,33):null;
                            if(run)view.FootingHint(band==0?"向远侧躲避":"向近侧躲避","回响护身","已在安全区","全场日蚀","术式保护",false,"落点确认中");
                            else
                            {
                                view.SpellChoice(view.Root,cards,0,-289,-452,"焰羽","伤害 4",()=>{},false,"1");
                                view.SpellChoice(view.Root,cards,1,-17,-452,"霜花","伤害 3",()=>{},false,"2");
                                view.SpellChoice(view.Root,cards,2,255,-452,"日轮盾","守护",()=>{},false,"3");
                                view.Choice(view.Root,"Q  书页",525,-447,213,72,()=>{});
                                view.PlanningHint("镜光落下时，金圈为你免伤并追加伤害，每圈限一人");
                                view.Impact("−"+(foe[band]-foe[index]),band==0?"":"−"+(hp[band]-hp[index]),false,blow);
                                hero.BeginRecovery(6);
                                friend.BeginRecovery(6,heavy?WorldArt.Frost:WorldArt.Strike);
                                if(band!=0)hero.React(heavy?WorldReaction.Flinch:WorldReaction.Stagger,-1);
                                if(band!=1)friend.React(WorldReaction.Flinch,-1);
                            }
                            skin.Adapt(page);page.gameObject.SetActive(true);
                            mix.Attach(view);mix.Now=band*5+step*3.6f;
                            if(run)view.Play(WorldCue.Gate,.42f,1.12f);
                            else
                            {
                                spell.Sound(view.Sound);
                                view.Play(WorldCue.Strike,.73f,blow.Pitch,.31f);
                            }
                            var weapon=page.Find("CelestialMirror/Mirror weapons").GetComponent<Graphic>();
                            var light=page.Find("Battle light").GetComponent<Graphic>();
                            if(weapon.raycastTarget||light.raycastTarget)throw new InvalidDataException("Attack blocks movement");
                            int initial=page.GetComponentsInChildren<Transform>(true).Length;
                            int Vertices(Graphic g)=>g.canvasRenderer.GetMesh()?.vertexCount??0;
                            for(int f=run?0:contact;f<(run?contact:frames);f++)
                            {
                                float t=f*dt,age=(f-contact)*dt;
                                mix.Now=band*5+t;
                                float p=run?f/(float)contact:0;
                                if(run)
                                {
                                    var aim=band==0?(t<1.68f?new Vector2(.58f,.395f):path[1]):t<1.13f?path[band]:path[band+1];
                                    var at=motor.Advance(hero.At,Vector2.zero,aim,null,dt);
                                    hero.Pose(at,dt,t);friend.Pose(second,dt,t);
                                    if(f%9==0)trail[f/9]=at;
                                    if(f==contact-1)
                                    {
                                        trail[24]=at;
                                        if(at!=aim)throw new InvalidDataException("Footwork missed the example endpoint");
                                    }
                                    if(index>0)view.Claim(0,TravelMotor.Ground(at-path[band]).magnitude<=155?ids[0]:"",true);
                                    view.Pan(at);view.Arrange(t);
                                    timer.localScale=new Vector3(1-p,1,1);
                                    count.text="镜光落下    "+(Mathf.CeilToInt((contact-f)/6f)*.1f).ToString("0.0")+" s";
                                }
                                else {view.Pan(hero.At);view.Idle(t,dt);}
                                view.Climate(t);view.AnimateRite(t,dt,p,run);
                                if(!run)view.Settle(age);
                                string shot=f==132?"Tell":f==186?"Cast":f==(band==0?221:224)?"Hit":f==232?"Wake":"";
                                Render(camera,canvas,shot==""?"":"Terrius-"+clips[band]+shot,1280,720,frame=>{
                                    frame.GetRawTextureData<byte>().CopyTo(buffer);encoder.StandardInput.BaseStream.Write(buffer,0,buffer.Length);
                                });
                                int vertices=Vertices(weapon)+Vertices(light);
                                if((f==132||f==221)&&(Vertices(weapon)<100||Vertices(light)<100))
                                    throw new InvalidDataException("Empty attack phase "+names[band]+" "+f);
                                if((f==0||f==frames-1)&&vertices!=0)throw new InvalidDataException("Stale mirror attack");
                                if(!run&&(f==contact||f==contact+10||f==contact+33))
                                {
                                    var next=page.Find("Threat/Next pattern").GetComponent<CanvasGroup>();
                                    var rings=page.Find("Path/Echo marks").GetComponent<CanvasGroup>();
                                    float expected=f==contact+33?1:0;
                                    if(rings.alpha!=expected||next.alpha!=expected)
                                        throw new InvalidDataException("Next attack and echo must fade in after contact");
                                    if(band>0)
                                    {
                                        var loss=page.GetComponentsInChildren<Text>().Single(label=>label.text==(heavy?"−4":"−5"));
                                        if((loss.transform.lossyScale.x>.1f)!=(f>contact))
                                            throw new InvalidDataException("Damage displayed before weapon contact");
                                    }
                                }
                                if(f==156)
                                {
                                    var before=weapon.canvasRenderer.GetMesh().vertices;
                                    var rays=light.canvasRenderer.GetMesh().vertices;
                                    view.AnimateRite(5300,0,p,true);Canvas.ForceUpdateCanvases();
                                    if(!before.SequenceEqual(weapon.canvasRenderer.GetMesh().vertices)||
                                        !rays.SequenceEqual(light.canvasRenderer.GetMesh().vertices))
                                        throw new InvalidDataException("Mirror or sky advanced under pause");
                                }
                                peak=Math.Max(peak,vertices);
                            }
                            if(page.GetComponentsInChildren<Transform>(true).Length!=initial)
                                throw new InvalidDataException("Attack created new objects while running");
                            if(run)
                            {
                                view.AnimateRite(3.6f,0,1,true);Canvas.ForceUpdateCanvases();
                                var pending=weapon.canvasRenderer.GetMesh().vertices;
                                view.AnimateRite(42,0,1,true);Canvas.ForceUpdateCanvases();
                                if(pending.Length==0||!pending.SequenceEqual(weapon.canvasRenderer.GetMesh().vertices))
                                    throw new InvalidDataException("Waiting for settlement must hold the telegraph");
                            }
                            page.gameObject.SetActive(false);
                        }
                        previous=trail;
                    }
                }
                finally
                {
                    canvas.scaleFactor=oldScale;
                    UnityEngine.Object.DestroyImmediate(holder.gameObject);
                    encoder.StandardInput.Close();
                    if(!encoder.WaitForExit(30000)||encoder.ExitCode!=0)throw new IOException("Counter film failed");
                }
                Debug.Log("[Terrius] Counter: 900 frames, three attacks, pause, cleanup, peak "+peak+" vertices for weapons and sky");
            }
        }
    }
}
