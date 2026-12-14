using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Library;

internal sealed partial class ArchiveBookView
{
    private readonly Dictionary<ScrollRect,(string Key,float Position)> reading=new();
    private readonly Dictionary<(ScrollRect,string),float> offsets=new();
    private GameObject? tools;
    private void BindRecord(ArchiveLine? row)
    {
        var state=sources[lists[chapter]];
        if(row!=null)state.Selection=row.Key;
        int epoch=++generation;
        var root=pages.Find(chapter);
        var right=root.Find("Right");
        ArchiveDetails? data=null;
        try{data=row?.Describe?.Invoke();}
        catch(Exception e){Message("资料暂不可用");Diag.For(log,"gui.library.detail-unavailable")?.Write(("reason",e.GetBaseException()));}
        var page=new ArchiveSpread(chapter,context,row,data,state.All){Filters=new Dictionary<string,string>(state.Filters)};
        controller.Bind(page);
        Transform At(string path)=>root.Find(path)??throw new InvalidOperationException("缺少档案节点 "+chapter+"/"+path);
        foreach(var label in root.GetComponentsInChildren<TMP_Text>(true))
        {
            if(!label.name.StartsWith("Value.",StringComparison.Ordinal))continue;
            string key=label.name.Substring(6);
            label.text=key switch{"Name"=>row?.Name??(state.Query==null?"资料暂不可用":"暂无匹配记录"),
                "Note"=>row?.Note??"","Count"=>state.Query==null?"资料暂不可用":"共 "+state.All.Count+" 项",
                _=>data!=null&&data.Fields.TryGetValue(key,out var value)?value:""};
        }
        foreach(var image in right.GetComponentsInChildren<Image>(true))
        {
            if(!image.name.StartsWith("Art.",StringComparison.Ordinal))continue;
            Sprite? sprite=null;
            CharacterAppearance? request=null;
            if(row!=null && image.name=="Art.Avatar")
            {
                request=row.Avatar;
                sprite=art.Card(row);
            }
            else if(row?.Portrait!=null && image.name=="Art.0" && data?.Icons.Count==0)
            {
                request=row.Portrait;
                sprite=art.Body(row).FirstOrDefault();
            }
            else if(data!=null&&int.TryParse(image.name.Substring(4),out int i)&&i>=0&&i<data.Icons.Count)sprite=art.Icon(data.Icons[i]);
            Media.AppearanceSprites.Fit(image,request);
            image.sprite=sprite;image.enabled=sprite!=null;
        }
        foreach(var b in right.GetComponentsInChildren<Button>(true))
        {
            if(!b.name.StartsWith("Jump.",StringComparison.Ordinal))continue;
            string id=b.name.Substring(5);
            BindButton(b.transform,row==null?null:()=>Open(id),false,epoch);
        }
        foreach(var item in page.Labels)At(item.Key).GetComponent<TMP_Text>().text=item.Value;
        foreach(var item in page.Visibility)At(item.Key).gameObject.SetActive(item.Value);
        actor=null;frames=Array.Empty<Sprite>();
        foreach(var item in page.Images)
        {
            var image=At(item.Key).GetComponent<Image>();
            var value=item.Value;
            Media.AppearanceSprites.Fit(image,value.Animate?value.Row?.Portrait:value.Row?.Avatar);
            if(value.Animate)PresentActor(image,value.Row==null?Array.Empty<Sprite>():art.Body(value.Row));
            else{var sprite=value.Row!=null?art.Card(value.Row):art.Icon(value.Icon);image.sprite=sprite;image.enabled=sprite!=null;}
        }
        foreach(var item in page.Fallbacks)At(item.Value).gameObject.SetActive(At(item.Key).GetComponent<Image>().sprite==null);
        foreach(var item in page.Actions)
        {
            var node=At(item.Key);var action=item.Value;
            if(action.Label!=null&&node.GetComponentInChildren<TMP_Text>(true) is {} label)label.text=action.Label;
            BindButton(node,action.Run,action.Write,epoch);
        }
        foreach(var existing in root.GetComponentsInChildren<HoverTableAnchor>(true))existing.enabled=false;
        foreach(var item in page.Hints)
        {
            var node=At(item.Key);HitArea(node);
            var hint=node.GetComponent<HoverTableAnchor>()??node.gameObject.AddComponent<HoverTableAnchor>();
            hint.Parent=()=>(RectTransform)transform;hint.enabled=true;hint.Bind(item.Value);
        }
        foreach(var item in page.Drags)
        {
            var node=At(item.Key);HitArea(node);
            var drag=node.GetComponent<BookDrag>()??node.gameObject.AddComponent<BookDrag>();
            var spec=item.Value;
            drag.Group=spec.Group;drag.Key=spec.Key;drag.Epoch=epoch;
            drag.Drop=key=>{if(spec.Drop!=null)Invoke(epoch,()=>spec.Drop(key),true);};
        }
        foreach(var scroll in right.GetComponentsInChildren<ScrollRect>(true))
        {
            var content=scroll.content;var body=content.GetComponent<TMP_Text>();
            if(body==null)continue;
            if(reading.TryGetValue(scroll,out var last))offsets[(scroll,last.Key)]=content.anchoredPosition.y;
            string key=row?.Key??"";reading[scroll]=(key,0);
            float height=body.GetPreferredValues(body.text,content.rect.width,Mathf.Infinity).y+18;
            float viewport=scroll.viewport.rect.height;
            content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,Mathf.Max(viewport,height));
            scroll.StopMovement();
            content.anchoredPosition=new Vector2(0,Mathf.Clamp(offsets.GetValueOrDefault((scroll,key)),0,Mathf.Max(0,height-viewport)));
            if(scroll.verticalScrollbar!=null)scroll.verticalScrollbar.gameObject.SetActive(height>viewport);
        }
        Remove(ref tools);
        tools=Box(transform,"PageTools",39,532,184,435).gameObject;
        int n=0;
        if(history.Count!=0)Ribbon(tools.transform,"返回原页",0,n++*78,182,64,Back,false,epoch);
        foreach(var tool in page.Tools)Ribbon(tools.transform,tool.Label,0,n++*78,182,64,tool.Run,false,epoch);
    }

    private static Graphic HitArea(Transform node)
    {
        var graphic=node.GetComponent<Graphic>();
        if(graphic==null){graphic=node.gameObject.AddComponent<Image>();graphic.color=Color.clear;}
        graphic.raycastTarget=true;
        return graphic;
    }
    private void BindButton(Transform node,Action? action,bool write,int epoch)
    {
        var b=node.GetComponent<Button>()??node.gameObject.AddComponent<Button>();
        b.targetGraphic=HitArea(node);
        b.onClick.RemoveAllListeners();b.interactable=action!=null;
        var guard=node.GetComponent<BookPress>()??node.gameObject.AddComponent<BookPress>();
        guard.Epoch=epoch;
        if(action!=null)b.onClick.AddListener(()=>{if(guard.Accept())Invoke(epoch,action,write);});
    }
}

