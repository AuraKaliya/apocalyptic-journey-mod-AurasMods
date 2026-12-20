using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Records
        {
            static GameObject Fighter(bool enemy)
            {
                int w=enemy?230:154;
                var r=Root(enemy?"Opponent":"PartyMember",w,94);
                Art(r,"Highlight",w/2-72,-12,144,24,false);
                Art(r,"Body",w/2-150,-300,300,300);
                if(enemy)
                {
                    var intent=Box(r,"Intent",w/2-26,-380,52,76);
                    Art(intent,"Frame",0,0,52,52);Art(intent,"Icon",6,5,40,40);
                    Label(intent,"Power","",0,48,52,27,19,Cream,'C',true);
                }
                Label(r,"Name","",0,1,w,26,18,Cream,'C',true);
                Solid(r,"Rim",0,27,w,21,"BA9168");
                Solid(r,"Well",1,28,w-2,19,"32152D");
                Solid(r,"Life",2,29,w-4,17,"CB315E");
                Label(r,"Health","",18,26,w-36,23,17,"FFFFFF",'C',true);
                Art(r,"Shield",-42,1,71,75);
                Solid(r,"GuardWell",-21,27,30,22,"0A0D2B");
                Label(r,"Guard","",-25,22,38,30,16,"CDF3FF",'C',true);
                var buffs=Box(r,"Buffs",7,55,88,35);
                for(int i=0;i<2;i++)
                {
                    Solid(buffs,"Tile"+i,35*i,0,28,28,"090623");
                    Art(buffs,"Buff"+i,35*i,0,28,28);
                    Label(buffs,"Stack"+i,"",35*i+17,14,20,22,14,Light,'C',true);
                }
                return r.gameObject;
            }
            static GameObject HandCard()
            {
                var r=Root("HandCard",167,255);
                Fill(r,Tint("070522"));Hit(r);
                Art(r,"Painting",10,34,147,141);
                Skin(Box(r,"Frame",0,0,167,255),"Deck/DeckSilver").preserveAspect=false;
                Label(r,"Cost","",6,3,23,27,18,Gold,'C',true);
                Label(r,"Name","",31,2,113,28,17,Cream,'C',true);
                return r.gameObject;
            }
            static GameObject RoundAction()
            {
                var r=Root("RoundAction",294,69);
                Skin(r,"Surfaces/Candidate");Hit(r);
                Solid(r,"Tile",13,12,45,45,"070520");
                Art(r,"Icon",17,16,37,37);
                Label(r,"Name","",72,5,146,33,18,Cream,'L',true);
                Label(r,"Detail","",72,36,159,28,15,Muted);
                Label(r,"Damage","",221,3,63,63,21,Gold,'R',true);
                return r.gameObject;
            }
            static GameObject ControlBar()
            {
                var r=Root("Playback",1600,144);
                Art(r,"Fade",0,0,1600,144,false).color=Tint("090720");
                var rail=Box(r,"Time",47,43,1506,28);
                Fill(rail,Color.clear).raycastTarget=true;
                Solid(rail,"Line",0,11,1506,6,"48405F");
                var fill=Solid(rail,"Elapsed",0,0,0,-22,Gold);
                fill.rectTransform.pivot=Vector2.one*.5f;
                var handle=Solid(rail,"Knob",0,0,16,-12,Cream);
                handle.rectTransform.pivot=Vector2.one*.5f;
                var slider=rail.gameObject.AddComponent<Slider>();
                slider.fillRect=fill.rectTransform;slider.handleRect=handle.rectTransform;
                slider.targetGraphic=handle;slider.direction=Slider.Direction.LeftToRight;
                for(int i=0;i<5;i++)
                {
                    var t=Action(r,"Turn"+i,"",47+280*i,17,84,29,16);
                    Solid(t,"Tick",41,35,2,11,Gold);
                }
                Skin(Box(r,"Marker",1030,24,16,18),"Decorations/SectionLozenge");
                Action(r,"Play","▶",43,77,50,49,22,true);
                Action(r,"Previous","|◀",111,77,49,49,18);
                Action(r,"Next","▶|",168,77,49,49,18);
                Label(r,"Clock","",242,77,239,49,19,Light,'L',true);
                Action(r,"Peak","◇ 最强一击",1118,77,143,49);
                Action(r,"Review","回合记录",1270,77,128,49);
                Action(r,"Speed","1 ×",1413,79,82,45,18,true);
                Action(r,"Hide","隐藏",1504,77,76,49,17);
                return r.gameObject;
            }
            static GameObject Review()
            {
                var r=Root("RoundRecord",1600,205);
                Art(r,"Fade",0,0,1600,205,false).color=Tint("090720");
                Heading(r,"Title","第 1 回合",42,14,1389);
                Action(r,"Collapse","收起 ﹀",1456,14,104,41,17);
                var move=Part("RoundAction",RoundAction);
                for(int i=0;i<5;i++)Place(r,"Move"+i,move,42+i*305,63);
                Solid(r,"Rule",42,145,1516,1,Line);
                Label(r,"Action","",43,148,483,48,19,Gold,'L',true);
                Label(r,"Result","",539,148,665,48,18,Light,'C');
                Action(r,"Stats","本战统计  ›",1426,148,134,48,17);
                return r.gameObject;
            }
            static GameObject Battlefield()
            {
                var root=Root("Battlefield",1600,900);Fill(root,Tint("090623"));
                Art(root,"Sky",0,0,1600,900,false);
                var layers=Box(root,"Layers",0,0,1600,900);
                for(int i=0;i<8;i++)Art(layers,"Layer"+i,0,0,1600,900,false);
                Art(root,"Shade",0,495,1600,405,false).color=Tint("05041AE6");
                var ally=Part("PartyMember",()=>Fighter(false));
                for(int i=0;i<4;i++)Place(root,"Ally"+i,ally,136+i*193,510);
                Place(root,"Enemy",Part("Opponent",()=>Fighter(true)),1125,510);
                var fx=Box(root,"Impact",1237,395,0,0);
                Art(fx,"Glow",-103,-103,206,206,false).color=Tint("FFE3AF90");
                for(int i=0;i<2;i++)
                {
                    var ray=Art(fx,"Flash"+i,0,0,i==0?248:133,11,false);
                    ray.rectTransform.pivot=Vector2.one*.5f;
                    ray.transform.localEulerAngles=Vector3.forward*(22+90*i);
                }
                return root.gameObject;
            }
            static void Hud(Transform r)
            {
                var hud=Box(r,"Player",11,11,436,235);
                Avatar(hud,11,12,117);
                Art(hud,"Frame",0,0,436,246,false);
                Solid(hud,"Track",141,19,263,23,"421B2C");
                Solid(hud,"Life",141,19,263,23,"AC475B");
                Label(hud,"Health","",150,16,248,28,15,"FFFFFF",'R',true);
                Label(hud,"Stats","",144,46,260,19,13,Cream);
                for(int i=0;i<6;i++)
                {
                    Solid(hud,"Tile"+i,144+37*i,70,32,32,"120D28");
                    Art(hud,"Relic"+i,146+37*i,72,28,28);
                }
                Label(hud,"Money","",63,145,53,23,14,Cream,'R',true);
                Label(hud,"Crystals","",63,174,53,24,14,Muted,'R',true);
                Label(r,"Round","",630,13,340,56,25,Gold,'C',true);
                var action=Box(r,"Cast",630,85,340,61);
                Art(action,"Backdrop",0,0,340,61,false).color=Tint("080620DB");
                Art(action,"Icon",49,8,45,45);
                Label(action,"Name","",107,0,186,61,21,Cream,'C',true);
                var hit=Box(r,"Hit",959,184,261,146);
                Label(hit,"Amount","",0,0,261,110,73,"FFE398",'C',true).transform.localEulerAngles=Vector3.forward*6;
                Label(hit,"Peak","最强一击",0,101,261,43,22,Gold,'C',true);
                var hand=Box(r,"Hand",0,615,1600,285);
                var energy=Box(hand,"Energy",37,74,164,164);
                Skin(Box(energy,"Ring",0,0,164,164),"Decorations/AstralDial");
                Art(energy,"Icon",38,38,88,88);
                Solid(energy,"Orb",-5,-10,71,71,Gold);
                Solid(energy,"Well",-2,-7,65,65,"17132F");
                Label(energy,"Cost","",-3,1,67,48,19,Gold,'C',true);
                var card=Part("HandCard",HandCard);
                for(int i=0;i<6;i++)Place(hand,"Card"+i,card,249+184*i,25);
            }
            static GameObject Replay()
            {
                var r=Root("Replay",1600,900);
                r.gameObject.AddComponent<RectMask2D>();Hit(r);
                Place(r,"Field",Part("Battlefield",Battlefield),0,0);
                Hud(r);
                var menu=Box(r,"Menu",1151,24,421,46);
                Action(menu,"Battle","",0,0,267,46,18,true);
                Action(menu,"Back","返回统计",280,0,141,46,18,true);
                HideInitially(Action(r,"Reveal","↻  回放",1465,14,122,46,18));
                Place(r,"Playback",Part("Playback",ControlBar),0,756);
                HideInitially(Place(r,"Review",Part("RoundRecord",Review),0,572));
                return r.gameObject;
            }
        }
    }
}
