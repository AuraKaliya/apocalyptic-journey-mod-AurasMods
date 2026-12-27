using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        internal static partial class Abyss
        {
            static GameObject Header()
            {
                var p=Root("Header",1600,148);
                InkLayer(p,"Wings","Wings",270,0,1060,100);
                InkLayer(p,"Gaze","Gaze",747,4,106,63);
                Type(p,"Title","深渊震荡",558,48,484,58,45,"FFE8AA",true);
                Type(p,"Source","",390,106,820,39,20,"EADBDE").richText=true;
                var fold=Box(p,"Fold",1407,38,144,45);
                var face=Fill(Box(fold,"Face",0,0,144,45),Color.white);
                face.sprite=SharedSprite("Buttons/Sprites/ButtonFace");
                var rim=Fill(Box(fold,"Rim",0,0,144,45),Color.white);
                rim.sprite=SharedSprite("Buttons/Sprites/ButtonRim");
                InkLayer(fold,"Mark","FoldMark",21,11,28,24);
                Type(fold,"Label","收 起",46,2,83,41,21,"FFEDC9");
                Target(fold,face);
                return p.gameObject;
            }

            static GameObject Refresh()
            {
                var p=Root("Refresh",200,46);
                var face=InkLayer(p,"Face","Refresh",0,0,200,46);
                Type(p,"Label","刷新",48,4,68,38,19,"F5E5D2");
                Type(p,"Count","1 / 1",121,4,64,38,18,"FFE0AC");
                Type(p,"Spent","已刷新   0 / 1",5,4,190,38,18,"B8ACBF").gameObject.SetActive(false);
                Target(p,face);
                return p.gameObject;
            }

            static GameObject Strategy(GameObject refresh)
            {
                var p=Root("StrategyCard",390,585);
                InkLayer(p,"Halo","Halo",-43,-102,476,800).gameObject.SetActive(false);
                var frame=InkLayer(p,"Frame","GothicFrame",0,0,390,585);
                InkLayer(p,"Orbit","Orbit",51,56,288,208);
                // Artwork stays proportional inside a fixed centre. The four original compositions have different bounds.
                var art=Box(p,"Illustration",75,58,240,202);
                var icon=Artwork(Box(art,"Art",120,101,180,180));
                icon.rectTransform.pivot=Vector2.one*.5f;
                InkLayer(p,"Dividers","Dividers",75,326,240,96);
                Type(p,"Name","",66,267,258,47,33,"FFE8AD",true);
                Type(p,"CostTitle","代价",159,319,72,29,18,"FF9EAA",true);
                Type(p,"Cost","",60,345,270,33,20).richText=true;
                Type(p,"Condition","",60,373,270,30,17,"DBB3C3");
                Type(p,"RewardTitle","收益",159,400,72,30,18,"94EADC",true);
                Type(p,"Reward","",60,422,270,58,20).richText=true;
                InkLayer(p,"Selected","Selected",15,20,360,564).gameObject.SetActive(false);
                Target(Box(p,"Choose",31,41,328,433),frame);
                Part(p,"Refresh",refresh,95,485);
                return p.gameObject;
            }

            static GameObject Footer()
            {
                var p=Root("Footer",1100,166);
                InkLayer(p,"Forecast","Forecast",6,43,1088,64);
                InkLayer(p,"GazeIcon","Gaze",139,57,62,40);
                Type(p,"GazeTitle","注视",202,55,57,40,21);
                Type(p,"GazeNow","",259,54,46,42,23,"FFF3DF",true);
                Type(p,"GazeNext","",332,54,36,42,24,"FFA2A8",true);
                InkLayer(p,"EvolutionIcon","Evolution",739,55,40,40);
                Type(p,"EvolutionTitle","进化",785,55,57,40,21);
                Type(p,"EvolutionNow","",840,54,40,42,23,"FFF3DF",true);
                Type(p,"EvolutionNext","",908,54,42,42,24,"D7A4FF",true);
                var button=Box(p,"Confirm",413,40,274,70);
                var face=InkLayer(button,"Plate","Confirm",-63,-13,400,96);
                Type(button,"Label","确认震荡",48,9,178,52,25,"FFF4CC",true);
                Target(button,face);
                Type(p,"Count","",387,1,326,36,20,"F7D99C");
                Type(p,"Explanation","",10,119,1080,36,18,"E1C2CE");
                return p.gameObject;
            }

            static GameObject Shock(GameObject header,GameObject card,GameObject footer)
            {
                var p=Root("Shock",1600,900);
                Stretch(p);
                // Modal input is captured even in the gutters of wide and narrow canvases.
                Fill(p,Color.clear).raycastTarget=true;
                var body=Box(p,"Body",0,0,1600,900);
                Center(body);
                InkLayer(body,"Veil","Veil",0,0,1600,900);
                Part(body,"Header",header,0,0);
                for(int i=0;i<3;i++)Part(body,"Slot"+i,card,205+i*400,150);
                Part(body,"Footer",footer,250,734);
                return p.gameObject;
            }
        }
    }
}
