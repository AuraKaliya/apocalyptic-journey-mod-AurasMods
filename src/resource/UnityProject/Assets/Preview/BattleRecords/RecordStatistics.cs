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
        static readonly string[] Metrics={"平均 DPT","总伤害","最强一击","最高回合伤害","生命伤害","破盾伤害"};
        static decimal Average(int damage,int turns)=>Math.Round((decimal)damage/turns,1,MidpointRounding.AwayFromZero);
        void SortBy()=>Choose("排名依据",Metrics.Select((name,i)=>(name,(Action)(()=>{metric=i;ShowDpt();}))));
        void EnemyIcon(Transform p,string path,Battle battle)
        {
            var file=battle.foe.Replace(" ","")+"1";
            var image=Show(p,path,Asset($"AnimationLib/{battle.foe}/Idle/{file}"));
            var (zoom,offset)=battle.foe switch{
                "红心女仆"=>(1.41f,.18f),"方片舞者"=>(1.7f,.34f),"魔将 帕梅拉"=>(1.28f,.05f),
                "普拉提之王"=>(2.25f,-.27f),"巨大玩偶熊"=>(.86f,.06f),"腐化巨蜥"=>(.83f,.18f),_=>(1f,0f)};
            image.rectTransform.pivot=Vector2.one*.5f;
            var parent=(RectTransform)image.transform.parent;
            Move(image.rectTransform,parent.sizeDelta.x*.5f,parent.sizeDelta.y*(.5f-offset));
            float height=parent.sizeDelta.y*zoom;
            if(image.sprite)Size(image.rectTransform,height*image.sprite.rect.width/image.sprite.rect.height,height);
        }
        void ShowDpt()
        {
            var d=Find(journal,"Dpt");var all=RunNow.battles;
            var battles=scope<0?all:new[]{all[scope]};
            var hits=battles.SelectMany(b=>b.events).ToArray();
            int total=hits.Sum(x=>x.Amount),turns=battles.Sum(b=>b.Turns);
            var peak=hits.OrderByDescending(x=>x.Amount).First();
            int pos=BattleOf(peak);
            bool solo=RunNow.member.Length==1;
            Write(d,"Summary/Title0",solo?"平均 DPT":"队伍 DPT");
            Write(d,"Summary/Value0",Average(total,turns).ToString("F1"));
            Write(d,"Summary/Value1",Num(total));
            var high=Find(d,"Summary/Peak");
            Write(high,"Title",solo?"最强一击":"队伍最强一击");
            Write(high,"Name",Who(peak.hero)+"  ·  "+peak.card);
            Write(high,"Value",Num(peak.Amount));
            Write(high,"Position",$"第 {pos+1} 战　 第 {peak.round} 回合");
            Show(high,"Card",Asset("Icon/Card/"+peak.card));
            Visible(d,"Standings",!solo);Visible(d,"Scope",!solo);Visible(d,"Solo",solo);
            var area=Find(d,solo?"Solo":"Scope");
            string range=scope<0?$"单人 · {all.Length} 场战斗":$"第 {scope+1} 战 · 共 {all.Length} 战";
            Write(area,solo?"Count":"All/Count",solo?range:$"全部 {all.Length} 战");
            Selected(area,"All",scope<0);
            if(solo)
            {
                var section=area;
                Visible(area,"Fights",all.Length>3);
                Click(area,"Fights",()=>Choose("战斗范围",all.Select((b,i)=>($"第 {i+1} 战　{b.foe}　·　{b.Turns} 回合",
                    (Action)(()=>{OpenStats(i);Find(section,"Battles").GetComponent<ScrollRect>().verticalNormalizedPosition=
                        1-Mathf.Clamp01(i/(float)Math.Max(1,all.Length-3));})))));
            }
            Click(area,"All",()=>OpenStats(-1));Click(area,"Archive",OpenJournal);
            if(solo)
            {
                area=Find(area,"Battles/Viewport/Content");
                area.sizeDelta=new Vector2(0,all.Length*154-16);
                foreach(Transform row in area)row.gameObject.SetActive(false);
            }
            for(int j=0;j<(solo?all.Length:4);j++)
            {
                int i=j;string key="Battle"+i;
                if(solo&&!area.Find(key))
                {
                    var copy=Instantiate(Find(area,"Template"),area,false);
                    copy.name=key;Move(copy,0,154*i);
                    foreach(var text in copy.GetComponentsInChildren<TMP_Text>(true))
                        labels[text.transform]=text.transform.Find("PreviewText").GetComponent<Text>();
                }
                Visible(area,key,i<all.Length);
                if(i>=all.Length)continue;
                var b=all[i];var tile=Find(area,key);
                EnemyIcon(tile,"Crop/Enemy",b);
                Write(tile,"Name",b.foe);Write(tile,"Info",$"第 {i+1} 战 · {b.Turns} 回合");
                Click(area,key,()=>OpenStats(i));Selected(area,key,scope==i);
                if(!solo)continue;
                int value=b.events.Sum(x=>x.Amount);
                Write(tile,"Value0",Num(value));Write(tile,"Value1",Num(b.Peak.Amount));
                Write(tile,"Value2",Average(value,b.Turns).ToString("F1"));
            }
            var rounds=battles.SelectMany(b=>Enumerable.Range(1,b.Turns).Select(t=>(battle:b,number:t))).ToArray();
            // The selected adventure owns the denominator. One row per participant in this sample.
            int Amount(int id)=>hits.Where(x=>x.hero==id).Sum(x=>x.Amount);
            int InTurn(int id,Battle b,int turn)=>b.events.Where(x=>x.hero==id&&x.round==turn).Sum(x=>x.Amount);
            int Value(int id)
            {
                var set=hits.Where(x=>x.hero==id);
                return metric switch{
                    2=>set.Select(x=>x.Amount).DefaultIfEmpty().Max(),
                    3=>rounds.Max(t=>InTurn(id,t.battle,t.number)),
                    4=>set.Sum(x=>x.life),5=>set.Sum(x=>x.shield),_=>Amount(id)};
            }
            if(!solo)
            {
                var list=Find(d,"Standings");
                Selected(list,"Players",!role);Selected(list,"Roles",role);
                Click(list,"Players",()=>{role=false;ShowDpt();});Click(list,"Roles",()=>{role=true;ShowDpt();});
                Write(list,"Identity",role?"角色 / 玩家":"玩家 / 角色");
                Write(list,"Amount",metric==1?"平均 DPT":"总伤害");
                Write(list,"Scope",(scope<0?$"本局累计　{all.Length} 场战斗":$"第 {scope+1} 战　{battles[0].foe}")+$"　·　{turns} 回合");
                Write(list,"Sort/Label",Metrics[metric]+" ﹀");Click(list,"Sort",SortBy);
                var order=RunNow.member.OrderByDescending(Value).ToArray();
                for(int i=0;i<4;i++)
                {
                    string key="Row"+i;
                    Visible(list,key,i<order.Length);
                    if(i>=order.Length)continue;
                    int id=order[i];var r=Find(list,key);
                    var h=Character(id);int damage=Amount(id);
                    float share=damage/(float)total;
                    Selected(list,key,id==hero);Click(list,key,()=>{hero=id;ShowDpt();});
                    Avatar(r,id);
                    string tone=new[]{Gold,"C2DEFF","F1A67B","A19BBB"}[i];
                    Find(r,"Medal").GetComponent<Image>().color=Tint(tone);
                    Write(r,"Rank",(i+1).ToString(),tone);
                    string character=role?"Name":"Role";
                    Write(r,character,h.role);Width(Find(r,character),138);
                    PlayerName(r,role?"Role":"Name",id,168,138);
                    var bar=Show(r,"Fill",MaskArt("Bar"));bar.color=Tint(Hues[id]);Width(bar.rectTransform,265*share);
                    Write(r,"Share",$"{share*100:F1}%",Hues[id]);
                    var avg=Average(damage,turns).ToString("F1");
                    Write(r,"Total",metric==1?avg:Num(damage));Write(r,"Metric",metric==0?avg:Num(Value(id)));
                }
            }
            var detail=Find(d,"Detail");var subject=Character(hero);
            var face=Show(detail,"Hero/Portrait",Asset("Images/CareerImage/"+subject.role));
            if(face.sprite)
            {
                float w=new[]{678,668,620,615}[hero];
                Size(face.rectTransform,w,w*face.sprite.rect.height/face.sprite.rect.width);
                Move(face.rectTransform,new[]{11,21,37,48}[hero],-5);
            }
            Show(detail,"Hero/Fade",MaskArt("Fade"));
            PlayerName(Find(detail,"Hero"),"Name",hero,32,234);
            Write(detail,"Hero/Class",subject.job);Write(detail,"Hero/Role",subject.role);
            var mine=hits.Where(x=>x.hero==hero).ToArray();
            var strongest=mine.OrderByDescending(x=>x.Amount).FirstOrDefault();
            Write(detail,"Metric0/Value",Num(mine.Sum(t=>t.life)));
            Write(detail,"Metric1/Value",Num(mine.Sum(t=>t.shield)));
            Write(detail,"Metric2/Value",strongest==null?"—":Num(strongest.Amount));
            var cards=mine.GroupBy(x=>x.card).OrderByDescending(g=>g.Sum(x=>x.Amount)).ToArray();
            Write(detail,"Count",$"共 {cards.Length} 种");
            for(int i=0;i<4;i++)
            {
                string key="Card"+i;Visible(detail,key,i<cards.Length);
                if(i>=cards.Length)continue;
                var card=cards[i];var row=Find(detail,key);
                int damage=card.Sum(x=>x.Amount);float ratio=damage/(float)Amount(hero);
                Write(row,"Name",card.Key);Write(row,"Share",$"{100*ratio:F1}%");Write(row,"Amount",Num(damage));
                Show(row,"Icon",Asset("Icon/Card/"+card.Key));
                Width(Show(row,"Fill",MaskArt("Bar")).rectTransform,141*ratio);
            }
            var chart=Find(detail,"Chart");
            int max=rounds.Max(t=>InTurn(hero,t.battle,t.number));
            Write(detail,"Maximum","单回合最高 "+Num(max));
            float step=482f/rounds.Length;
            for(int i=0;i<5;i++)Visible(chart,"Caption"+i,false);
            for(int i=0;i<14;i++)
            {
                string key="Turn"+i;Visible(chart,key,i<rounds.Length);
                if(i>=rounds.Length)continue;
                var (b,t)=rounds[i];int v=InTurn(hero,b,t),index=Array.IndexOf(all,b);
                var rect=Find(chart,key);Move(rect,i*step,0);Width(rect,step);
                var bar=Find(rect,"Value");float h=Mathf.Max(2,v*71f/Math.Max(1,max));
                float w=Mathf.Min(step*.57f,32);Move(bar,(step-w)/2,76-h);Size(bar,w,h);
                bar.GetComponent<Image>().color=Tint(v==max?Gold:"A796D0");
                Move(Find(rect,"Mark"),step/2-6,68-h);Visible(rect,"Mark",v==max&&v!=0);
                if(scope<0&&t!=1)continue;
                string caption="Caption"+(scope<0?index:i);Visible(chart,caption,true);
                var c=Find(chart,caption);Write(chart,caption,scope<0?$"第 {index+1} 战":$"第 {t} 回合");
                Move(c,i*step,78);Width(c,step*(scope<0?b.Turns:1));
            }
        }
    }
}
#endif