internal sealed class BookPress:MonoBehaviour,IPointerDownHandler,IPointerUpHandler
{
    internal int Epoch;
    private int down=-1,released=-1;
    public void OnPointerDown(PointerEventData e){down=Epoch;}
    public void OnPointerUp(PointerEventData e){released=Time.frameCount;}
    internal bool Accept()=>released!=Time.frameCount||down==Epoch;
}

internal sealed class BookDrag:MonoBehaviour,IBeginDragHandler,IDragHandler,IDropHandler,IEndDragHandler
{
    internal string Group="",Key="";
    internal int Epoch;
    internal Action<string>? Drop;
    private int started;
    private CanvasGroup? fade;
    public void OnBeginDrag(PointerEventData e)
    {
        started=Epoch;e.eligibleForClick=false;
        fade=GetComponent<CanvasGroup>()??gameObject.AddComponent<CanvasGroup>();
        fade.alpha=.5f;fade.blocksRaycasts=false;
    }
    public void OnDrag(PointerEventData e){}
    public void OnEndDrag(PointerEventData e)=>Restore();
    private void OnDisable()=>Restore();
    private void Restore(){if(fade!=null){fade.alpha=1;fade.blocksRaycasts=true;}}
    public void OnDrop(PointerEventData e)
    {
        var from=e.pointerDrag?.GetComponent<BookDrag>();
        if(from!=null&&from!=this&&from.started==Epoch&&from.Group==Group&&from.transform.root==transform.root)Drop?.Invoke(from.Key);
    }
}
