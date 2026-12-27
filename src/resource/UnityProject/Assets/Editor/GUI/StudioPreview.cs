using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.GUI;
using AuraTools.Opening;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // Synthetic player's view tree exported by the card-studio case. No fixtures in the player package.
#pragma warning disable 649
        [Serializable] sealed class StudioSample { public StudioPart[] Items; }
        [Serializable] sealed class StudioPart
        {
            public string Key,Kind,Role,Size,Resource,Text,AccessibleName,Illustration;
            public bool Selected,Enabled;
            public string Layout,DetailBackText;
            public int GridColumns,GridMinimum;
            public float Fraction;
            public string[] ChildKeys;
            [NonSerialized] public StudioPart[] Children;
            [NonSerialized] public bool HeaderClose,HeaderBack;
            [NonSerialized] public string Example;
            [NonSerialized] public InventoryCell Placement;
            [NonSerialized] public Action<string,string> Dispatch;
            public string Pose;
            public BitmapExample Bitmap;
            public PixelExample Pixels;
            public GraphSample Diagram;
            public ProofSample Card;
        }
        [Serializable] sealed class ProofSample
        {
            public string Name,Description,Note,Rgba,Subject,Theme,Effect;
            public int Cost,Rarity,Width,Height;
            public bool Burnout,Retain,Targeted;
        }
        [Serializable] sealed class GraphSample
        {
            public NodeSample[] Nodes;
            public WireSample[] Links;
            public double OriginX,OriginY,Scale;
        }
        [Serializable] sealed class NodeSample
        {
            public string Id,Title,Detail,TypeId,Group;
            public double X,Y,Width,Height;
            public bool Selected,Folded,Issue;
            public PortSample[] Ports;
        }
        [Serializable] sealed class PortSample {public string Id,Label,Color,SignalType;public bool Output;public int Row;}
        [Serializable] sealed class WireSample {public string From,Output,To,Input;}
