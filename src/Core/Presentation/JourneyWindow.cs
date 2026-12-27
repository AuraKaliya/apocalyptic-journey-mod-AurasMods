using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Worlds;
using Aura.Core.Api.Adventure.Worlds;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation.Library;
using Aura.Core.Presentation.Media;
using Aura.Foundation.Storage;
using Data.Save;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;
using static Aura.Core.Presentation.TravelSurface;

namespace Aura.Core.Presentation;

// Roster changes invalidate command stamps, but do not end planning. Only carry a control's
// identity across that refresh. Its callback always belongs to the newly drawn session.
internal static class JourneyFocus
{
    internal static bool SameStreet(TravelFrame? before,TravelFrame? after,string local)=>
        before!=null&&after!=null&&before.Session==after.Session&&before.Site!=""&&before.Site==after.Site&&
        before.Round==0&&after.Round==0&&before.Target==""&&after.Target==""&&before.Outcome==after.Outcome&&
        before.Find(local) is {Room:"",Selected:true}&&after.Find(local) is {Room:"",Selected:true};
    internal static bool Retain(TravelFrame? before,TravelFrame? after)=>
        before!=null&&after!=null&&before.Session==after.Session&&before.Site==after.Site&&
        before.Round==after.Round&&before.Running==after.Running&&
        (before.Stage==after.Stage||before.Round>0&&!before.Running&&before.Target==""&&after.Target=="");
}

