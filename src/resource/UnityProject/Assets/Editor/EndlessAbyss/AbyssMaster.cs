using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        // Only the seed layout lives here. Subsequent layout changes belong to the nested prefabs.
        internal static partial class Abyss
        {
            internal const string Folder=AbyssSpriteImporter.Folder;
            internal const string Scene="Assets/Preview/EndlessAbyss.unity";
            internal const string Data="Assets/Preview/EndlessAbyss/Examples.json";
            const string Common="Assets/Core/GUI/Common/";
            static GameObject Piece(string id,Func<GameObject> build)=>EnsurePrefab(Folder+id+".prefab",build);
            static Sprite SharedSprite(string id)
            {
                var sprite=AssetDatabase.LoadAssetAtPath<Sprite>(Common+id+".png");
                return sprite?sprite:throw new FileNotFoundException(id);
            }
            static RectTransform Part(Transform parent,string name,GameObject asset,float x,float y)
            {
                var r=Nested(asset,parent,name,x,-y);
                r.anchorMin=r.anchorMax=r.pivot=Vector2.up;
                r.anchoredPosition=new Vector2(x,-y);
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                return r;
            }
            static void Center(RectTransform r)
            {
                r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;
                r.anchoredPosition=Vector2.zero;
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            }
            static void Stretch(RectTransform r)
            {
                r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;
                r.offsetMin=r.offsetMax=Vector2.zero;
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            }
            static Image InkLayer(Transform p,string key,string art,int x,int y,int w,int h)
            {
                var im=Fill(Box(p,key,x,y,w,h),Color.white);
                im.preserveAspect=true;
                im.sprite=AbyssSpriteImporter.Read(art);
                return im;
            }
            static TextMeshProUGUI Type(Transform p,string name,string text,int x,int y,int w,int h,int size,
                string hex="F5EBDD",bool bold=false)
            {
                if(!ColorUtility.TryParseHtmlString("#"+hex,out var color))throw new ArgumentException(hex);
                var label=L(p,name,text,x,y,w,h,size,color);
                if(bold)label.fontStyle=FontStyles.Bold;
                label.fontSizeMin=Mathf.Max(12,size-4);
                return label;
            }
            static void Target(RectTransform r,Graphic face)
            {
                var ray=Fill(r,Color.clear);
                ray.raycastTarget=true;
                var button=ButtonAt(r);
                button.targetGraphic=face;
                var c=button.colors;
                c.colorMultiplier=1.25f;
                c.normalColor=c.selectedColor=new Color(.8f,.8f,.8f,1);
                c.highlightedColor=Color.white;c.pressedColor=new Color(.59f,.53f,.57f);
                c.disabledColor=new Color(.45f,.45f,.45f,.5f);
                button.colors=c;
                var focus=Fill(Box(r,"Focus",-4,-4,r.sizeDelta.x+8,r.sizeDelta.y+8),Color.white);
                focus.sprite=SharedSprite("Indicators/Sprites/FocusCorners");
                focus.type=Image.Type.Sliced;focus.pixelsPerUnitMultiplier=1.8f;
                focus.gameObject.SetActive(false);
            }

            static GameObject Crown()
            {
                var p=Root("Crown",576,120);
                InkLayer(p,"Metal","Crown",0,0,576,120);
                Type(p,"Mode","无尽深渊",176,43,126,44,27,"FFE6A5",true);
                Type(p,"Floor","第 5 层",313,43,94,44,25,"FFE6A5",true);
                Type(p,"Phase","潜行阶段",238,10,100,28,17,"FFE3AB",true);
                InkLayer(p,"GazeIcon","Gaze",28,49,44,34);
                Type(p,"GazeTitle","注视",71,49,40,33,17,"FFDFD3");
                Type(p,"Gaze","5",112,48,28,35,22,"FF9196",true);
                InkLayer(p,"EvolutionIcon","Evolution",432,49,34,34);
                Type(p,"EvolutionTitle","进化",465,49,38,33,17,"ECDEFF");
                Type(p,"Evolution","1",503,48,28,35,22,"D599FF",true);
                return p.gameObject;
            }
            static GameObject Resume()
            {
                var p=Root("Resume",204,54);
                var face=InkLayer(p,"Plate","Task",-7,-11,220,80);
                InkLayer(p,"Icon","Gaze",-1,6,78,48);
                Type(p,"Label","深渊震荡",65,7,108,40,22,"FFF0CA",true);
                Target(p,face);
                return p.gameObject;
            }
            static GameObject Map(GameObject crown,GameObject resume)
            {
                var p=Root("Map",1600,900);
                var head=Part(p,"Crown",crown,512,0);
                head.anchorMin=head.anchorMax=new Vector2(.5f,1);
                head.anchoredPosition=new Vector2(-288,0);
                PrefabUtility.RecordPrefabInstancePropertyModifications(head);
                var button=Part(p,"Resume",resume,1367,89);
                button.anchorMin=button.anchorMax=Vector2.one;
                button.anchoredPosition=new Vector2(-233,-89);
                PrefabUtility.RecordPrefabInstancePropertyModifications(button);
                return p.gameObject;
            }
            static GameObject Make()
            {
                var crown=Piece("Crown",Crown);
                var resume=Piece("Resume",Resume);
                var map=Piece("Map",()=>Map(crown,resume));
                var header=Piece("Header",Header);
                var refresh=Piece("Refresh",Refresh);
                var card=Piece("StrategyCard",()=>Strategy(refresh));
                var footer=Piece("Footer",Footer);
                var shock=Piece("Shock",()=>Shock(header,card,footer));
                var master=Piece("EndlessAbyss",()=>{
                    var p=Root("EndlessAbyss",1600,900);
                    Center(p);
                    Center(Part(p,"Map",map,0,0));
                    Stretch(Part(p,"Shock",shock,0,0));
                    return p.gameObject;
                });
                AttachJourney(master,refresh);
                return master;
            }
        }
    }
}
