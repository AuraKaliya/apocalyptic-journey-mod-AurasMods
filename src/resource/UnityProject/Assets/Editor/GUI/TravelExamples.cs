using System.IO;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            // Preview the shipped first frames. The game's Cubism runtime is checked separately.
            RectTransform TravelPoster(Transform parent,string id,float width,float height)
            {
                var file=Path.Combine(Application.dataPath,"../../Terrias/Resources/Travel",id,"Poster.png");
                var holder=Box(parent,"Travel."+id,0,0,width,height);
                holder.pivot=new Vector2(.5f,0);
                var image=holder.gameObject.AddComponent<Image>();
                image.sprite=ExampleSprite("Travel/"+id,file,pageAssets);
                image.raycastTarget=false;image.preserveAspect=true;
                holder.sizeDelta=new Vector2(width,Mathf.Min(height,width*image.sprite.rect.height/image.sprite.rect.width));
                return holder;
            }

            void CaptureTravel(Canvas canvas,Camera camera,bool lobby)
            {
                var scene=Cover(content,"Travel",false);
                scene.gameObject.SetActive(false);
                var skin=new ShopSkin(this);
                try
                {
                    if(lobby)
                    {
                        var pet=TravelPoster(scene,"Dusk",114,114);
                        pet.anchoredPosition=new Vector2(-302,-178);
                        var panel=LayoutBar(scene,null,"星幕",_=>{});
                        var labels=new[]{"云层","石柱","雕像","远山","游鱼","队伍"};
                        for(int i=0;i<labels.Length;i++)
                        {
                            var tab=LayerTab(panel,null,i,"Layer"+i,labels[i],()=>{});
                            tab.GetComponent<SceneFrame>().Bind(SceneFrame.Kind.Button,i==2);
                            if(i==2)tab.GetComponentInChildren<TMP_Text>(true).color=Color.white;
                        }
                        panel.Find("Status/Caption").GetComponent<TMP_Text>().text="拖动画布移动「雕像」    横向 0    纵向 62     ·     右键取消";
                        Mark(scene,"Focus",0xffda87,46).rectTransform.anchoredPosition=new Vector2(6,-69);
                    }
                    else
                    {
                        var pet=TravelPoster(scene,"Raven",128,132);
                        pet.anchoredPosition=new Vector2(-385,-118);
                        var source=new Vector2(-845,-140);
                        Launcher(scene,null,()=>{}).anchoredPosition=source;
                        var palette=Palette(scene,null);
                        palette.anchoredPosition=PalettePosition(scene.rect,source);
                        var ids=new[]{"Focus","Break","Spare","Guard","Heal","Wait","Ready","End"};
                        var labels=new[]{"集火","破盾","留手","保护","治疗","等等我","可以行动","准备结束"};
                        for(int i=0;i<ids.Length;i++)
                            SignalButton(palette,null,i,ids[i],labels[i],i<3?0xff9577:i<5?0x87f5d9:0xffe4a0);
                        var start=new Vector2(-268,15);
                        var point=new Vector2(356,15);
                        Mark(scene,"Arrow",0xff9577,1).Aim(start,point);
                        Badge(scene,null,"Focus","集火",0xff9577).anchoredPosition=BadgeCenter(scene.rect,start,point,50,0);
                    }
                    skin.Adapt(scene);scene.gameObject.SetActive(true);
                    string id=lobby?"Travel-Workshop":"Travel-Signals";
                    Render(camera,canvas,id);
                    canvas.scaleFactor=2f/3;
                    Render(camera,canvas,id+"-Small",1280,720);
                }
                finally
                {
                    canvas.scaleFactor=1;skin.Dispose();UnityEngine.Object.DestroyImmediate(scene.gameObject);
                }
            }
        }
    }
}
