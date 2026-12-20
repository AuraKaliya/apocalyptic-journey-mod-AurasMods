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
        Page returnPage;
        string Who(int id)=>id==RunNow.Self?"青禾":id==0?"千羽":Character(id).who;
        bool Watching=>page==Page.Replay&&replay>=0;
        void SelectRun(int i)
        {
            run=i;hero=RunNow.Self>=0?RunNow.Self:RunNow.member.First();filter=0;role=false;metric=0;scope=-1;
            replay=-1;history.Clear();journalPos=1;
        }
        void Save()
        {
            var focus=EventSystem.current?.currentSelectedGameObject;
            var oldPage=page;
            var source=returnPage;
            int id=hero,b=scope,f=filter,k=replay,sort=metric;
            bool group=role,inspect=review;
            float position=clock,rate=speed;
            float saved=oldPage==Page.Adventure&&Find(archive,"Events").gameObject.activeInHierarchy?
                Find(archive,"Events").GetComponent<ScrollRect>().verticalNormalizedPosition:journalPos;
            history.Push(()=>{
                page=oldPage;returnPage=source;hero=id;scope=b;filter=f;replay=k;metric=sort;role=group;journalPos=saved;
                clock=position;review=inspect;hidden=false;speed=rate;
                Paint();if(focus)Focus(focus.transform);
            });
        }
        void Back()
        {
            if(dialog.gameObject.activeSelf){Dismiss();return;}
            if(Watching&&review){Review(false);return;}
            Leave();
        }
        void Leave()
        {
            playing=false;
            if(history.Count>0){history.Pop()();return;}
            if(Watching){page=Page.Adventure;Paint();return;}
            window.gameObject.SetActive(false);
        }
        void Tab(Page dest)
        {
            if(dest==Page.Replay)
            {
                int i=scope>=0&&RunNow.battles[scope].watch?scope:Array.FindLastIndex(RunNow.battles,b=>b.watch);
                if(i>=0){PlayBattle(i,0);return;}
                replay=-1;
            }
            history.Clear();page=dest;Paint();
        }
        void OpenStats(int index)
        {
            if(page!=Page.Dpt)Save();
            scope=index;page=Page.Dpt;Paint();
        }
        void OpenJournal()
        {
            Save();page=Page.Adventure;filter=0;journalPos=1;Paint();
        }
        void Paint()
        {
            playing=false;
            dialog.gameObject.SetActive(false);
            window.gameObject.SetActive(true);
            screen.gameObject.SetActive(Watching);
            journal.gameObject.SetActive(!Watching);
            if(Watching){LoadField();PaintFilm();return;}
            var r=RunNow;bool list=page==Page.Adventure;
            var header=Find(journal,"Header");
            Visible(header,"Back",history.Count>0);Visible(header,"Crest",history.Count==0);
            for(int i=0;i<3;i++)Selected(header,"Tab"+i,i==(int)page);
            Write(header,"Adventure/Label",list?(r.fav?"★   已收藏":"☆   收藏"):$"普通冒险　│　{r.date}  {r.time}   ﹀");
            Click(header,"Adventure",list?ToggleFavorite:ChooseRun);
            bool blank=!list&&(page==Page.Replay||r.battles.Length==0);
            Visible(journal,"Dpt",!list&&!blank);Visible(journal,"Adventure",list);Visible(journal,"Empty",blank);
            if(list)ShowJournal();
            else if(blank)
            {
                bool none=r.battles.Length==0;
                Write(journal,"Empty/Headline",r.Self<0?"缺少本人视角的回放":none?"这次冒险还没有战斗":"本局没有可播放的战斗");
                Write(journal,"Empty/Message",r.Self<0?"请选择由本人记录的冒险。":none?"可到场次信息查看历程，或切换冒险。":"本局保留了战斗统计和冒险历程。");
            }
            else ShowDpt();
        }
        void Dismiss()
        {
            dialog.gameObject.SetActive(false);
            Focus(modalFocus);
        }
        void Choose(string title,IEnumerable<(string text,Action click)> options)
        {
            if(Watching){playing=false;hidden=false;Tools();}
            if(!dialog.gameObject.activeSelf)modalFocus=EventSystem.current?.currentSelectedGameObject?.transform;
            var rows=options.ToArray();
            if(rows.Length>10)throw new InvalidDataException("Too many sample actions");
            var panel=Find(dialog,"Panel");
            Write(panel,"Heading/Label",title);
            Width(Find(panel,"Heading/Label"),524);
            Visible(panel,"Heading/Rule",false);
            var scroll=Find(panel,"Choices").GetComponent<ScrollRect>();
            for(int i=0;i<10;i++)
            {
                string id="Row"+i;
                Visible(scroll.content,id,i<rows.Length);
                if(i>=rows.Length)continue;
                var row=rows[i];
                Write(scroll.content,id+"/Label",row.text);
                Click(scroll.content,id,()=>{Dismiss();row.click?.Invoke();});
            }
            int h=Math.Max(90,Math.Min(510,rows.Length*72));
            Size(panel,660,h+114);Move(panel,470,(786-h)/2);
            Size((RectTransform)scroll.transform,588,h);Size(Find(panel,"ChoicesTrack"),6,h);
            scroll.content.sizeDelta=new Vector2(0,72*rows.Length);
            dialog.gameObject.SetActive(true);
            scroll.StopMovement();scroll.verticalNormalizedPosition=1;
            Focus(Find(panel,"Close"));
        }
        void ChooseRun()=>Choose("切换冒险",data.runs.Select((r,i)=>(
            $"{r.date}  {r.time}　{(r.Self<0?"冒险记录":Character(r.Self).role)}　·　第 {r.stage} 层　·　{r.battles.Length} 场战斗",
            (Action)(()=>{
                SelectRun(i);favorites=false;
                if(page==Page.Replay){page=Page.Adventure;Paint();Tab(Page.Replay);}
                else Paint();
            }))));
        void ChooseBattle()
        {
            var options=new List<(string,Action)>();
            foreach(var b in RunNow.battles.Where(x=>x.watch))
            {
                int i=Array.IndexOf(RunNow.battles,b);
                options.Add(($"第 {i+1} 战　{b.foe}　·　{b.Turns} 回合　·　{Timecode(b.End)}",()=>PlayBattle(i,0)));
            }
            options.Add(("切换冒险",ChooseRun));
            Choose("本局回放",options);
        }
        int BattleOf(Hit hit)=>Array.FindIndex(RunNow.battles,b=>b.events.Contains(hit));
        void Locate(Hit hit)
        {
            int i=BattleOf(hit);
            if(RunNow.battles[i].watch)PlayBattle(i,hit.sec);
            else Choose("命中详情",new (string,Action)[]{
                ($"{Who(hit.hero)} · {hit.card}　生命伤害 {hit.life}　破盾伤害 {hit.shield}",null),
                ("本场仅有统计　·　查看本战统计",()=>OpenStats(i))});
        }
        void InspectHits(string title,IEnumerable<Hit> hits)
        {
            var choices=hits.OrderByDescending(x=>x.Amount).Select(x=>(
                $"第 {BattleOf(x)+1} 战　·　第 {x.round} 回合　 {x.card}　 {Num(x.Amount)}", (Action)(()=>Locate(x)))).ToList();
            if(choices.Count==0)choices.Add(("这一回合没有造成伤害",null));
            Choose(title,choices);
        }
    }
}
#endif
