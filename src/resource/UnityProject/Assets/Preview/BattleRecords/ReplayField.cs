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
        // Native frame padding varies by character. Normalized foot positions keep poses on the same ground.
        static readonly (string folder,string prefix,int count,int height,float x,float y)[] Idle={
            ("原初魔女","",12,315,.553f,.756f),("支配魔女","支配魔女",20,243,.526f,.999f),
            ("见习魔女","",20,303,.518f,.754f),("卡洛琳","卡洛琳",20,409,.496f,.999f)};
        static readonly (int h,float x,float y)[] Casting={(452,.472f,.742f),(443,.512f,.781f),(451,.515f,.723f),(393,.525f,.832f)};
        static readonly string[] Castle={"9紫城区","6城堡","8蓝桥","5路灯","4地面","3草","1树木左","2树木右"};
        static readonly string[] Forest={"10建筑1","11树屋建筑2","9水面","4墙壁后","3墙壁","5枯木","1前景左","2前景右"};
        static readonly string[,] Buffs={{"元素","超凡"},{"黑曜骑士","结构防护"},{"血河","流血"},{"锋锐","反击"},{"易伤","狂暴"}};
        static readonly int[] MaxHp={148,162,131,180};
        void LoadField()
        {
            LoadControls();
            bool forest=Film.bg=="samsara_garden";
            var sky=Show(field,"Sky",Asset("Sky/"+Film.bg));sky.color=Tint("C6BACA");
            var castle=new (int x,int y,int w,int h,string tint)[]{
                (0,0,1600,900,"A69DAB39"),(80,108,1264,648,"63616BCB"),(0,-45,1600,900,"B4B4BB"),
                (0,-27,1728,900,"B9B4B9"),(-232,-18,2064,900,"EEE9EF"),(-96,-36,1600,900,"FFFFFF99"),
                (-296,0,1872,900,"ACA7B4"),(16,0,1872,900,"ACA7B4")};
            for(int i=0;i<8;i++)
            {
                string file=forest?"密林遗址/"+Forest[i]:"魔王城/"+Castle[i];
                var layer=Show(field,"Layers/Layer"+i,Asset("UI/fight/"+file));
                var (x,y,w,h,tint)=castle[i];
                if(forest&&i<6)
                {
                    (x,y,w,h)=i<3?(0,0,1600,900):(-104,i==5?-54:-34,1808,900);
                    tint=i<2?"C7C5C5ED":"FFFFFF";
                }
                Move(layer.rectTransform,x,y);Size(layer.rectTransform,w,h);layer.color=Tint(tint);
            }
            Show(field,"Shade",MaskArt("Fade"));
            Show(field,"Impact/Glow",MaskArt("Glow"));
            for(int i=0;i<2;i++)Show(field,"Impact/Flash"+i,MaskArt("Flash"));
            Show(field,"Enemy/Intent/Frame",Asset("Icon/ActionIcon/攻击底"));
            Show(field,"Enemy/Intent/Icon",Asset("Icon/ActionIcon/重击"));
            var hud=Find(screen,"Player");
            hud.gameObject.SetActive(RunNow.Self>=0);
            if(RunNow.Self<0)return;
            Avatar(hud,RunNow.Self);
            var rim=Show(hud,"Frame",Asset("UI/fightscene/Topbar"));
            if(rim.sprite)Size(rim.rectTransform,436,436*rim.sprite.rect.height/rim.sprite.rect.width);
            Write(hud,"Stats"," 力量 12　 感知 8　 精神 9　 幸运 6");
            Write(hud,"Money","160");Write(hud,"Crystals","48");
            var relics=RunNow.log.TakeWhile(x=>x.kind!="战"||x.slot!=replay).Where(x=>x.kind=="物").ToArray();
            for(int i=0;i<6;i++)Show(hud,"Relic"+i,i<relics.Length?Asset("Icon/Relic/"+RunNow.relics[relics[i].slot]):null);
            Show(hand,"Energy/Orb",MaskArt("Circle"));Show(hand,"Energy/Well",MaskArt("Circle"));
            Show(hand,"Energy/Icon",Personal==null?null:Asset("Icon/Card/"+Personal.ability));
        }
        void DrawParty(int enemyLife,int barrier)
        {
            var ids=RunNow.member;
            for(int i=0;i<5;i++)
            {
                bool enemy=i==4;
                string unit=enemy?"Enemy":"Ally"+i;
                Visible(field,unit,enemy||i<ids.Length);
                if(!enemy&&i>=ids.Length)continue;
                int id=enemy?4:ids[i],cap=enemy?Film.events.Sum(x=>x.life):MaxHp[id];
                int hp=enemy?enemyLife:cap-(Round-1)*new[]{10,14,9,17}[id]-replay*2;
                int shield=enemy?barrier:new[]{8,18,0,6}[id]+(Round==1?0:2);
                var tile=Find(field,unit);bool active=!enemy&&id==current?.hero&&!Finished;
                if(!enemy)Move(tile,ids.Length==4?136+193*i:339+224*i,510);
                string name=enemy?Film.foe:Who(id)+(id==RunNow.Self?"（我）":"");
                Write(tile,"Name",active?"✦ "+name+" ✦":name,active?Gold:Light);
                Write(tile,"Health",Num(hp));
                Width(Find(tile,"Life"),(enemy?226:150)*(float)hp/cap);
                Write(tile,"Guard",Num(shield));Show(tile,"Shield",Asset("UI/ui_icons/native/血条/护盾图标"));
                Show(tile,"Highlight",MaskArt("Circle")).color=Tint(active?"FFE39F8F":"0805196A");
                for(int k=0;k<2;k++)
                {
                    Show(tile,"Buffs/Buff"+k,Asset("Icon/Buff/"+Buffs[id,k]));
                    Write(tile,"Buffs/Stack"+k,k==0?"2":"1");
                }
                if(enemy)
                {
                    Visible(tile,"Intent",!Finished);
                    Write(tile,"Intent/Power",(14+3*Round).ToString());
                }
                if(enemy||id!=RunNow.Self)continue;
                Width(Find(screen,"Player/Life"),263f*hp/cap);Write(screen,"Player/Health",$"{hp} / {cap}");
            }
        }
        void Animate(bool cast)
        {
            int n=(int)(clock*7);
            void Frame(string name,string key,int height,float x,float y)
            {
                var tile=Find(field,name);
                var img=Show(tile,"Body",Asset("AnimationLib/"+key));
                if(!img.sprite)return;
                float w=height*img.sprite.rect.width/img.sprite.rect.height;
                Size(img.rectTransform,w,height);Move(img.rectTransform,tile.sizeDelta.x*.5f-w*x,-height*y);
            }
            for(int i=0;i<RunNow.member.Length;i++)
            {
                int id=RunNow.member[i];
                var a=Idle[id];
                if(cast&&current?.hero==id)
                {
                    var c=Casting[id];
                    Frame("Ally"+i,a.folder+"/Skill/"+Character(id).role+"-施法",c.h,c.x,c.y);
                }
                else Frame("Ally"+i,a.folder+"/Idle/"+a.prefix+(n%a.count+1).ToString(id==0?"00":"0"),a.height,a.x,a.y);
            }
            var (count,h,px,py)=Film.foe switch {
                "魔将 帕梅拉"=>(48,404,.567f,.791f),"红心女仆"=>(10,350,.493f,.998f),
                "黑桃骑士"=>(10,330,.57f,.998f),_=>(30,355,.5f,.998f)};
            Frame("Enemy",Film.foe+"/Idle/"+Film.foe.Replace(" ","")+(n%count+1),h,px,py);
        }
        static int Cost(string card)=>card switch{"覆灭雷枪" or "无我一击"=>2,"魔能电池"=>0,_=>1};
        // Never reconstruct a hand from the damage timeline or from a participant's deck.
        PersonalView Personal=>RunNow.Self>=0&&Film.personal?.owner==RunNow.viewer?Film.personal:null;
        HandFrame shownHand;
        HandFrame HandAt(int turn)=>Personal?.hand?.LastOrDefault(f=>f.round==turn&&f.sec<=clock);
        void DrawHand()
        {
            shownHand=HandAt(Round);
            var cards=shownHand?.cards??Array.Empty<string>();
            castingSlot=-1;
            Write(hand,"Energy/Cost",shownHand==null?"":$"{shownHand.energy} / 3");
            for(int i=0;i<6;i++)
            {
                string key="Card"+i;
                Visible(hand,key,i<cards.Length);
                if(i>=cards.Length)
                {
                    Click(hand,key,null);
                    Show(hand,key+"/Painting",null);
                    Write(hand,key+"/Name","");Write(hand,key+"/Cost","");
                    continue;
                }
                var slot=Find(hand,key);
                var name=cards[i];
                bool selected=current!=null&&current.hero==RunNow.Self&&current.sec==shownHand.sec&&name==current.card;
                if(selected)castingSlot=i;
                slot.GetComponent<Image>().color=Tint(selected?"201333":"070522");
                Show(slot,"Painting",Asset("Icon/Card/"+name));
                Show(slot,"Frame",Core(selected?"Deck/DeckGold":"Deck/DeckSilver"));
                Write(slot,"Name",name);Write(slot,"Cost",Cost(name).ToString());
                Click(hand,key,()=>Choose(name,new (string,Action)[]{
                    ($"我的手牌　·　第 {Round} 回合　·　费用 {Cost(name)}",null)}));
            }
        }
    }
}
#endif