#pragma warning restore 649

        static string WrapProof(string text)
        {
            if(string.IsNullOrEmpty(text)||text.Length<10||text.Length>40)return text;
            var lines=new List<string>();
            foreach(string part in text.Split('\n'))
            {
                var line=part;
                while(line.Length>11)
                {
                    int at=line.LastIndexOfAny(new[]{'，','。','、','：'},9);
                    int count=at>=4?at+1:Math.Min(10,(line.Length+1)/2);
                    if("。，、：".Contains(line[count].ToString()))count++;
                    lines.Add(line.Substring(0,count));line=line.Substring(count);
                }
                lines.Add(line);
            }
            return string.Join("\n",lines);
        }

        // Build the same disposable uGUI elements in the interactive scene and in batch captures.
        static RectTransform DrawModel(Library library,Transform container,List<Object> temporary,string filename,
            StudioPart root,Dictionary<string,StudioPart> map,Dictionary<string,RectTransform> nodes,out GraphSample canvasGraph,
            StudioPlayer author=null,Func<bool> active=null,Action<string,string> paint=null)
        {
            GraphSample graph=null;
            RectTransform Add(Transform parent,StudioPart data)
            {
                bool section=data.Resource=="settings.section",heading=data.Resource=="settings.heading";
                bool detail=!string.IsNullOrEmpty(root.Layout);
                bool directory=root.Kind=="SettingsColumns"||root.Resource=="tool.card";
                bool custom=data==root&&detail||data.GridColumns>0||DetailCard.IsCard(data.Resource)||DetailStrip.Uses(data.Resource)||data.Resource is "detail.header" or "detail.sheet" or "gui.inventory"||
                    data.Kind is "SplitColumns" or "Image" or "SettingsColumns" or "Hidden";
                string id=custom?null:data.Kind switch
                {
                    "Button"=>data.Role switch {"Category"=>"Tab","Switch"=>"Switch","Segment"=>"Segment","CheckBox"=>"ToggleButton",_=>"TextButton"},
                    "Search"=>"SearchBox","Input" or "ConfirmedInput"=>"InputField","Text"=>heading?"Heading":section?"Section":"Label",
                    "Diagram" or "CardPreview" or "PixelCanvas" or "Progress" or "Slider" or "Bitmap"=>null,_=>data.Kind
                };
                var go=id==null?Rect(data.Key,parent).gameObject:Object.Instantiate(library.Prefab(id),parent,false);
                go.name="Studio."+data.Key;go.SetActive(true);
                var rect=nodes[data.Key]=(RectTransform)go.transform;
                var size=go.GetComponent<LayoutElement>()??go.AddComponent<LayoutElement>();
                size.minWidth=size.preferredWidth=0;size.flexibleWidth=1;
                if(data.Kind=="Hidden"){go.SetActive(false);return rect;}
                if(data.Kind=="Slider"||data.Kind=="Bitmap")
                {
                    StudioMedia(rect,data,temporary,size);return rect;
                }
                if(data.Kind=="PixelCanvas")
                {
                    DrawPixels(rect,author!=null?author.Pixels(data.Key):Drawing(data.Pixels),data.Enabled,active,value=>paint?.Invoke(data.Key,value),temporary);
                    return rect;
                }
                if(data.Kind=="CardPreview")
                {
                    var card=data.Card;
                    bool small=data.Key.StartsWith("LibraryProof/",StringComparison.Ordinal);
                    int w=small?194:data.Key.StartsWith("Mini/",StringComparison.Ordinal)?154:data.Key.StartsWith("Edition/",StringComparison.Ordinal)?226:
                        data.Key.StartsWith("Spot/",StringComparison.Ordinal)?216:data.Key=="RemoteLarge"?450:data.Key=="ExpandedProof"?382:data.Key=="InkProof"?220:data.Key=="Proof"?326:294;
                    int h=Mathf.RoundToInt(w*296f/196);
                    var slot=Object.Instantiate(library.Prefab("Label"),rect,false);
                    var display=(RectTransform)slot.transform;
                    Anchor(display,.5f,.5f,.5f,.5f,-w*.5f,-h*.5f,w*.5f,h*.5f);
                    InventoryLayout.Bind(display,new InventoryCell {Key=data.Key,Kind="Text",Style="Card",Text=card.Name,
                        Cost=card.Cost.ToString(),Note=WrapProof(card.Description),Rank=card.Rarity,W=w,H=h,
                        Tag=(card.Retain?"保留  ":"")+(card.Burnout?"焚毁":"")},Theme(library),null);
                    if(!string.IsNullOrEmpty(card.Rgba))DisplayProof(display,card,temporary);
                    if(!string.IsNullOrEmpty(card.Subject))StyleExample(display,card,temporary);
                    go.AddComponent<StudioProofSlot>().Show(display);
                    slot.SetActive(true);
                    size.minHeight=size.preferredHeight=h;
                    return rect;
                }
                if(data.Resource=="gui.inventory")
                {
                    go.AddComponent<InventoryLayout>();
                    foreach(var part in data.Children)Add(rect,part);
                    return rect;
                }
                if(data.Kind=="SettingsColumns")
                {
                    rect.sizeDelta=new Vector2(962,874);
                    Anchor(Add(rect,data.Children[0]),.018f,.02f,.265f,.975f);
                    Anchor(Add(rect,data.Children[1]),.28f,.02f,.982f,.975f);
                    return rect;
                }
                if(data.Kind=="Image"&&data.Key.StartsWith("Emblem/",StringComparison.Ordinal))
                {
                    var emblem=go.AddComponent<Image>();
                    if(!SetIcon(rect,data.Resource,temporary))throw new InvalidDataException("Unknown module icon "+data.Resource);
                    emblem.preserveAspect=true;emblem.raycastTarget=false;emblem.color=Color.white;
                    return rect;
                }
                if(data.Kind=="Image")
                {
                    if(data.Key=="FieldPreview")
                    {
                        size.minHeight=size.preferredHeight=592;
                        DetailSurface.Picture(go,Theme(library));return rect;
                    }
                    if(!string.IsNullOrEmpty(data.Pose))
                    {
                        MotionExample(rect,data.Pose,temporary);return rect;
                    }
                    // The isolated records contain addresses only. Use an editor-only
                    // marker, not a substitute registered as player artwork.
                    var plate=go.AddComponent<Image>();
                    plate.color=MediaExample(filename)?Color.clear:new Color32(39,36,76,255);
                    if(detail)DetailSurface.Picture(go,Theme(library));
                    if(!string.IsNullOrEmpty(data.Example))
                    {
                        ExamplePicture(rect,data.Example,temporary);
                        size.minHeight=size.preferredHeight=DetailLayout.ImageHeight(rect,root.Layout=="Objects");
                        return rect;
                    }
                    var icon=Rect("MediaSlot",rect);
                    Anchor(icon,.5f,.5f,.5f,.5f,-30,-30,30,30);
                    icon.gameObject.AddComponent<Image>();
                    SetIcon(icon,filename.StartsWith("Role",StringComparison.Ordinal)?"AuraTools/Gui.skin":"AuraTools/Gui.presentation",temporary);
                    size.minHeight=size.preferredHeight=DetailLayout.ImageHeight(rect,root.Layout=="Objects");
                    return rect;
                }
                if(data.GridColumns>0||data.Kind=="SplitColumns")
                {
                    if(data.GridColumns>0)
                    {
                        var grid=go.AddComponent<DetailGridLayout>();
                        grid.Limit=data.GridColumns;grid.Minimum=data.GridMinimum;
                        if(data.Children.Length>0&&data.Children[0].Resource=="detail.subject")grid.Gap=24;
                    }
                    else
                    {
                        var panes=go.AddComponent<DetailPanes>();
                        panes.Ratio=data.Fraction;
                        panes.Portrait=data.Children[1].Resource=="detail.inspector";
                        panes.Gap=panes.Portrait?24:go.GetComponentInParent<DetailLayout>(true)?.Log==true?28:16;
                    }
                    for(int i=0;i<data.Children.Length;i++)
                    {
                        var child=data.Children[i];
                        var cell=Add(rect,child);
                        if(data.GridColumns>0)DetailSurface.Cell(data.Resource,child.Resource,cell.gameObject,i,child.Selected,child.Role=="Switch");
                    }
                    return rect;
                }
                if(data.Kind=="Progress")
                {
                    var track=go.AddComponent<Image>();track.color=new Color32(24,20,50,255);track.raycastTarget=false;
                    var value=Rect("Value",rect);Anchor(value,0,0,Mathf.Clamp01(data.Fraction),1);
                    var bar=value.gameObject.AddComponent<Image>();bar.color=new Color32(104,82,63,255);bar.raycastTarget=false;
                    var caption=Object.Instantiate(library.Prefab("Label"),rect,false);caption.SetActive(true);
                    Anchor((RectTransform)caption.transform,0,0,1,1);
                    var number=caption.GetComponentInChildren<TMP_Text>(true);number.text=data.Text;number.fontSize=20;
                    number.alignment=TextAlignmentOptions.Center;number.color=Gold;
                    size.minHeight=size.preferredHeight=44;
                    return rect;
                }
                if(data.Kind=="Diagram")
                {
                    graph=data.Diagram;
                    go.AddComponent<Image>().color=new Color32(13,11,50,255);
                    go.AddComponent<RectMask2D>();return rect;
                }
                if(data.Kind=="Column"||data.Kind=="Row"||data.Kind=="Scroll")
                {
                    if(data.Resource=="gui.detail-header"&&data.Children.Length>0)
                    {
                        data.Children[^1].HeaderClose=true;
                        if(data.Children.Length==3)data.Children[0].HeaderBack=true;
                    }
                    var fill=go.GetComponent<Image>()??go.AddComponent<Image>();
                    if(DetailCard.IsCard(data.Resource))go.AddComponent<DetailCard>();
                    else if(DetailStrip.Uses(data.Resource))go.AddComponent<DetailStrip>();
                    else if(data.Resource=="detail.header")go.AddComponent<DetailHeaderStack>();
                    else if(data.Resource=="detail.sheet")go.AddComponent<DetailSheet>();
                    else if(custom)go.AddComponent<DetailLayout>();
                    bool scroll=data.Kind=="Scroll",row=data.Kind=="Row";
                    Transform body=scroll?go.GetComponent<ScrollRect>().content:rect;
                    var group=body.GetComponent<HorizontalOrVerticalLayoutGroup>();
                    group.padding=data==root?new RectOffset(16,16,16,16):new RectOffset(0,0,3,3);
                    group.spacing=row?8:scroll?5:8;
                    group.childControlHeight=group.childControlWidth=group.childForceExpandWidth=true;
                    group.childForceExpandHeight=false;
                    group.childAlignment=scroll?TextAnchor.UpperLeft:TextAnchor.MiddleLeft;
                    fill.color=data==root?new Color32(18,15,42,255):scroll?new Color32(16,14,41,255):Color.clear;
                    if(scroll)size.minHeight=size.preferredHeight=44;
                    if(StudioLayout.IsRegion(data.Resource))StudioLayout.Apply(data.Resource,group,fill);
                    else if(scroll&&go.GetComponentInParent<StudioPanes>(true)!=null)StudioLayout.PaneList(group,fill);
                    if(group is DetailLayout frame)
                    {
                        var page=root.Children[1];
                        frame.Configure(root.Layout,page.Children.Length>0&&page.Resource!="gui.inventory"?page.Children[0].Resource:page.Resource,page.Kind=="SplitColumns",fill,Theme(library));
                    }
                    else if(parent.TryGetComponent<DetailGridLayout>(out _))DetailLayout.Tile(group,fill);
                    else if(data.Resource=="gui.detail-header"||data.Resource=="gui.detail-tools")
                    {
                        group.childForceExpandWidth=false;group.spacing=16;
                        group.padding=new RectOffset();
                    }
                    else if(data.Resource=="settings.caption")group.spacing=3;
                    if(directory||detail)ReviewPanel(data,group,fill,size,directory,Theme(library));
                    if(detail||data.Resource is "detail.select" or "detail.dropdown" or "detail.catalog-row")DetailSurface.Panel(data.Resource,group,fill,Theme(library));
                    if(data.Resource=="detail.dropdown")body=ChoicePopup.Attach(body,Theme(library),nodes[root.Key]);
                    int i=0;
                    foreach(var child in data.Children)
                    {
                        var obj=Add(body,child).gameObject;
                        var cell=obj.GetComponent<LayoutElement>();
                        bool reviewed=(directory||detail)&&ReviewCell(data,child,obj,i);
                        if(detail||child.Resource=="detail.selection/Catalog"||data.Resource is "detail.select" or "detail.dropdown" or "detail.catalog-row")DetailSurface.Cell(data.Resource,child.Resource,obj,i,child.Selected,child.Role=="Switch");
                        if(reviewed){i++;continue;}
                        if(StudioLayout.IsRegion(data.Resource))
                            StudioLayout.Cell(data.Resource,obj,i,child.Kind=="Text",child.Text);
                        else if(data.Resource=="gui.workspace")
                        {
                            cell.flexibleHeight=i==1?1:0;
                            if(i==1)cell.minHeight=cell.preferredHeight=48;
                            else if(detail)cell.minHeight=i==0?64:56;
                        }
                        else if(data.Resource=="gui.detail-tools")
                            DetailLayout.ToolCell(cell,i,data.Children.Length);
                        else if(data.Resource=="gui.detail-header")
                            DetailLayout.HeaderCell(cell,i,data.Children.Length,child.HeaderClose);
                        i++;
                    }
                    if(group is DetailLayout owner)DetailSurface.ReturnHint(owner,string.IsNullOrEmpty(root.DetailBackText)?"返回":root.DetailBackText);
                    return rect;
                }
                bool search=data.Kind=="Search";
                if(search||data.Kind is "Input" or "ConfirmedInput")
                {
                    var field=go.GetComponent<TMP_InputField>();field.enabled=false;
                    size.minHeight=size.preferredHeight=52;
                    var text=rect.Find(search?"Viewport/Hint":"Viewport/Value").GetComponent<TMP_Text>();
                    text.text=search?data.AccessibleName:data.Text;
                    if(!search)rect.Find("Viewport/Hint").GetComponent<TMP_Text>().text="";
                    if(search&&(data.Placement!=null||root.Key is "CardStudio" or "BooksWorkspace" or "TacticWorkspace"))
                    {
                        bool filled=data.Text!="";
                        rect.Find("Clear").gameObject.SetActive(filled);
                        if(filled&&data.Dispatch==null)
                        {
                            text.text="";
                            text=rect.Find("Viewport/Value").GetComponent<TMP_Text>();
                            text.text=data.Text;
                        }
                    }
                    text.fontSize=20;text.color=new Color32(205,196,211,255);
                    if(data.Resource=="detail.multiline")DetailSurface.Multiline(field,size);
                    return rect;
                }
                var label=go.GetComponentInChildren<TMP_Text>(true);
                label.text=data.Text;
                label.color=Gold;
                if((directory||detail)&&ReviewLabel(data,rect,label,size,temporary,Theme(library)))return rect;
                if(data.Kind=="Button"&&StudioLayout.IsCommand(parent))StudioLayout.Availability(go,data.Enabled);
                if(data.Role=="Switch")
                {
                    go.GetComponent<Image>().color=Color.clear;
                    label.gameObject.SetActive(!(directory||detail)||map[parent.name.Substring("Studio.".Length)].Resource is not ("settings.row" or "tool.actions"));
                    label.alignment=TextAlignmentOptions.MidlineLeft;
                    label.fontSize=22;label.margin=new Vector4(10,4,120,4);
                    var track=(RectTransform)rect.Find("Track");
                    track.anchorMin=track.anchorMax=new Vector2(1,.5f);
                    track.anchoredPosition=new Vector2(-54,0);
                    if(!label.gameObject.activeSelf)
                    {
                        track.anchorMin=track.anchorMax=new Vector2(.5f,.5f);
                        track.anchoredPosition=Vector2.zero;
                    }
                    var handle=(RectTransform)track.Find("Travel/Handle");
                    handle.anchorMin=handle.anchorMax=new Vector2(data.Selected?1:0,.5f);
                    handle.anchoredPosition=Vector2.zero;
                    if(data.Selected)handle.Find("Gem").GetComponent<Image>().color=GemOn;
                    size.minHeight=size.preferredHeight=CommonSkin.Standard;
                    return rect;
                }
                if(data.Kind=="Text")
                {
                    label.alignment=TextAlignmentOptions.MidlineLeft;
                    label.fontSize=heading?32:section?26:data.Resource=="settings.hint"?19:22;
                    if(!section&&!heading)label.color=new Color32(229,219,210,255);
                    size.minHeight=size.preferredHeight=heading?56:section?48:Math.Max(32,data.Text.Length>15&&data.Key=="NodeDescription"?90:32);
                }
                else
                {
                    bool compact=data.Size=="Compact";
                    label.fontSize=compact?22:data.Size=="Large"?26:24;
                    size.minHeight=size.preferredHeight=compact?CommonSkin.Small:data.Size=="Large"?CommonSkin.Large:CommonSkin.Standard;
                    if(detail)
                    {
                        label.margin=new Vector4(12,3,12,3);
                        label.textWrappingMode=TextWrappingModes.Normal;
                        if(DetailLayout.IsTileAction(rect)&&!parent.TryGetComponent<DetailCard>(out _))DetailLayout.TileAction(go.GetComponent<Image>(),label);
                        DetailLayout.MeasureCaption(go,label);
                    }
                    rect.Find("Selection")?.gameObject.SetActive(data.Selected);
                    if(data.Selected&&rect.Find("Selection"))
                    {
                        var selection=rect.Find("Selection");
                        selection.SetAsFirstSibling();
                    }
                    if(StudioLayout.IsCommand(parent)&&data.Role!="Segment"&&!data.Resource.StartsWith("diagram.",StringComparison.Ordinal))
                        StudioLayout.Command(go.GetComponent<Image>(),label,data.Resource,data.Role=="Danger");
                    if(data.Role=="Danger")label.color=new Color32(244,163,155,255);
                    if(data.Resource.StartsWith("diagram.",StringComparison.Ordinal))
                        DiagramPaletteStyle.Apply(go,data.Resource.Split('/').Last(),data.Resource=="diagram.group",data.Selected);
                }
                return rect;
            }
            var page=Add(container,root);
            var theme=Theme(library);
            foreach(var pair in nodes)
            {
                if(pair.Value.TryGetComponent<Image>(out var surface))PreviewControl(theme,surface,map[pair.Key]);
                var data=map[pair.Key];
                if(!string.IsNullOrEmpty(data.Illustration)&&root.Key=="CardStudio"&&
                    (data.Key=="ArtOriginal"||data.Key.StartsWith("ArtPick/",StringComparison.Ordinal)))
                    IllustrateSample(pair.Value,data.Illustration,temporary);
                if(data.Key.StartsWith("Card/",StringComparison.Ordinal)&&!string.IsNullOrEmpty(data.Illustration))
                    ExampleThumbnail(pair.Value,data.Illustration,temporary);
                if(data.Placement is not {} placement)continue;
                InventoryLayout.Bind(pair.Value,placement,theme,data.Dispatch);
                ApplyExampleFrame(placement,pair.Value,temporary);
                if(!string.IsNullOrEmpty(placement.Art)&&OpeningIllustration(placement,temporary) is {} sprite)
                    InventoryLayout.Illustrate(pair.Value,sprite);
            }
            if(root.Key=="CardStudio"||MediaExample(filename))
            {
                var themeRoot=library.Prefab("ControlTheme").transform;
                StudioLayout.Skin(page,id=>themeRoot.Find(id)?.GetComponent<Image>()?.sprite);
            }
            canvasGraph=graph;
            return page;
        }

        public static void PreviewVisuals()=>PreviewStudioCore(true);
        public static void PreviewStudio()=>PreviewStudioCore(false);
        public static void PreviewTacticalSettings()=>PreviewStudioCore(false,true);
        static void PreviewStudioCore(bool visualsOnly,bool tacticsOnly=false)
        {
            var library=Read();
            ValidateSources(library);
            var core=StudioRuntime.Core;
            Type Contract(string name)=>StudioRuntime.Api.GetType("Aura.Core.Api.Presentation."+name,true);
            void TacticalSettings()
            {
                foreach(var name in new[]{"TacticalHome","TacticalDaily","TacticalStyleOpen","TacticalProjection","TacticalPlans","TacticalRule","TacticalServices","TacticalModels","TacticalAdvice","TacticalKnowledge","TacticalWorkshop","TacticalEntry","TacticalStudy","TacticalCatalog","TacticalSearch"})
                    RenderStudio(name);
            }
            if(tacticsOnly){TacticalSettings();return;}
            foreach(var sample in MediaExamples)RenderStudio(sample.sample);
            RenderStudio("VisualPackOpen");RenderStudio("VisualEffectOpen");
            foreach(var name in new[]{"MediaMusic","MediaEffects","MediaVoice","MediaSkill","MediaCard","MediaPicker","MediaEmpty","MediaOptions","MediaVoiceSettings"})
                RenderStudio(name);
            if(visualsOnly){ExportShowcases(true);return;}
            foreach(var sample in TrialExamples)RenderStudio(sample.sample);
            foreach(var sample in ShelfExamples.Concat(PublicationExamples))RenderStudio(sample.sample);
            RenderStudio("CardStudioTemplate");
            foreach(var sample in StudioExamples)RenderStudio(sample.sample);
            foreach(var sample in FinishingExamples)RenderStudio(sample.sample);
            RenderStudio("ToolCards");
            foreach(string sample in new[]{"PresetMenu","EmojiReceive","EmojiExamples","EmojiExampleCopy","DiagnosticSummary","LogCategories","SimulationHand","RoomWorkspace"})
                RenderStudio(sample);
            PreviewConversation();
            TacticalSettings();
            foreach(string sample in new[]{"RoleOverview","MaterialOverview","MaterialPreview",
                "Settings-records","Settings-logs","Settings-engine","Settings-commands","Settings-storage","Settings-trace","Settings-session"})
                RenderStudio(sample);
            foreach(var row in WindowSamples.Where(w=>OpeningSample(w.sample)))RenderStudio(row.sample);
            RenderStudio("CustomStartCards",true);
            ExportShowcases();

            void RenderStudio(string filename,bool compact=false)
            {
                StudioPart root;
                OpeningPage Opening()
                {
                    var session=ExampleSession();session.CompactCards=compact;
                    return ExampleEditor(session,filename).Render();
                }
                using var author=Finishing(filename)?new StudioPlayer(filename):null;
                var map=author!=null?ParseModel(author.Snapshot(),out root):OpeningSample(filename)
                    ?OpeningModel(Opening(),null,out root)
                    :ReadModel(filename,out root);
                PrepareExamples(filename,map);
                var scene=EditorSceneManager.NewPreviewScene();
                var temporary=new List<Object>();
                try
                {
                    var camera=new GameObject("StudioCamera").AddComponent<Camera>();
                    SceneManager.MoveGameObjectToScene(camera.gameObject,scene);
                    camera.scene=scene;camera.clearFlags=CameraClearFlags.SolidColor;
                    camera.backgroundColor=new Color32(10,8,26,255);
                    camera.orthographic=true;camera.orthographicSize=540;
                    camera.transform.position=Vector3.back*100;
                    var owner=new GameObject("StudioCanvas",typeof(RectTransform),typeof(Canvas));
                    SceneManager.MoveGameObjectToScene(owner,scene);
                    var canvas=owner.GetComponent<Canvas>();
                    canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;canvas.planeDistance=100;
                    var design=new RenderTexture(1920,1080,24);
                    temporary.Add(design);camera.targetTexture=design;
                    Canvas.ForceUpdateCanvases();
                    if(filename=="ToolCards")
                    {
                        ToolCardGuide(library,owner.transform,temporary,true);
                        PreviewText(owner,temporary);
                        Canvas.ForceUpdateCanvases();
                        var page=(RectTransform)owner.transform.Find("ToolCards");
                        LayoutRebuilder.ForceRebuildLayoutImmediate(page);
                        ApplyGuide(owner,temporary);
                        Render(camera,canvas,"ToolCardsProduction",1024,936,_=>CheckToolCards(page));
                        return;
                    }
                    var nodes=new Dictionary<string,RectTransform>();
                    if(author!=null)foreach(var part in map.Values)part.Enabled&=StudioRuntime.Available(part.Key);
                    var screen=DrawModel(library,owner.transform,temporary,filename,root,map,nodes,out var graph,author);
                    foreach(var layer in screen.GetComponentsInChildren<Image>(true))
                    {
                        if(layer.name is not ("StarChart" or "ProofDial" or "VioletBack"))continue;
                        if(layer.transform.GetSiblingIndex()!=0||StudioLayout.FirstContentIndex(layer.transform.parent)==0||
                            layer.raycastTarget||!layer.GetComponent<LayoutElement>().ignoreLayout)
                            throw new InvalidDataException(filename+" misplaced background "+layer.name);
                    }
                    // Match ScaleWithScreenSize's 1920×1080 design rectangle before binding
                    // the production diagram. Batch camera dimensions change again on ReadPixels.
                    Anchor(screen,.5f,.5f,.5f,.5f,-946,-526,946,526);
                    PreviewText(owner,temporary);
                    Canvas.ForceUpdateCanvases();
                    LayoutRebuilder.ForceRebuildLayoutImmediate(screen);
                    Canvas.ForceUpdateCanvases();
                    // The editor substitutes a local font. Its TMP caption cannot supply a measured height.
                    foreach(var part in map.Values)
                    {
                        if(part.Resource!="detail.prompt"||!nodes.TryGetValue(part.Key,out var host))continue;
                        var preview=host.GetComponentInChildren<Text>(true);
                        if(!preview)continue;
                        preview.horizontalOverflow=HorizontalWrapMode.Wrap;
                        var inset=host.GetComponentInChildren<TMP_Text>(true).margin;
                        host.GetComponent<LayoutElement>().minHeight=Mathf.Ceil(preview.preferredHeight+inset.y+inset.w)+8;
                        LayoutRebuilder.ForceRebuildLayoutImmediate(screen);
                        Canvas.ForceUpdateCanvases();
                    }
                    if(MediaExample(filename))
                    {
                        void CheckMenu(Texture2D image)=>CheckPopupPixels(filename,camera,screen,image);
                        Render(camera,canvas,filename,verify:CheckMenu);
                        if(filename is "VisualCards" or "RoleSelection" or "EmojiCanvas" or "VisualBatch" or "VisualRule" or "VisualMaterials" or "VisualPackOpen" or "VisualEffectOpen")
                        {
                            canvas.scaleFactor=2f/3;
                            Render(camera,canvas,filename+"-Small",1280,720,CheckMenu);
                            canvas.scaleFactor=1;
                        }
                        if(filename=="RoleSelection")CheckPortraitLayers(camera,canvas,screen,nodes,temporary);
                        return;
                    }
                    if(!OpeningSample(filename)&&root.Key!="CardStudio")ApplyGuide(owner,temporary);
                    if(!string.IsNullOrEmpty(root.Layout))
                    {
                        CheckDetails(camera,canvas,filename,screen,nodes,compact);
                        if(filename=="CustomStartCards"&&!compact)
                            CheckOpeningFrames(camera,canvas,screen,nodes,temporary);
                        return;
                    }
                    if(author!=null)
                    {
                        if(nodes.TryGetValue("Diagram",out var previewSurface))
                        {
                            var previewFont=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei","Arial"},36);
                            temporary.Add(previewFont);
                            StudioRuntime.Bind(previewSurface,author.Diagram(),false,previewFont,null,null);
                        }
                        RenderFinishing(filename,camera,canvas,nodes,screen);
                        return;
                    }
                    var surface=nodes["Diagram"];
                    if(graph.Nodes.Length<2||graph.Links.Length==0)throw new InvalidDataException("Expected a connected production graph");
                    var font=Font.CreateDynamicFontFromOSFont(new[]{"Microsoft YaHei","SimHei","Arial"},36);
                    temporary.Add(font);
                    var canvasView=StudioRuntime.Bind(surface,StudioRuntime.ReadDiagram(filename),map["Diagram"].Enabled,font,null,null);
                    void CheckFrame(Texture2D frame)
                    {
                        if(surface.rect.width<520||surface.rect.height<300)
                            throw new InvalidDataException("Studio canvas too small "+surface.rect);
                        foreach(string part in new[]{"Connections/Edges","Nodes/Bodies","Ports/Pins"})
                        {
                            var layer=surface.Find("DiagramSpace/"+part);
                            var renderer=layer?layer.GetComponent<CanvasRenderer>():null;
                            var mesh=renderer?renderer.GetMesh():null;
                            if(mesh==null||mesh.vertexCount==0||renderer.cull)
                                throw new InvalidDataException("Unrendered diagram layer "+part);
                            // The actual mesh must fit after the editor host applies its final canvas scale.
                            var box=mesh.bounds;
                            foreach(var vertex in new[]{box.min,box.max})
                            {
                                Vector2 p=surface.InverseTransformPoint(layer.TransformPoint(vertex));
                                var bounds=surface.rect;
                                if(p.x<bounds.xMin-1||p.y<bounds.yMin-1||p.x>bounds.xMax+1||p.y>bounds.yMax+1)
                                    throw new InvalidDataException(part+" clipped at "+frame.width+"x"+frame.height+" "+p+" "+bounds);
                            }
                        }
                        Debug.Log("[CoreCommon] Production studio "+frame.width+"x"+frame.height+" "+surface.rect+" nodes "+graph.Nodes.Length+" / links "+graph.Links.Length);
                    }
                    Render(camera,canvas,filename,verify:CheckFrame);
                    if(filename=="CardStudio")
                    {
                        // A group can have orders of magnitude more fields than an ordinary node.
                        // Check the actual uGUI meshes, including the low-zoom overview and hidden pins.
                        foreach(double zoom in new[]{1d,.5d,.03d})
                        {
                            var dense=StudioRuntime.Session.GetMethod("DenseDiagram").Invoke(null,new object[]{zoom});
                            StudioRuntime.Rebind(canvasView,dense,true);
                            Render(camera,canvas,null,verify:_=>
                            {
                                var layers=surface.Find("DiagramSpace").GetComponentsInChildren<CanvasRenderer>();
                                int largest=layers.Max(layer=>layer.GetMesh()?.vertexCount??0);
                                bool Visible(string name)=>layers.Any(layer=>layer.name==name&&!layer.cull&&
                                    (layer.GetMesh()?.vertexCount??0)>0);
                                if(largest>=65000||!Visible("Bodies")||!Visible("Grid")||Visible("Pins")!=(zoom>=.35))
                                    throw new InvalidDataException("Invalid mesh for 630 fields at "+zoom+" max "+largest);
                                if(zoom==1&&!surface.GetComponentsInChildren<Text>().Any(t=>t.text=="伤害值"))
                                    throw new InvalidDataException("Missing exposed group fields at full size");
                                Debug.Log("[CoreCommon] Studio 630 inputs at "+zoom+" max layer "+largest+" vertices.");
                            });
                        }
                        StudioRuntime.Rebind(canvasView,StudioRuntime.ReadDiagram(filename),map["Diagram"].Enabled);
                        foreach(var pixels in new[]{new Vector2Int(1280,720),new Vector2Int(1600,900),new Vector2Int(2520,1080)})
                        {
                            // The live scaler interpolates the logarithms of width and height, at 0.5.
                            float scale=Mathf.Sqrt((pixels.x/1920f)*(pixels.y/1080f));
                            canvas.scaleFactor=scale;
                            screen.sizeDelta=new Vector2(pixels.x,pixels.y)/scale-Vector2.one*28;
                            Render(camera,canvas,filename+"-"+pixels.x+"x"+pixels.y,pixels.x,pixels.y,CheckFrame);
                        }
                        screen.gameObject.SetActive(false);
                        canvas.scaleFactor=1;
                        // Exercise Core's real paint area, separately from the native DisplayCard asset.
                        var board=Rect("Board",owner.transform);
                        Anchor(board,.5f,.5f,.5f,.5f,-268,-268,268,268);
                        var data=new byte[64*64*4];
                        for(int y=0;y<64;y++)for(int x=0;x<64;x++)
                        {
                            int i=(y*64+x)*4;
                            data[i+(y<32?0:2)]=255;
                            data[i+3]=255;
                        }
                        var viewState=Activator.CreateInstance(Contract("PixelCanvasViewport"));
                        var brush=Enum.Parse(Contract("PixelCanvasGesture"),"Brush");
                        var painting=Activator.CreateInstance(Contract("PixelCanvas"),64,64,data,0xffffffffU,brush,viewState);
                        var boardType=core.GetType("Aura.Core.Presentation.PixelCanvasView",true);
                        var control=board.gameObject.AddComponent(boardType);
                        boardType.GetMethod("Bind",BindingFlags.Instance|BindingFlags.NonPublic)
                            .Invoke(control,new object[]{painting,true,null,null});
                        foreach(var image in board.GetComponentsInChildren<RawImage>())temporary.Add(image.texture);
                        Render(camera,canvas,null,600,600,pixels=>
                        {
                            var top=pixels.GetPixel(304,428);
                            var bottom=pixels.GetPixel(304,172);
                            var grid=board.Find("Transparency/PixelGrid").GetComponent<CanvasRenderer>().GetMesh();
                            if(top.r<.7f||top.b>.3f||bottom.b<.7f||bottom.r>.3f||grid==null||grid.vertexCount<=16)
                                throw new InvalidDataException("Incorrect pixel orientation or grid "+top+" "+bottom);
                            Debug.Log("[CoreCommon] Pixel board orientation and grid verified.");
                        });
                    }
                }
                finally{ClosePreview(scene,temporary);}
            }
        }
    }
}
