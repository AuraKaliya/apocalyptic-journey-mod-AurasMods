using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Presentation;
using AuraTools.Opening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // Reuse the actual picker shell, mask, scroll and slots. No battle or player
        // is created in the editor. The inert editor cards use the local game atlas.
        static void PreviewPicker(Camera camera,Canvas canvas,Library library,List<Object> temporary)
        {
            var theme=Theme(library);
            var examples=ExampleSession().Cards.ToDictionary(c=>c.Id);
            examples["sea"]=new Entry{Id="sea",Name="海洋之梦",Cost="0",Rarity=2,Description="获得2层元素。抽1张牌。",Tags="焚毁",Emphasis="元素"};
            string[] deck={"burningcard_2","morning_light_bulwark","card_1","burningcard_1","card_2","solar_return","card_3","spark",
                "card_2","card_1","card_4","sea","card_1","card_3","morning_light_bulwark","card_4","burningcard_2"};
            void Face(RectTransform holder,int index)
            {
                var c=examples[deck[index%deck.Length]];
                var cell=new InventoryCell{Key="Card"+index,Kind="Card",Style="Card",Art=c.Id,ArtKind="Card",
                    W=196,H=296,Text=c.Name,Cost=c.Cost,Rank=c.Rarity,Note=c.Description,Tag=c.Tags,Emphasis=c.Emphasis};
                var face=SceneSurface.Child(holder,"Sample");
                face.sizeDelta=new Vector2(196,296);
                face.anchorMin=face.anchorMax=face.pivot=Vector2.one*.5f;
                face.anchoredPosition=Vector2.zero;
                face.localScale=Vector3.one*Mathf.Min(holder.rect.width/206,holder.rect.height/314);
                SceneSurface.Child(face,"Label").gameObject.AddComponent<TextMeshProUGUI>();
                InventoryLayout.Bind(face,cell,theme,null);
                if(c.Id=="sea")
                {
                    string file=Path.Combine(ReferenceAssets,"GameResources/Icon/Card/海洋之梦.png");
                    if(File.Exists(file))InventoryLayout.Illustrate(face,ExampleSprite("Card/Sea",file,temporary));
                    face.GetComponent<CardDisplay>().SetFrame(OpeningFrame("金卡",temporary),null);
                }
                else
                {
                    InventoryLayout.Illustrate(face,OpeningIllustration(cell,temporary));
                    ApplyExampleFrame(cell,face,temporary);
                }
            }
            void Sample(string name,int width,int height,int count,bool mixed,bool last=false)
            {
                float scale=Mathf.Sqrt(width/1920f*(height/1080f));
                canvas.scaleFactor=scale;
                var frame=SceneSurface.Child(canvas.transform,"PickerSample");
                frame.gameObject.SetActive(false);
                frame.sizeDelta=new Vector2(width,height)/scale;
                frame.anchoredPosition=Vector2.zero;
                var view=CardPickerSurface.Create(frame,theme,null,last?"Choose the next Guidance Card":mixed?"选择下一张指引牌":"选择本场指引牌",
                    last?"Draw pile  30      Discard pile  18":mixed?"抽牌堆  10      弃牌堆  7":"抽牌堆  17");
                var close=view.ActionButton("Cancel",last?"Close & pick first":"关闭并选择首张",false,0);
                view.Footer(1);
                view.Summary.text=last?"Hover to inspect, click to choose. The Natural Morning Star copy costs 1 and gains Burnout and Nihility.":
                    "悬停查看，点击即选。自然晨星生成的副本费用固定为 1，附带【焚毁】和【虚无】。";
                view.Arrange(count,mixed,0);
                int selected=last?count-1:11;
                if(last)
                {
                    view.Reveal(0);
                    view.Cards.content.anchoredPosition=new Vector2(0,view.RowHeight);
                    if(view.VisibleFocus(0)!=view.Columns||view.Visible().First!=0)
                        throw new InvalidDataException("An overscan row received keyboard focus");
                    view.Reveal(0);
                    if(view.Limit<=0||view.Offset!=0)throw new InvalidDataException("Long list did not start at the first row");
                }
                view.Reveal(selected);
                var range=view.Visible();
                var slots=new List<CardPickerSurface.Slot>();
                for(int i=range.First;i<range.End;i++)
                {
                    var slot=view.CreateSlot();
                    view.Position(slot,i);
                    slot.Mark(i==selected,-1,!mixed?"":last?(i<30?"Draw pile":"Discard pile"):(i<10?"抽牌堆":"弃牌堆"));
                    Face(slot.Face,i);
                    slots.Add(slot);
                }
                var current=examples[deck[selected%deck.Length]];
                Face(view.Preview,selected);
                string info=last?string.Join("\n\n",Enumerable.Repeat("Long effect text for an enchanted card with multiple keywords and an additional face.",7)):
                    "获得2层元素。抽1张牌。\n\n<color=#FFE29C>元素</color>　行动后获得层数×2层超凡。\n\n<color=#FFE29C>焚毁</color>　该牌在使用后本场战斗中会消逝，无法再次使用。";
                view.Describe(current.Name,last?"Discard pile":mixed?"二阶  ·  弃牌堆":"二阶  ·  抽牌堆",info);
                if(slots.Any(x=>(x.Pile.text.Length>0)!=mixed))throw new InvalidDataException(name+" source labels");
                PreviewText(frame.gameObject,temporary,null,library);
                var body=view.Body.GetComponentInChildren<Text>(true);
                body.supportRichText=true;
                body.lineSpacing=1.04f;
                view.SizeReading(body.preferredHeight);
                foreach(var text in frame.GetComponentsInChildren<TMP_Text>(true))Object.DestroyImmediate(text);
                frame.gameObject.SetActive(true);
                Render(camera,canvas,name,width,height,_=>
                {
                    void Check(bool ok,string why){if(!ok)throw new InvalidDataException(name+" "+why);}
                    Rect Bounds(RectTransform r)
                    {
                        var a=frame.InverseTransformPoint(r.TransformPoint(r.rect.min));
                        var b=frame.InverseTransformPoint(r.TransformPoint(r.rect.max));
                        return UnityEngine.Rect.MinMaxRect(a.x,a.y,b.x,b.y);
                    }
                    var viewport=Bounds(view.Cards.viewport);
                    var detail=Bounds(view.Preview);
                    var description=Bounds(view.Reading.viewport);
                    var focus=Bounds(slots[selected-range.First].Root);
                    Check(viewport.xMax<detail.xMin&&detail.yMin>description.yMax&&description.yMin>Bounds((RectTransform)close.transform).yMax,"overlapping panes");
                    Check(view.Cards.verticalScrollbar.gameObject.activeSelf==(view.Limit>.01f)&&
                        view.Reading.verticalScrollbar.gameObject.activeSelf==(view.Reading.content.rect.height>view.Reading.viewport.rect.height+.01f),"scrollbar visibility");
                    Check(focus.yMin>=viewport.yMin-1&&focus.yMax<=viewport.yMax+1,"focused card was clipped");
                    Check(slots.Count(x=>x.Corners.enabled)==1&&slots.Count<=view.Columns*6,"focus or row pool");
                    Check(slots.All(x=>x.Face.rect.width*scale>78&&x.Face.rect.height*scale>125),"unreadable face");
                    if(last)
                    {
                        Check(Mathf.Abs(view.Offset-view.Limit)<1&&range.First>0&&range.End==count,"unreachable last row");
                        Check(view.Reading.content.rect.height>view.Reading.viewport.rect.height,"missing keyword scroll");
                        view.ScrollText(10000);
                        Check(view.Reading.content.anchoredPosition.y>0&&Mathf.Abs(view.Offset-view.Limit)<1,"scrolls are coupled");
                    }
                });
                Object.DestroyImmediate(frame.gameObject);
            }
            Sample("CardPicker-1600x900",1600,900,17,false);
            Sample("CardPicker-Mixed-1280x720",1280,720,17,true);
            Sample("CardPicker-Narrow-1024x768",1024,768,17,true);
            Sample("CardPicker-Last-2520x1080",2520,1080,48,true,true);
            Debug.Log("[CoreCommon] Card picker layout, pile labels, first/last rows and reading scroll verified");
        }
    }
}