// Lives on the existing UnityViewHost. No scene objects, input ownership or player data survive a closed journey.
internal sealed partial class JourneyWindow:IDisposable
{
    JourneyAudio? sounds;
    enum Page { Prologue, Role, Save, Play, Exit }
    readonly WorldCatalog catalog;
    readonly LibraryArchiveHost house;
    readonly MediaService media;
    readonly Func<Transform> canvas;
    readonly Action<string> log;
    readonly WorldConnection link;
    readonly Dictionary<string,ResourceLease<Texture2D>> images=new();
    readonly HashSet<string> shown=new();
    bool controlArtWarning;
    int lostActionFrame=-1;
    bool lostActionHeld;
    WorldJourney Definition=>catalog.Definition!;
    HouseEntranceView? gate;
    (HouseEntranceView Gate,string Player)? returnGate;
    RectTransform? root;
    TravelWorldView view=null!;
    TravelFrame? current;
    TravelFrame Frame=>current!;
    TravelMember Me=>Frame.Find(link.Local)!;
    bool Host=>link.Party!=null;
    string profile="",site="",error="";
    bool dirty,disposed,flushFailed,confirmingRetreat,interactive;
    TravelFrame? drawnFrame;
    float introTime,nextSave,guardCancelUntil,guardConsentUntil;
    Page screen;
    GameObject? prior;
    CanvasGroup? notification;
    readonly Dictionary<string,(int Pose,WorldArt Art,bool Left)> releasedPoses=new();
    readonly Dictionary<string,(WorldReaction Kind,int Source)> reactions=new();
    int playedSlots;
    TravelLaunches launches=new();
    (Vector2 Center,float Scale)? lastEnemyPose;
    TravelWorldView.Blow lastBlow;
    bool ClaimRelease(int slot)
    {
        if(!interactive||bookOpen||!Frame.Running||Frame.Held||slot is <0 or >3)return false;
        int bit=1<<slot;
        if((playedSlots&bit)!=0)return false;
        playedSlots|=bit;
        return true;
    }
    float hitAt=-50,mirrorAt=-50,enterAt=-50;
    int dealt,loss;
    string costSpell="";
    float notifyUntil;
    bool bell;
    internal bool Open=>root!=null;
    bool presented;
    float mountedAt;
    string blockedBy="";
    internal bool CapturesInput=>Open&&presented&&interactive&&CanInteract();
    void EntryLog(string stage,string reason="")=>Diag.For(log,"journey.entry")?.Write(
        ("provider",catalog.Owner?.Provider.Value),("stage",stage),("page",screen),("reason",reason));
    internal bool Enabled=>catalog.Owner?.IsActive==true&&catalog.Definition!=null;
    internal GameObject? FocusRoot=>Open&&interactive&&view!=null&&view.Root!=null&&!dirty?view.Root.gameObject:null;
    private bool CanInteract()=>BlockedBy()=="";
    private string BlockedBy()
    {
        var manager=UIManager.Instance;
        if(!Application.isFocused)return "focus";
        if(manager==null)return "ui";
        if(manager.WindowObj!=null)return "window";
        if(manager.InputObj!=null)return "input";
        var selected=EventSystem.current?.currentSelectedGameObject;
        return selected!=null&&!selected.transform.IsChildOf(root!)&&selected.GetComponentInParent<TMP_InputField>()?.isFocused==true?"field":"";
    }
    static string L(string cn,string tw,string en,string ja)=>new GuiText(cn,tw,en,ja).Resolve(Globals.Language);
    static string T(GuiText label)=>label.Resolve(Globals.Language);
    string Head=>T(Definition.Title);
    string WorldMap=>L("世界地图","世界地圖","World map","世界地図");
    string BackLabel=>L("返回","返回","Back","戻る");
    string EnterLabel=>L("进入世界","進入世界","Enter world","世界に入る");
    string LeaveLabel=>L("离开世界","離開世界","Leave world","世界を出る");
    string Clock(long hour)=>L("第 ","第 ","Day ","第 ")+(hour/24+1)+L(" 日"," 日",""," 日")+"   "+(hour%24).ToString("00")+":00";
    string Place(string id)=>id==""||id=="@map"?WorldMap:T(Definition.Sites.Single(s=>s.Id==id).Title);
    internal JourneyWindow(WorldCatalog source,LibraryArchiveHost library,MediaService appearances,Func<Transform> overlay,Action<string> report)
    {
        catalog=source;house=library;media=appearances;canvas=overlay;log=report;
        link=new WorldConnection(source,report);
        catalog.RequestSave=RequestWorldSave;
        link.CurrentProfile=ProfileMatches;
        Application.quitting+=Flush;
        link.Received+=Sync;
        link.Disconnected+=()=>Close(false);
        link.Problem+=Problem;
    }
    private bool ProfileMatches()=>catalog.Owner?.IsActive==true&&catalog.Owner.HasLocalPlayer&&
        catalog.Owner.LocalPlayer.Id==GameRuntimeData.Instance?.PlayerId&&WorldStore.ValidId(catalog.Owner.LocalPlayer.Id)&&
        (!Open||profile==catalog.Owner.LocalPlayer.Id);
    private void Flush()
    {
        try{link.Party?.Flush();}
        catch(Exception ex){log("[World] Flush failed "+ex.GetBaseException());}
    }
    private Texture2D Art(string address)
    {
        shown.Add(address);
        if(images.TryGetValue(address,out var lease)&&lease.Active)return lease.Value;
        lease?.Dispose();
        byte[] data=catalog.Art(address);
        images[address]=lease=media.Resources.VerifiedTexture(AtomicFileStore.Digest(data),data);
        return lease.Value;
    }
    private void Entry()
    {
        if(gate!=null&&gate.transform.parent!=house.Gate){gate.Retire();gate=null;}
        if(gate==null&&house.Gate!=null&&house.HouseScene!=null)
        {
            gate=HouseEntranceView.PlaceGate(house.Gate,house.HouseScene,house.HouseFont,Head,()=>Guard(Begin));
        }
        if(gate==null)return;
        bool enable=!Open&&house.MayTravel&&ProfileMatches();
        if(gate.gameObject.activeSelf!=enable)gate.gameObject.SetActive(enable);
        if(returnGate is {} pending)
        {
            returnGate=null;
            if(enable&&pending.Gate==gate&&pending.Player==catalog.Owner!.LocalPlayer.Id&&house.CanTravel()&&
                Application.isFocused&&gate.IsInteractable()&&EventSystem.current!=null)
                EventSystem.current.SetSelectedGameObject(gate.gameObject);
        }
    }
    private void Begin()
    {
        if(Open||!house.CanTravel()||!ProfileMatches()||link.Switching)return;
        EntryLog("click");
        try{Mount();bell=false;Go(Page.Prologue);EntryLog("mount");}
        catch{Close(false);throw;}
    }
    private void Mount()
    {
        if(root!=null)return;
        profile=catalog.Owner!.LocalPlayer.Id;
        prior=EventSystem.current?.currentSelectedGameObject;
        root=Cover(canvas(),"Aura.Journey",true);
        var group=root.gameObject.AddComponent<CanvasGroup>();
        group.alpha=0;group.blocksRaycasts=group.interactable=false;
        mountedAt=Time.realtimeSinceStartup;presented=interactive=false;blockedBy="";
        root.GetComponent<Image>().color=new Color32(9,9,28,255);
        root.gameObject.AddComponent<HouseBookShield>();
        root.gameObject.AddComponent<RectMask2D>();
        introTime=0;
        try{sounds=new JourneyAudio(catalog,root,log);}
        catch(Exception e){log("[World] Audio unavailable "+e.GetBaseException());}
    }
    private void Sync(TravelFrame next)
    {
        var old=current;
        var self=next.Find(link.Local);
        if(self==null)return;
        bool fresh=old==null||old.Session!=next.Session;
        if(fresh||next.Round==0)enterAt=-50;
        else if(old!.Round==0&&next.Round==1)enterAt=Time.unscaledTime;
        if(fresh||old?.Running!=next.Running||old?.Round!=next.Round)
        {
            if(next.Running)launches=new TravelLaunches();
            playedSlots=0;
        }
        if(fresh||self.Selected)selectionDeadline=0;
        // A waiting guest may be browsing portraits while the party plays a turn.
        if(!fresh&&!self.Selected&&screen==Page.Role&&carousel!=null){current=next;return;}
        bool draining=screen==Page.Exit&&walk.Pending;
        bool missed=doorStage>=0&&!fresh&&old!.Site==next.Site&&old.Find(link.Local)?.Room==self.Room&&next.Stage!=doorStage;
        if(missed)doorStage=-1;
        if(fresh){Mount();site="";}
        bool moved=fresh||old!.Site!=next.Site||old.Find(link.Local)?.Room!=self.Room||
            old.Round!=next.Round||old.Target!=next.Target||old.Running!=next.Running;
        if(moved)
        {
            if(next.Target!=""&&bookOpen)guardConsentUntil=Time.unscaledTime+.45f;
            hitAt=mirrorAt=-50;lastEnemyPose=null;hostEcho=false;releasedPoses.Clear();reactions.Clear();ResetTravel();bookOpen=false;
            if(fresh||old!.Site!=next.Site)site=next.Site==""?next.Next(Definition)?.Id??old?.Site??"":next.Site;
        }
        else walk.Confirm(next,self);
        dirty|=moved||old!.Resuming!=next.Resuming||old.Blocked!=next.Blocked||old.Held!=next.Held||old.Leaf!=next.Leaf||old.Closed!=next.Closed||old.Shop!=next.Shop||
            !old.Chorus.SequenceEqual(next.Chorus)||old.Stage!=next.Stage||old.Outcome!=next.Outcome||old.Members.Count!=next.Members.Count||
            next.Members.Any(m=>old.Find(m.Id) is not {} p||p.Ready!=m.Ready||p.Selected!=m.Selected||p.Played!=m.Played||
                p.Room!=m.Room||p.Waiting!=m.Waiting||p.Slot!=m.Slot||m.Id==link.Local&&!p.Cards.SequenceEqual(m.Cards));
        if(Host&&flushFailed&&link.Party is {Blocked:false,Dirty:false}){flushFailed=false;dirty=true;}
        if(next.Running)clockAt=Time.unscaledTime;
        current=next;
        if(fresh)sounds?.Play(WorldCue.Bell,.45f);
        else
        {
            var before=old!.Find(link.Local);
            if(old.Site!=next.Site||before?.Room!=self.Room)sounds?.Play(WorldCue.Gate,.42f,1.25f);
            if(old.Leaf!=next.Leaf&&next.Leaf!="")sounds?.Play(WorldCue.Chime,.48f,.82f);
            if(!old.Running&&next.Running)sounds?.Play(WorldCue.Gate,.42f,1.12f);
            if(next.Running&&!next.Held&&old.Round==next.Round)
            {
                int threshold=Definition.Magic.ExecutionMs*49/100;
                if(old.Elapsed<threshold&&next.Elapsed>=threshold&&next.Elapsed<threshold+480&&
                    !WorldChorus.Score(Definition.Magic,next.Chorus,next.Leaf,next.Burn).StopsCounter(next.Enemy))
                    sounds?.Play(WorldCue.Charge,.57f,TravelWorldView.MirrorAttack.ChargePitch(WorldChorus.Band(next.Round)));
                if(!Host&&self.Slot>=0&&next.Members.Any(m=>m.Claimant==self.Slot)&&
                    (before==null||before.Slot<0||!old.Members.Any(m=>m.Claimant==before.Slot)))
                    sounds?.Play(WorldCue.Chime,.45f,1.18f);
            }
            if(next.Outcome=="explore"&&old.Stage!=next.Stage&&next.Visited.Length>old.Visited.Length)
            {
                mirrorAt=Time.unscaledTime;
                sounds?.Play(WorldCue.Charge,.54f,1.29f);
            }
            if(next.Wins!=old.Wins||!old.Shop&&next.Shop||next.Visited.Length>old.Visited.Length&&next.Site==old.Site)
                sounds?.Play(WorldCue.Bell,.66f,next.Wins!=old.Wins?.94f:1.28f);
            if(self.Played&&before?.Played==false||self.Slot!=before?.Slot&&self.Played&&!next.Running)
                sounds?.Play(WorldCue.Page,.36f,1.3f);
        }
        if(draining&&!walk.Pending)dirty=true;
        var pageForMember=self.Selected?Page.Play:Page.Role;
        if((fresh||screen!=Page.Exit)&&screen!=pageForMember)Go(pageForMember);
        if(!fresh&&old!.Running&&!next.Running&&(next.Round>old.Round||next.Outcome is "victory" or "defeat"))
        {
            hitAt=Time.unscaledTime;
            lastEnemyPose=view?.MirrorPose;
            var sequence=WorldChorus.Score(Definition.Magic,old.Chorus,old.Leaf,old.Burn);
            WorldArt? finisher=null;
            foreach(var art in sequence.Effects)
                if(art!=WorldArt.Mend&&art!=WorldArt.Ward)finisher=art;
            // Only the host verdict can authorize the counter. An echo may have
            // finished the mirror after its attack was already telegraphed.
            var reply=next.Outcome=="victory"||sequence.StopsCounter(old.Enemy)?default:Pattern(old.Round,sequence);
            lastBlow=new TravelWorldView.Blow(finisher,sequence.Shatter,launches.FromRight,reply);
            reply.Sound(view?.Sound);
            if(next.Outcome=="victory"||next.Round>0&&old.Enemy>next.Enemy)
                sounds?.Play(WorldCue.Strike,.73f,lastBlow.Pitch,.31f);
            else if(!sequence.StopsCounter(old.Enemy))
                sounds?.Play(WorldCue.Strike,.43f,1.08f);
            releasedPoses.Clear();
            foreach(var member in next.Members)reactions[member.Id]=(member.Reaction,member.EchoSource);
            if(next.Members.Any(m=>m.EchoSource>=0))sounds?.Play(WorldCue.Bell,.28f,1.52f);
            if(view!=null&&view.Root!=null&&!bookOpen)
                foreach(var pair in view.Walkers)
                    if(pair.Value.GestureFrame>=1&&old.Find(pair.Key) is {Played:true,Health:>0})
                        releasedPoses[pair.Key]=(pair.Value.GestureFrame,pair.Value.Casting,pair.Value.CastLeft);
            loss=old.Find(link.Local) is {Waiting:false,Health:>0,Played:true} priorHero?priorHero.Health-self.Health:0;
            // A copied Nova has no cost. If the mirror also hit us the number is
            // the combined change in HP, so keep the ordinary damage treatment.
            costSpell=loss>0&&self.Reaction is WorldReaction.None or WorldReaction.Guard or WorldReaction.Heal&&
                old.Find(link.Local) is {Played:true} caster&&Definition.Magic.Spell(caster.Move)?.Effect==WorldArt.Nova?
                caster.Move:"";
            dealt=next.Round>0?old.Enemy-next.Enemy:0;
        }
        if(!fresh&&old!.Stage!=next.Stage&&next.Outcome is "victory" or "retreat" or "defeat" or "explore" or "rest"&&
            (old.Outcome!=next.Outcome||old.Hour!=next.Hour))
            Notify(next.Outcome switch{
                "victory" when old.Find(link.Local)?.Waiting==true=>L("试炼结束，已归队","試煉結束，已歸隊","Trial over · rejoined party","試練終了・合流しました"),
                "victory" when old.Wins==0=>T(Definition.Trial.FirstWin),
                "victory"=>L("试炼完成，获得历练","試煉完成，獲得歷練","Trial won · experience gained","試練突破・経験獲得"),
                "retreat"=>L("队伍撤离，未获得奖励","隊伍撤離，未獲得獎勵","Withdrew without rewards","撤退・報酬なし"),
                "defeat" when next.IsClosed(Definition,WorldSiteKind.Town)=>L("全队倒下，圣都已关闭。可在世界地图扎营。","全隊倒下，聖都已關閉。可在世界地圖紮營。",
                    "Defeated. The city is closed. Camp on the map.","全滅。街は閉鎖中。地図から野営できます。"),
                "defeat"=>L("全队倒下，未获得历练。可回圣都休息。","全隊倒下，未獲得歷練。可回聖都休息。",
                    "Defeated. No EXP gained. Rest in town.","全滅・経験なし。街で休めます。"),
                "explore"=>T(Definition.Relay.Result),
                _=>L("新的一天，全队恢复","新的一天，全隊恢復","A new day · party restored","新しい朝・全員回復")},next.Outcome=="explore"?1.14f:next.Outcome is "victory" or "defeat"?.60f:0);
        if(missed)Problem("sync");
    }
    private void Go(Page p)
    {
        screen=p;dirty=true;
        if(p==Page.Exit){CancelApproach();SendPosition(true);}
    }
    private void SendPosition(bool final)
    {
        if(current!=null&&walk.Pending&&walk.TrySend(Frame,Me,Time.unscaledTime,final) is {} command)
            link.Submit(command);
    }
    private void Run(string action,string destinationId="",int index=0)
    {
        if(current==null)return;
        if(action=="room"&&!Host)
        {
            if(doorStage>=0)return;
            doorStage=Frame.Stage;doorUntil=Time.unscaledTime+4;
        }
        if(!link.Submit(Frame.Order(link.Local,action,destinationId,index)))
        {
            if(action=="room")doorStage=-1;
            Problem("sync");
        }
    }
    private void Guard(Action act)
    {
        if(Open&&!ProfileMatches()){Close(false);return;}
        try{act();}
        catch(Exception ex){log("[World] "+ex.GetBaseException());Problem("save");}
    }
    internal void Tick(bool available)
    {
        if(disposed)return;
        if(!Enabled)
        {
            if(Open)Close(false);
            if(gate!=null)gate.Retire();
            gate=null;return;
        }
        try
        {
            if(Open&&(!ProfileMatches()||link.Switching||Host&&GameApp.Instance?.IsHouseOpen!=true))
            {Close(false);return;}
            link.Tick();Entry();
            if(!Open)return;
            string blocker=available?BlockedBy():"choice-or-overlay";
            if(blockedBy!=blocker){blockedBy=blocker;EntryLog(blocker==""?"resumed":"blocked",blocker);}
            interactive=blocker=="";
            sounds?.Tick(interactive,!interactive||bookOpen?.07f:current==null?.24f:Me.Room!=""?.12f:Frame.Round>0?.26f:.42f);
            var cg=root!.GetComponent<CanvasGroup>();
            if(!interactive)
            {
                cg.blocksRaycasts=cg.interactable=false;
                cg.alpha=presented&&blocker=="focus"?1:0;
                if(!presented&&current==null&&Time.realtimeSinceStartup-mountedAt>=8)
                {
                    Diag.For(log,"journey.entry-timeout")?.Write(("reason",blocker),("page",screen));
                    Close(false);return;
                }
            }
            if(Host&&!link.Party!.Blocked&&link.Party.Dirty&&Time.unscaledTime>=nextSave)
            {
                nextSave=Time.unscaledTime+3;
                Guard(()=>{
                    link.Party.Flush();
                    if(flushFailed&&screen==Page.Exit)dirty=true;
                    flushFailed=false;
                });
            }
            if(screen==Page.Exit)SendPosition(true);
            if(Host&&current?.Running==true&&(!interactive||bookOpen||confirmingRetreat||screen!=Page.Play))
                Guard(()=>link.Advance(0,true));
            if(doorStage>=0&&Time.unscaledTime>=doorUntil){doorStage=-1;Problem("sync");}
            if(!interactive){CancelApproach();return;}
            ReadDevice();
            if(lostActionHeld&&!SubmitHeld())lostActionHeld=false;
            if(dirty)Draw();
            if(view==null||view.Root==null)return;
            if(!presented)
            {
                presented=true;EntryLog("first-frame");
                if(screen==Page.Prologue)sounds?.Play(WorldCue.Gate,.65f,.79f);
            }
            if(!cg.interactable){cg.blocksRaycasts=cg.interactable=true;cg.alpha=1;}
            float scale=Mathf.Min(root.rect.width/1920,root.rect.height/1080);
            if(scale>0)view.Root.localScale=new Vector3(scale,scale,1);
            if(screen==Page.Prologue)
            {
                introTime+=Mathf.Min(.075f,Time.unscaledDeltaTime);
                float t=Mathf.Clamp01(introTime/4.6f);
                view.GateTime(introTime,t);
                if(t>.21f&&!bell){bell=true;sounds?.Play(WorldCue.Bell,.51f,.94f);}
                if(t>=1)Go(Page.Role);
            }
            else if(screen==Page.Role)Browse();
            if(screen==Page.Play)
            {
                if(!bookOpen&&mirrorAt>=0)
                {
                    float age=Time.unscaledTime-mirrorAt;
                    view.Illuminate(age);
                    if(age>=TravelWorldView.AlignmentDuration)mirrorAt=-50;
                }
                if(!bookOpen&&hitAt>=0&&Frame.Round==0)
                {
                    float age=Time.unscaledTime-hitAt;
                    view.Settle(age);
                    if(age>=1.45f)hitAt=-50;
                }
                Motion();
                if(Host&&current?.Running==true&&!bookOpen&&!confirmingRetreat&&screen==Page.Play)
                    Guard(()=>link.Advance(Frame.Held?0:Time.unscaledDeltaTime,false));
            }
            if(notification!=null)
            {
                if(Time.unscaledTime>notifyUntil){Retire(notification.transform);notification=null;}
                else
                {
                    notification.transform.SetAsLastSibling();
                    TravelWorldView.NoticeTime(notification,3.6f+Time.unscaledTime-notifyUntil,scale);
                }
            }
        }
        catch(Exception e)
        {
            log("[World] Display "+e.GetBaseException());
            if(root!=null&&error=="display"){Close(false);return;}
            if(root!=null){var group=root.GetComponent<CanvasGroup>();group.alpha=0;group.blocksRaycasts=group.interactable=false;interactive=false;}
            error="display";dirty=true;
        }
    }
    private void Draw()
    {
        shown.Clear();
        try{DrawPage();}
        finally
        {
            foreach(var key in images.Keys.Where(k=>!shown.Contains(k)).ToArray())
            {images[key].Dispose();images.Remove(key);}
        }
    }
    private void DrawPage()
    {
        string focus="";
        if(screen==Page.Play&&JourneyFocus.Retain(drawnFrame,current)&&view!=null&&EventSystem.current?.currentSelectedGameObject is {} selected&&
            selected.transform.IsChildOf(view.Root)&&selected.name.StartsWith("WorldAction.",StringComparison.Ordinal))
            focus=selected.name;
        // A guest can retract readiness just as the host submits Depart. The only
        // remaining focused control would interpret that same input as Cancel.
        if(focus=="WorldAction.Depart"&&screen==Page.Play&&Frame.Target!=""&&!Frame.AllReady)
            guardCancelUntil=Time.unscaledTime+.45f;
        var street=screen==Page.Play&&!bookOpen&&JourneyFocus.SameStreet(drawnFrame,current,link.Local)?view:null;
        drawnFrame=screen==Page.Play?current:null;
        dirty=false;carousel=null;hints.Clear();
        if(view!=null)Retire(view.Root);
        var content=Box(root!,"World",0,0,1920,1080);
        view=new TravelWorldView(content,house.HouseFont??TMP_Settings.defaultFontAsset){MotionOwnsAxis=MotionOwnsAxis};
        if(error=="display")
        {
            var p=view.Plate(content,0,0,920,370);
            view.Text(p,L("场景暂时无法显示。已保存的进度会保留。","場景暫時無法顯示。已儲存的進度會保留。",
                "Scene unavailable. Saved progress is safe.","表示できません。保存済みの進行は保持されます。"),0,57,828,145,35);
            view.Choice(p,BackLabel,0,-97,310,75,()=>Close(true));return;
        }
        view.Vesper(Layer);
        if(screen==Page.Play&&Definition.Gallery.Controls is {Length:>0} ornaments)
        {
            try
            {
                if(!view.BindControls(Art(ornaments)))throw new InvalidOperationException("Unexpected journey control atlas size");
                controlArtWarning=false;
            }
            catch(Exception e)
            {
                // A missing decorative layer cannot prevent resuming play or reaching the exit.
                if(!controlArtWarning)log("[World] Controls fallback "+e.GetBaseException());
                controlArtWarning=true;
            }
        }
        view.LiveCues=false;
        if(current?.Running==true)view.Launches=launches;
        view.ClaimRelease=ClaimRelease;
        view.Sound=(cue,gain,pitch,pan)=>sounds?.Play(cue,gain,pitch,pan);
        if(screen==Page.Play){DrawWorld(street);view.KeyboardShortcuts(!gamepadHints);}
        else if(screen==Page.Exit)ExitDialog();
        else if(screen==Page.Save)WorldSaveDialog();
        else DrawSetup();
        if(EventSystem.current!=null)
        {
            EventSystem.current.SetSelectedGameObject(null);
            var next=view.RestoreFocus(focus,out bool replaced);
            if(replaced&&screen==Page.Play)
            {
                lostActionFrame=Time.frameCount;
                lostActionHeld=SubmitHeld();
            }
            if(screen==Page.Play&&(lostActionHeld||lostActionFrame==Time.frameCount))
                view.SuppressSubmit=()=>lostActionHeld||lostActionFrame==Time.frameCount;
            if(next!=null)next.Select();
            else if(Gamepad.current!=null&&view.Buttons.Count!=0)view.Buttons[0].Select();
        }
    }
    private Button Key(Transform parent,string label,float x,float y,float w,Action? callback,bool selected=false,string focus="")
    {
        var b=view.Choice(parent,label,x,y,w,72,callback==null?null:OnPage(callback),selected);
        if(focus!="")b.name="WorldAction."+focus;
        return b;
    }
    private void Notify(string text,float delay=0)
    {
        if(!Open)return;
        if(notification!=null)Retire(notification.transform);
        notification=TravelWorldView.Notice(root!,house.HouseFont??TMP_Settings.defaultFontAsset,text);
        notifyUntil=Time.unscaledTime+3.6f+delay;
    }
    private void Problem(string reason)
    {
        if(selectionDeadline>0&&reason is "sync" or "save")
        {
            selectionDeadline=0;carousel?.Waiting("");
        }
        Notify(reason switch{
            "starting"=>L("正在建立好友房间…","正在建立好友房間…","Opening friends lobby…","ロビーを作成中…"),
            "offline"=>L("请检查 Steam 连接与好友界面","請檢查 Steam 連線與好友介面","Check Steam connection and overlay","Steam 接続とオーバーレイを確認"),
            "occupied"=>L("请先退出原有房间","請先退出原有房間","Leave the current lobby first","先にロビーを退出してください"),
            "access"=>L("没有存档目录的读写权限。请检查权限后重试。","沒有存檔目錄的讀寫權限。","Check save folder permissions and retry.","保存先へのアクセス権を確認してください。"),
            "damaged"=>L("进度和备份均无法读取，已保留原文件。","進度和備份均無法讀取，已保留原檔。","Save and backup unreadable. Files kept.","セーブと予備を読めません。ファイルは保持されます。"),
            "path"=>L("存档目录无法访问，请检查游戏安装路径。","存檔目錄無法存取，請檢查安裝路徑。","Check the game installation path.","ゲームのインストール先を確認してください。"),
            "sync"=>L("队伍状态已变化，请重试","隊伍狀態已變化，請重試","Party changed. Try again.","隊の状態が変わりました。再試行してください。"),
            _=>L("存档读写失败，原进度保留。请重试。","存檔讀寫失敗，原進度保留。請重試。",
                "Save unavailable. Previous progress retained. Retry.","保存に失敗しました。元のデータは保持されています。")});
    }
    internal void Back()
    {
        if(!Open||!interactive||!CanInteract())return;
        Guard(()=>{
            if(error!=""){Close(true);return;}
            if(confirmingRetreat){confirmingRetreat=false;dirty=true;return;}
            if(screen==Page.Play&&bookOpen){ShutBook();return;}
            if(screen==Page.Play&&Frame.Target!=""&&Host){Run("cancel");return;}
            if(screen==Page.Play&&(destination.HasValue||approach!=""||Time.unscaledTime<guideUntil)){CancelApproach();return;}
            if(screen==Page.Play&&Frame.Target==""){OpenBook(0);return;}
            if(screen==Page.Prologue)Go(Page.Role);
            else if(screen==Page.Save){savePrompt=null;Go(Page.Role);}
            else if(screen==Page.Exit)Go(Me.Selected?Page.Play:Page.Role);
            else if(current!=null)Go(Page.Exit);
            else Close(true);
        });
    }
    private void Close(bool explicitExit,bool discardUnsaved=false)
    {
        if(explicitExit&&!discardUnsaved)
        {
            SendPosition(true);
            if(walk.Pending){Go(Page.Exit);return;}
            try{link.Party?.Flush();}
            catch(Exception ex)
            {
                log("[World] Exit "+ex.GetBaseException());flushFailed=true;error="";Go(Page.Exit);return;
            }
        }
        else if(!discardUnsaved)Flush();
        bool restoreFocus=Open&&interactive&&CanInteract();
        if(restoreFocus&&explicitExit&&gate!=null&&gate.KeyboardActivation&&prior==gate.gameObject)
            returnGate=(gate,profile);
        if(Open)EntryLog("closed",blockedBy);
        bool guest=current!=null&&!Host;
        link.Leave();
        sounds?.Dispose();sounds=null;
        Retire(root);root=null;carousel=null;notification=null;selectionDeadline=0;hints.Clear();
        foreach(var lease in images.Values)lease.Dispose();
        images.Clear();shown.Clear();drawnFrame=current=null;site="";error="";dirty=false;
        lostActionFrame=-1;lostActionHeld=controlArtWarning=false;
        bookOpen=false;profile="";flushFailed=interactive=false;releasedPoses.Clear();reactions.Clear();ResetTravel();
        savePrompt=null;presented=false;
        if(restoreFocus&&EventSystem.current!=null)EventSystem.current.SetSelectedGameObject(prior!=null&&prior.activeInHierarchy?prior:null);
        prior=null;
        if(guest&&explicitExit&&!link.Switching&&GameApp.Instance!=null&&!GameApp.Instance.IsHouseOpen)GameApp.Instance.StartHouse();
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;Application.quitting-=Flush;Close(false);link.Dispose();
        if(catalog.RequestSave==RequestWorldSave)catalog.RequestSave=null;
        if(gate!=null)gate.Retire();
    }
}
