using System;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using Aura.Core.Api.Adventure.Worlds;
using Terrias.Adventure;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
using static Aura.Core.Presentation.TravelSurface;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            void CaptureWorld(Canvas canvas,Camera camera)
            {
                var home=Path.GetFullPath(Path.Combine(Application.dataPath,"../../Terrias"));
                Texture Get(string file)=>ExampleSprite("Terrius/"+file,Path.Combine(home,file),pageAssets).texture;
                Texture Art(string file)=>Get("GUI/World/"+file+".png");
                Texture Layer(string file)=>Art("Vesper/"+file);
                TravelWorldView.Carousel chooser=null;
                int entered=0;
                Texture avatar=Get("Resources/Characters/Wuna/Avatar.png");
                var seal=Art("HeliosSeal");
                var cards=Art("Arcana");
                var book=Art("Grimoire");
                TMP_Text runningTime=null;
                RectTransform timerBar=null;
                var sheets=new TravelWorldView.Sheets(TerriusWalker.Wuna,key=>Art(Path.GetFileNameWithoutExtension(key)));
                string[] names={"霁月","夏枝","灯里","北辰"};
                void Draw(string name,Action<TravelWorldView> paint,int members)
                {
                    var screen=Box(canvas.transform,"World",0,0,1920,1080);
                    screen.gameObject.SetActive(false);
                    var skin=new ShopSkin(this);
                    ShopSkin nextSkin=null;
                    try
                    {
                        var view=new TravelWorldView(screen,null);
                        view.Vesper(Layer);
                        if(!view.BindControls(Layer("Controls")))throw new InvalidDataException("Invalid world controls atlas");
                        paint(view);
                        if(members>0)
                        {
                            bool rally=name=="Rally";
                            if(members>1)for(int n=0;n<members;n++)
                            {
                                var status=rally?(n==2?"集合中":"就绪"):name=="Trial"?"HP 8":name=="Interior"?"药铺":n==0?"房主":"同行";
                                view.Companion(n,members,avatar,names[n],status,n==0);
                            }
                            bool map=name=="Atlas"||name=="Camp"||rally;
                            view.BookShortcut("魔女书卷",map?-812:795,-457,()=>{});
                            if(map)view.Choice(screen,"联机协作",795,-459,248,72,()=>{});
                            if(rally)
                            {
                                var underneath=view.Buttons.ToArray();
                                var pane=view.Rally("全员同行","圣都","已准备 3 / 4");
                                for(int i=0;i<4;i++)view.ReadySlot(pane,i,4,names[i],i!=2);
                                var cancel=view.Choice(pane,"取消集合",-198,-191,330,72,()=>{});
                                var depart=view.Choice(pane,"全队出发",198,-191,330,72,null);
                                if(Array.Exists(underneath,b=>b.interactable)||depart.interactable||
                                    view.Buttons.Count!=1||view.Buttons[0]!=cancel)
                                    throw new InvalidOperationException("Only cancel should be reachable while gathering.");
                            }
                        }
                        if(name=="Mirror")TravelWorldView.Notice(screen,view.Font,"镜面已校准，边境驿站开放");
                        skin.Adapt(screen);screen.gameObject.SetActive(true);
                        Render(camera,canvas,"Terrius-"+name,verify:_=>CheckTravelHits(name,view,canvas,camera));
                        canvas.scaleFactor=2f/3;
                        Render(camera,canvas,"Terrius-"+name+"-Small",1280,720,_=>CheckTravelHits(name,view,canvas,camera));
                        CheckTravelFeedback(name,view,canvas,camera);
                        if(name=="Pages"||name=="Bag")
                        {
                            var images=screen.GetComponentsInChildren<Image>().Where(i=>i.name=="PictureHit").ToArray();
                            if(images.Length!=3||images.Any(i=>!i.raycastTarget||ExecuteEvents.GetEventHandler<IPointerClickHandler>(i.gameObject)!=i.transform.parent.gameObject))
                                throw new InvalidDataException("Book thumbnail detached from its button");
                        }
                        if(name=="Atlas")
                        {
                            var pin=screen.Find("Landscape/Landmark") as RectTransform;
                            var label=pin.GetComponentInChildren<Text>();
                            var target=ExecuteEvents.GetEventHandler<IDragHandler>(label.gameObject);
                            if(target!=view.Landscape.gameObject||target.GetComponent<TravelMapDrag>()==null)
                                throw new InvalidDataException("Landmark drag is detached from the map.");
                            var bounds=pin.lossyScale;
                            var clamped=view.PlaceMap(2.5f,new Vector2(1400,900));
                            if(Math.Abs(pin.lossyScale.x-bounds.x)>.01f||clamped.y>810.1f)
                                throw new InvalidDataException("Map zoom changed the label scale or exposed a gap.");
                            view.PlaceMap(1.65f,new Vector2(80,-45));
                            Render(camera,canvas,"Terrius-Zoom-Small",1280,720);
                        }
                        if(name=="Hero")
                        {
                            if(chooser.Current!=1||!chooser.Playing||view.Preferred==null||
                                screen.GetComponentsInChildren<TravelCardHit>().Length!=4)
                                throw new InvalidDataException("Invalid initial selection");
                            SelectionFilm(view,chooser,camera,canvas);
                            for(int i=0;i<214;i++)chooser.Tick(1f/30);
                            if(chooser.Current!=2||chooser.Moving)throw new InvalidDataException("Carousel never advanced");
                            chooser.Confirm();
                            if(entered!=0||chooser.Playing||chooser.Current!=1)throw new InvalidDataException("Preview granted a role");
                            for(int i=0;i<26;i++)chooser.Tick(1f/30);
                            chooser.Step(-1);
                            for(int i=0;i<26;i++)chooser.Tick(1f/30);
                            chooser.Step(-1);
                            for(int i=0;i<26;i++)chooser.Tick(1f/30);
                            if(chooser.Current!=3)throw new InvalidDataException("Carousel failed to wrap");
                            Render(camera,canvas,"Terrius-Preview-Small",1280,720);
                            chooser.Pick(1);
                            for(int i=0;i<26;i++)chooser.Tick(1f/30);
                            var hit=screen.GetComponentsInChildren<TravelCardHit>().Single(h=>h.transform.localScale.y>.98f);
                            var cam=canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:camera;
                            Vector2 At(float x,float y)=>RectTransformUtility.WorldToScreenPoint(cam,hit.transform.TransformPoint(new Vector3(x,y,0)));
                            if(!hit.IsRaycastLocationValid(At(0,0),cam)||hit.IsRaycastLocationValid(At(-148,246),cam)||
                                !hit.IsRaycastLocationValid(At(145,236),cam))
                                throw new InvalidDataException("Slanted hit area diverged from visible card");
                            view.SuppressSubmit=()=>true;
                            view.Preferred.OnSubmit(new BaseEventData(EventSystem.current));
                            if(entered!=0)throw new InvalidDataException("Held skip entered the world");
                            view.SuppressSubmit=null;
                            view.Preferred.onClick.Invoke();
                            if(entered!=1)throw new InvalidDataException("Confirmed role did not reach entry once");
                            Debug.Log("[Terrius] Selection, slanted hit area, locked previews, pause, wrap, held skip and confirmation passed");
                        }
                        if(name=="Execution")CheckMobileCast(view);
                        if(name=="Sunfall")SunfallFilm(view,camera,canvas,runningTime,timerBar,NextRound);
                        if(name=="Mirror")MirrorFilm(view,camera,canvas);
                        if(name=="Gate")GateFilm(view,camera,canvas);
                        if(name=="Walk"||name=="Stride")WalkFilm(view,camera,canvas,sheets,name=="Stride");
                        if(name=="Stride")CheckFlightRedraw(view);
                        if(name=="Walk")CheckWaterRedraw(view);
                        if(name=="CloseCast")CheckMirrorFacing(view);
                        if(name=="Finale")
                        {
                            var photo=view.Landscape;
                            foreach(float y in new[]{0f,1f})
                            foreach(float age in new[]{0f,.43f,.63f,.82f,.98f})
                            {
                                view.Pan(new Vector2(.5f,y));view.Settle(age);
                                if(photo.sizeDelta.y*photo.localScale.y<1080+2*Mathf.Abs(photo.anchoredPosition.y))
                                    throw new InvalidDataException("Uncovered screen edge on returning to street");
                            }
                            Debug.Log("[Terrius] Mirror exit kept the landscape over both edges through camera recovery");
                        }
                        if(name=="Defeat")
                        {
                            var unit=view.Walkers[names[0]];
                            if(unit.GestureFrame<1)throw new InvalidDataException("Lost pose before the full-field hit");
                            unit.Pose(unit.At+Vector2.left*.004f,1f/60,1);
                            view.Settle(.12f);
                            unit.Pose(unit.At,.12f,1.12f);view.Settle(.24f);
                            if(unit.GestureFrame>=0||unit.MobileCast)throw new InvalidDataException("Movement retained a release after defeat");
                            Debug.Log("[Terrius] Movement during defeat cleared the pending release pose");
                        }
                        if(name=="Stasis")
                        {
                            var blade=screen.Find("CelestialMirror/Mirror weapons").GetComponent<Graphic>();
                            var sky=screen.Find("Battle light").GetComponent<Graphic>();
                            view.AnimateRite(3,0,.85f,true);Canvas.ForceUpdateCanvases();
                            if((blade.canvasRenderer.GetMesh()?.vertexCount??0)!=0||(sky.canvasRenderer.GetMesh()?.vertexCount??0)==0)
                                throw new InvalidDataException("Stasis must silence the attack while both suns still illuminate the floor");
                            view.AnimateRite(4,0,1,true);Canvas.ForceUpdateCanvases();
                            if((blade.canvasRenderer.GetMesh()?.vertexCount??0)!=0)
                                throw new InvalidDataException("Counter leaked at the deadline");
                            Debug.Log("[Terrius] No mirror attack under stasis, two suns still light the scene");
                        }
                        if(name=="SoloVoice")
                        {
                            // Only one actor remains. A missing attack still has a seat,
                            // while a later guard must not consume an impact interval.
                            view.LockChorus(new[]{WorldArt.Repeat,WorldArt.Ward,WorldArt.Frost});
                            var contact=screen.Find("CelestialMirror/Impact");
                            view.AnimateRite(0,0,0,false);
                            view.AnimateRite(3,0,.935f,true);
                            if(contact.localScale.x>.01f)throw new InvalidDataException("Guard counted as projectile");
                            view.AnimateRite(3,0,.96f,true);
                            if(contact.localScale.x<.85f)throw new InvalidDataException("Lost earlier hit after disconnect");
                            Debug.Log("[Terrius] Locked three-slot score kept contact time with two absent walkers");
                        }
                        if(name=="Spring")CheckHealingTargets(view);
                        TravelWorldView NextRound(Vector2[][] paths)
                        {
                            foreach(Transform child in screen)child.gameObject.SetActive(false);
                            var page=Box(screen,"Next round",0,0,1920,1080);
                            page.gameObject.SetActive(false);
                            var next=new TravelWorldView(page,null);
                            next.Vesper(Layer);
                            next.BindControls(Layer("Controls"));
                            Rite(next,false,false,paths.Length==4,paths,name=="Sunfall");
                            nextSkin=new ShopSkin(this);nextSkin.Adapt(page);
                            page.gameObject.SetActive(true);
                            return next;
                        }
                        if(name=="Spring"||name=="Quartet")SpellFilm(view,camera,canvas,name,
                            name=="Quartet"?runningTime:null,name=="Quartet"?timerBar:null,NextRound);
                        if(name=="Execution")RiteFilm(view,camera,canvas,runningTime,timerBar,NextRound);
                    }
                    finally
                    {
                        canvas.scaleFactor=1;nextSkin?.Dispose();skin.Dispose();UnityEngine.Object.DestroyImmediate(screen.gameObject);
                    }
                }
                Draw("Gate",v=>{
                    v.SkyGate(Art("NightGate"));
                    v.Prelude("特瑞厄斯","档案里，这个世界早已被注销。\n水面的倒影中，圣都却又响起了晨钟。");
                    v.Choice(v.Root,"跳过",810,-475,206,72,()=>{});
                    v.GateTime(3,1);
                },0);
                Draw("Hero",v=>{
                    var ids=new[]{"Loneer","Wuna","Olimya","Columbina"};
                    var labels=new[]{"洛奈尔","乌娜","奥莉米娅","哥伦比娅"};
                    var roster=ids.Select((id,i)=>new TravelWorldView.CastingCard(Layer("Card"+id),Layer("Focus"+id),
                        labels[i],id.ToUpperInvariant())).ToArray();
                    chooser=new TravelWorldView.Carousel(v,Layer,roster,1,"角色选取","进入世界","暂未开放","返回乌娜",
                        ()=>entered++,()=>{},()=>{},()=>true);
                },0);
                void Map(TravelWorldView v)
                {
                    v.Map(Art("Atlas"));v.Veil();
                    v.Landmark("圣都",794,602,true,false,()=>{});
                    v.Landmark("环日镜塔",402,340,false,true,()=>{});
                    v.Landmark("边境驿站",1516,572,false,true,()=>{});
                    v.PlaceMap(1,Vector2.zero);
                    v.Location("下一站   ·   圣都","在长廊漫步，走近左侧药铺。","发起集合",()=>{},Art("Capital"));
                    v.Choice(v.Root,"−",684,-341,63,72,()=>{});
                    v.Choice(v.Root,"+",862,-341,63,72,()=>{});
                    v.Choice(v.Root,"复位",763,-341,110,72,()=>{});
                    v.Waymark("世界地图","第 1 日   08:00",seal);
                }
                Draw("Atlas",Map,4);
                Draw("Camp",v=>{
                    Map(v);
                    var depart=v.Preferred.GetComponent<RectTransform>();
                    var camp=v.Camp("扎营至明早",()=>{}).GetComponent<RectTransform>();
                    Rect Bounds(RectTransform r)
                    {
                        var at=(Vector2)v.Root.InverseTransformPoint(r.position);
                        return new Rect(at-r.rect.size*.5f,r.rect.size);
                    }
                    if(Bounds(depart).Overlaps(Bounds(camp)))
                        throw new InvalidDataException("Camp overlaps destination");
                    Debug.Log("[Terrius] Camp and travel hit rectangles separated");
                },4);
                Draw("Rally",Map,4);
                void Company(TravelWorldView v,bool battle,bool host)
                {
                    if(battle)Rite(v,false,true);else Map(v);
                    var page=v.OpenTome(book);
                    string[] captions={"旅程","术式","书页","队伍","行囊"};
                    for(int i=0;i<captions.Length;i++)v.Chapter(page,i,captions[i],i==3,()=>{});
                    v.CloseTome(page,"返回",()=>{});
                    v.FolioHeading(page,"全员同行",-351);
                    v.FolioHeading(page,host?"房主":"同行",351);
                    for(int n=0;n<(host?4:3);n++)
                        v.PartyRow(page,n,names[n],new[]{"房主","同行","选角","离线"}[n],n!=3);
                    v.PartyActions(page,host?"房主离开时会保存世界，并结束全队旅途。":"进度保存在房主的世界中。",
                        "联机协作",host?()=>{}:(Action)null,"全队撤离",battle&&host?()=>{}:(Action)null,"离开世界",()=>{});
                }
                Draw("Company",v=>Company(v,false,true),0);
                Draw("CompanyTrial",v=>Company(v,true,true),0);
                Draw("Guest",v=>Company(v,false,false),0);

                void Street(TravelWorldView v,string location,int count)
                {
                    bool inside=location=="Interior",capital=location=="Capital";
                    bool tower=location=="Mirror";
                    v.Scene(Art(inside?"Apothecary":capital?"Skyline":tower?"MirrorCourt":location),capital?Art("Vines"):null,false,
                        capital?Art("RainCourt"):null,inside?82:capital?398:tower?374:160);
                    v.Atmosphere(inside?TravelLight.Weather.Interior:capital?TravelLight.Weather.Garden:
                        tower?TravelLight.Weather.Frost:location=="BorderDawn"?TravelLight.Weather.Dawn:TravelLight.Weather.Fire);
                    if(capital)v.PlaceLight(Art("SunLantern"),new Vector2(.707f,.355f));
                    if(!inside)v.Ground();
                    for(int i=0;i<count;i++)
                    {
                        var at=new Vector2(.5f+(i-(count-1)*.5f)*(inside?.18f:.19f),i%2==0?.45f:.75f);
                        var actor=v.AddWalker(names[i],sheets,names[i],i==0,i,at);
                        if(!inside&&count==4&&i==2)actor.Pose(at+Vector2.up*.28f,.115f,0);
                        if(!inside&&count==4&&i==1)actor.Pose(at+Vector2.right*.033f,.1f,0);
                        if(!inside&&count==4&&i==3)actor.Pose(at+Vector2.left*.055f,.15f,0);
                    }
                    var spot=inside?"药铺":capital?"圣都":location=="Mirror"?"环日镜塔":"边境驿站";
                    var verb=inside?"回到长廊":capital?"进入药铺":location=="Mirror"?"校准镜面":"迎战";
                    if(!inside)
                    {
                        if(tower)v.Mirror(seal,false);
                        v.PointOfInterest(new Vector2(capital?.10f:tower?.788f:.865f,capital?.927f:.84f),verb,()=>{});
                        if(capital)v.PointOfInterest(new Vector2(.917f,.918f),"环日镜塔   ›",()=>{});
                        v.GuideShortcut("引路",()=>{});
                    }
                    else v.Choice(v.Root,"E   "+verb,0,-444,342,72,()=>{},true);
                    v.Pan(inside?Vector2.one*.5f:v.Walkers[names[0]].At);
                    v.Waymark(spot,"第 1 日   "+(location=="Mirror"?"10:00":location=="Border"?"14:00":location=="BorderDawn"?"15:00":"08:00"),seal);
                    v.Arrange(0);
                }
                void CheckWaterRedraw(TravelWorldView previous)
                {
                    var before=previous.Walkers[names[0]];
                    before.Pose(new Vector2(.224f,.37f),0,25,WorldFacing.Right);
                    var step=previous.Root.Find("Path/Footfalls").GetComponent<Graphic>();
                    int Vertices(Graphic g)=>g.canvasRenderer.GetMesh()?.vertexCount??0;
                    float now=25;
                    for(int i=1;i<=56;i++)
                    {
                        now=25+i/60f;
                        before.Pose(before.At+Vector2.right*.0024f,1f/60,now);
                        previous.Arrange(now);Canvas.ForceUpdateCanvases();
                        if(Vertices(step)>0)break;
                    }
                    before.Pose(before.At,1f/60,now,WorldFacing.Right);
                    before.Door(.45f);
                    var next=new TravelWorldView(Box(previous.Root,"Wet street redraw",0,0,1920,1080),null);
                    Street(next,"Capital",1);
                    next.Walkers[names[0]].Pose(before.At,0,now,WorldFacing.Right);
                    int replayed=0;
                    next.Sound=(_,_,_,_)=>replayed++;
                    next.ResumeStreet(previous);next.Arrange(now);Canvas.ForceUpdateCanvases();
                    var wet=next.Root.Find("Path/Footfalls").GetComponent<Graphic>();
                    if(wet.raycastTarget||Vertices(step)==0||Vertices(step)!=Vertices(wet)||replayed!=0)
                        throw new InvalidDataException("Water lost its contact or replayed audio");
                    next.Arrange(now+.8f);Canvas.ForceUpdateCanvases();
                    if(Vertices(wet)!=0)throw new InvalidDataException("Water lived past its last wave");
                    Debug.Log("[Terrius] Water retained through redraw and expired without another footstep");
                }
                void CheckFlightRedraw(TravelWorldView previous)
                {
                    var before=previous.Walkers[names[0]];
                    const float dt=1f/60;
                    before.Pose(new Vector2(.17f,.36f),0,8,WorldFacing.Right);
                    for(int i=1;i<=74;i++)before.Pose(before.At+Vector2.right*.005f,dt,8+i*dt);
                    var next=new TravelWorldView(Box(previous.Root,"Roster redraw",0,0,1920,1080),null);
                    Street(next,"Capital",1);
                    var after=next.Walkers[names[0]];
                    after.Pose(before.At,0,9,WorldFacing.Right);
                    int landings=0;
                    next.Sound=(cue,gain,pitch,pan)=>{if(cue==WorldCue.Chime)landings++;};
                    next.ResumeStreet(previous);
                    if(!before.InFlight||!after.InFlight||before.Figure.uvRect!=after.Figure.uvRect||landings!=0)
                        throw new InvalidDataException("Lost hovering on roster refresh");
                    for(int i=0;i<15;i++)after.Pose(after.At,dt,9.25f+i*dt);
                    var ring=(RectTransform)next.Root.Find("Path/Touchdown");
                    var position=ring.anchoredPosition;
                    for(int i=0;i<7;i++)after.Pose(after.At+Vector2.right*.0025f,dt,9.5f+i*dt);
                    if(landings!=1||after.InFlight||position!=ring.anchoredPosition||ring.localScale.x<=0)
                        throw new InvalidDataException("Touchdown moved with the actor or played twice");
                    Debug.Log("[Terrius] Roster refresh kept flight, then one stationary touchdown");
                }
                Draw("Capital",v=>Street(v,"Capital",4),4);
                Draw("Walk",v=>Street(v,"Capital",1),1);
                Draw("Stride",v=>Street(v,"Capital",1),1);
                Draw("Interior",v=>Street(v,"Interior",4),4);
                Draw("Mirror",v=>Street(v,"Mirror",1),1);
                Draw("Finale",v=>{
                    Street(v,"BorderDawn",1);
                    v.Finale(Art("WildMirror"),true,"击破");
                    v.Settle(.105f);
                },1);
                Draw("Defeat",v=>{
                    Street(v,"Border",1);
                    var unit=v.Walkers[names[0]];
                    unit.BeginRecovery(6,WorldArt.Strike);
                    unit.React(WorldReaction.Down,-1);
                    v.Finale(Art("WildMirror"),false,"",new TravelWorldView.Blow(WorldArt.Strike,false,
                        reply:new TravelWorldView.MirrorAttack(2)));
                    v.Settle(1f/60);
                },1);
                Draw("Border",v=>Street(v,"Border",1),1);
                Draw("Dawn",v=>Street(v,"BorderDawn",1),1);
                void Rite(TravelWorldView v,bool running,bool chosen,bool ensemble=false,Vector2[][] paths=null,bool sunfall=false)
                {
                    v.Scene(Art("Border"),null,false,null,160,true);
                    v.Atmosphere(TravelLight.Weather.Fire);
                    v.Ground();
                    bool settled=paths!=null,duet=(running||settled)&&!ensemble;
                    int count=duet?2:4;
                    var spawn=new[]{new Vector2(.19f,.34f),new Vector2(.41f,.82f),new Vector2(.58f,.49f),new Vector2(.72f,.72f)};
                    if(running&&!ensemble){spawn[0]=new Vector2(.305f,.25f);spawn[1]=new Vector2(.405f,.75f);}
                    if(sunfall)spawn[1]=new Vector2(.18f,.76f);
                    if(settled)for(int i=0;i<count;i++)spawn[i]=paths[i][24];
                    for(int i=0;i<count;i++)v.AddWalker(names[i],sheets,names[i],i==0,i,spawn[i],WorldFacing.Right);
                    v.Arena(Art("WildMirror"),seal,chosen?Art("Mirror"):null,new TravelWorldView.MirrorAttack(settled?2:1));
                    var track=Enumerable.Range(0,25).Select(n=>new Vector2(.52f-.215f*n/24f,.12f+.5f*Mathf.Sin(n*.12f))).ToArray();
                    if(running&&!ensemble)track=Enumerable.Range(0,25).Select(n=>Vector2.Lerp(new Vector2(.865f,.84f),spawn[0],Mathf.Clamp01(n/21f))).ToArray();
                    // In the quartet sample nobody moves this round. Stationary paths
                    // supply positions on redraw, but never earn a new echo.
                    if(!sunfall&&!(ensemble&&settled))v.Echo(sheets,seal,settled?paths[0]:track,0,155,"回响  +4");
                    if(settled&&!ensemble&&!sunfall)v.Echo(sheets,seal,paths[1],1,155,"回响  +3");
                    if(settled&&sunfall)v.Echo(sheets,seal,paths[0],0,155,"回响  +9");
                    if(ensemble&&!settled)
                    {
                        for(int n=1;n<4;n++)
                        {
                            var end=new[]{Vector2.zero,new Vector2(.454f,.795f),new Vector2(.611f,.22f),new Vector2(.749f,.708f)}[n];
                            var path=Enumerable.Range(0,25).Select(k=>Vector2.Lerp(new Vector2(end.x-.175f,1-end.y),end,k/24f)).ToArray();
                            v.Echo(sheets,seal,path,n,155,n==1?"回响  +3":"回响  +4");
                            if(running&&TravelMotor.Ground(spawn[n]-end).magnitude<=155)v.Claim(n,names[n],false);
                        }
                    }
                    if(running)
                    {
                        if(ensemble)
                        {
                            v.LockChorus(new[]{WorldArt.Frost,WorldArt.Strike,WorldArt.Ward,WorldArt.Nova});
                            v.Channel(v.Walkers[names[0]],1,0xffc270,WorldArt.Strike,WorldArt.Strike);
                            v.Channel(v.Walkers[names[1]],0,0x91f5ff,WorldArt.Frost,WorldArt.Frost);
                            v.Channel(v.Walkers[names[2]],3,0xff7949,WorldArt.Nova,WorldArt.Nova);
                            v.Channel(v.Walkers[names[3]],2,0xffdc78,WorldArt.Ward,WorldArt.Ward);
                        }
                        else if(sunfall)
                        {
                            v.Channel(v.Walkers[names[0]],0,0xff7949,WorldArt.Nova,WorldArt.Nova);
                            v.Channel(v.Walkers[names[1]],1,0xffdc78,WorldArt.Ward,WorldArt.Ward);
                        }
                        else
                        {
                            v.Channel(v.Walkers[names[0]],1,0xffc270,WorldArt.Strike,WorldArt.Strike);
                            v.Channel(v.Walkers[names[1]],0,0x91f5ff,WorldArt.Frost,WorldArt.Frost);
                        }
                    }
                    v.Veil();
                    v.Waymark(settled?"第 3 轮":"第 2 轮",running?"行动中":"规划中",seal);
                    // Quartet: frost, fire, shatter, ward and sun (21), tower (7), two echoes (3+4).
                    int damage=ensemble?35:sunfall?10:22;
                    v.BossStrip("失控的环日镜",settled?45-damage:running?45:92,28*count,settled?"全场日蚀   ·   8 伤害":"远侧棱枪   ·   5 伤害",
                        running||settled?"":chosen?"碎冰  18 伤害":"术式  3 伤害");
                    if(!running&&!settled)v.Sequence(cards,0,chosen?2:1,1,"霜花",TravelWorldView.Identity(1));
                    if(chosen&&!running)v.Sequence(cards,1,2,0,"焰羽",TravelWorldView.Identity(0),true);
                    for(int i=0;i<count;i++)
                    {
                        int hp=(duet?i==0:i==1)?8:12;
                        if(settled&&(ensemble&&i==2||sunfall&&i==0))hp-=2;
                        v.Squad(i,names[i],running?hp+" / 12":settled?"选牌":i==1?"霜花":i==0&&chosen?"焰羽":"选牌",hp,12,
                            running||settled?-1:i==1?0:i==0&&chosen?1:-1);
                    }
                    v.Vitals(avatar,"乌娜",sunfall&&settled?6:duet?8:12,12,chosen?"环日镜塔":"历练 1");
                    if(running)
                    {
                        runningTime=v.Text(v.Root,"镜光落下    3.6 s",0,-415,940,50,33);
                        timerBar=v.Countdown();
                        v.FootingHint("向近侧躲避","回响护身","已在安全区","全场日蚀","术式保护",false,"落点确认中");
                    }
                    else
                    {
                        if(!chosen)
                        {
                            v.SpellChoice(v.Root,cards,sunfall?5:0,-289,-452,sunfall?"落日":"焰羽",
                                sunfall?"−2 HP":"伤害 4",()=>{},false,"1");
                            v.SpellChoice(v.Root,cards,1,-17,-452,"霜花","伤害 3",()=>{},false,"2");
                            v.SpellChoice(v.Root,cards,2,255,-452,"日轮盾","守护",()=>{},false,"3");
                        }
                        else
                        {
                            v.Choice(v.Root,"撤回 · 焰羽",-20,-449,288,72,()=>{});
                            v.Shift("提前",true,()=>{});
                            v.Shift("推后",false,null);
                        }
                        v.Choice(v.Root,"Q  书页",525,-447,213,72,()=>{});
                        if(chosen)v.WaitingForParty("等待同伴",2,4);
                        v.PlanningHint(chosen?"伤害 4。碎冰每层追加 4，击碎日蚀外环可减伤 4。":ensemble&&settled?
                            "全场日蚀无法躲开，碎冰或日轮盾可减伤，效果不叠加":"镜光落下时，金圈为你免伤并追加伤害，每圈限一人");
                    }
                    if(settled)v.Impact("−"+damage,sunfall?"−2":"",false,
                        new TravelWorldView.Blow(ensemble||sunfall?WorldArt.Nova:WorldArt.Strike,!sunfall,
                            reply:new TravelWorldView.MirrorAttack(1)),sunfall?"落日":"");
                    v.BookShortcut("魔女书卷",-795,341,()=>{}).name="WorldAction.Book";
                    v.Pan(spawn[0]);v.Arrange(0);v.AnimateRite(0,0,0,running);
                }
                Draw("Trial",v=>Rite(v,false,false),0);
                Draw("Fold",v=>Rite(v,false,true),0);
                Draw("Chorus",v=>Rite(v,false,true,true),0);
                Draw("EchoCluster",v=>{
                    Rite(v,false,true);
                    foreach(float x in new[]{.67f,.62f,.65f})
                        v.Echo(sheets,seal,new[]{new Vector2(.09f,.73f),new Vector2(x,.5f)},1,155,
                            x<.65f?"回响  +3":"回响  +4");
                    v.Claim(1,names[1],false);v.Claim(3,names[0],true);
                    v.AnimateRite(.2f,0,0,false);
                },0);
                Draw("EchoEdge",v=>{
                    Rite(v,false,true);
                    for(int i=1;i<4;i++)
                        v.Echo(sheets,seal,new[]{new Vector2(.71f,.4f),new Vector2(.972f,.01f)},i,155,"回响  +3");
                    v.AnimateRite(.2f,0,0,false);
                },0);
                Draw("Unavailable",v=>{
                    v.Backdrop(Art("Border"),.55f);v.Veil();
                    v.SpellChoice(v.Root,cards,5,-289,-452,"Sunfall","Need 3 HP",null,false,"1");
                    v.SpellChoice(v.Root,cards,2,-17,-452,"Sun ward","Guard",()=>{},false,"2");
                    v.SpellChoice(v.Root,cards,4,255,-452,"Bloom","Heal 3",()=>{},false,"3");
                    v.Squad(0,"Winterchime","Choosing",2,12);
                    v.Squad(1,"Alexandria","Sun ward",11,12,0);
                    v.Squad(2,"Olimya","Down",0,12);
                    v.Squad(3,"Loneer","Waiting",12,12);
                    v.Sequence(cards,0,1,2,"Sun ward",TravelWorldView.Identity(1));
                    var plain=new TravelWorldView(Box(v.Root,"Plain",0,0,1920,1080),null);
                    if(plain.BindControls(cards))throw new InvalidDataException("Wrong atlas format accepted");
                    var test=plain.PageAction(plain.OpenTome(book),"Return",0,0,324,()=>{});
                    if(!test.interactable||!plain.Buttons.Contains(test))throw new InvalidDataException("No fallback command");
                    plain.Root.gameObject.SetActive(false);
                },0);
                Draw("Quartet",v=>{
                    Rite(v,true,true,true);
                    float p=.909f;
                    timerBar.localScale=new Vector3(1-p,1,1);
                    runningTime.text="镜光落下    0.3 s";
                    v.Arrange(3.27f);v.AnimateRite(3.27f,1/30f,p,true);
                },0);
                Draw("Execution",v=>Rite(v,true,true),0);
                CounterFilm(canvas,camera,Art,Layer,avatar,sheets);
                Draw("Sunfall",v=>Rite(v,true,false,sunfall:true),0);
                Draw("CloseCast",v=>{
                    v.Scene(Art("Border"),null,false,null,160,true);
                    v.Atmosphere(TravelLight.Weather.Fire);
                    var origin=new Vector2(.36f,.27f);
                    var one=v.AddWalker(names[0],sheets,names[0],true,0,origin,WorldFacing.Right);
                    var two=v.AddWalker(names[1],sheets,names[1],false,1,new Vector2(.62f,.32f),WorldFacing.Right);
                    v.Arena(Art("WildMirror"),seal,null,new TravelWorldView.MirrorAttack(1));
                    v.Channel(one,0,0xffc270,WorldArt.Strike,WorldArt.Strike);
                    v.Pan(origin);
                    // Compare the same outstretched hand with and without another face in its light.
                    float Sample(Vector2 at)
                    {
                        two.Pose(at,0,2.94f,WorldFacing.Right);
                        v.Arrange(2.94f);v.AnimateRite(2.94f,0,.816f,true);
                        return one.Body.Find("Palm").localScale.x;
                    }
                    var far=two.At;
                    var near=origin+new Vector2(103f/TravelMotor.Width,.05f);
                    float full=Sample(far),close=Sample(near),restored=Sample(far);
                    if(full<.8f||close<.15f||close>full*.8f||!Mathf.Approximately(full,restored))
                        throw new InvalidDataException($"Palm light failed to yield and recover: {full}, {close}, {restored}");
                    Sample(near);
                    Debug.Log($"[Terrius] Palm light beside an ally: {full:F2} / {close:F2} / {restored:F2}");
                },0);
                Draw("SoloVoice",v=>{
                    v.Scene(Art("Border"),null,false,null,160,true);
                    var actor=v.AddWalker(names[0],sheets,names[0],true,0,new Vector2(.28f,.29f));
                    v.Arena(Art("WildMirror"),seal,null,new TravelWorldView.MirrorAttack(1));
                    v.Channel(actor,0,0xd7a3ff,WorldArt.Repeat,WorldArt.Repeat);
                    v.Pan(actor.At);v.Arrange(3.2f);v.AnimateRite(3.2f,0,.89f,true);
                },0);
                Draw("Stasis",v=>{
                    v.Scene(Art("Border"),null,false,null,160,true);
                    var actor=v.AddWalker(names[0],sheets,names[0],true,0,new Vector2(.78f,.64f));
                    v.Arena(Art("WildMirror"),seal,null,new TravelWorldView.MirrorAttack(1),false);
                    v.Channel(actor,0,0xff7949,WorldArt.Nova,WorldArt.Nova);
                    v.Channel(v.AddWalker(names[1],sheets,names[1],false,1,new Vector2(.31f,.33f)),
                        1,0xff7949,WorldArt.Repeat,WorldArt.Nova);
                    int charge=0;
                    v.Sound=(cue,_,_,_)=>{if(cue==WorldCue.Charge)charge++;};
                    v.AnimateRite(181,0,.54f,true);
                    var seals=v.Root.GetComponentsInChildren<RectTransform>(true).Where(x=>x.name=="Sunfall").ToArray();
                    if(seals.Length!=2||charge!=0||v.Root.GetComponentsInChildren<TravelDecor>(true)
                        .Any(x=>x.Form==TravelDecor.Style.Threat&&x.gameObject.activeSelf))
                        throw new InvalidDataException("Stasis or repeated solar cast lost");
                    var last=Vector2.zero;
                    for(int i=0;i<=38;i++)
                    {
                        actor.Pose(new Vector2(.76f+.005f*i,.64f),0,181,WorldFacing.Right);
                        v.Pan(actor.At);v.Arrange(181);v.AnimateRite(181,0,.825f,true);
                        var now=seals[0].anchoredPosition;
                        if(i>0&&Vector2.Distance(now,last)>15)throw new InvalidDataException("Discontinuous solar aim");
                        last=now;
                    }
                    var detached=seals[0];
                    foreach(int hz in new[]{24,30,60,144})
                    {
                        float dt=1f/hz;
                        var start=new Vector2(.44f,.64f);
                        actor.Pose(start,0,0,WorldFacing.Right);v.Pan(start);
                        v.AnimateRite(0,0,0,false);
                        for(int n=0;n*dt<.91f*3.6f;n++)v.AnimateRite(n*dt,dt,n*dt/3.6f,true);
                        v.AnimateRite(3.28f,0,.91f,true);
                        var released=detached.anchoredPosition;
                        var hand=actor.Hand;
                        actor.Pose(start+Vector2.left*.045f,dt,3.28f);
                        v.AnimateRite(3.28f,0,.91f,true);
                        if((hand-actor.Hand).magnitude<22||(detached.anchoredPosition-released).sqrMagnitude>.0001f)
                            throw new InvalidDataException("Sunfall followed a moving hand after release at "+hz+" Hz");
                    }
                    v.AnimateRite(0,0,0,false);
                    actor.Pose(new Vector2(.95f,.64f),0,181,WorldFacing.Right);
                    v.Pan(actor.At);v.Arrange(181);v.AnimateRite(181,0,.825f,true);
                    v.Sound=null;
                    Debug.Log("[Terrius] Detached Sunfall stayed on its arc during lateral motion at 24-144 Hz");
                    Debug.Log("[Terrius] Stasis suppressed counter. Solar repeat and crossing the mirror passed");
                },0);
                Draw("Spring",v=>{
                    v.Scene(Art("Border"),null,false,null,160,true);
                    v.Atmosphere(TravelLight.Weather.Fire);
                    var one=v.AddWalker(names[0],sheets,names[0],true,0,new Vector2(.285f,.25f),WorldFacing.Right);
                    var two=v.AddWalker(names[1],sheets,names[1],false,1,new Vector2(.538f,.71f),WorldFacing.Right);
                    v.Arena(Art("WildMirror"),seal,null,new TravelWorldView.MirrorAttack(0));
                    v.Channel(one,0,0x74ffc6,WorldArt.Mend,WorldArt.Mend);
                    v.Channel(two,1,0x74ffc6,WorldArt.Repeat,WorldArt.Mend);
                    v.Pan(one.At);v.Arrange(3.1f);v.AnimateRite(3.1f,1/30f,.86f,true);
                    if(one.Casting!=WorldArt.Mend||two.Casting!=WorldArt.Repeat||one.Figure.uvRect==two.Figure.uvRect)
                        throw new InvalidDataException("Repeat and healing poses must differ");
                },0);
                void Tome(TravelWorldView v,bool pages)
                {
                    if(pages)Rite(v,false,false);else Street(v,"Capital",1);
                    var sheet=v.OpenTome(book);
                    string[] tabs={"旅程","术式","书页","队伍","行囊"};
                    for(int i=0;i<tabs.Length;i++)v.Chapter(sheet,i,tabs[i],i==(pages?2:1),()=>{});
                    v.CloseTome(sheet,"返回",()=>{});
                    v.FolioHeading(sheet,pages?"折叠圣都":"术式",-351);
                    v.FolioHeading(sheet,pages?"环日镜塔":"复唱",351);
                    if(!pages)
                    {
                        var titles=new[]{"焰羽","霜花","日轮盾","复唱","瓶中春","落日"};
                        for(int i=0;i<6;i++)v.SpellChoice(sheet,cards,i,-490+i%2*276,130-i/2*161,titles[i],
                            i<3?"已带 "+(i+1):i==3?"复现":i==4?"治疗 3":"未解锁",()=>{},i==3,"",260,i==5);
                        v.SpellArt(sheet,cards,3,351,99,187);
                        v.Text(sheet,"复现上一道术式。首发时造成 3 点伤害。",351,-62,492,114,27,0x41273b);
                        v.Text(sheet,"选择要替换的牌",351,-155,490,53,26,0x41273b);
                        for(int i=0;i<3;i++)v.PageAction(sheet,titles[i],181+170*i,-218,156,()=>{});
                    }
                    else
                    {
                        for(int i=0;i<3;i++)
                        {
                            v.Illustration(sheet,Art(new[]{"Apothecary","Mirror","Skyline"}[i]),-533,136-i*153,140,99);
                            TravelWorldView.IncludePicture(v.PageAction(sheet,new[]{"圣都药铺","环日镜塔","晨钟长廊"}[i],-251,136-i*153,344,()=>{},i==1,TravelWorldView.BookAction.ListEntry));
                        }
                        v.Illustration(sheet,Art("Mirror"),351,91,464,204);
                        v.Text(sheet,"折返镜光，追加 7 点伤害。\n执行后，镜塔关闭至明早。",351,-67,500,100,28,0x41273b);
                        v.Text(sheet,"每天一页，执行前可收回。",351,-151,524,65,23,0x41273b);
                        v.PageAction(sheet,"准备折叠",351,-245,336,()=>{},true);
                    }
                }
                Draw("Tome",v=>Tome(v,false),0);
                Draw("Pages",v=>Tome(v,true),0);
                Draw("Bag",v=>{
                    Street(v,"BorderDawn",1);
                    var sheet=v.OpenTome(book);
                    string[] tabs={"旅程","术式","书页","队伍","行囊"};
                    for(int i=0;i<tabs.Length;i++)v.Chapter(sheet,i,tabs[i],i==4,()=>{});
                    v.CloseTome(sheet,"返回",()=>{});
                    v.FolioHeading(sheet,"旅途纪念   3 / 3",-351);
                    v.FolioHeading(sheet,"日轮残片",351);
                    for(int i=0;i<3;i++)
                    {
                        v.SpellArt(sheet,cards,i+3,-533,136-i*153,101);
                        TravelWorldView.IncludePicture(v.PageAction(sheet,new[]{"定音棱镜","封春小瓶","日轮残片"}[i],-251,136-i*153,344,()=>{},i==2,TravelWorldView.BookAction.ListEntry));
                    }
                    v.Illustration(sheet,Art("BorderDawn"),351,91,464,204);
                    v.Text(sheet,"镜碎时，我听见了圣都的晨钟。\n从此驿站的长夜有了尽头。",351,-81,501,140,26,0x41273b);
                    v.PageAction(sheet,"术式  ·  落日",351,-236,370,()=>{});
                },0);
            }
            static void RiteFilm(TravelWorldView view,Camera camera,Canvas canvas,TMP_Text counter,RectTransform bar,Func<Vector2[][],TravelWorldView> nextRound)
            {
                var args=Environment.GetCommandLineArgs();
                int flag=Array.IndexOf(args,"-auraWorldEncoder");
                if(flag<0)return;
                using var encoder=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(args[flag+1],
                    "-nostdin -loglevel error -y -f rawvideo -pix_fmt rgb24 -s 1280x720 -framerate 30 -i pipe:0 -vf vflip -an -c:v libx264 -threads 4 -preset veryfast -crf 15 -pix_fmt yuv420p -movflags +faststart Terrius-Echo.mp4")
                    {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,WorkingDirectory=Output});
                var buffer=new byte[1280*720*3];
                var actor=view.Walkers["霁月"];var ally=view.Walkers["夏枝"];
                var motor=new TravelMotor();var other=new TravelMotor();
                var paths=new[]{new Vector2[25],new Vector2[25]};int sample=0;
                try
                {
                    using var mix=new FieldMix(view,"Echo",5,.26f);
                    view.Play(WorldCue.Gate,.42f,1.12f);
                    for(int i=0;i<150;i++)
                    {
                        mix.Now=i/30f;
                        float dt=1/30f,t=i*dt,progress=Mathf.Clamp01(t/3.6f);
                        if(i<108)
                        {
                            var target=progress<.37f?new Vector2(.39f,.72f):new Vector2(.305f,.25f);
                            var point=motor.Advance(actor.At,Vector2.zero,target,null,dt);
                            actor.Pose(point,dt,t);
                            ally.Pose(other.Advance(ally.At,Vector2.zero,new Vector2(.593f,.274f),null,dt),dt,t);
                            var offset=TravelMotor.Ground(point-new Vector2(.305f,.25f));
                            view.Claim(0,offset.sqrMagnitude<=155*155?"霁月":"",true);
                            while(sample<24&&sample*108<=i*24)
                            {
                                paths[0][sample]=point;paths[1][sample]=ally.At;sample++;
                            }
                            view.Pan(point);view.Arrange(t);view.AnimateRite(t,dt,progress,true);
                            bar.localScale=new Vector3(1-progress,1,1);
                            counter.text="镜光落下    "+((1-progress)*3.6f).ToString("0.0")+" s";
                        }
                        else
                        {
                            if(i==108)
                            {
                                if(actor.At!=new Vector2(.305f,.25f)||sample!=24)throw new InvalidDataException("Missed echo");
                                paths[0][24]=actor.At;paths[1][24]=ally.At;
                                view.Play(WorldCue.Strike,.73f,new TravelWorldView.Blow(WorldArt.Strike,true).Pitch,.31f);
                                new TravelWorldView.MirrorAttack(1).Sound(view.Sound);
                                view.Play(WorldCue.Bell,.28f,1.52f);
                                int caster=actor.GestureFrame,partner=ally.GestureFrame;
                                view=nextRound(paths);
                                if(caster<4||partner<4)throw new InvalidDataException("Missing release poses");
                                view.Walkers["霁月"].BeginRecovery(caster);
                                view.Walkers["霁月"].React(WorldReaction.None,0);
                                view.Walkers["夏枝"].BeginRecovery(partner,WorldArt.Frost);
                            }
                            view.Idle(t,dt);view.AnimateRite(t,dt,0,false);view.Settle(t-3.6f);
                            // The claimant is reaching for the echo. The other caster must still recover normally.
                            int pose=view.Walkers["夏枝"].GestureFrame;
                            if(i==112&&pose!=3||i==114&&pose!=7||i==122&&pose!=-1)
                                throw new InvalidDataException("Incomplete recovery at "+i+" / "+pose);
                        }
                        if(i==114&&!view.Walkers["霁月"].ReceivingEcho||i==146&&view.Walkers["霁月"].ReceivingEcho)
                            throw new InvalidDataException("Echo contact failed to settle");
                        string shot=i switch{28=>"Terrius-Dodge",88=>"Terrius-Prepare",95=>"Terrius-Ice",98=>"Terrius-Cast",101=>"Terrius-Volley",107=>"Terrius-Release",109=>"Terrius-ContactFlash",112=>"Terrius-Strike",114=>"Terrius-Contact",_=>""};
                        Render(camera,canvas,shot,1280,720,frame=>{
                            frame.GetRawTextureData<byte>().CopyTo(buffer);encoder.StandardInput.BaseStream.Write(buffer,0,buffer.Length);
                        });
                    }
                }
                finally
                {
                    encoder.StandardInput.Close();
                    if(!encoder.WaitForExit(30000)||encoder.ExitCode!=0)throw new IOException("Rite film failed");
                }
                Debug.Log("[Terrius] Echo playback and cast, 150 frames");
            }
            static void CheckHealingTargets(TravelWorldView view)
            {
                var ally=view.Walkers["夏枝"];
                var petals=view.Root.GetComponentsInChildren<TravelDecor>(true)
                    .Where(m=>m.Form==TravelDecor.Style.Petal).ToArray();
                // Keep the pose, camera and scale identical. Change only the draw order,
                // then sample the actual petals on both sides of the crossing.
                var original=ally.At;
                ally.Pose(original,0,3.1f,WorldFacing.Right);
                view.Arrange(3.1f);view.AnimateRite(3.1f,0,.86f,true);
                var first=petals.Select(p=>p.rectTransform.anchoredPosition).ToArray();
                int depth=ally.Body.GetSiblingIndex();
                ally.Pose(new Vector2(original.x,.11f),0,3.1f,WorldFacing.Right);
                view.Arrange(3.1f);
                if(depth==ally.Body.GetSiblingIndex())throw new InvalidDataException("Party did not cross");
                ally.Pose(original,0,3.1f,WorldFacing.Right);
                view.AnimateRite(3.1f,0,.86f,true);
                float drift=petals.Select((p,i)=>Vector2.Distance(p.rectTransform.anchoredPosition,first[i])).Max();
                if(petals.Length!=24||drift>.01f)
                    throw new InvalidDataException($"Healing switched target on depth change: {petals.Length} petals, {drift} displacement");
                Debug.Log("[Terrius] Healing and repeat kept their recipients when crossing");
            }
            static void CheckMirrorFacing(TravelWorldView view)
            {
                var actor=view.Walkers["霁月"];
                foreach(float x in new[]{.85f,.92f})
                {
                    var at=new Vector2(x,.25f);
                    actor.Pose(at,0,3,WorldFacing.Right);
                    view.Pan(at);view.Arrange(3);
                    foreach(float p in new[]{0,.815f,0})
                    {
                        view.AnimateRite(3,0,p,p>0);
                        if(actor.CastLeft!=(x>.9f)||actor.Figure.rectTransform.localScale.x<0!=actor.CastLeft)
                            throw new InvalidDataException("Mirror-facing flicker at "+x+" / "+p);
                    }
                }
                actor.React(WorldReaction.Guard,-1);
                view.Settle(.08f);
                if(actor.Figure.rectTransform.localScale.x>=0)throw new InvalidDataException("Guard turned away from mirror");
                Debug.Log("[Terrius] Both mirror directions and left-facing guard passed");
            }
            static void CheckMobileCast(TravelWorldView view)
            {
                var actor=view.Walkers["霁月"];
                var at=actor.At;
                var next=at-Vector2.right*.005f;
                actor.Pose(next,1f/60,3.28f);
                view.AnimateRite(3.28f,1f/60,.91f,true);
                if(actor.GestureFrame<1||!actor.MobileCast||actor.Facing!=WorldFacing.Left||actor.At!=next||
                    actor.Hand.x<=actor.Body.anchoredPosition.x)
                    throw new InvalidDataException("A spell overrode movement");
                actor.Pose(at,.07f,3.42f,WorldFacing.Right);
                actor.Pose(at,.13f,3.55f,WorldFacing.Right);
                view.AnimateRite(3.55f,.13f,.986f,true);
                if(actor.MobileCast||actor.GestureFrame<4||actor.Hand.x<=actor.Body.anchoredPosition.x||actor.Hand.y<=actor.Body.anchoredPosition.y)
                    throw new InvalidDataException("Casting pose missing or wrong hand");
                view.AnimateRite(0,0,0,false);
                Debug.Log("[Terrius] Walk while casting, stop, and resume gesture passed");
            }
            static void CheckFooting(TravelWorldView view)
            {
                void Require(bool condition,string text){if(!condition)throw new InvalidDataException(text);}
                var lamp=view.Post.Value;
                var motor=new TravelMotor();
                foreach(int hz in new[]{24,30,60,144})
                {
                    motor.Halt();
                    var p=new Vector2(.15f,.15f);
                    float dt=1f/hz;
                    for(int n=0;n<hz;n++)p=motor.Advance(p,Vector2.right,null,null,dt);
                    Require(Mathf.Abs(TravelMotor.Ground(p).x-.15f*TravelMotor.Width-368.446f)<.2f,"frame-dependent acceleration "+hz);
                    Require(motor.Advance(p,Vector2.zero,null,null,dt)==p,"coasting without input");
                    Require(motor.Advance(p,Vector2.left,null,null,dt).x<p.x,"late reversal");
                    for(int k=0;k<12;k++)
                    {
                        motor.Halt();
                        var ray=new Vector2(Mathf.Cos(k*Mathf.PI/6),Mathf.Sin(k*Mathf.PI/6));
                        ray=Vector2.Scale(ray,new Vector2(132f/TravelMotor.Width,132f/TravelMotor.Depth));
                        p=lamp+ray;
                        var goal=TravelMotor.Aim(p,lamp-ray,lamp);
                        for(int n=0;n<2*hz&&p!=goal;n++)
                        {
                            p=motor.Advance(p,Vector2.zero,goal,lamp,dt);
                            Require(TravelMotor.Ground(p-lamp).magnitude>TravelMotor.Radius-.1f,"crossed the lamp base");
                        }
                        Require(p==goal,"stuck behind lamp "+hz+" / "+k);
                    }
                }
                var remote=new Vector2(.675f,.355f);
                var across=new Vector2(.739f,.355f);
                for(int n=0;n<120&&remote!=across;n++)
                {
                    remote=TravelMotor.Follow(remote,across,lamp,1f/60);
                    Require(TravelMotor.Ground(remote-lamp).magnitude>=TravelMotor.Radius-.1f,"guest crossed post");
                }
                Require(remote==across,"guest stuck at post");
                var move=new AxisEventData(EventSystem.current){moveDir=MoveDirection.Right};
                view.MotionOwnsAxis=()=>true;
                view.Buttons.OfType<TravelButton>().First().OnMove(move);
                Require(move.used,"walking input also navigated the UI");
                view.MotionOwnsAxis=null;
                var firstButton=view.CycleAction(null,false);
                Require(firstButton!=null&&view.CycleAction(firstButton.gameObject,true)==view.Buttons.Last()&&
                    view.CycleAction(view.Buttons.Last().gameObject,false)==firstButton,"keyboard cycle lost an action");
                Require(TravelMotor.Stick(new Vector2(.12f,.05f))==Vector2.zero,"controller drift");
                Require(TravelMotor.Direction(new Vector2(-1,.92f),WorldFacing.Back)==WorldFacing.BackLeft&&
                    TravelMotor.Direction(new Vector2(-1,1.03f),WorldFacing.Right)==WorldFacing.BackLeft,"diagonal flicker");
                Require(TravelMotor.Direction(new Vector2(1,.425f),WorldFacing.Right)==WorldFacing.Right&&
                    TravelMotor.Direction(new Vector2(1,.406f),WorldFacing.BackRight)==WorldFacing.BackRight,"unstable heading");
                Require(TravelMotor.Pace(true,true,1)==1&&TravelMotor.Pace(false,false,1)==TravelMotor.Run&&
                    TravelMotor.Pace(false,true,0)==TravelMotor.Run&&TravelMotor.Pace(false,false,.4f)==1,"run input");
                foreach(WorldFacing face in Enum.GetValues(typeof(WorldFacing)))
                    Require(TravelMotor.Direction(TravelMotor.Axis(face),WorldFacing.Front)==face,"lost facing "+face);
                Require(TravelMotor.Ground(TravelMotor.Aim(Vector2.zero,lamp,lamp)-lamp).magnitude>=TravelMotor.Radius,
                    "cannot route a click on the lantern itself");
                Debug.Log("[Terrius] Motion checks passed at 24/30/60/144 Hz and 48 detours");
            }
            static void WalkFilm(TravelWorldView view,Camera camera,Canvas canvas,TravelWorldView.Sheets sheets,bool study)
            {
                var args=Environment.GetCommandLineArgs();
                int flag=Array.IndexOf(args,"-auraWorldEncoder");
                string name=study?"Stride":"Walk";
                int rate=study?60:24,seconds=study?8:24;
                float dt=1f/rate;
                var actor=view.Walkers.Values.Single();
                using var encoder=flag<0?null:System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(args[flag+1],
                    $"-nostdin -loglevel error -y -f rawvideo -pix_fmt rgb24 -s 1280x720 -framerate {rate} -i pipe:0 -vf vflip -an -c:v libx264 -threads 4 -preset veryfast -crf 15 -pix_fmt yuv420p -movflags +faststart Terrius-{name}.mp4")
                    {UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,WorkingDirectory=Output});
                CheckFooting(view);
                var motor=new TravelMotor();
                var looks=new System.Collections.Generic.HashSet<WorldFacing>();
                var frames=new System.Collections.Generic.HashSet<(Texture,Rect)>();
                bool behind=false,ahead=false;
                int count=rate*seconds;
                var audit=study&&encoder!=null?new StrideAudit(sheets):null;
                bool floated=false,landed=false;
                var buffer=encoder==null?null:new byte[1280*720*3];
                try
                {
                    using var mix=encoder==null?null:new FieldMix(view,name,seconds,.42f);
                    for(int i=0;i<count;i++)
                    {
                        float t=i/(float)rate;
                        if(mix!=null)mix.Now=t;
                        // Back, front, walk across the near plane, pass behind the light,
                        // click directly across its solid base and finally approach the shop.
                        Vector2 point=t<.5f?new Vector2(.5f,.45f):
                            t<1.75f?new Vector2(.5f,.955f):
                            t<3.45f?new Vector2(.5f,.055f):
                            t<5.4f?new Vector2(.855f,.055f):
                            t<6.8f?new Vector2(.855f,.91f):
                            t<8.5f?new Vector2(.575f,.91f):
                            t<9.55f?new Vector2(.575f,.355f):
                            t<11.15f?new Vector2(.823f,.355f):
                            t<12.25f?new Vector2(.705f,.77f):
                            t<13.35f?new Vector2(.84f,.32f):
                            t<14.35f?new Vector2(.72f,.024f):
                            t<15.75f?new Vector2(.87f,.72f):new Vector2(.10f,.927f);
                        if(study)point=StrideAudit.Target(t);
                        var goal=TravelMotor.Aim(actor.At,point,view.Post);
                        bool sprint=t>=3.45f&&t<5.2f||t>=15.75f&&t<17.85f;
                        if(study)sprint=t<6.65f;
                        var position=motor.Advance(actor.At,Vector2.zero,goal,view.Post,dt,TravelMotor.Pace(false,sprint,0));
                        bool entering=t>=15.75f&&position==goal;
                        actor.Pose(position,dt,t,entering?WorldFacing.Back:(WorldFacing?)null);
                        floated|=actor.InFlight;landed|=floated&&!actor.InFlight;
                        if(t>23.66f)actor.Door((t-23.66f)*3);
                        view.Guide(t>=15.75f&&position!=goal?goal:(Vector2?)null);
                        view.Pan(position,dt);view.Destination(position==goal?(Vector2?)null:goal);
                        view.Arrange(t);
                        frames.Add((actor.Figure.texture,actor.Figure.uvRect));looks.Add(actor.Facing);
                        if(Math.Abs(actor.At.x-view.Post.Value.x)<.045f)
                        {
                            bool farther=actor.At.y>view.Post.Value.y;
                            if(farther!=(actor.Body.GetSiblingIndex()<view.Lamp.GetSiblingIndex()))
                                throw new InvalidDataException("Incorrect depth ordering at the lamp");
                            behind|=farther;ahead|=!farther;
                        }
                        if(encoder==null)continue;
                        string still=study?i switch{88=>"Terrius-RunFront",151=>"Terrius-RunBack",357=>"Terrius-QuickTurn",_=>""}:
                            i switch{25=>"Terrius-Back",60=>"Terrius-Front",107=>"Terrius-Near",
                            181=>"Terrius-Behind",244=>"Terrius-Detour",304=>"Terrius-Side",339=>"Terrius-Water",409=>"Terrius-Soar",
                            552=>"Terrius-Idle",575=>"Terrius-Door",_=>""};
                        Render(camera,canvas,still,1280,720,frame=>{
                            audit?.Read(actor);
                            frame.GetRawTextureData<byte>().CopyTo(buffer);
                            encoder.StandardInput.BaseStream.Write(buffer,0,buffer.Length);
                        });
                    }
                }
                finally
                {
                    if(encoder!=null)
                    {
                        encoder.StandardInput.Close();
                        if(!encoder.WaitForExit(30000)||encoder.ExitCode!=0)throw new IOException("Cannot export world movement");
                    }
                }
                if(study)
                {
                    audit?.Verify();
                    return;
                }
                if(looks.Count!=8||frames.Count<52||!floated||!landed||!behind||!ahead||Mathf.Abs(actor.At.x-.10f)>.001f||Mathf.Abs(actor.At.y-.927f)>.001f)
                    throw new InvalidDataException("Incomplete directional walk "+frames.Count+" / "+looks.Count+" / "+actor.At);
                Debug.Log("[Terrius] Walk passed "+count+" samples, "+frames.Count+" distinct poses, both sides of the lamp and the doorway");
            }
        }
    }
}
