using System;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            // Native-size specimen made from live prefab instances, not a scaled picture.
            void DrawControlSheet()
            {
                var art=Theme(library);
                var sheet=Box(staging,"ControlSheet",0,0,1408,836);
                var paper=sheet.gameObject.AddComponent<Image>();
                paper.color=new Color32(10,9,40,255);
                paper.raycastTarget=false;
                var divider=Box(sheet,"Divider",0,-38,1,636);
                var line=divider.gameObject.AddComponent<Image>();
                line.color=new Color32(87,68,87,255);line.raycastTarget=false;
                RectTransform Sample(string id,string name,ControlFace face,float x,float y,int w,int h,
                    string text="",bool selected=false,int pt=24,Transform parent=null)
                {
                    var go=Object.Instantiate(library.Prefab(id),parent?parent:sheet,false);
                    go.name=name;
                    var r=(RectTransform)go.transform;
                    r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;
                    r.sizeDelta=new Vector2(w,h);r.anchoredPosition=new Vector2(x,y);
                    if(r.Find("Label") is {} caption)
                    {
                        var label=caption.GetComponent<TMP_Text>();
                        label.text=text;label.fontSize=pt;label.color=Gold;
                        if(face is ControlFace.Switch or ControlFace.Close or ControlFace.Decrease or ControlFace.Increase)
                            caption.gameObject.SetActive(false);
                    }
                    if(go.TryGetComponent<TMP_InputField>(out var field))
                    {
                        field.enabled=false;
                        r.Find("Viewport/Hint").GetComponent<TMP_Text>().text=text;
                        r.Find("Viewport/Value").GetComponent<TMP_Text>().text="";
                    }
                    art.Bind(go.GetComponent<Image>(),face,selected);
                    go.SetActive(true);
                    return r;
                }
                void Title(float x,float y,string value)=>Sample("Section",value,ControlFace.Section,x,y,592,48,value,pt:28);
                Text Copy(string text,float x,float y,int width)=>TextAt(Box(sheet,text,x,y,width,48),text,24,TextAnchor.MiddleLeft);
                Sample("Heading","Title",ControlFace.Heading,-40,348,1240,72,"基础控件",pt:36);
                var close=Sample("TextButton","CloseSheet",ControlFace.Close,628,348,64,64);
                Title(-356,236,"操作按钮");
                Title(356,236,"角色检索");
                var buttons=new RectTransform[3];
                var types=new[]{ControlFace.Ordinary,ControlFace.Primary,ControlFace.Danger};
                for(int i=0;i<3;i++)
                    buttons[i]=Sample("TextButton","Action"+i,types[i],-556+i*200,155,184,52,new[]{"预览","应用","删除"}[i]);
                var search=Sample("SearchBox","Search",ControlFace.Search,356,155,592,52,"搜索角色");
                Title(-356,62,"交互状态");
                for(int i=0;i<6;i++)
                {
                    var face=Sample("TextButton","State"+i,ControlFace.Ordinary,-556+i%3*200,-16-i/3*78,184,52,
                        new[]{"常态","悬停","按下","焦点","等待中","禁用"}[i]);
                    if(i==4)
                    {
                        face.Find("Busy").gameObject.SetActive(true);
                        face.GetComponent<CommonSkin>().Waiting(true);
                    }
                    face.GetComponent<CommonSkin>().Paint(false,i==1,i==2,i==3,i==5);
                    if(i==5)face.Find("Label").GetComponent<TMP_Text>().color=new Color32(184,179,199,255);
                }
                Title(356,62,"开关与复选");
                var left=Sample("Switch","On",ControlFace.Switch,212,-16,108,52,selected:true);
                var right=Sample("Switch","Off",ControlFace.Switch,524,-16,108,52);
                var on=Copy("开启",104,-16,80);
                var off=Copy("关闭",416,-16,80);
                var checks=new RectTransform[3];
                for(int i=0;i<3;i++)
                    checks[i]=Sample("ToggleButton","Check"+i,ControlFace.Check,144+i*201,-94,184,52,
                        new[]{"未勾选","已勾选","部分选中"}[i],i==1);
                checks[2].GetComponent<CommonSkin>().SetCheck(false,true);
                Title(-356,-182,"数值调整");
                Title(356,-182,"分段选择");
                var rows=new RectTransform[2];
                var segments=new RectTransform[2];
                var limits=Sample("ToggleButton","Unlimited",ControlFace.Check,-145,-260,146,52,"不限");
                for(int j=0;j<2;j++)
                {
                    int y=-260-j*78;
                    Copy(j==0?"刷新次数":"回放上限",-577,y,150);
                    var row=rows[j]=Box(sheet,"Stepper"+j,-368,y,216,52);
                    row.gameObject.AddComponent<DetailStepper>();
                    Sample("TextButton","Less",ControlFace.Decrease,-82,0,52,52,parent:row);
                    Sample("InputField","ValueField",ControlFace.Number,0,0,112,52,parent:row);
                    Sample("TextButton","More",ControlFace.Increase,82,0,52,52,parent:row);
                    Copy(j==0?"联机同步":"记录级别",145,y,170);
                    var group=segments[j]=Box(sheet,"Options"+j,438,y,424,52);
                    var options=j==0?new[]{"仅本地","可共享","按声明"}:new[]{"基础","详细","完整"};
                    for(int i=0;i<3;i++)Sample("Segment","Part"+i,ControlFace.Segment,(i-1)*144,0,136,52,options[i],i==1,parent:group);
                }

                Skin(sheet.gameObject,content);
                Bind(close,()=>Show(false));
                foreach(var button in buttons)Bind(button,()=>
                {
                    var copy=content.Find("Notes/Caption")?.GetComponent<Text>();
                    if(copy)copy.text=button.name switch
                    {
                        "Action0"=>"预览　·　普通操作",
                        "Action1"=>"应用　·　主要操作",
                        _=>"删除　·　危险操作"
                    };
                });
                SearchField(search,"乌娜",_=>{});
                void WireSwitch(Transform r,Text display)
                {
                    var skin=r.GetComponent<CommonSkin>();
                    Bind(r,()=>{SetSwitch(r,!skin.Selected);display.text=skin.Selected?"开启":"关闭";});
                }
                WireSwitch(left,on);WireSwitch(right,off);
                foreach(var check in checks)
                {
                    var box=check.GetComponent<CommonSkin>();
                    Bind(check,()=>
                    {
                        box.SetCheck(!box.Selected);
                        check.GetComponentInChildren<Text>().text=box.Selected?"已勾选":"未勾选";
                    });
                }
                foreach(var group in segments)SegmentButtons(group);
                WireValue(rows[0],3,0,999,limits);
                WireValue(rows[1],20,1,500,null);
            }
        }
    }
}
