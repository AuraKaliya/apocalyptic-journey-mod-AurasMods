#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Preview
{
    public sealed partial class BattleRecordsPreview
    {
        int castingSlot;
        bool playing,review,hidden;
        float clock,speed=1,activity;
        Vector3 mouse;
        RectTransform playback=>Find(screen,"Playback");
        RectTransform roundLog=>Find(screen,"Review");
        RectTransform field=>Find(screen,"Field");
        RectTransform hand=>Find(screen,"Hand");
        Slider slider;
        Hit current;
        int Round=>current?.round??1;
        bool Finished=>clock>=Film.End;
        void ConfigurePlayer()
        {
            screen.GetComponent<Button>().onClick.AddListener(()=>{if(hidden)Reveal();else Toggle();});
            Click(screen,"Menu/Battle",ChooseBattle);
            Click(screen,"Menu/Back",Leave);
            Click(screen,"Reveal",Reveal);
            Click(playback,"Play",Toggle);
            Click(playback,"Previous",()=>Step(-1));
            Click(playback,"Next",()=>Step(1));
            Click(playback,"Peak",()=>PauseAt(Film.Peak.sec));
            Click(playback,"Hide",Hide);
            Click(playback,"Review",()=>Review(!review));
            Click(playback,"Speed",()=>{speed=speed==2?.5f:speed+.5f;Reveal();});
            Click(roundLog,"Collapse",()=>Review(false));
            Click(roundLog,"Stats",()=>OpenStats(replay));
            slider=Find(playback,"Time").GetComponent<Slider>();
            slider.onValueChanged.AddListener(t=>{activity=Time.unscaledTime;Seek(t);});
            Show(playback,"Fade",MaskArt("Panel"));Show(playback,"Time/Knob",MaskArt("Circle"));
            Show(roundLog,"Fade",MaskArt("Panel"));Show(screen,"Cast/Backdrop",MaskArt("Ribbon"));
        }
        void PlayBattle(int index,float position)
        {
            if(RunNow.Self<0||!RunNow.battles[index].watch)
            {
                replay=-1;page=Page.Replay;Paint();return;
            }
            if(!Watching){Save();returnPage=page;}
            replay=index;clock=position;playing=false;review=false;hidden=false;speed=1;
            page=Page.Replay;Paint();Focus(Find(playback,"Play"));
        }
        void LoadControls()
        {
            var b=Film;
            Write(screen,"Menu/Battle/Label",$"第 {replay+1} 战　{b.foe}　﹀");
            Write(screen,"Menu/Back/Label",returnPage==Page.Adventure?"返回场次":"返回统计");
            slider.SetValueWithoutNotify(0);slider.maxValue=b.End;
            int peak=b.Peak.sec;
            float mark=47+1506f*peak/b.End;
            for(int i=0;i<5;i++)
            {
                string id="Turn"+i;
                Visible(playback,id,i<b.Turns);
                if(i>=b.Turns)continue;
                int sec=i==0?0:b.events.First(x=>x.round==i+1).sec;
                float x=47+1506f*sec/b.End;
                Move(Find(playback,id),i==0?37:x-42,17);
                Move(Find(playback,id+"/Tick"),i==0?10:41,35);
                Click(playback,id,()=>PauseAt(sec));
                if(sec==peak)mark+=49;
            }
            Move(Find(playback,"Marker"),mark-8,23);
            activity=Time.unscaledTime;mouse=Input.mousePosition;
        }
        void Review(bool on)
        {
            playing=false;hidden=false;review=on;PaintFilm();
        }
        void Reveal()
        {
            hidden=false;activity=Time.unscaledTime;Tools();
        }
        void Hide()
        {
            review=false;hidden=true;Tools();
        }
        void Tools()
        {
            Visible(screen,"Menu",!hidden);Visible(screen,"Playback",!hidden);
            Visible(screen,"Reveal",hidden);Visible(screen,"Review",review);Visible(screen,"Hand",!review&&shownHand!=null);
            Write(playback,"Play/Label",playing?"Ⅱ":Finished?"↻":"▶");
            Write(playback,"Speed/Label",speed.ToString("0.#")+" ×");
            Write(playback,"Review/Label",review?"收起记录":"回合记录");
            for(int i=0;i<5;i++)Visible(field,(i==4?"Enemy":"Ally"+i)+"/Buffs",!review);
            Move(hand,0,hidden?712:615);
            Move(Find(hand,"Energy"),37,hidden?-12:23);
            var scale=hidden?1f:.88f;
            var cards=hand.Cast<Transform>().Where(t=>t.name.StartsWith("Card")&&t.gameObject.activeSelf).ToList();
            for(int i=0;i<cards.Count;i++)
            {
                var slot=(RectTransform)cards[i];
                float offset=i-(cards.Count-1)*.5f;
                bool selected=slot.name=="Card"+castingSlot;
                slot.localScale=Vector3.one*scale;
                Move(slot,800+(offset*195-83.5f)*scale,selected?5:23+Mathf.Abs(offset)*3);
                slot.localEulerAngles=Vector3.forward*(selected?0:-offset*1.35f);
            }
        }
        void Toggle()
        {
            if(playing)playing=false;
            else
            {
                review=false;
                if(Finished)clock=0;
                playing=true;
            }
            hidden=false;activity=Time.unscaledTime;PaintFilm();
        }
        void Step(int dir)
        {
            var jumps=Film.events;
            PauseAt(dir<0?jumps.LastOrDefault(t=>t.sec<clock-.01f)?.sec??0:
                jumps.FirstOrDefault(t=>t.sec>clock+.01f)?.sec??Film.End);
        }
        void PauseAt(float value)
        {
            playing=false;hidden=false;clock=value;PaintFilm();
        }
        void Seek(float t)
        {
            bool end=Finished;
            clock=Mathf.Clamp(t,0,Film.End);
            if(Finished){playing=false;hidden=false;}
            var hit=Film.events.LastOrDefault(x=>x.sec<=clock);
            if(hit!=current||end!=Finished||HandAt(hit?.round??1)!=shownHand)PaintFilm();
            else Tick();
        }
        void Update()
        {
            if(!Application.isPlaying||!window)return;
            if(!window.gameObject.activeSelf)
            {
                if(Input.GetKeyDown(KeyCode.Escape))Paint();
                return;
            }
            if(Input.GetKeyDown(KeyCode.Escape)){Back();return;}
            if(!Watching||dialog.gameObject.activeSelf)return;
            if(Input.mousePosition!=mouse)
            {
                mouse=Input.mousePosition;activity=Time.unscaledTime;
                if(hidden)Reveal();
            }
            if(Input.GetKeyDown(KeyCode.Space))Toggle();
            else if(Input.GetKeyDown(KeyCode.LeftArrow))Step(-1);
            else if(Input.GetKeyDown(KeyCode.RightArrow))Step(1);
            else if(Input.GetKeyDown(KeyCode.H)){if(hidden)Reveal();else Hide();}
            if(!playing)return;
            if(!hidden&&Time.unscaledTime-activity>2.25f&&!Input.GetMouseButton(0))Hide();
            Seek(clock+Time.unscaledDeltaTime*speed);
        }
        void OnApplicationFocus(bool active)
        {
            if(!active&&playing&&window&&Watching){playing=false;Reveal();}
        }
        // A teammate contributes a public effect, never a card face, cost or hand action.
        string Effect(Hit hit)=>hit.hero==RunNow.Self?hit.card:
            hit.life==0?"削减护盾":hit.shield==0?"造成伤害":"伤害与破盾";
        Sprite EffectIcon(Hit hit)=>Asset(hit.hero==RunNow.Self?"Icon/Card/"+hit.card:
            "Images/Avatar/"+Character(hit.hero).role);
        void PaintFilm()
        {
            var b=Film;current=b.events.LastOrDefault(e=>e.sec<=clock);
            var after=b.events.Where(x=>x.sec>clock).ToArray();
            int hp=after.Sum(x=>x.life),guard=after.Where(x=>x.round==Round).Sum(x=>x.shield);
            Write(screen,"Round",Finished?"战斗胜利":$"—  第 {Round} 回合  —");
            Write(screen,"Cast/Name",Finished?b.foe:current==null?"":Who(current.hero)+"　"+Effect(current));
            Show(screen,"Cast/Icon",!Finished&&current!=null?EffectIcon(current):null);
            Write(screen,"Hit/Amount",current==null?"":"−"+Num(current.Amount));
            Visible(screen,"Hit/Peak",current==b.Peak);
            for(int i=0;i<b.Turns;i++)Write(playback,$"Turn{i}/Label",$"第 {i+1} 回合",i+1==Round?Gold:Muted);
            DrawParty(hp,guard);DrawHand();
            if(review)
            {
                var moves=b.events.Where(x=>x.round==Round&&x.sec<=clock).ToArray();
                Write(roundLog,"Title/Label",$"第 {Round} 回合");
                for(int i=0;i<5;i++)
                {
                    string id="Move"+i;Visible(roundLog,id,i<moves.Length);
                    if(i>=moves.Length)continue;
                    var x=moves[i];
                    Selected(roundLog,id,x==current);Click(roundLog,id,()=>PauseAt(x.sec));
                    Show(roundLog,id+"/Icon",EffectIcon(x));
                    Write(roundLog,id+"/Name",Effect(x));Write(roundLog,id+"/Detail",Who(x.hero)+"  ·  "+Timecode(x.sec));
                    Write(roundLog,id+"/Damage",Num(x.Amount));
                }
                Write(roundLog,"Action",current==null?"尚无已结算的行动":Who(current.hero)+"  ·  "+Effect(current));
                Write(roundLog,"Result",$"{b.foe}　　 生命　{Num(hp+(current?.life??0))} → {Num(hp)}　　 护盾　{guard+(current?.shield??0)} → {guard}");
            }
            Tools();Tick();
        }
        void Tick()
        {
            slider.SetValueWithoutNotify(clock);
            Write(playback,"Clock",Timecode(clock)+"   /   "+Timecode(Film.End));
            float dt=current==null?100:clock-current.sec;
            Visible(screen,"Cast",Finished||dt<2.55f);Visible(screen,"Hit",!Finished&&dt<1.37f);
            Move(Find(screen,"Hit"),959,184-Mathf.Min(dt,1.4f)*23);
            var fx=Find(field,"Impact");
            fx.gameObject.SetActive(dt<.75f);
            if(dt<.75f)fx.localScale=Vector3.one*(1-dt/.75f);
            Animate(dt<.88f);
        }
    }
}
#endif
