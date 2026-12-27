using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        static void CheckPopupPixels(string name,Camera camera,RectTransform root,Texture2D pixels)
        {
            var popup=root.GetComponentInChildren<ChoicePopup>();
            if(!popup)return;
            var panel=popup.Panel;
            if(!panel||panel.IsChildOf(popup.Trigger)||Math.Abs(panel.rect.width-popup.Trigger.rect.width)>1)
                throw new InvalidDataException(name+" detached menu bounds");
            var captions=panel.GetComponentsInChildren<Text>();
            int checkedRows=0;
            foreach(var caption in captions)
            {
                if(string.IsNullOrEmpty(caption.text))continue;
                var r=caption.rectTransform;
                var local=panel.InverseTransformPoint(r.TransformPoint(r.rect.center));
                if(!panel.rect.Contains(local))continue;
                var a=camera.WorldToScreenPoint(r.TransformPoint(r.rect.min));
                var b=camera.WorldToScreenPoint(r.TransformPoint(r.rect.max));
                int bright=0;
                for(int y=Math.Max(0,(int)a.y+2);y<Math.Min(pixels.height,(int)b.y-2);y++)
                for(int x=Math.Max(0,(int)a.x+2);x<Math.Min(pixels.width,(int)b.x-2);x++)
                {
                    Color c=pixels.GetPixel(x,y);
                    if(c.r>.58f&&c.g>.5f)bright++;
                }
                if(bright<6)throw new InvalidDataException($"{name} blank option {caption.text} {a} {b}, culled={caption.canvasRenderer.cull}.");
                checkedRows++;
            }
            if(checkedRows==0)throw new InvalidDataException($"{name} no visible choices, captions {captions.Length}, panel {panel.rect}, content {panel.GetComponent<ScrollRect>().content.rect}.");
        }

        static void CheckDetails(Camera camera,Canvas canvas,string sample,RectTransform root,Dictionary<string,RectTransform> views,bool compact=false)
        {
            void Require(bool pass,string message)
            {
                if(!pass)throw new InvalidDataException(sample+" "+root.rect.size+" "+message);
            }
            void Verify(Texture2D pixels)
            {
                CheckPopupPixels(sample,camera,root,pixels);
                Require(root.childCount>=2,"missing body");
                if(views.ContainsKey("Library")&&views.TryGetValue("PreviewPane",out var stage))
                {
                    var library=views["Library"];
                    if(root.rect.width>=1000)Require(Mathf.Abs(stage.rect.height-library.rect.height)<2,"uneven media panes");
                    else Require(Mathf.Abs(stage.rect.width-library.rect.width)<2&&Bottom(library)>=Top(stage)-1,"overlapping stacked media panes");
                    if(views.TryGetValue("PreviewImage",out var poster))
                        Require(Bottom(poster)>=Bottom((RectTransform)poster.parent)-1&&Top(poster)<=Top((RectTransform)poster.parent)+1,
                            "poster escapes media pane");
                    if(views.TryGetValue("Transport",out var actions))
                        Require(actions.rect.height>=48&&stage.rect.Contains(stage.InverseTransformPoint(actions.TransformPoint(actions.rect.center))),
                            "missing media transport");
                    var candidates=views["Candidates"];
                    var scroll=candidates.GetComponent<ScrollRect>();
                    if(LayoutUtility.GetPreferredHeight(scroll.content)>candidates.rect.height+1)
                    {
                        var thumb=candidates.Find("ScrollTrack/ScrollPosition");
                        Require(thumb&&thumb.GetComponent<Image>().enabled&&!thumb.GetComponent<Image>().raycastTarget,
                            "long media list missing scroll position");
                        scroll.onValueChanged.Invoke(Vector2.zero);
                        Require(((RectTransform)thumb).anchorMin.y<.001f,"media position failed to reach end");
                        scroll.onValueChanged.Invoke(Vector2.up);
                    }
                }
                if(views.TryGetValue("Detail/page:logs",out var logSplit)&&logSplit.rect.width>1000)
                {
                    var bars=logSplit.GetComponentsInChildren<ScrollRect>();
                    Require(bars.Length>=2&&bars.Take(2).All(list=>list.GetComponent<Image>().sprite&&list.content.GetComponentInChildren<PreferenceGroup>()),
                        "missing fixed log surfaces");
                    Require(Math.Abs(bars[0].viewport.rect.height-bars[1].viewport.rect.height)<2&&Math.Abs(logSplit.rect.height-bars[0].viewport.rect.height)<4,
                        "log navigation and content must share viewport height");
                }
                var panels=root.Cast<RectTransform>().Where(r=>!r.TryGetComponent<LayoutElement>(out var cell)||!cell.ignoreLayout).ToArray();
                var header=panels[0];
                var body=panels[1];
                Require(body.rect.height>240,"insufficient workspace "+body.rect);
                float Bottom(RectTransform r)=>root.InverseTransformPoint(r.TransformPoint(r.rect.min)).y;
                float Top(RectTransform r)=>root.InverseTransformPoint(r.TransformPoint(r.rect.max)).y;
                Require(Bottom(header)>=Top(body)-1,"header overlapped body");
                if(panels.Length==3)Require(Bottom(body)>=Top(panels[2])-1,"footer overlapped body");
                if((views.ContainsKey("TacticSplit")||views.ContainsKey("BooksSplit"))&&root.rect.width>1100)
                {
                    Require(panels.Length==3&&(views.ContainsKey("ApplyTactics")||views.ContainsKey("FinishBooks")||views.ContainsKey("FinishArticle")||views.ContainsKey("SaveBook")),"missing fixed action");
                    Require(Bottom(header)-Top(body)<56,"navigation shifted down");
                    void Visible(string key)
                    {
                        Require(views.TryGetValue(key,out var row)&&row.rect.width>=90&&row.rect.height>=44&&
                            Top(row)<=Top(body)+1&&Bottom(row)>=Bottom(body)-1,"not accessible on the first screen: "+key);
                    }
                    Visible(views.ContainsKey("TacticSplit")?"TabHome":"BooksMine");
                    var nav=(RectTransform)body.GetChild(0);
                    var sheet=(RectTransform)body.GetChild(1);
                    foreach(var pane in new[]{nav,sheet})
                    {
                        Require(Math.Abs(Top(pane)-Top(body))<1&&Math.Abs(Bottom(pane)-Bottom(body))<1,
                            "the two viewport frames must fill the same body");
                        Require(pane.TryGetComponent<Image>(out var frame)&&frame.sprite!=null&&frame.color.a>.1f,
                            "an empty viewport is missing its fixed background");
                        var scroll=pane.GetComponent<ScrollRect>();
                        Require(scroll.content.GetComponentInChildren<PreferenceGroup>()?.GetComponent<Image>()?.color.a==0,
                            "the primary frame moves with its content");
                    }
                    if(sample is "TacticalHome" or "TacticalStyleOpen")
                    {
                        Visible("Advisor");Visible("Chatter1");Visible("SelectStyle");
                        Require(!views["Advisor"].GetComponentsInChildren<Text>().Any(t=>t.text=="启用战术顾问"),"duplicated switch caption");
                    }
                    if(sample is "TacticalHome" or "TacticalModels" or "TacticalServices" or "TacticalStyleOpen")
                    {
                        var trigger=views[sample is "TacticalHome" or "TacticalStyleOpen"?"SelectStyle":"SelectProvider"];
                        Require(trigger.GetComponent<Image>() is {} face&&face.sprite!=null&&face.color.a>.8f,"missing field face");
                        if(sample is "TacticalServices" or "TacticalStyleOpen")
                        {
                            var menu=root.GetComponentInChildren<ChoicePopup>();
                            var rect=menu.Panel;
                            Require(menu.Trigger==trigger&&!rect.IsChildOf(sheet)&&Math.Abs(rect.rect.width-trigger.rect.width)<1&&
                                Math.Abs(Top(rect)-Bottom(trigger)+8)<2&&Bottom(rect)>Bottom(body),"detached or clipped options "+rect.rect.size);
                            Visible(sample=="TacticalServices"?"ProviderOption4":"StyleOption2");
                            if(sample=="TacticalServices")Require(Top(views["InputEndpoint"])>Bottom(rect),"options expanded the form");
                        }
                    }
                    if(sample=="TacticalProjection"){Visible("Projection");Visible("SelectMode");}
                    if(sample=="TacticalPlans"){Visible("ManagePlans");Visible("Rule0");Visible("NewRule");}
                    if(sample=="TacticalRule")Visible("InputNumberC");
                    if(sample=="TacticalModels")
                    {
                        var right=views["TacticSplit"].GetChild(1);
                        var pos=right.Find("ScrollTrack/ScrollPosition");
                        Require(pos&&pos.GetComponent<Image>().enabled&&!pos.GetComponent<Image>().raycastTarget,
                            "long settings page has no passive scroll indicator");
                        var list=right.GetComponent<ScrollRect>();
                        list.onValueChanged.Invoke(Vector2.zero);
                        Require(((RectTransform)pos).anchorMin.y<.001f,"scroll indicator did not reach the bottom");
                        list.onValueChanged.Invoke(Vector2.up);
                        Require(((RectTransform)pos).anchorMax.y>.999f,"scroll indicator did not return to the top");
                    }
                    if(sample=="TacticalAdvice"){Visible("Depth");Visible("OpenServices");}
                    if(sample=="TacticalModels"){Visible("InputEndpoint");Visible("InputModel");Visible("TestConnection");}
                    if(sample=="TacticalCatalog")
                    {
                        Visible("BookSearch");Visible("SelectSource");Visible("SelectChapter");Visible("ReadBook9");
                        Require(views["ReadBook0"].rect.width>=355&&views["ReadBook0"].rect.height>=76&&
                            Math.Abs(Top(views["ReadBook0"])-Top(views["ReadBook1"]))<1,"catalog alignment or density");
                    }
                    if(sample=="TacticalSearch")
                    {
                        Visible("ReadBook0");
                        var lookup=views["BookSearch"];
                        Require(lookup.Find("Clear").gameObject.activeSelf&&
                            lookup.Find("Viewport/Value").GetComponentInChildren<Text>(true)?.text=="血刃术","search draft or clear action missing");
                    }
                    if(sample=="TacticalWorkshop"){Visible("InputBookTitle");Visible("EditArticle0");}
                    if(sample=="TacticalEntry"){Visible("InputArticle");Visible("LinkObject");}
                    if(sample=="TacticalKnowledge")
                    {
                        Visible("Library0");Visible("Library3");
                        foreach(string id in new[]{"Library0","Library1","Library2","Library3"})
                        {
                            var labels=views[id].GetComponentsInChildren<TMPro.TMP_Text>().Where(t=>!string.IsNullOrEmpty(t.text)&&
                                (t.isActiveAndEnabled||t.GetComponentInChildren<UnityEngine.UI.Text>()?.isActiveAndEnabled==true)).ToArray();
                            Require(labels.Length==3&&labels.Select(t=>t.name).Distinct().Count()==3,"overlapping or hidden selection captions: "+id);
                        }
                        Require(views["Library0"].rect.height>=116&&views["Library0"].rect.width>=340,"library covers are too small");
                        var field=views["InputNotes"].GetComponent<TMPro.TMP_InputField>();
                        Require(field.lineType==TMPro.TMP_InputField.LineType.MultiLineNewline&&views["InputNotes"].rect.height>=128,"personal experience is not a multiline field");
                        Require(views["PromptPreview"].rect.height>70,"prompt was clipped to a single line");
                    }
                }
                if(OpeningSample(sample))VerifyOpeningSheet(sample,body,views,Require);
                foreach(var panes in root.GetComponentsInChildren<DetailPanes>())
                {
                    var left=(RectTransform)panes.transform.GetChild(0);
                    var right=(RectTransform)panes.transform.GetChild(1);
                    var space=(RectTransform)panes.transform;
                    float gap=space.InverseTransformPoint(right.TransformPoint(right.rect.min)).x-
                        space.InverseTransformPoint(left.TransformPoint(left.rect.max)).x;
                    Require(gap>=15||Bottom(left)>=Top(right)+15,"overlapping panes");
                    if(gap>=15)Require(Math.Abs(left.rect.width-(space.rect.width-panes.Gap)*panes.Ratio)<2,"pane ratio");
                    if(views.TryGetValue("Media",out var media)&&space.rect.width>=840)
                        Require(media.rect.height>320&&media.rect.width>Mathf.Min(left.rect.width,right.rect.width),"preview remained a thumbnail");
                }
                foreach(var grid in root.GetComponentsInChildren<DetailGridLayout>())
                {
                    var tiles=grid.transform.Cast<RectTransform>().Where(r=>r.gameObject.activeSelf).ToArray();
                    var area=(RectTransform)grid.transform;
                    bool checks=grid.GetComponentsInChildren<CommonSkin>().Any(s=>s.Face==ControlFace.Check);
                    bool records=tiles.Length!=0&&tiles.All(t=>t.TryGetComponent<SelectionCard>(out _));
                    if(sample=="SimulationHand")Require(records,"hand or target first paint lost its record style");
                    if(records)
                    {
                        Require(tiles.All(t=>Mathf.Abs(t.rect.height-80)<1),"catalog grid row height");
                        int rows=tiles.Select(t=>Mathf.RoundToInt(t.anchoredPosition.y)).Distinct().Count();
                        Require(Mathf.Abs(area.rect.height-(rows*80+(rows-1)*grid.Gap))<1,"catalog grid height");
                    }
                    else Require(tiles.Length>0&&area.rect.height>=(checks?CommonSkin.Standard:160),"empty grid");
                    if(checks)Require(tiles.All(t=>t.rect.height>=CommonSkin.Small),"checkbox hit area");
                    else if(tiles[0].TryGetComponent<DetailCard>(out _)&&root.rect.width>=1400)
                    {
                        var viewport=grid.GetComponentInParent<ScrollRect>().viewport;
                        Require(Bottom(tiles.Last())>=Bottom(viewport)-1,"page cut through a card");
                    }
                    for(int i=0;i<tiles.Length;i++)
                    {
                        var tile=tiles[i];
                        Require(tile.rect.width>=Mathf.Min(grid.Minimum,area.rect.width)-1,"unreadable tile "+tile.rect);
                        Require(Bottom(tile)>=Bottom(area)-1,"grid height clipped a tile");
                        foreach(var cell in tile.GetComponentsInChildren<Image>())
                        {
                            if(!cell.transform.Find("Busy")||!DetailLayout.IsTileAction(cell.transform))continue;
                            Require(cell.sprite==null,"preview applied a second button frame to "+cell.name);
                            if(cell.TryGetComponent<CommonSkin>(out var skin)&&skin.Face==ControlFace.DetailEntry)
                            {
                                Require(Mathf.Abs(cell.rectTransform.rect.width-tile.rect.width)<1&&
                                    Mathf.Abs(cell.rectTransform.rect.height-tile.rect.height)<1,"partial card action");
                                var caption=(RectTransform)cell.transform.Find("Label");
                                var start=caption.anchoredPosition;
                                skin.Paint(skin.Selected,true,false,true,false);
                                Require(caption.anchoredPosition==start,"hover moved the caption");
                                skin.Paint(skin.Selected,false,false,false,false);
                            }
                            var text=cell.GetComponentInChildren<TMPro.TMP_Text>();
                            text.ForceMeshUpdate();
                            Require(text.textBounds.size.y<=cell.rectTransform.rect.height+2&&
                                text.textBounds.size.x<=cell.rectTransform.rect.width+2,"caption overflow "+cell.name);
                        }
                        if(i>0)Require(tile.anchoredPosition.x>tiles[i-1].anchoredPosition.x||
                            Top(tile)<=Bottom(tiles[i-1])-15,"overlapping tiles");
                    }
                }
            }
            foreach(var pixels in new[]{new Vector2Int(1920,1080),new Vector2Int(1280,720),new Vector2Int(2520,1080)})
            {
                if(sample=="CustomStartCards"&&Aura.Core.Api.GUI.InventoryCell.Compact(pixels.x,pixels.y)!=compact)continue;
                float scale=Mathf.Sqrt((pixels.x/1920f)*(pixels.y/1080f));
                canvas.scaleFactor=scale;
                root.sizeDelta=new Vector2(pixels.x,pixels.y)/scale-Vector2.one*28;
                if(views.TryGetValue("ResourceGrid",out var gallery))
                {
                    int capacity=DetailGridLayout.PageSize(root.sizeDelta+Vector2.one*28,false);
                    for(int i=0;i<gallery.childCount;i++)gallery.GetChild(i).gameObject.SetActive(i<capacity);
                    if(views.TryGetValue("ResourcePage",out var page))
                        page.GetComponentInChildren<Text>(true).text="1 / "+Mathf.CeilToInt(24f/capacity);
                }
                // Mirror single-line TMP truncation when the editor uses the local UI.Text substitute.
                if(views.ContainsKey("BooksSplit"))
                {
                    Canvas.ForceUpdateCanvases();
                    foreach(var card in root.GetComponentsInChildren<SelectionCard>())
                    foreach(var caption in card.GetComponentsInChildren<TMPro.TMP_Text>().Where(t=>t.maxVisibleLines==1))
                    {
                        var substitute=caption.GetComponentInChildren<Text>();
                        if(!substitute)continue;
                        string full=caption.text;substitute.text=full;
                        float max=substitute.rectTransform.rect.width-2;
                        if(substitute.preferredWidth<=max)continue;
                        int lo=0,hi=full.Length;
                        while(lo+1<hi)
                        {
                            int mid=(lo+hi)/2;
                            substitute.text=full.Substring(0,char.IsHighSurrogate(full[mid-1])?mid-1:mid)+"…";
                            if(substitute.preferredWidth>max)hi=mid;else lo=mid;
                        }
                        substitute.text=full.Substring(0,lo>0&&char.IsHighSurrogate(full[lo-1])?lo-1:lo)+"…";
                    }
                }
                Render(camera,canvas,pixels.x==1920?sample:sample+"-"+pixels.x+"x"+pixels.y,pixels.x,pixels.y,Verify);
                if(sample=="TacticalDaily"&&views.ContainsKey("OpenTraces"))
                {
                    var scroll=views["OpenTraces"].GetComponentInParent<ScrollRect>();
                    scroll.verticalNormalizedPosition=0;scroll.onValueChanged.Invoke(Vector2.zero);
                    Render(camera,canvas,"TacticalTrace-"+pixels.x+"x"+pixels.y,pixels.x,pixels.y,Verify);
                    scroll.verticalNormalizedPosition=1;scroll.onValueChanged.Invoke(Vector2.up);
                }
            }
            // Narrow detached host: force a column-count change without replacing the view.
            root.sizeDelta=new Vector2(780,1080);
            Render(camera,canvas,null,1280,1080,Verify);
        }
    }
}
