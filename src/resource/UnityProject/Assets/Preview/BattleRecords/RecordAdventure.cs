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
        void ToggleFavorite()
        {
            RunNow.fav=!RunNow.fav;
            if(!RunNow.fav)favorites=false;
            Paint();
        }
        void ShowJournal()
        {
            var r=RunNow;
            Write(archive,"Favorites/Label",favorites?"查看全部":"☆ 只看收藏");
            Click(archive,"Favorites",()=>{favorites=!favorites;ShowJournal();});
            int n=0;
            for(int i=0;i<data.runs.Length;i++)
            {
                int id=i;var runInfo=data.runs[i];string key="Run"+i;
                bool show=!favorites||runInfo.fav;Visible(archive,key,show);
                if(!show)continue;
                var tile=Find(archive,key);Move(tile,0,67+140*n++);
                Visible(tile,"Avatar",runInfo.Self>=0);if(runInfo.Self>=0)Avatar(tile,runInfo.Self);Selected(archive,key,i==run);
                Write(tile,"Role",(runInfo.Self<0?"冒险记录":Character(runInfo.Self).role)+"　"+(runInfo.member.Length==1?"单人":runInfo.member.Length+" 人同行"));
                Write(tile,"Start",$"{runInfo.date} {runInfo.time}　 ·　第 {runInfo.stage} 层");
                Write(tile,"Results",(runInfo.battles.Length==0?"暂无战斗":runInfo.battles.Length+" 场战斗")+$"　 ·　{runInfo.minutes} 分钟");
                Visible(tile,"Favorite",runInfo.fav);
                Click(archive,key,()=>{SelectRun(id);Paint();});
            }
            Visible(archive,"NoFavorite",n==0);
            var intro=Find(archive,"Team");
            Show(intro,"Scenery",Asset("Sky/"+(r.battles.LastOrDefault()?.bg??"samsara_garden")));
            Write(intro,"Start",$"{r.date}　{r.time} 启程");
            Write(intro,"Title",$"普通冒险  ·  第 {r.stage} 层");
            Write(intro,"Results",$"{r.done}　·　{r.minutes} 分钟　·　{r.battles.Length} 场战斗");
            Visible(intro,"Stats",r.battles.Length!=0);Click(intro,"Stats",()=>OpenStats(-1));
            for(int i=0;i<4;i++)
            {
                string key="Member"+i;Visible(intro,key,i<r.member.Length);
                if(i>=r.member.Length)continue;
                int id=r.member[i];var slice=Find(intro,key);
                float step=r.member.Length==1?468:660f/r.member.Length,w=step/.866f;
                Move(slice,1068-step*(r.member.Length-i)-7,0);Width(slice,w);
                var mask=Show(intro,key,MaskArt("Slice"));mask.type=Image.Type.Simple;
                mask.color=Color.Lerp(Tint("282039"),Tint(Hues[id]),.28f);
                var art=Show(slice,"Portrait",Asset("Images/CareerImage/"+Character(id).role));
                if(art.sprite)
                {
                    float height=r.member.Length==1?361:new[]{318,285,292,299}[id],width=height*art.sprite.rect.width/art.sprite.rect.height;
                    Size(art.rectTransform,width,height);
                    Move(art.rectTransform,w*new[]{.50f,.48f,.47f,.56f}[id]-width/2,new[]{-18,-5,0,0}[id]);
                }
                Width(Show(slice,"Fade",MaskArt("Fade")).rectTransform,w);
                PlayerName(slice,"Name",id,5,w*.89f-10,true);
            }
            for(int i=0;i<5;i++)
            {
                int id=i;
                Selected(archive,"Filter"+i,i==filter);
                Click(archive,"Filter"+i,()=>{filter=id;journalPos=1;ShowJournal();});
            }
            var log=r.log.Reverse().Where(x=>filter==0||x.kind==" 战牌物成"[filter].ToString()).ToArray();
            var scroll=Find(archive,"Events").GetComponent<ScrollRect>();
            Visible(archive,"Growth",filter==4);
            Visible(archive,"Events",filter!=4&&log.Length>0);
            Visible(archive,"EventsTrack",filter!=4&&log.Length>4);
            Visible(archive,"NoEntries",filter!=4&&log.Length==0);
            Write(archive,"NoEntries","本次冒险还没有这类记录");
            if(filter==4)
            {
                for(int i=0;i<2;i++)
                {
                    bool relic=i==1;
                    var items=relic?r.relics:r.cards;
                    var g=Find(archive,"Growth/Group"+i);
                    Write(g,"Count",relic?$"遗物　0 → {items.Length} 件":$"牌组　12 → {12+items.Length} 张");
                    for(int j=0;j<3;j++)
                    {
                        string key="Pick"+j;Visible(g,key,j<items.Length);
                        if(j>=items.Length)continue;
                        var item=r.log.First(x=>x.slot==j&&x.kind==(relic?"物":"牌"));
                        Show(g,key+"/Image",Asset((relic?"Icon/Relic/":"Icon/Card/")+items[j]));
                        Write(g,key+"/Name",items[j]);Write(g,key+"/Time",$"第 {item.floor} 层　·　{item.at}");
                    }
                }
                return;
            }
            for(int i=0;i<11;i++)
            {
                string key="Entry"+i;Visible(scroll.content,key,i<log.Length);
                if(i>=log.Length)continue;
                var row=Find(scroll.content,key);var x=log[i];int j=x.slot;
                bool combat=x.kind=="战",start=x.kind=="入",relic=x.kind=="物";
                var b=combat?r.battles[j]:null;
                Write(row,"Time",x.at);Write(row,"Floor",$"第 {x.floor} 层");
                Visible(row,"Icon/Combat",combat);Visible(row,"Icon/Departure",start);
                Visible(row,"Icon/Relic",relic);Visible(row,"Icon/Card",x.kind=="牌");
                Visible(row,"Row",combat);Visible(row,"Tile",!start||r.Self>=0);
                if(combat)EnemyIcon(row,"Tile/Image",b);
                else if(!start||r.Self>=0)
                {
                    var image=Show(row,"Tile/Image",Asset(start?"Images/Avatar/"+Character(r.Self).role:
                        relic?"Icon/Relic/"+r.relics[j]:"Icon/Card/"+r.cards[j]));
                    image.rectTransform.pivot=Vector2.one*.5f;Move(image.rectTransform,34,37);Size(image.rectTransform,44,44);
                }
                Write(row,"Kind",combat?$"第 {j+1} 战":start?"普通冒险":relic?"获得遗物":"选入卡组");
                Write(row,"Name",combat?b.foe:start?"启程":relic?r.relics[j]:r.cards[j]);
                Write(row,"Summary",combat?$"胜利　　{b.Turns} 回合":start?$"{r.member.Length} 人同行":
                    relic?$"遗物　{j} → {j+1} 件":$"牌组　{12+j} → {13+j} 张",combat?"8BE4CA":Muted);
                Visible(row,"Stats",combat);Visible(row,"Open",combat);
                Click(row,"Stats",combat?()=>OpenStats(j):null);
                Click(row,"Open",combat&&b.watch?()=>PlayBattle(j,0):null);
                if(combat)Write(row,"Open/Label",b.watch?"▶  回放":"仅有统计");
            }
            scroll.content.sizeDelta=new Vector2(0,85*log.Length);
            if(log.Length>0)
            {
                Canvas.ForceUpdateCanvases();
                scroll.StopMovement();scroll.verticalNormalizedPosition=journalPos;
            }
        }
    }
}
#endif
