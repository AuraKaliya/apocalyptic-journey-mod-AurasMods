using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Adventure.Worlds;
using Aura.Core.Presentation;
using Aura.Core.Api.Adventure.Worlds;
using Aura.Core.Api.Adventure.Modes;
using Newtonsoft.Json;
using Aura.Foundation.Storage;

namespace Aura.Adventure.Tests;

internal static class WorldJourneyChecks
{
    static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
    static void Fail(Action act)
    {
        try{act();}catch(IOException){return;}catch(InvalidDataException){return;}
        throw new Exception("Unexpected write or load");
    }
    internal static void Run(string root,string runtime)
    {
        var d=(WorldJourney)Assembly.LoadFrom(runtime).GetType("Terrias.Adventure.TerriusJourney",true)!
            .GetField("Definition",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        Check(WorldCatalog.Valid(d)&&d.Hero=="Wuna"&&d.Sites.Count==3,"world definition");
        Check(d.Gallery.Controls==d.Gallery.Folder+"Controls.png"&&d.Gallery.Files().Count(p=>p==d.Gallery.Controls)==1,
            "the journey declares exactly one control sheet");
        var plain=new WorldGallery(d.Gallery.Folder,d.Gallery.Cards);
        Check(plain.Controls==""&&!plain.Files().Contains(d.Gallery.Controls),"the gallery never presumes undeclared artwork");
        Check(d.Sites.First().FloorDepth>=360&&d.Sites[1].FloorDepth>=360&&
            d.Sites.First().Street.EndsWith("/RainCourt.png")&&d.Sites[1].Background.EndsWith("/MirrorCourt.png")&&
            d.Gate.EndsWith("/NightGate.png")&&d.SoundFolder=="Resources/Audio/Terrius/","light and sound declarations");
        var pcm=new byte[48];
        var header=new[]{0x46464952,40,0x45564157,0x20746d66,16,0x10001,24000,48000,0x100002,0x61746164,4,0x40008000};
        Buffer.BlockCopy(header,0,pcm,0,pcm.Length);
        Check(WorldSound.Decode(pcm).SequenceEqual(new[]{-1f,.5f}),"mono PCM sample conversion");
        Fail(()=>WorldSound.Decode(pcm.Take(24).ToArray()));
        foreach(int index in new[]{0,4,8,12,16,20,24,28,32,36,40})
        {
            var wrong=(byte[])pcm.Clone();wrong[index]^=1;Fail(()=>WorldSound.Decode(wrong));
        }
        Check(d.Gait.Valid&&d.Gait.Side.Atlas.EndsWith("/WunaTravel.png")&&d.Gait.Front.Atlas.EndsWith("/WunaFront.png")&&
            d.Gait.Back.Atlas.EndsWith("/WunaBack.png")&&d.Gait.For(WorldFacing.Left)==d.Gait.For(WorldFacing.Right),
            "three separate directional atlases");
        foreach(var stride in new[]{d.Gait.Side,d.Gait.Front,d.Gait.Back})
            Check(stride.Pivots.Count==8&&Enumerable.Range(0,stride.Distance).Select(i=>stride.Step(i)).Distinct()
                .OrderBy(n=>n).SequenceEqual(Enumerable.Range(2,6))&&stride.Step(stride.Distance)==2,"two idle and six steps per view");
        var gesture=d.Gait.Cast;
        Check(gesture.Valid&&gesture.Atlas.EndsWith("/WunaCast.png")&&gesture.Frames[5].HandX-gesture.Frames[5].Center>110&&
            gesture.Frames[5].Sole-gesture.Frames[5].HandY>300,"hand cannot reach release point");
        Check(!new WorldGesture("",1,1,gesture.Frames).Valid&&!new WorldGesture("crop",64,64,gesture.Frames).Valid,
            "invalid action crop");
        Check(!new WorldStride("bad",2,8,8,12,new[]{(2,7),(2,7),(2,7),(2,7)},new[]{2,2}).Valid,"duplicate gait frame");
        Check(d.Gait.Front.Order!.SequenceEqual(new[]{2,5,3,6,4,7})&&
            d.Gait.Back.Order!.SequenceEqual(new[]{2,6,7,3,4,5}),"support foot alternation");
        var angles=Enum.GetValues(typeof(WorldFacing)).Cast<WorldFacing>().ToArray();
        Check(angles.Length==8&&angles.All(WorldGait.Known)&&!WorldGait.Known((WorldFacing)(-1))&&
            !WorldGait.Known((WorldFacing)8),"facing range");
        var clips=d.Gait.Clips;
        Check(clips.Count==15&&clips.Values.Select(v=>v.Atlas).Distinct().Count()==15&&
            clips.Values.Sum(v=>v.Frames.Count)==160,"missing motion art");
        foreach(bool run in new[]{false,true})
        {
            var cycles=angles.Select(dir=>WorldGait.Cycle(dir,run)).Distinct().ToArray();
            Check(cycles.Length==5&&cycles.All(k=>clips[k].Valid&&clips[k].Frames.Count==12&&clips[k].Steps.Count==12&&
                clips[k].Frames.Select(f=>(f.Left,f.Top)).Distinct().Count()==12),"directional cycles");
        }
        var runSide=clips[WorldClip.RunSide];
        bool AcceptSteps((int HairY,int FootX)[] marks)=>new WorldGesture(runSide.Atlas,runSide.Width,runSide.Height,
            runSide.Frames,marks).Valid;
        var marks=runSide.Steps.ToArray();
        Check(AcceptSteps(marks)&&!AcceptSteps(marks.Take(11).ToArray()),"incomplete gait registration");
        marks[3]=(runSide.Frames[3].Sole,33);
        Check(!AcceptSteps(marks),"head below foot accepted");
        marks[3]=(23,runSide.Frames[3].Width);
        Check(!AcceptSteps(marks),"shoe from neighbouring frame accepted");
        foreach(var direction in angles)
        {
            Check(WorldGait.Cycle(direction,false)!=WorldGait.Cycle(direction,true),"run reused walk");
            Check(WorldGait.Mirrored(direction)==(direction==WorldFacing.Left||direction==WorldFacing.BackLeft||direction==WorldFacing.FrontLeft),"mirrored view");
        }
        var missing=clips.Where(k=>k.Key!=WorldClip.Touch).ToDictionary(k=>k.Key,k=>k.Value);
        Check(!new WorldGait(d.Gait.Side,d.Gait.Front,d.Gait.Back,gesture,missing).Valid,"missing mirror gestures accepted");
        Check(d.Sites[0].Lantern!=""&&d.Sites[0].ApproachY>800,"missing lamp or doorway depth");
        Check(!WorldStore.ValidId("Unknown")&&!WorldStore.ValidId(" unknown ")&&!WorldStore.ValidId(""),"placeholder account");
        Check(Enumerable.Range(1,6).Select(d.Trial.DamageAt).SequenceEqual(new[]{4,5,8,4,5,8}),"trial forecast");
        WorldChorus Chorus(params string[] ids)=>WorldChorus.Score(d.Magic,ids,"",0);
        var support=Chorus("mend","echo");
        Check(support.Damage==0&&support.Healing==6&&support.Effects.SequenceEqual(new[]{WorldArt.Mend,WorldArt.Mend}),
            "repeating a heal animated an attack");
        Check(Chorus("guard","echo").Effects[1]==WorldArt.Ward,"repeated shield became attack");
        var fog=Chorus("attack","frost");
        var shatter=Chorus("frost","attack");
        Check(fog.Mist&&fog.Loss(d.Trial,3,0,0,false)==0&&shatter.Shatter&&shatter.Damage==11,"order effects");
        Check(Chorus("frost","attack","echo").Damage==19&&Chorus("frost","echo","attack").Burn==4,"reprise");
        Check(!WorldChorus.Exposed(1,500)&&WorldChorus.Exposed(2,500)&&WorldChorus.Exposed(3,800),"sweep boundaries");
        Check(Chorus("guard","guard","attack").Loss(d.Trial,3,700,2,false)==4,"cover does not stack");
        Check(shatter.Pressure(d.Trial,3)==4&&shatter.Loss(d.Trial,6,499,0,false)==4&&
            shatter.Loss(d.Trial,3,500,1,true)==0,"broken outer ring or echo immunity");
        Check(shatter.Loss(d.Trial,1,499,1,false)==4&&shatter.Loss(d.Trial,2,500,0,false)==5&&
            shatter.Loss(d.Trial,2,499,1,false)==0,"shatter affected one of the half-field attacks");
        var split=Chorus("frost","nova","guard","echo");
        Check(split.Pressure(d.Trial,3)==4&&split.Loss(d.Trial,3,0,2,false)==0&&split.Loss(d.Trial,3,0,1,false)==4,
            "multiple wards stacked with the shattered ring");
        Check(Chorus("frost","attack","frost").Pressure(d.Trial,3)==0&&
            Chorus("attack","attack").Pressure(d.Trial,3)==8,"mist takes priority over fracture, ordinary hits do not break the ring");
        Check(WorldChorus.EchoDamage(d,3,"guard")==8&&WorldChorus.Score(d.Magic,new[]{"mend"},"shop",0).Healing==7,
            "healing and reflected damage");
        var bells=WorldChorus.Score(d.Magic,new[]{"attack"},"bell",0);
        Check(bells.Loss(d.Trial,3,500,0,false)==0&&bells.StopsCounter(999),"stasis");
        Check(shatter.StopsCounter(shatter.Damage)&&!shatter.StopsCounter(shatter.Damage+1)&&
            !fog.StopsCounter(fog.Damage+1),"only committed lethal damage or stasis suppresses the sweep");
        Check(d.Sites.First().Horizon!=""&&d.Sites.First().Street!=""&&
            d.Trial.EnemyArt=="Resources/GUI/World/WildMirror.png","world art not bound");
        var frontier=d.Sites.Single(s=>s.Kind==WorldSiteKind.Encounter);
        Check(frontier.Landscape(0)==frontier.Background&&frontier.Landscape(1).EndsWith("/BorderDawn.png")&&
            d.Magic.Spells.Skip(3).All(c=>c.Item!=null&&c.Memory!=null),"dawn and keepsakes");
        var files=new WorldStore(root,"Terrias",d,"a");
        Check(!File.Exists(files.Primary),"opening the portal wrote a world");
        Fail(()=>files.Open("<bad>",out _));
        var w1=files.Open("甲",out bool firstBackup);
        Check(!firstBackup&&files.Open("改名",out _).Id==w1.Id&&File.Exists(files.Primary+".bak")&&
            !File.ReadAllText(files.Primary).Contains("\"Title\""),"single account binding");
        var guest=new WorldStore(root,"Terrias",d,"b");
        Check(!File.Exists(guest.Primary)&&guest.Primary!=files.Primary,"account separation");
        var second=new WorldStore(root,"AnotherProvider",d,"a");
        var w2=second.Open("甲",out _);
        Check(w1.Id!=w2.Id&&w2.Heroes.Count==1,"provider shared host world");
        var previous=Path.GetFullPath(Path.Combine(root,"migrate"));
        if(previous.Length<123)previous=Path.Combine(previous,new string('m',123-previous.Length));
        var dir=Path.Combine(previous,"Worlds",AtomicFileStore.Key("Terrias/"+d.Id),AtomicFileStore.Key("a"));
        // Stage a moved legacy save. Production Open still receives the ordinary path.
        if(Path.DirectorySeparatorChar=='\\')dir=@"\\?\"+dir;
        Directory.CreateDirectory(dir);
        string Old(WorldSave save)=>Path.Combine(dir,save.Id+".json");
        string Serialize(WorldSave save)=>JsonConvert.SerializeObject(save).Insert(1,"\"Title\":\"old\",");
        File.WriteAllText(Old(w1),Serialize(w1));
        File.SetLastWriteTimeUtc(Old(w1),DateTime.UtcNow.AddHours(-1));
        File.WriteAllText(Old(w2),"{");
        File.WriteAllText(Old(w2)+".bak",Serialize(w2));
        var imported=new WorldStore(previous,"Terrias",d,"a");
        Check(imported.Open("甲",out bool legacyBackup).Id==w2.Id&&legacyBackup&&
            File.ReadAllText(Old(w1))==Serialize(w1)&&File.ReadAllText(Old(w2))=="{","legacy backup adoption mutated an original");
        File.SetLastWriteTimeUtc(Old(w1),DateTime.UtcNow.AddHours(1));
        Check(imported.Open("甲",out _).Id==w2.Id,"legacy order rebound account");
        var alien=w1.Copy();alien.Revision++;Fail(()=>imported.Write(alien));
        var longRoot=Path.GetFullPath(root);
        if(longRoot.Length<123)longRoot=Path.Combine(root,new string('s',123-longRoot.Length));
        var longStore=new WorldStore(longRoot,"Terrias",d,"host-of-typical-steam-install");
        var longSave=longStore.Open("甲",out _);longSave.Revision++;longSave.Hour++;
        longStore.Write(longSave);
        Check(longStore.Primary.Length<=Path.GetFullPath(longRoot).Length+82&&
            longStore.Open("甲",out _).Hour==9,"Steam installation path or verified readback");
        var live=new WorldParty(d,w1,files.Write);
        void Team(string ids)=>live.Roster(ids.Select(x=>(x.ToString(),"同名")));
        bool Play(string p,string action,string site="",int x=0,int y=0)=>live.Apply(p,live.Frame().Order(p,action,site,x,y));
        void Act(string p,string action,string site="",int x=0,int y=0)=>Check(Play(p,action,site,x,y),p+" "+action);
        void Approach(string player){
            var s=d.Sites.Single(s=>s.Id==live.Save.Site);
            Act(player,"walk","",s.ApproachX,s.ApproachY);
        }
        void Travel(string site,string team)
        {
            Act("a","gather",site);
            if(team.Length==1)return;
            Check(!Play("a","depart")&&!Play("b","depart"),"premature departure");
            foreach(char member in team.Skip(1))Act(member.ToString(),"ready");
            Act("a","depart");
            Check(live.Save.Site==site&&live.Save.Heroes.All(p=>p.Room==""),"members split across areas");
        }
        Check(!Play("a","equip","mend",0)&&!Play("a","equip","nova",1)&&
            !Play("a","equip","guard",1),"locked or duplicate spell equipped");
        void Cast(string id,string choice)=>Act(id,"cast",choice);
        void Release()
        {
            Act("a","release");
            Check(live.Frame().Running&&!Play("a","release")&&!Play("a","unpick"),"release not frozen");
        }
        void EndBeat()=>Check(live.Advance(d.Magic.ExecutionMs)&&!live.Frame().Running,"host settlement");
        Check(live.Frame().Next(d)?.Id=="Capital","first objective should be reachable");
        Check(!Play("a","gather","Border"),"locked site");
        Team("ab");Check(!Play("a","gather","Capital"),"unselected party");
        var beforeSelection=live.Frame();
        Act("b","select");Check(!Play("b","select")&&!Play("b","gather","Capital"),"guest authority");
        Check(!beforeSelection.Find("b")!.Selected&&live.Frame().Find("b")!.Selected,"selection snapshots");
        var stale=live.Frame().Order("b","ready");Act("a","gather","Capital");
        Check(!live.Apply("b",stale),"prior phase accepted");
        Act("b","ready");Team("abc");
        Check(live.Frame().Target==""&&!Play("a","depart"),"new member attached to old assembly");
        Act("c","select");Travel("Capital","abc");
        Check(live.Frame().Next(d)?.Id=="Mirror","town visit did not advance the objective");
        Check(!Play("b","room")&&!Play("c","walk","",-1,1),"bounds and entrance proximity");
        Act("b","walk","",100,200);
        Check(!Play("b","room"),"same column, wrong depth opened the door");
        var invalidFacing=live.Frame().Order("b","walk","",100,927);
        invalidFacing.Facing=(WorldFacing)100;
        Check(!live.Apply("b",invalidFacing),"invalid facing");
        var town=d.Sites[0];
        var safe=town.Footing(town.LanternX,town.LanternY);
        Check(safe!=(town.LanternX,town.LanternY)&&town.Footing(safe.X,safe.Y)==safe,"unstable post correction");
        Act("b","walk","",town.LanternX,town.LanternY);
        var onPath=live.Frame().Find("b")!;
        Check((onPath.X,onPath.Y)==safe,"lamp collision ignored at host");
        var prior=live.Save.Copy();
        var oldHero=prior.Find("b")!;
        oldHero.X=town.LanternX;oldHero.Y=town.LanternY;
        var resumed=new WorldParty(d,prior,_=>{});
        Check(resumed.Dirty&&resumed.Save.Find("b")!.Y==safe.Y&&town.Footing(0,500).X==25,"saved position inside prop");
        var travel=new WorldWalkIntent();
        TravelOrder? Send(float t)=>travel.TrySend(live.Frame(),live.Frame().Find("b")!,t);
        void Confirm()=>travel.Confirm(live.Frame(),live.Frame().Find("b")!);
        travel.Aim(330,420);var first=Send(0);
        Check(first!=null&&Send(.1f)==null,"multiple outstanding positions");
        travel.Aim(120,910,WorldFacing.Back);Approach("c");Act("c","room");
        Confirm();Check(travel.Pending,"other player's interior transition erased the final position");
        Check(live.Apply("b",first!),"first position");Confirm();
        Check(travel.Pending,"earlier acknowledgement erased the final position");
        var lost=Send(.15f);
        Check(lost?.X==120&&Send(.31f)==null,"last position not submitted or sent too often");
        var retry=Send(.90f);
        Check(retry?.X==120&&retry.Y==910&&retry.Facing==WorldFacing.Back&&live.Apply("b",retry)&&!live.Apply("b",lost!),"dropped movement recovery or duplicate");
        Confirm();Check(!travel.Pending&&Send(2f)==null,"acknowledged position replayed");
        Check(live.Frame().Find("b")!.Facing==WorldFacing.Back,"facing lost on retry");
        var bothOutside=live.Frame();
        Act("b","room");
        Check(JourneyFocus.SameStreet(bothOutside,live.Frame(),"a")&&!JourneyFocus.SameStreet(bothOutside,live.Frame(),"b"),
            "a companion's arrival interrupted the wrong walker");
        Check(live.Save.Find("a")!.Room==""&&live.Save.Find("b")!.Room=="inside","private town interior");
        var door=live.Frame().Order("b","room");
        Act("a","rest");Check(live.Save.Hour==32,"world clock");
        Check(!live.Apply("b",door)&&live.Frame().Find("b")!.Room=="inside","stale toggle after rest");
        travel.Aim(444,760,WorldFacing.Left);
        Check(live.Apply("a",travel.TrySend(live.Frame(),live.Frame().Find("a")!,3)!),"host movement");
        travel.Confirm(live.Frame(),live.Frame().Find("a")!);
        travel.Aim(445,760,WorldFacing.Front);
        Check(travel.TrySend(live.Frame(),live.Frame().Find("a")!,3.01f)==null,"unthrottled movement");
        Check(live.Apply("a",travel.TrySend(live.Frame(),live.Frame().Find("a")!,3.01f,true)!),"last step on exit");
        travel.Confirm(live.Frame(),live.Frame().Find("a")!);
        Check(!travel.Pending&&live.Save.Find("a")!.X==445,"final coordinate not acknowledged");
        Travel("","abc");Travel("Mirror","abc");Team("abcd");
        Check(!Play("a","explore"),"unselected character was charged");
        Act("d","select");Check(!Play("d","explore"),"guest relay");
        Check(!Play("a","explore"),"remote relay use");Approach("a");
        var order=live.Frame().Order("a","explore");
        Check(live.Apply("a",order)&&!live.Apply("a",order)&&!Play("a","explore"),"relay replay");
        Check(live.Save.Hour==35&&live.Save.Heroes.All(p=>p.Experience==1),"shared objective");
        Travel("","abcd");Travel("Mirror","abcd");Check(live.Save.Hour==35,"fast travel");
        Check(live.Frame().Next(d)?.Id=="Border","relay objective");
        Travel("Border","abcd");
        Team("ab");Check(!Play("a","fight"),"remote encounter");Approach("a");
        CheckCounterFilm(d,live.Save.Copy());
        Act("a","fight");
        Check(!Play("b","retreat")&&!Play("a","gather","")&&!Play("a","fight"),"single encounter");
        Check(!Play("a","walk","",600,800)&&!Play("a","equip","echo",1)&&!Play("b","fold","shop"),
            "planning allowed movement, equipment or guest folding");
        Cast("a","attack");
        var planning=live.Frame();
        Team("a");
        var alone=live.Frame();
        Team("ab");
        var together=live.Frame();
        Check(!planning.AllPlanned&&alone.AllPlanned&&!together.AllPlanned&&planning.Stage!=alone.Stage&&
            JourneyFocus.Retain(planning,alone)&&JourneyFocus.Retain(alone,together)&&
            !live.Apply("a",alone.Order("a","release")),"a roster change transferred input or accepted stale execution");
        Act("a","unpick");
        var swing=live.Frame().Order("b","cast","frost");
        Check(live.Apply("b",swing)&&!live.Apply("b",swing)&&!Play("b","cast","attack"),"replayed spell");
        Check(!Play("a","release")&&!Play("b","release"),"premature release");
        var snapshot=files.Load(out bool backup);
        var legacy=snapshot.Copy();
        legacy.Format=1;legacy.Pulse=new();
        foreach(var member in legacy.Heroes)member.Cards=Array.Empty<string>();
        var frozen=JsonConvert.SerializeObject(legacy);
        File.WriteAllText(files.Primary,frozen);
        snapshot=files.Load(out backup);
        Check(snapshot.Format==2&&snapshot.Pulse.Order.Single()=="b"&&snapshot.Find("a")!.Cards.SequenceEqual(d.Magic.Initial())&&
            File.ReadAllText(files.Primary)==frozen,"migration changed the file before a save");
        live=new WorldParty(d,snapshot,files.Write);Team("abc");
        Check(!backup&&live.Frame().Find("c")!.Waiting&&!Play("c","cast","attack")&&!live.Apply("b",swing),"mid-battle resume");
        Check(live.Frame().Find("b")!.Played&&!Play("b","cast","attack"),"paid move after reload");
        Cast("a","attack");Act("a","shift","",-1);
        Check(live.Frame().Chorus.SequenceEqual(new[]{"attack","frost"})&&!Play("a","shift","",-1),"invalid queue order");
        Act("a","unpick");Cast("a","attack");
        Act("a","fold","shop");Act("a","fold","");Act("a","fold","spire");
        Check(live.Frame().Closed==""&&!Play("b","release"),"preview spent the page");
        var priorPlan=live.Frame();
        Release();
        Check(!JourneyFocus.Retain(priorPlan,live.Frame())&&!JourneyFocus.Retain(planning,priorPlan),
            "focus survived a change of action phase or session");
        Check(live.Frame().Closed=="spire"&&!Play("a","fold","shop"),"fold not sealed");
        live.Advance(900);Act("a","walk","",665,890);
        live.Advance(500,true);
        Check(live.Frame().Held&&!Play("a","walk","",400,300)&&live.Frame().Elapsed==900,"pause race");
        live.Advance(300,false);live.Flush();
        var mid=files.Load(out backup);
        Check(!backup&&mid.Pulse.Elapsed==1200&&mid.Pulse.Running&&mid.Pulse.Paths["a"].Count==9,"lost execution");
        var disconnected=mid.Copy();
        disconnected.Find("a")!.Health=0;
        disconnected.Played.Remove("a");disconnected.Pulse.Order.Remove("a");disconnected.Pulse.Paths.Remove("a");
        var dropped=new WorldParty(d,disconnected,_=>{});
        var duo=new[]{("a","甲"),("b","乙")};
        // Replay the two-player example through the actual host. The next planning frame must reflect the hit.
        var film=new WorldParty(d,snapshot.Copy(),_=>{});
        film.Roster(duo);
        void Order(string actor,string op,string arg="",int x=0,int y=0)=>
            Check(film.Apply(actor,film.Frame().Order(actor,op,arg,x,y)),"example "+actor+" "+op);
        Order("a","cast","attack");Order("a","release");
        Check(film.TrackHost(305,250,WorldFacing.Front),"example first endpoint");
        film.Advance(3600);
        Check(film.Frame().Round==2&&film.Frame().Enemy==45&&film.Frame().Find("a")!.Health==8&&
            film.Frame().Find("b")!.Health==12,"unexpected first-round positions");
        Order("b","cast","frost");Order("a","cast","attack");Order("a","fold","spire");Order("a","release");
        Check(!film.TrackHost(390,720,(WorldFacing)8)&&film.TrackHost(390,720,WorldFacing.BackRight)&&
            film.Frame().Find("a")!.Facing==WorldFacing.BackRight,"diagonal facing lost in host frame");
        film.Advance(1350);Order("b","walk","",593,274);
        Check(film.TrackHost(305,250,WorldFacing.Front),"missed return");
        Check(film.Frame().Find("a")!.Claimant==1&&film.Frame().Find("a")!.Prior=="attack","missing echo");
        film.Advance(2250);
        var result=film.Frame();
        Check(result.Find("a")!.EchoSource==0&&result.Find("b")!.EchoSource<0,"host's own echo missing");
        Check(result.Enemy==23&&result.Round==3&&result.Outcome=="echo"&&!result.Running&&
            result.Members.All(m=>!m.Played&&m.Trail.Length==25)&&result.Find("a")!.Health==8&&
            result.Find("b")!.Health==12&&WorldChorus.Band(result.Round)==2,"stale example outcome");
        // Leave both echoes before the end. The locked fracture alone weakens the
        // full-field attack. Reopening that execution must not consume it twice.
        Order("b","cast","frost");Order("a","cast","attack");Order("a","release");
        Order("a","walk","",180,880);Order("b","walk","",740,820);film.Advance(1600);
        film=new WorldParty(d,film.Save.Copy(),_=>{});film.Roster(duo);Order("a","resume");
        film.Advance(2000);
        var brokenRing=film.Frame();
        Check(brokenRing.Round==4&&brokenRing.Enemy==12&&brokenRing.Find("a")!.Health==4&&
            brokenRing.Find("b")!.Health==8&&brokenRing.Members.All(m=>m.EchoSource<0&&m.Reaction==WorldReaction.Flinch),
            "resumed heavy attack did not preserve fracture, HP or the actual impact reaction");
        dropped.Roster(duo);
        Check(dropped.Apply("a",dropped.Frame().Order("a","resume")),"late clock");
        dropped.Advance(2300);dropped.Roster(duo.Take(1));
        Check(dropped.Frame().Resuming&&!dropped.Frame().HasFighter&&!dropped.Advance(120)&&
            !dropped.Apply("a",dropped.Frame().Order("a","resume"))&&dropped.Save.Pulse.Elapsed==3500,"disconnect ended world");
        dropped.Roster(duo);
        Check(dropped.Apply("a",dropped.Frame().Order("a","resume"))&&dropped.Advance(100)&&dropped.Save.Round==2,
            "last fighter could not reconnect");
        var active=live.Frame();var me=active.Find("b")!;
        travel.Clear();travel.Aim(500,me.Y<500?900:100);
        Check(travel.Urgent(active,me,d.Magic.EchoRadius),"danger boundary throttled");
        travel.Clear();travel.Aim(500,me.Y);
        me.Trail=Enumerable.Repeat(WorldPulse.Pack(500,me.Y),25).ToArray();me.X=100;
        Check(travel.Urgent(active,me,d.Magic.EchoRadius),"echo boundary throttled");
        bool failOnce=true;
        var failing=new WorldParty(d,mid.Copy(),_=>{if(failOnce)throw new IOException();});
        Check(!failing.Advance(3600)&&failing.Frame().Resuming&&failing.Frame().Held,"restored before party returns");
        Check(failing.Apply("a",failing.Frame().Order("a","resume")),"resume");
        Fail(()=>failing.Advance(3000));
        Check(failing.Blocked&&failing.Save.Pulse.Elapsed==1200&&failing.Save.Enemy==56&&
            !failing.TrackHost(800,5,WorldFacing.Front)&&!failing.Apply("a",failing.Frame().Order("a","walk","",700,300)),
            "failed write advanced cast");
        Check(failing.Frame().Members.All(m=>m.EchoSource==-1&&m.Reaction==WorldReaction.None),"uncommitted feedback");
        failOnce=false;failing.RetrySettlement();
        Check(failing.Save.Enemy==38&&!failing.Blocked&&failing.Save.Round==2,"retry did not reuse settlement");
        live=new WorldParty(d,mid,files.Write);Team("abc");Act("a","resume");EndBeat();
        Check(live.Save.Enemy==38&&live.Save.Round==2&&!live.Advance(5000)&&
            live.Frame().Find("a")!.Trail.Length==25&&!Play("a","fold","bell"),"shatter and fold duplicated");
        Check(live.Save.Find("a")!.Health==12,"failed to dodge");
        Cast("b","attack");Cast("a","attack");Release();
        var occupants=new System.Collections.Generic.Dictionary<string,string>();
        var initial=live.Frame();
        Check(live.TrackHost(665,890,WorldFacing.Back),"host enter echo");
        live.CurrentClaims(occupants);
        Check(occupants.TryGetValue("a",out var localClaim)&&localClaim=="a","host missing current claim");
        Check(live.TrackHost(230,890,WorldFacing.Left),"host leave echo");
        live.CurrentClaims(occupants);
        Check(!occupants.ContainsKey("a")&&live.Frame().Elapsed==initial.Elapsed,"stale shield before broadcast");
        Check(live.TrackHost(665,890,WorldFacing.Back),"host return");
        Act("b","walk","",665,890);
        live.CurrentClaims(occupants);
        Check(occupants["a"]=="b","claim changed in local presentation");
        Check(live.Frame().Find("a")!.Claimant==0,"circle forecast ignored cast order");
        Check(live.Frame().Members.All(m=>m.EchoSource<0),"preview triggered a contact");
        bool outage=true;
        var interrupted=new WorldParty(d,live.Save.Copy(),_=>{if(outage)throw new IOException();});
        interrupted.Roster(duo);
        Check(interrupted.Apply("a",interrupted.Frame().Order("a","resume")),"resume contested echo");
        Fail(()=>interrupted.Advance(3600));
        interrupted.Roster(duo.Take(1));
        interrupted.CurrentClaims(occupants);
        Check(interrupted.Blocked&&occupants.Count==0&&interrupted.Frame().Find("a")!.Claimant==-1,
            "disconnect reassigned a frozen claim");
        outage=false;interrupted.RetrySettlement();
        Check(interrupted.Frame().Find("a")!.Reaction==WorldReaction.Stagger&&
            interrupted.Frame().Find("a")!.EchoSource<0&&interrupted.Save.Find("b")!.Health==12,
            "retry changed the winner of a contested echo");
        EndBeat();
        var receipt=JsonConvert.DeserializeObject<TravelFrame>(JsonConvert.SerializeObject(live.Frame()))!;
        Check(receipt.Find("b")!.EchoSource==0&&receipt.Find("b")!.Reaction==WorldReaction.Guard&&
            receipt.Find("a")!.EchoSource==-1&&receipt.Find("a")!.Reaction==WorldReaction.Stagger,"shared echo handoff");
        Check(live.Save.Enemy==26&&live.Save.Find("b")!.Health==12&&live.Save.Find("a")!.Health==7,
            "echo shared twice or crossing order ignored");
        for(int i=0;i<2;i++){
            Cast("a","attack");Cast("b","attack");Release();
            Check(live.Frame().Members.All(m=>m.EchoSource<0&&m.Reaction==WorldReaction.None),"previous impact replayed");
            Act("b","walk","",430,810);Act("a","walk","",300,790);live.Advance(900);
            Act("b","walk","",665,890);Act("a","walk","",665,890);EndBeat();
        }
        Check(live.Save.Round==0&&live.Save.Wins==1&&live.Save.Find("a")!.Experience==1+d.Trial.Reward&&
            live.Save.Find("c")!.Experience==1&&!live.Frame().Find("c")!.Waiting,"participant-only award");
        Check(!Play("a","gather","Mirror"),"borrowed spire entered before dawn");
        Approach("a");Act("a","fight");Cast("a","attack");Team("a");Release();
        Team("ab");Check(live.Frame().Find("b")!.NextRound&&!Play("b","walk","",250,500),"late combatant moved mid-pulse");
        Team("a");EndBeat();Act("a","retreat");
        Check(live.Save.Wins==1&&live.Save.Round==0,"disconnect deadlock or false reward");
        var serialized=JsonConvert.SerializeObject(live.Frame());
        Check(!serialized.Contains("Title")&&!serialized.Contains("Heroes")&&live.Frame().Find("b")==null,"offline data leaked");
        Team("ab");Check(live.Frame().Find("b")!.Experience==1+d.Trial.Reward,"rejoin lost character");
        Act("b","walk","",451,889);live.Flush();
        Check(files.Load(out _).Find("b")!.X==451&&second.Load(out _).Heroes.Count==1,"save isolation");
        var backupBefore=File.ReadAllBytes(files.Primary+".bak");
        files.Write(live.Save.Copy());
        Check(backupBefore.SequenceEqual(File.ReadAllBytes(files.Primary+".bak")),"retry rotated backup");
        Check(frontier.Landscape(files.Load(out _).Wins)!=frontier.Landscape(second.Load(out _).Wins),"dawn crossed worlds");
        var malformed=live.Save.Copy();malformed.Revision++;malformed.Find("a")!.Cards=Array.Empty<string>();
        Fail(()=>files.Write(malformed));
        var staleSave=live.Save.Copy();Act("b","walk","",400,100);live.Flush();
        staleSave.Revision++;Fail(()=>files.Write(staleSave));
        var broken=new WorldParty(d,live.Save,_=>throw new IOException());
        Fail(()=>broken.Apply("a",broken.Frame().Order("a","fight")));
        Check(broken.Save.Round==0,"failed commit published");
        File.WriteAllText(files.Primary,"{");
        var recovered=files.Load(out backup);
        Check(backup&&recovered.Find("b")!.X==451,"previous coherent version");
        recovered.Revision++;files.Write(recovered);
        Check(files.Load(out backup).Wins==1&&!backup,"did not recover from backup");
        File.WriteAllText(files.Primary,"{}");File.WriteAllText(files.Primary+".bak","{}");
        Fail(()=>files.Load(out _));
        Check(File.ReadAllText(files.Primary)=="{}","damaged source silently replaced");
        Fail(()=>files.Open("甲",out _));
        Check(File.ReadAllText(files.Primary)=="{}"&&!File.Exists(guest.Primary),"entry reset corrupted state or created guest save");
        string damaged=files.Primary;
        var failed=files.Inspect();
        Check(failed.Status==AdventureSaveStatus.Unreadable,"no recovery choice for damaged world");
        File.WriteAllText(damaged+".bak","{");
        Fail(()=>files.Open("甲",out _,failed,true));
        var reset=files.Open("甲",out _,files.Inspect(),true);
        Check(reset.Id!=w1.Id&&files.Load(out _).Id==reset.Id&&File.ReadAllText(damaged)=="{}"&&
            File.ReadAllText(damaged+".bak")=="{"&&!File.Exists(guest.Primary),"confirmed new world destroyed old files");
        Fail(()=>files.Write(recovered));
        var ready=files.Inspect();
        var newer=files.Open("甲",out _,ready,true);
        Check(newer.Id!=reset.Id&&files.Open("甲",out _).Id==newer.Id,"new world was not the single current slot");
        Fail(()=>files.Open("甲",out _,ready,true));
        string current=files.Primary;
        File.WriteAllText(current,"bad");
        var automatic=files.Inspect();
        Check(automatic.Status==AdventureSaveStatus.Backup&&File.ReadAllText(current)=="bad","inspection rewrote primary");
        Check(files.Open("甲",out var restored,automatic).Id==newer.Id&&restored&&
            files.Inspect().Status==AdventureSaveStatus.Ready,"confirmed backup did not restore primary before exit");
        var future=newer.Copy();future.Format=80;
        File.WriteAllText(current,JsonConvert.SerializeObject(future));
        var unsupported=files.Inspect();
        Check(unsupported.Status==AdventureSaveStatus.Incompatible,"a newer world was downgraded to an old backup");
        Check(files.Open("甲",out _,unsupported,true).Id!=newer.Id&&File.ReadAllText(current)==JsonConvert.SerializeObject(future),
            "unsupported world blocked a new game or lost its contents");
        files=second;
        live=new WorldParty(d,w2,files.Write);
        Travel("Capital","a");Act("a","walk","",125,899);Act("a","room");
        live=new WorldParty(d,files.Load(out _),files.Write);
        Check(live.Frame().Find("a")!.Room=="inside","indoor resume");
        Act("a","room");Travel("","a");Travel("Mirror","a");Approach("a");Act("a","explore");
        Travel("","a");Travel("Border","a");Approach("a");Act("a","fight");
        var stationary=new WorldParty(d,live.Save.Copy(),_=>{});
        for(int i=0;i<3;i++)
        {
            Check(stationary.Apply("a",stationary.Frame().Order("a","cast","attack"))&&
                  stationary.Apply("a",stationary.Frame().Order("a","release")),"stationary volley");
            stationary.Advance(4000);
        }
        Check(stationary.Frame().Outcome=="defeat","standing still grants endless echoes");
        foreach(int hz in new[]{24,60,144,240,360})
        {
            var clock=new WorldParty(d,live.Save.Copy(),_=>{});
            Check(clock.Apply("a",clock.Frame().Order("a","cast","attack"))&&
                  clock.Apply("a",clock.Frame().Order("a","release")),"time trial");
            for(int i=0;i<hz;i++)clock.Tick(1d/hz,false);
            Check(clock.Save.Pulse.Elapsed==1000,"frame-rate-dependent execution");
            clock.Tick(.2,true);
            Check(clock.Save.Pulse.Elapsed==1000&&!clock.TrackHost(500,500,WorldFacing.Front),"pause lost");
            clock.Advance(2590);
            Check(clock.TrackHost(500,501,WorldFacing.Back),"last step rejected");
            clock.Advance(10);
            Check(clock.Save.Find("a")!.Health==12&&clock.Save.Pulse.Echoes["a"].Last()==WorldPulse.Pack(500,501),"impact used stale coordinates");
        }
        for(int i=0;i<4;i++)
        {
            Cast("a","attack");Release();
            Check(live.TrackHost(511,240,WorldFacing.Front),"host input");
            live.Advance(700);
            Check(live.TrackHost(865,840,WorldFacing.Back),"host last step");
            EndBeat();
        }
        var solo=second.Load(out backup);
        Check(!backup&&solo.Hour==15&&solo.Wins==1&&solo.Find("a")!.Health==12&&solo.Find("a")!.Experience==4,
            "solo route totals");
        var invalid=solo.Copy();invalid.Revision++;invalid.Find("a")!.Room="inside";
        Fail(()=>files.Write(invalid));
        Check(second.Load(out _).Find("a")!.Room=="","unexpected room retained on frontier");
        Travel("Capital","a");Act("a","rest");Team("abc");Act("b","select");Act("c","select");
        Act("a","equip","echo",1);
        Check(live.Frame().Find("a")!.Cards[1]=="echo"&&live.Frame().Find("b")!.Cards[1]=="frost","equipment leaked");
        Act("a","equip","frost",1);
        Travel("Border","abc");Approach("a");Act("a","fight");
        for(int i=0;i<2;i++)
        {
            Cast("a","attack");Cast("b","attack");Cast("c","attack");Release();
            foreach(var id in new[]{"a","b","c"})Act(id,"walk","",500,i==0?900:100);
            EndBeat();
        }
        Cast("b","guard");Cast("a","guard");
        live=new WorldParty(d,files.Load(out _),files.Write);Team("abc");
        Cast("c","attack");Release();
        foreach(var id in new[]{"a","b","c"})Act(id,"walk","",500,900);
        EndBeat();
        Check(live.Save.Find("a")!.Health==12&&live.Save.Find("b")!.Health==12&&live.Save.Find("c")!.Health==8,
            "cover deviates from the saved forecast");
        Act("a","retreat");Check(live.Frame().Outcome=="retreat","withdrawal result");
        Team("a");Approach("a");Act("a","fight");Act("a","fold","bell");Cast("a","attack");Release();
        Act("a","retreat");Travel("","a");
        Check(!Play("a","gather","Capital"),"city open despite fold");
        Act("a","rest");Travel("Capital","a");Check(live.Frame().Closed=="","page did not reset at dawn");
        Travel("Border","a");Approach("a");Act("a","fight");
        for(int i=0;i<3;i++)
        {
            Cast("a","attack");Release();Act("a","walk","",500,i==1?900:100);EndBeat();
        }
        Check(live.Frame().Outcome=="defeat"&&live.Save.Wins==1&&live.Save.Find("a")!.Health==1,
            "defeat incorrectly treated as withdrawal or victory");
        Act("a","equip","nova",0);Act("a","equip","mend",1);
        Approach("a");Act("a","fight");
        Check(!Play("a","cast","nova"),"nova cost bypassed at 1 HP");
        Cast("a","mend");Release();EndBeat();
        Check(live.Save.Find("a")!.Health==4&&live.Save.Enemy==28,"bloom became an attack");
        Cast("a","nova");Release();Act("a","walk","",865,100);EndBeat();
        Check(live.Save.Find("a")!.Health==2&&live.Save.Enemy==19&&!Play("a","cast","nova"),"nova or last 2 HP");
        Act("a","fold","shop");Cast("a","mend");Release();Act("a","walk","",360,100);EndBeat();
        Check(live.Save.Find("a")!.Health==1&&live.Save.Enemy==19,"stacked healing must precede the 8 hit");
        Act("a","retreat");Travel("Capital","a");Approach("a");
        Check(!Play("a","room")&&live.Frame().Closed=="shop","folded apothecary reopened after withdrawal");
        Act("a","rest");Act("a","room");Act("a","room");
        Team("abcd");Act("d","select");Travel("Border","abcd");Approach("a");Act("a","fight");
        Cast("a","nova");Cast("b","attack");Cast("c","guard");Cast("d","frost");Release();
        foreach(var m in live.Frame().Members)Act(m.Id,"walk","",m.X>500?210:800,900);
        EndBeat();
        var all=live.Frame();
        Check(all.Members.All(m=>m.Trail.Length==25)&&System.Text.Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(all))<16384,
            "four complete trails exceeded the network message size");
        Act("a","retreat");
    }
    static void CheckCounterFilm(WorldJourney d,WorldSave opening)
    {
        var trial=new WorldParty(d,opening,_=>{});
        trial.Roster(new[]{("a","霁月"),("b","夏枝")});
        void Send(string actor,string action,string site="",int x=0,int y=0)=>
            Check(trial.Apply(actor,trial.Frame().Order(actor,action,site,x,y)),actor+" "+action);
        Send("b","walk","",644,230);Send("a","fight");
        var initial=trial.Frame();
        Check(initial.Find("a") is {X:865,Y:840,Health:12}&&initial.Find("b") is {X:644,Y:230,Health:12}&&initial.Enemy==56,
            "counter example must start at the frontier challenge");
        var start=trial.Save.Copy();
        var ends=new[]{(440,840,48,12,8),(215,810,40,7,8),(410,240,29,3,4)};
        for(int i=0;i<ends.Length;i++)
        {
            var (x,y,enemy,host,ally)=ends[i];
            Send("b","cast",i==2?"frost":"attack");Send("a","cast","attack");Send("a","release");
            trial.Advance(1500);
            if(i==0)Send("a","walk","",580,395);
            trial.Advance(1500);Send("a","walk","",x,y);
            trial.Advance(599);
            Check(trial.Frame().Running&&trial.Frame().Members.All(m=>m.Reaction==WorldReaction.None),
                "telegraph caused a premature reaction");
            trial.Advance(1);
            var result=trial.Frame();
            Check(result.Round==i+2&&result.Enemy==enemy&&result.Find("a")!.Health==host&&result.Find("b")!.Health==ally&&
                result.Find("a")!.Trail.Length==25&&result.Find("b")!.Trail.Length==0&&result.Members.All(m=>m.EchoSource<0),
                "counter sample "+i+" differs from host");
        }
        trial=new WorldParty(d,start,_=>{});
        trial.Roster(new[]{("a","霁月"),("b","夏枝")});
        Send("b","cast","guard");Send("a","cast","attack");Send("a","fold","bell");Send("a","release");
        trial.Advance(d.Magic.ExecutionMs);
        Check(trial.Frame().Find("b") is {Health:12,Reaction:WorldReaction.None},"stasis played a phantom block");
    }
}
