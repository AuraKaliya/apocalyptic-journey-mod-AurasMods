using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
            public string Key,Kind,Role,Size,Resource,Text,AccessibleName;
            public bool Selected,Enabled;
            public string[] ChildKeys;
            [NonSerialized] public StudioPart[] Children;
            public GraphSample Diagram;
        }
        [Serializable] sealed class GraphSample
        {
            public NodeSample[] Nodes;
            public WireSample[] Links;
            public double OriginX,OriginY,Scale;
        }
        [Serializable] sealed class NodeSample
        {
            public string Id,Title,Detail;
            public double X,Y,Width,Height;
            public bool Selected;
            public PortSample[] Ports;
        }
        [Serializable] sealed class PortSample {public string Id,Label,Color,SignalType;public bool Output;}
        [Serializable] sealed class WireSample {public string From,Output,To,Input;}
#pragma warning restore 649

        public static void PreviewStudio()
        {
            var library=Read();
            ValidateSources(library);
            var args=Environment.GetCommandLineArgs();
            int option=Array.IndexOf(args,"-auraConfiguration");
            string configuration=option>=0&&args[option+1]=="Debug"?"Debug":"Release";
            var folder=Path.GetFullPath(Path.Combine(Output,"../bin/Aura.Core",configuration,"netstandard2.1"));
            Assembly Load(string name)=>Assembly.Load(File.ReadAllBytes(Path.Combine(folder,name+".dll")));
            Load("Aura.Foundation");
            var api=Load("Aura.Core.Api");
            var core=Load("Aura.Core");
            var type=core.GetType("Aura.Core.Presentation.DiagramCanvasView",true);
            Type Contract(string name)=>api.GetType("Aura.Core.Api.Presentation."+name,true);
            Array ConvertItems<T>(T[] items,string name,Func<T,object[]> convert)
            {
                var shape=Contract(name);
                var array=Array.CreateInstance(shape,items.Length);
                for(int i=0;i<items.Length;i++)array.SetValue(Activator.CreateInstance(shape,convert(items[i])),i);
                return array;
            }
            RenderStudio("CardStudioWelcome");
            RenderStudio("CardStudio");
            RenderStudio("ToolCards");
            void RenderStudio(string filename)
            {
                var parts=JsonUtility.FromJson<StudioSample>(File.ReadAllText(Path.Combine(Output,filename+".json"))).Items;
                var map=parts.ToDictionary(p=>p.Key);
                foreach(var part in parts)part.Children=part.ChildKeys.Select(k=>map[k]).ToArray();
                var root=parts.First();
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
                    GraphSample graph=null;
                    RectTransform Add(Transform parent,StudioPart data)
                    {
                        bool section=data.Resource=="settings.section";
                        string id=data.Kind switch
                        {
                            "Button"=>data.Role switch {"Switch"=>"Switch","Segment"=>"Segment","CheckBox"=>"ToggleButton",_=>"TextButton"},
                            "Search"=>"SearchBox","Input"=>"InputField","Text"=>section?"Section":"Label",
                            "Diagram"=>null,_=>data.Kind
                        };
                        var go=id==null?Rect(data.Key,parent).gameObject:Object.Instantiate(library.Prefab(id),parent,false);
                        go.name="Studio."+data.Key;go.SetActive(true);
                        var rect=nodes[data.Key]=(RectTransform)go.transform;
                        var size=go.GetComponent<LayoutElement>()??go.AddComponent<LayoutElement>();
                        size.minWidth=size.preferredWidth=0;size.flexibleWidth=1;
                        if(data.Kind=="Diagram")
                        {
                            graph=data.Diagram;
                            go.AddComponent<Image>().color=new Color32(13,11,50,255);
                            go.AddComponent<RectMask2D>();return rect;
                        }
                        if(data.Kind=="Column"||data.Kind=="Row"||data.Kind=="Scroll")
                        {
                            var fill=go.GetComponent<Image>();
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
                            int i=0;
                            foreach(var child in data.Children)
                            {
                                var obj=Add(body,child).gameObject;
                                var cell=obj.GetComponent<LayoutElement>();
                                if(StudioLayout.IsRegion(data.Resource))
                                    StudioLayout.Cell(data.Resource,obj,i,child.Kind=="Text",child.Text);
                                else if(data.Resource=="gui.workspace")
                                {
                                    cell.flexibleHeight=i==1?1:0;
                                    if(i==1)cell.minHeight=cell.preferredHeight=48;
                                }
                                i++;
                            }
                            return rect;
                        }
                        bool search=data.Kind=="Search";
                        if(search||data.Kind=="Input")
                        {
                            var field=go.GetComponent<TMP_InputField>();field.enabled=false;
                            size.minHeight=size.preferredHeight=52;
                            if(search)SetIcon(rect.Find("Icon"),"search",temporary);
                            var text=rect.Find(search?"Viewport/Hint":"Viewport/Value").GetComponent<TMP_Text>();
                            text.text=search?data.AccessibleName:data.Text;
                            if(!search)rect.Find("Viewport/Hint").GetComponent<TMP_Text>().text="";
                            text.fontSize=20;text.color=new Color32(205,196,211,255);
                            return rect;
                        }
                        var label=go.GetComponentInChildren<TMP_Text>(true);
                        label.text=data.Text;
                        label.color=Gold;
                        if(data.Kind=="Button"&&StudioLayout.IsCommand(parent))StudioLayout.Availability(go,data.Enabled);
                        if(data.Role=="Switch")
                        {
                            go.GetComponent<Image>().color=Color.clear;
                            label.gameObject.SetActive(true);
                            label.alignment=TextAlignmentOptions.MidlineLeft;
                            label.fontSize=22;label.margin=new Vector4(10,4,120,4);
                            var track=(RectTransform)rect.Find("Track");
                            track.anchorMin=track.anchorMax=new Vector2(1,.5f);
                            track.anchoredPosition=new Vector2(-54,0);
                            var handle=(RectTransform)track.Find("Travel/Handle");
                            handle.anchorMin=handle.anchorMax=new Vector2(data.Selected?1:0,.5f);
                            handle.anchoredPosition=Vector2.zero;
                            if(data.Selected)handle.Find("Gem").GetComponent<Image>().color=GemOn;
                            size.minHeight=size.preferredHeight=50;
                            return rect;
                        }
                        if(data.Kind=="Text")
                        {
                            label.alignment=TextAlignmentOptions.MidlineLeft;
                            label.fontSize=section?26:22;
                            if(!section)label.color=new Color32(229,219,210,255);
                            size.minHeight=size.preferredHeight=section?48:Math.Max(32,data.Text.Length>15&&data.Key=="NodeDescription"?90:32);
                        }
                        else
                        {
                            bool compact=data.Size=="Compact";
                            label.fontSize=compact?20:22;
                            size.minHeight=size.preferredHeight=data.Role=="Segment"?48:compact?40:50;
                            rect.Find("Selection")?.gameObject.SetActive(data.Selected);
                            if(data.Selected&&rect.Find("Selection"))
                            {
                                var selection=rect.Find("Selection");
                                selection.SetAsFirstSibling();
                            }
                            if(StudioLayout.IsCommand(parent)&&data.Role!="Segment"&&!data.Resource.StartsWith("diagram.",StringComparison.Ordinal))
                                StudioLayout.Command(go.GetComponent<Image>(),label,data.Role=="Primary",data.Role=="Danger");
                            if(data.Role=="Danger")label.color=new Color32(244,163,155,255);
                            if(data.Resource.StartsWith("diagram.",StringComparison.Ordinal))
                                DiagramPaletteStyle.Apply(go,data.Resource.Split('/').Last(),data.Resource=="diagram.group",data.Selected);
                        }
                        return rect;
                    }
                    var screen=Add(owner.transform,root);
                    // Match ScaleWithScreenSize's 1920×1080 design rectangle before binding
                    // the production diagram. Batch camera dimensions change again on ReadPixels.
                    Anchor(screen,.5f,.5f,.5f,.5f,-946,-526,946,526);
                    PreviewText(owner,temporary);
                    Canvas.ForceUpdateCanvases();
                    LayoutRebuilder.ForceRebuildLayoutImmediate(screen);
                    Canvas.ForceUpdateCanvases();
                    ApplyGuide(owner,temporary);
                    var surface=nodes["Diagram"];
                    if(graph.Nodes.Length<2||graph.Links.Length==0)throw new InvalidDataException("Expected a connected production graph");
                    var model=Activator.CreateInstance(Contract("ViewDiagram"),
                        ConvertItems(graph.Nodes,"DiagramNode",n=>new object[]{n.Id,n.Title,n.Detail,n.X,n.Y,n.Width,n.Height,n.Selected,
                            ConvertItems(n.Ports,"DiagramPort",p=>new object[]{p.Id,p.Label,p.Output,p.Color,p.SignalType})}),
                        ConvertItems(graph.Links,"DiagramLink",w=>new object[]{w.From,w.Output,w.To,w.Input}),
                        graph.OriginX,graph.OriginY,graph.Scale,"");
                    var target=surface.gameObject.AddComponent(type);
                    type.GetMethod("Bind",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(target,
                        new object[]{"Diagram",model,map["Diagram"].Enabled,null,new Color(.94f,.90f,.81f),Gold,null,null});
                    PreviewText(surface.gameObject,temporary);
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
                            .Invoke(control,new object[]{painting,true,null});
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
