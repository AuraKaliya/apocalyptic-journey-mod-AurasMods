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
    private sealed class SheetState
    {
        internal Func<ArchiveSheet> Render=null!;
        internal GameObject? Previous;
        internal readonly float[] Offset=new float[2];
        internal int Focus=-1;
        internal bool Confirmation;
    }
    private readonly Stack<SheetState> sheets=new();
    internal GameObject? OperationPrefab;
    private GameObject? surface,notice;
    private float hideNotice;
    private static readonly Color Ink=new(.21f,.12f,.095f),Wine=new(.45f,.11f,.14f),Ivory=new(1,.94f,.78f);
    private static RectTransform Box(Transform parent,string name,float x,float y,float w,float h)
    {
        var go=new GameObject(name,typeof(RectTransform));go.layer=parent.gameObject.layer;
        var r=(RectTransform)go.transform;r.SetParent(parent,false);
        r.anchorMin=r.anchorMax=r.pivot=Vector2.up;r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);
        return r;
    }
    private static void Remove(ref GameObject? go)
    {
        if(go!=null){go.SetActive(false);Destroy(go);}
        go=null;
    }
    private TMP_Text Label(Transform parent,string text,float x,float y,float w,float h,int size,Color color,bool center=true)
    {
        var node=Box(parent,"Label",x,y,w,h);
        var label=node.gameObject.AddComponent<TextMeshProUGUI>();
        label.font=font;label.fontSharedMaterial=font.material;label.text=text;label.richText=false;label.raycastTarget=false;
        label.color=color;label.fontSize=size;label.enableAutoSizing=center;label.fontSizeMax=size;label.fontSizeMin=16;
        label.alignment=center?TextAlignmentOptions.Center:TextAlignmentOptions.MidlineLeft;
        return label;
    }
    private Button Ribbon(Transform parent,string title,float x,float y,float w,float h,Action run,bool write,int epoch)
    {
        var r=Box(parent,"Action",x,y,w,h);
        var image=r.gameObject.AddComponent<Image>();image.sprite=ribbonArt;image.color=ribbonArt==null?Wine:Color.white;
        Label(r,title,14,3,w-28,h-6,26,Ivory);
        BindButton(r,run,write,epoch);
        return r.GetComponent<Button>();
    }
    public void Message(string text)
    {
        if(closed)return;
        Remove(ref notice);
        notice=Box(transform,"Notice",284,937,1390,84).gameObject;
        var bg=notice.AddComponent<Image>();bg.color=Ink;bg.raycastTarget=false;
        Label(notice.transform,text,16,5,1358,74,26,Ivory);
        hideNotice=Time.unscaledTime+5;
    }
    public void Sheet(Func<ArchiveSheet> render)
    {
        if(closed)return;
        sheets.Push(new SheetState{Render=render,Previous=UnityViewHost.SelectedObject});
        DrawSheet();
    }
    public void Confirm(string title,string consequences,Action commit)
    {
        if(closed)return;
        sheets.Push(new SheetState{Confirmation=true,Previous=UnityViewHost.SelectedObject,Render=()=>{
            var prompt=new ArchiveSheet(title,"");
            prompt.Left.Text(consequences);
            prompt.Left.Button("确认"+title,commit,true);
            return prompt;
        }});
        DrawSheet();
    }
    private void ClearSheets()
    {
        sheets.Clear();Remove(ref surface);
        pages.gameObject.SetActive(true);marks.gameObject.SetActive(true);
        if(tools!=null)tools.SetActive(true);
    }
    private void PopSheet()
    {
        var previous=sheets.Pop().Previous;
        if(sheets.Count==0){Enter(chapter,context,null);RestoreFocus(previous);}
        else DrawSheet();
    }
    private void DrawSheet()
    {
        if(closed||sheets.Count==0)return;
        var state=sheets.Peek();ArchiveSheet model;
        try{model=state.Render();}
        catch(Exception error)
        {
            Diag.For(log,"gui.library.chapter-failed")?.Write(("key",chapter),("reason",error.GetBaseException()));
            model=new ArchiveSheet("暂时无法继续","");model.Left.Text(error.GetBaseException().Message);
        }
        int epoch=++generation;
        Remove(ref surface);
        pages.gameObject.SetActive(false);marks.gameObject.SetActive(false);
        if(tools!=null)tools.SetActive(false);
        surface=OperationPrefab!=null?Instantiate(OperationPrefab,transform,false):Box(transform,"BookOperation",0,0,1920,1080).gameObject;
        var root=surface.transform;
        var controls=new List<Selectable>();
        Button back;
        if(OperationPrefab!=null)
        {
            foreach(var node in root.GetComponentsInChildren<Transform>(true))node.gameObject.layer=gameObject.layer;
            foreach(var label in root.GetComponentsInChildren<TMP_Text>(true))
            {label.font=font;label.fontSharedMaterial=font.material;label.richText=false;}
            root.Find("Shade").gameObject.SetActive(state.Confirmation);
            foreach(string key in new[]{"Left","Right","Confirmation"})
                root.Find(key).gameObject.SetActive((key=="Confirmation")==state.Confirmation);
            var button=root.Find("Back");
            button.GetComponentInChildren<TMP_Text>(true).text=state.Confirmation?"取消":"返回";
            BindButton(button,Back,false,epoch);back=button.GetComponent<Button>();
            if(ribbonArt!=null){var image=button.GetComponent<Image>();image.sprite=ribbonArt;image.type=Image.Type.Simple;image.color=Color.white;}
            surface.SetActive(true);
            if(state.Confirmation)Column(root,model.Left,0,0,0,0,0);
            else{Column(root,model.Left,0,0,0,0,0);Column(root,model.Right,1,0,0,0,0);}
        }
        else
        {
        if(state.Confirmation)
        {
            var shade=Box(root,"Shade",0,0,1920,1080).gameObject.AddComponent<Image>();shade.color=new Color(.08f,.04f,.02f,.55f);
            var panel=Box(root,"Confirmation",542,174,836,720);
            panel.gameObject.AddComponent<Image>().color=new Color(.95f,.86f,.69f);
            Column(panel,model.Left,0,0,0,836,700);
        }
        else
        {
            Column(root,model.Left,0,263,96,726,805);
            Column(root,model.Right,1,1080,96,726,805);
        }
            back=Ribbon(root,state.Confirmation?"取消":"返回",42,105,178,64,Back,false,epoch);
        }
        transform.Find("Close").SetAsLastSibling();
        notice?.transform.SetAsLastSibling();
        var focus=state.Focus>=0&&state.Focus<controls.Count?controls[state.Focus]:back;
        EventSystem.current?.SetSelectedGameObject(focus.gameObject);
        void Column(Transform parent,ArchiveColumn column,int side,float x,float y,float width,float height)
        {
            RectTransform panel,clip;
            if(OperationPrefab!=null)
            {
                panel=(RectTransform)parent.Find(state.Confirmation?"Confirmation":side==0?"Left":"Right");
                width=panel.rect.width;height=panel.rect.height;
                panel.Find("Heading").GetComponent<TMP_Text>().text=column.Title;
                clip=(RectTransform)panel.Find("Body");
            }
            else
            {
                panel=Box(parent,"Column",x,y,width,height);
                Label(panel,column.Title,12,3,width-24,80,39,Wine);
                var rule=Box(panel,"Rule",21,87,width-42,2).gameObject.AddComponent<Image>();rule.color=new Color(.5f,.33f,.16f,.5f);
                clip=Box(panel,"Viewport",18,99,width-88,height-109);
            }
            float viewport=clip.rect.height,w=clip.rect.width-6;
            clip.gameObject.AddComponent<Image>().color=Color.clear;
            clip.gameObject.AddComponent<RectMask2D>();
            var scroll=clip.gameObject.AddComponent<ScrollRect>();
            var content=Box(clip,"Content",0,0,w+6,viewport);
            scroll.viewport=clip;scroll.content=content;scroll.horizontal=false;scroll.scrollSensitivity=70;
            scroll.movementType=ScrollRect.MovementType.Clamped;
            float top=4;
            foreach(var item in column.Items)
            {
                if(item.Run!=null)
                {
                    int index=controls.Count;
                    var button=Ribbon(content,(item.Selected?"◆　":"")+item.Text,10,top,w-16,62,()=>{state.Focus=index;item.Run();},item.Write,epoch);
                    if(item.Role==Api.GUI.GuiActionRole.Danger)button.GetComponentInChildren<TMP_Text>(true).color=new Color(1f,.76f,.66f);
                    else if(item.Selected||item.Role==Api.GUI.GuiActionRole.Primary)
                        button.GetComponentInChildren<TMP_Text>(true).color=new Color(1f,.91f,.57f);
                    button.gameObject.AddComponent<BookReveal>();controls.Add(button);top+=72;
                }
                else if(item.Edit!=null)
                {
                    var field=Box(content,"Input",10,top,w-16,59);
                    field.gameObject.AddComponent<Image>().color=new Color(1,.95f,.78f,.7f);
                    var caption=Label(field,"",12,1,w-40,54,26,Ink,false);
                    var input=field.gameObject.AddComponent<TMP_InputField>();
                    input.textViewport=caption.rectTransform;input.textComponent=caption;input.richText=false;
                    input.lineType=TMP_InputField.LineType.SingleLine;input.SetTextWithoutNotify(item.Text);
                    input.onValueChanged.AddListener(value=>{if(epoch==generation&&!closed)item.Edit(value);});
                    input.gameObject.AddComponent<BookReveal>();controls.Add(input);top+=73;
                }
                else if(item.Image!=null&&art.Icon(item.Image) is Sprite sprite)
                {
                    var image=Box(content,"Art",14,top,w-20,156).gameObject.AddComponent<Image>();
                    image.sprite=sprite;image.preserveAspect=true;image.raycastTarget=false;top+=166;
                }
                else
                {
                    var label=Label(content,item.Text,14,top,w-26,40,25,Ink,false);
                    float h=Mathf.Max(40,label.GetPreferredValues(item.Text,w-26,Mathf.Infinity).y+12);
                    label.rectTransform.sizeDelta=new Vector2(w-26,h);top+=h+8;
                }
            }
            content.sizeDelta=new Vector2(w+6,Mathf.Max(top,viewport));
            void Move(float dy)
            {
                scroll.StopMovement();state.Offset[side]=Mathf.Clamp(content.anchoredPosition.y+dy,0,Mathf.Max(0,top-viewport));
                content.anchoredPosition=new Vector2(0,state.Offset[side]);
            }
            Move(state.Offset[side]);
            scroll.onValueChanged.AddListener(_=>{if(epoch==generation)state.Offset[side]=content.anchoredPosition.y;});
            if(top>viewport)
            {
                Ribbon(panel,"上",width-61,112,58,60,()=>Move(-viewport*.8f),false,epoch);
                Ribbon(panel,"下",width-61,height-85,58,60,()=>Move(viewport*.8f),false,epoch);
            }
        }
    }
}

internal sealed class BookReveal:MonoBehaviour,ISelectHandler
{
    public void OnSelect(BaseEventData data)
    {
        var scroll=GetComponentInParent<ScrollRect>();
        if(scroll==null||scroll.content==null)return;
        var row=(RectTransform)transform;
        float top=-row.anchoredPosition.y,bottom=top+row.rect.height;
        float y=scroll.content.anchoredPosition.y,height=scroll.viewport.rect.height;
        float next=Mathf.Clamp(y,bottom-height,top);
        if(Mathf.Approximately(next,y))return;
        scroll.StopMovement();
        scroll.content.anchoredPosition=new Vector2(0,next);
    }
}
