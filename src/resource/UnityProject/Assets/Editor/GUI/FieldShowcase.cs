using System;
using System.Collections.Generic;
using System.Reflection;
using Aura.Core.Presentation;
using Terrias.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            static readonly string[] FieldNames={"Canopy","Garden","Moon"};
            static readonly string[] FieldTitles={CanopySheet.Title,GardenSheet.Title,MoonSheet.Title};
            static readonly string[] FieldFiles={"scorching_canopy","samsara_garden","moon_domain"};
            static readonly string[] MoonTitles={MoonSheet.Charged,MoonSheet.Bloom,MoonSheet.Crystal};
            static readonly int[][] FieldLevels={new[]{1,5,9},new[]{1,4,5},new[]{1,1,1}};
            const BindingFlags InstanceMethod=BindingFlags.NonPublic|BindingFlags.Instance;
            readonly List<IDisposable> fields=new();
            readonly int[] galleryLevels={1,2,0};
            const string FieldSwitch="Toggle/Core/Media.Scenery.";
            float fieldStrength=.8f;
            bool strengthOverride;

            // Use the same renderer and shader as the game, with the local level and offline sample declarations.
            Component DisplayField(RectTransform parent,int kind,int level,bool paint,bool quiet,float intensity,int w,int h,bool fit=false)
            {
                var node=Rect("Landscape",parent);Anchor(node,0,0,1,1);
                if(fit)
                {
                    var ratio=node.gameObject.AddComponent<AspectRatioFitter>();
                    ratio.aspectMode=AspectRatioFitter.AspectMode.FitInParent;ratio.aspectRatio=(float)w/h;
                }
                var sky=paint?ProjectImage(FieldArt+FieldFiles[kind]+".png",pageAssets):null;
                var atlas=paint?ProjectImage(FieldArt+FieldNames[kind]+"Layers.png",pageAssets):null;
                var core=StudioRuntime.Core;
                var type=core.GetType("Aura.Core.Presentation.Media.FieldPreview",true);
                var view=node.gameObject.AddComponent(type);
                fields.Add((IDisposable)view);
                type.GetMethod("Open",InstanceMethod).Invoke(view,new object[]{
                    sky,atlas?.texture,BattlePresentationChecks.FieldModel(core,kind),level,paint,quiet,intensity,w,h});
                return view;
            }

            BattlefieldBadge FieldBadge(int kind,int level,RectTransform bar,RectTransform solo,RectTransform team,RectTransform buttons)
            {
                var badge=BattlefieldBadge.Create(bar,solo,team,buttons,r=>r.name=="Member",
                    ProjectImage(FieldArt+FieldNames[kind]+"Emblem.png",pageAssets),font);
                LevelBadge(badge,kind,level);
                badge.gameObject.SetActive(true);badge.Reflow();
                return badge;
            }
            static void LevelBadge(BattlefieldBadge badge,int kind,int level)
            {
                if(kind==1)badge.Bind(GardenSheet.Title,level>=5?GardenSheet.Maximum:GardenSheet.Description,"场地",level,5,GardenSheet.Color,level*5,30);
                else if(kind==2)badge.Bind(MoonSheet.Title,MoonSheet.Description,"场地",1,1,MoonSheet.Color);
                else badge.Bind(CanopySheet.Title,CanopySheet.Description,"场地",level,9,CanopySheet.Color);
            }

            bool FieldFlag(string key)=>switches.TryGetValue(FieldSwitch+key,out bool value)?value:key!="ReducedMotion";
            void FieldControls(string file)
            {
                foreach(string key in new[]{"Enabled","Background","ReducedMotion"})
                {
                    var node=nodes["Field/"+key];
                    SetSwitch(node,FieldFlag(key));
                    Bind(node,()=>{switches[FieldSwitch+key]=!FieldFlag(key);Draw();});
                }
                foreach(string id in FieldNames)Bind(nodes["FieldTarget/"+id],()=>Launch("FieldSettings"+id));
                int kind=Array.IndexOf(FieldNames,file.Substring("FieldSettings".Length));
                var view=DisplayField(nodes["FieldPreview"],kind,1,true,FieldFlag("ReducedMotion"),fieldStrength,960,540,true);
                var track=nodes["Field/Intensity"];
                var grip=(RectTransform)track.Find("Grip");
                var filled=(RectTransform)track.Find("Filled");
                var travel=Rect("Travel",track);Anchor(travel,.04f,0,.96f,1);
                grip.SetParent(travel,false);grip.sizeDelta=new Vector2(18,-4);
                var slider=track.gameObject.AddComponent<Slider>();
                slider.targetGraphic=grip.GetComponent<Image>();slider.handleRect=grip;
                track.gameObject.AddComponent<Image>().color=Color.clear;
                slider.SetValueWithoutNotify(fieldStrength);
                Bind(nodes["Field/Restore"],()=>
                {
                    strengthOverride=false;slider.SetValueWithoutNotify(.8f);
                    Strength(.8f);view.GetType().GetMethod("Strength",InstanceMethod).Invoke(view,new object[]{fieldStrength});
                });
                void Strength(float amount)
                {
                    fieldStrength=Mathf.Round(amount*100)/100;
                    filled.anchorMax=new Vector2(.04f+.92f*fieldStrength,.5f);
                    Enable(nodes["Field/Restore"].GetComponent<Button>(),strengthOverride);
                    Caption("StrengthValue",Mathf.RoundToInt(fieldStrength*100)+"%");
                }
                Strength(fieldStrength);
                slider.onValueChanged.AddListener(value=>
                {
                    strengthOverride=true;Strength(value);
                    view.GetType().GetMethod("Strength",InstanceMethod).Invoke(view,new object[]{fieldStrength});
                });
            }

            void DrawFieldGallery()
            {
                for(int i=0;i<FieldNames.Length;i++)
                {
                    int kind=i,index=galleryLevels[kind],level=FieldLevels[kind][index];
                    var panel=Box(content,FieldNames[kind],(kind-1)*586,0,562,760);
                    SceneSurface.Frame(panel,SceneFrame.Kind.Panel);
                    GameLabel(panel,FieldTitles[kind],20,12,522,64,32,true);
                    var landscape=DisplayField(Place(panel,"Stage",19,88,524,295),kind,level,true,false,.8f,800,450);
                    var anchor=Place(panel,"Badge",9,498,544,225);
                    var solo=Place(anchor,"Anchor",0,0,1,1);
                    var team=Place(anchor,"Roster",0,0,0,0);team.gameObject.SetActive(false);
                    var badge=FieldBadge(kind,level,anchor,solo,team,Place(anchor,"Menu",544,0,0,0));
                    for(int j=0;j<3;j++)
                    {
                        int step=j;
                        GameButton(panel,kind==2?MoonTitles[step]:FieldLevels[kind][step]+" 层",19+j*177,410,170,56,()=>
                        {
                            if(kind==2){badge.Notice(MoonTitles[step],false);return;}
                            galleryLevels[kind]=step;
                            int stacks=FieldLevels[kind][step];
                            LevelBadge(badge,kind,stacks);
                            landscape.GetType().GetMethod("SetLevel",InstanceMethod).Invoke(landscape,new object[]{stacks});
                            foreach(int count in FieldLevels[kind])
                            {
                                var button=panel.Find(count+" 层");
                                bool active=count==stacks;
                                Theme(library).Bind(button.GetComponent<Image>(),ControlFace.Category,active);
                                button.Find("Frame").GetComponent<CanvasGroup>().alpha=active?1:.54f;
                                button.Find("Selection").gameObject.SetActive(active);
                            }
                        },kind!=2&&index==j);
                    }
                    GameLabel(panel,kind==0?"天幕裂纹随层数增加":kind==1?"花庭满层后额外获得重生":"月反应仅提示名称",18,691,526,50,22,true);
                }
            }
        }
    }
}
