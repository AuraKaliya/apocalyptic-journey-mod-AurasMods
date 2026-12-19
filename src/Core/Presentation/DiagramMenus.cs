using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class DiagramCanvasView
{
    // All temporary editing UI belongs to this binding. It never commits on blur or rebinding.
    private sealed class Suggestion
    {
        internal string Title="", Hint="", Help="", Icon="";
        internal bool Dangerous;
        internal Action Run=null!;
    }
    private RectTransform? popup;
    private Rect menuRect;
    private int selection,scrollTop,rowsShown,consumedBack=-1,pressFrame;
    private float rowStart;
    private Graphic? hintLabel,menuGuide;
    private readonly List<Suggestion> choices=new(),matches=new();
    private readonly List<(Image Plate,DiagramGlyph Icon,Graphic Title,Graphic Hint)> menuRows=new();
    private TMP_InputField? input;
    private InputField? sampleInput;
    private Action<string>? commit;
    private string Typed => input!=null ? input.text : sampleInput!=null ? sampleInput.text : "";
    private int hovered=-1,menuPointer=int.MinValue;
    private Suggestion? pressedItem;
    private int pressedRow=-1;
    private bool Numeric,percent,allowPercent;
    private Vector2? pendingPort;
    private bool Asking => input!=null || sampleInput!=null;

    private static Image Plate(Transform parent,string name,Rect r,Color bg,bool receive=false)
    {
        var box=Child(name,parent);
        box.gameObject.layer=parent.gameObject.layer;
        Place(box,r);
        var plate=box.gameObject.AddComponent<Image>();plate.raycastTarget=receive;plate.color=bg;
        return plate;
    }
    private Graphic MenuText(string text,Rect rect,float size,Color c,bool bold=false,bool right=false)
    {
        var label=CaptionAt(popup!,"PopupLabel");
        Place(label.rectTransform,rect);
        Typeset(label,text,size,bold,c,right);
        return label;
    }
    private void Dismiss(bool restore)
    {
        if(popup==null)return;
        var old=popup;
        popup=null;commit=null;input=null;sampleInput=null;hintLabel=menuGuide=null;pendingPort=null;
        menuRows.Clear();choices.Clear();matches.Clear();hovered=-1;
        ResetMenuPress();
        old.gameObject.SetActive(false);
        Destroy(old.gameObject);
        if(gestureLayer!=null)gestureLayer.SetVerticesDirty();
        if(restore)RestoreFocus();
    }
    private void PlacePopup(Rect r)
    {
        popup=Child("DiagramOverlay",scene);
        popup.gameObject.layer=gameObject.layer;
        pressFrame=Time.frameCount;
        menuRect=new Rect(Mathf.Clamp(r.x,6,Width-r.width-6),Mathf.Clamp(r.y,6,Height-r.height-6),r.width,r.height);
        Place(popup,menuRect);
        var a=Child("Surface",popup);Stretch(a);
        a.gameObject.AddComponent<CanvasRenderer>();
        var bg=a.gameObject.AddComponent<DiagramInk>();
        bg.raycastTarget=false;
        bg.Draw=m=>
        {
            var panel=new Rect(0,0,a.rect.width,a.rect.height);
            Octagon(m,new Rect(1,5,panel.width+2,panel.height+1),7,new Color(.016f,.01f,.08f,.75f));
            Octagon(m,panel,8,Selection);Octagon(m,Pad(panel,-1.7f),7,new Color32(28,24,54,255));
            if(panel.height>90)
            {
                Corners(m,panel,.68f,Selection);
                Line(m,new Vector2(20,panel.height-98),new Vector2(panel.width-20,panel.height-98),1,Edge);
            }
        };
    }
    private void InputBox(Rect rect,string value,bool search)
    {
        var surface=Plate(popup!,"Value",rect,Night,true);
        var vp=Child("Viewport",surface.transform);
        Place(vp,new Rect(8,0,rect.width-16,rect.height));
        vp.gameObject.AddComponent<RectMask2D>();
        var text=CaptionAt(vp,"Text"); Stretch(text.rectTransform);
        Typeset(text,value,17,false,Caption);
        void Changed(string v)
        {
            if(popup==null)return;
            if(search)Filter(v);
            else if(Numeric&&hintLabel!=null)
                Typeset(hintLabel,ValidNumber(v)?"Enter 确认    Esc 取消":"请输入有效数值",15,false,ValidNumber(v)?Muted:Negative,false,true);
        }
        if(text is TMP_Text tmp)
        {
            input=surface.gameObject.AddComponent<TMP_InputField>();
            input.targetGraphic=surface;
            input.textViewport=vp;input.textComponent=tmp;input.lineType=TMP_InputField.LineType.SingleLine;
            input.richText=false;input.characterLimit=Numeric?32:search?80:256;
            input.SetTextWithoutNotify(value);
            input.onValueChanged.AddListener(Changed);
            input.Select();input.ActivateInputField();
        }
        else
        {
            sampleInput=surface.gameObject.AddComponent<InputField>();
            sampleInput.targetGraphic=surface;
            sampleInput.textComponent=(Text)text;
            sampleInput.characterLimit=Numeric?32:search?80:256;
            sampleInput.SetTextWithoutNotify(value);
            sampleInput.onValueChanged.AddListener(Changed);
            sampleInput.Select();sampleInput.ActivateInputField();
        }
    }
    private static System.Globalization.CultureInfo NumericLocale => System.Globalization.CultureInfo.InvariantCulture;
    private static bool ReadNumber(string value,out double number)=>
        double.TryParse(value.Trim().TrimEnd('%','％'),System.Globalization.NumberStyles.Float,NumericLocale,out number)&&double.IsFinite(number);
    private bool ValidNumber(string v)
    {
        if(string.IsNullOrWhiteSpace(v))return true;
        string trimmed=v.Trim();
        bool suffix=trimmed.EndsWith("%",StringComparison.Ordinal)||trimmed.EndsWith("％",StringComparison.Ordinal);
        if(suffix && (!allowPercent||trimmed.Length<2||trimmed.Substring(0,trimmed.Length-1).IndexOfAny(new[]{'%','％'})>=0))return false;
        return ReadNumber(trimmed,out var value) && Math.Abs(value)<=(percent||suffix?1e8:1e6);
    }
    private string Step(string v,int delta)
    {
        var trimmed=v.Trim();
        if(!ValidNumber(trimmed))return v;
        double current=0;
        if(trimmed.Length!=0&&!ReadNumber(trimmed,out current))return v;
        bool suffix=percent||trimmed.EndsWith("%",StringComparison.Ordinal)||trimmed.EndsWith("％",StringComparison.Ordinal);
        string result=(current+delta).ToString("G14",NumericLocale)+(suffix?"%":"");
        return ValidNumber(result)?result:v;
    }
    private void EditField(DiagramNode node,DiagramField f,Rect box,Vector2 at)
    {
        void Change(string text)=>Emit(new DiagramGesture(DiagramGestureKind.EditField,node.Id,f.Id,text:text));
        if(f.Kind=="status"){Change("");return;}
        if(f.Kind=="choice")
        {
            for(int j=0;j<f.Options.Count;j++)
            {
                int index=j;
                Offer(f.Captions[j],()=>Change(f.Options[index]),hint:f.Value==f.Captions[j]?"当前":"");
            }
            Menu(new Vector2(box.x,box.yMax+4),f.Label,false,254);
            return;
        }
        Numeric=f.Kind=="number";
        allowPercent=f.AllowPercent;
        percent=f.Value.EndsWith("%",StringComparison.Ordinal)||f.Value.EndsWith("％",StringComparison.Ordinal);
        if(Numeric && (at.x<box.x+26*scale||at.x>box.xMax-26*scale))
        {var v=Step(f.Value,at.x<box.center.x?-1:1);if(v!=f.Value)Change(v);return;}
        float w=Numeric?216:342;
        PlacePopup(new Rect(box.center.x-w*.5f,box.center.y-22,w,77));
        commit=Change;
        hintLabel=MenuText("",new Rect(3,45,w-6,27),15,Muted);
        Typeset(hintLabel,"Enter 确认    Esc 取消",15,false,Muted,false,true);
        InputBox(new Rect(6,5,w-12,37),f.Value,false);
    }

    private DiagramGesture WireRequest(DiagramLink w,DiagramGestureKind kind,Vector2 at,int index=0,string? type=null)
    {
        var p=World(at);
        return new DiagramGesture(kind,w.From,w.Output,w.To,w.Input,p.x,p.y,factor:index,text:type);
    }
    private void Offer(string title,Action run,string icon="",string hint="",string help="",bool danger=false)
        =>choices.Add(new Suggestion{Title=title,Hint=hint,Help=help,Run=run,Icon=icon,Dangerous=danger});

    private void ContextAt(Vector2 at)
    {
        var pin=Full?HitSocket(at):null;
        if(pin!=null){CreationMenu(at,pin,null);return;}
        if(HitNode(at) is {} n)
        {
            void Act(DiagramGestureKind op)=>Emit(new DiagramGesture(op,n.Id));
            Offer("复制",()=>Copy(n.Id),"Stack","Ctrl + C");
            Offer("创建副本",()=>Act(DiagramGestureKind.Duplicate),"Stack","Ctrl + D");
            if(n.Folded)Offer("展开组合",()=>Act(DiagramGestureKind.Fold),"Layers");
            else Offer("建立分组",()=>Act(DiagramGestureKind.Group),"Layers","Ctrl + G");
            if(n.Folded||n.Group.Length!=0)
                Offer("解除分组",()=>Act(DiagramGestureKind.Ungroup),"Layers","Ctrl + Shift + G");
            Offer("定位节点",()=>Act(DiagramGestureKind.Focus),"Fit","Shift + F");
            if(!n.Folded)
            {
                bool favorite=model.Catalog.Any(t=>t.Id==n.TypeId&&t.Favorite);
                Offer(favorite?"取消收藏":"加入收藏",()=>Act(DiagramGestureKind.ToggleFavorite),"Fav");
            }
            Offer("删除",()=>Act(DiagramGestureKind.Delete),"Delete","Delete","移除选区及相关连线，保留前后断开状态。",true);
            if(n.CanJoin)
            {
                string before="",after="";
                bool Included(DiagramNode step)=>n.Selected?step.Selected:step==n;
                foreach(var edge in model.Links)
                {
                    if(!Terminals(edge,out var from,out var to)||from.Port.SignalType!="Execution")continue;
                    if(Included(to.Node)&&!Included(from.Node))before=from.Node.Title;
                    if(Included(from.Node)&&!Included(to.Node))after=to.Node.Title;
                }
                if(before.Length>0&&after.Length>0)
                    Offer("删除并衔接",()=>Act(DiagramGestureKind.DeleteAndJoin),"Link","","删除后  "+before+" → "+after,true);
            }
            Menu(at,n.Title,false);return;
        }
        var link=HitWire(at,out int index,out bool onPoint);
        if(link==null){CreationMenu(at,null,null);return;}
        Highlight(link);
        if(Terminals(link,out var source,out var dest))
        {
            if(source.Port.SignalType=="Execution")
                Offer("插入节点",()=>CreationMenu(at,null,link),"Plus","","在这两个执行步骤之间插入。");
            if(onPoint)Offer("移除转接点",()=>Emit(WireRequest(link,DiagramGestureKind.RemoveWaypoint,at,index)),"Less");
            else Offer("添加转接点",()=>Emit(WireRequest(link,DiagramGestureKind.AddWaypoint,at,index)),"Pin");
            Offer("断开连线",()=>Emit(WireRequest(link,DiagramGestureKind.Disconnect,at)),"Link",danger:true);
            Menu(at,source.Node.Title+" → "+dest.Node.Title,false,440);
        }
    }

    private void CreationMenu(Vector2 at,Socket? pin,DiagramLink? wire)
    {
        var q=World(at);
        foreach(var t in model.Catalog)
        {
            if(!t.Enabled)continue;
            if(wire!=null)
            {
                if(!t.CanInsert)continue;
                Offer(t.Title,()=>Emit(WireRequest(wire,DiagramGestureKind.InsertNode,at,type:t.Id)),t.Icon,t.Category,t.Description);
            }
            else if(pin is Socket origin)
            {
                var possible=t.Ports.Where(origin.Port.Accepts).ToArray();
                foreach(var port in possible)
                {
                    string label=t.Title+(possible.Length>1?" · "+port.Label:"");
                    Offer(label,()=>Emit(new DiagramGesture(origin.Port.Output?DiagramGestureKind.CreateFromOutput:
                        DiagramGestureKind.CreateFromInput,origin.Node.Id,origin.Port.Id,endPort:port.Id,x:q.x,y:q.y,text:t.Id)),
                        t.Icon,t.Category,t.Description);
                }
            }
            else Offer(t.Title,()=>Emit(new DiagramGesture(DiagramGestureKind.CreateNode,x:q.x,y:q.y,text:t.Id)),t.Icon,t.Category,t.Description);
        }
        var point=at+new Vector2(at.x>Width*.56f?-452:12,10);
        string title=pin.HasValue?"可连接节点 · "+pin.Value.Port.Label:"添加节点";
        if(wire!=null&&Terminals(wire,out var first,out var last))title="插入 · "+first.Node.Title+" → "+last.Node.Title;
        Menu(point,title,true,440);
        pendingPort=pin?.Position;
        gestureLayer.SetVerticesDirty();
    }
    private void Menu(Vector2 point,string title,bool search,float width=390)
    {
        Numeric=false;
        rowStart=search?112:55;
        rowsShown=Math.Clamp(choices.Count,1,search?9:10);
        PlacePopup(new Rect(point.x,point.y,width,rowStart+rowsShown*39+106));
        MenuText(title,new Rect(19,8,width-38,40),20,Selection,true);
        if(search)
        {
            MenuText("搜索",new Rect(18,56,48,39),16,Muted);
            InputBox(new Rect(66,56,width-85,39),"",true);
        }
        for(int i=0;i<rowsShown;i++)
        {
            float y=rowStart+i*39;
            var plate=Plate(popup!,"Choice",new Rect(13,y,width-26,37),Color.clear);
            var icon=DiagramGlyph.Add(plate.transform,"",new Vector2(19,0),19,Selection);
            menuRows.Add((plate,icon,MenuText("",new Rect(50,y,width-168,37),17,Caption),
                MenuText("",new Rect(width-117,y,94,37),14,Muted,false,true)));
        }
        hintLabel=MenuText("",default,16,Muted);
        menuGuide=MenuText("↑↓ 选择    Enter 确认    Esc 取消",default,14,Selection);
        Filter("");
    }

    private void Filter(string query)
    {
        matches.Clear();ResetMenuPress();
        string probe=query.Trim();
        foreach(var item in choices)
        {
            if(probe.Length==0 || item.Title.IndexOf(probe,StringComparison.OrdinalIgnoreCase)>=0 ||
               item.Hint.IndexOf(probe,StringComparison.OrdinalIgnoreCase)>=0 || item.Help.IndexOf(probe,StringComparison.OrdinalIgnoreCase)>=0)
                matches.Add(item);
        }
        scrollTop=selection=0;hovered=-1;
        rowsShown=Math.Clamp(matches.Count,1,menuRows.Count);
        menuRect.height=rowStart+rowsShown*39+106;
        Place(popup!,menuRect);
        Place(hintLabel!.rectTransform,new Rect(22,menuRect.height-86,menuRect.width-44,48));
        Place(menuGuide!.rectTransform,new Rect(22,menuRect.height-36,menuRect.width-44,26));
        PaintMenu();
    }
    private void PaintMenu()
    {
        if(hintLabel==null)return;
        for(int i=0;i<menuRows.Count;i++)
        {
            var (plate,icon,title,hint)=menuRows[i];
            int j=scrollTop+i;
            bool valid=j<matches.Count, hot=j==selection;
            plate.color=valid&&hot?new Color32(80,62,81,255):Color.clear;
            var item=valid?matches[j]:null;
            icon.SetSymbol(item?.Icon??"");
            icon.color=item?.Dangerous==true?Negative:hot?Selection:Muted;
            Typeset(title,item?.Title??"",17,item!=null&&hot,item?.Dangerous==true?Negative:hot?Selection:Caption);
            Typeset(hint,item?.Hint??"",14,false,Muted,true);
        }
        string tip=matches.Count==0?"没有匹配的节点。":matches[selection].Help;
        if(tip.Length==0 && matches.Count>0)tip=matches[selection].Title;
        if(matches.Count>rowsShown)tip=(selection+1)+" / "+matches.Count+"   "+tip;
        Typeset(hintLabel,tip,15,false,Muted,wrap:true);
    }
    private void PickRow(int index)
    {
        if(matches.Count==0)return;
        selection=Mathf.Clamp(index,0,matches.Count-1);
        scrollTop=Mathf.Clamp(scrollTop,selection-rowsShown+1,selection);
        PaintMenu();
    }
    private void Activate()
    {
        if(!Allowed()){Dismiss(false);return;}
        if(commit!=null)
        {
            string value=Typed;
            if(Numeric&&!ValidNumber(value))return;
            var send=commit;Dismiss(true);send(value);
        }
        else if(selection>=0&&selection<matches.Count)
        {
            var run=matches[selection].Run;
            Dismiss(true);run();
        }
    }
    private int Row(Vector2 at)
    {
        if(!menuRect.Contains(at)||commit!=null)return -1;
        float y=at.y-menuRect.y-rowStart;
        int row=Mathf.FloorToInt(y/39);
        if(at.x<menuRect.x+13||at.x>=menuRect.xMax-13||y-row*39>=37)return -1;
        return row<0||row>=rowsShown||row+scrollTop>=matches.Count?-1:row+scrollTop;
    }
    private void ResetMenuPress()
    {
        menuPointer=int.MinValue;pressedRow=-1;pressedItem=null;
    }
    private bool MenuPointer(PointerEventData data,Vector2 at)
    {
        if(!menuRect.Contains(at))return false;
        if(data.button!=PointerEventData.InputButton.Left||pressedItem!=null)return true;
        int row=Row(at);
        if(row>=0)
        {
            menuPointer=data.pointerId;pressedItem=matches[row];pressedRow=row-scrollTop;
            PickRow(row);
        }
        return true;
    }
    private bool ReleaseMenu(PointerEventData data)
    {
        if(pressedItem==null||menuPointer!=data.pointerId)return false;
        int row=Point(data,out var at)?Row(at):-1;
        bool accepted=row>=0&&row-scrollTop==pressedRow&&matches[row]==pressedItem&&
            data.button==PointerEventData.InputButton.Left&&!data.dragging;
        ResetMenuPress();
        if(accepted){selection=row;Activate();}
        return true;
    }
    private DiagramNodeType? draggedTemplate,originalTemplate;
    private PointerEventData? palettePointer;
    private GameObject? paletteSource;
    private bool OwnsDrop(PointerEventData e)=>palettePointer==e&&paletteSource!=null&&paletteSource==e.pointerDrag;
    private void CancelDrop()
    {
        palettePointer=null;paletteSource=null;originalTemplate=null;
        ClearDrop();
    }
    private bool canPlace;
    private DiagramNodeType? ReadTemplate(PointerEventData e)
    {
        var source=e.pointerDrag;
        if(source==null||e.button!=PointerEventData.InputButton.Left||!source.activeInHierarchy||
           !source.TryGetComponent<Button>(out var button)||!button.isActiveAndEnabled||!button.IsInteractable()||
           source.GetComponentInParent<Canvas>()?.rootCanvas!=GetComponentInParent<Canvas>()?.rootCanvas)return null;
        foreach(Transform icon in source.transform)
        {
            const string prefix="NodeType:";
            if(!icon.name.StartsWith(prefix,StringComparison.Ordinal))continue;
            string id=icon.name.Substring(prefix.Length);
            foreach(var type in model.Catalog)if(type.Id==id&&type.Enabled)return type;
        }
        return null;
    }
    private bool CanDrop(Vector2 p,DiagramNodeType type,out DiagramLink? wire)
    {
        wire=null;
        if(!Inside(p)||overviewScale>0&&overview.Contains(p)||HitNode(p)!=null)return false;
        wire=HitWire(p,out _,out _);
        return wire==null||type.CanInsert&&Terminals(wire,out var source,out _)&&source.Port.SignalType=="Execution";
    }
    private void ClearDrop()
    {
        if(draggedTemplate==null)return;
        draggedTemplate=null;
        Highlight(null);
        gestureLayer.SetVerticesDirty();
    }
    public void OnDrop(PointerEventData data)
    {
        if(!OwnsDrop(data))return;
        var type=originalTemplate;
        CancelDrop();
        if(type==null||!Allowed()||popup!=null||drag!=DragKind.None||ReadTemplate(data)!=type||
           !Point(data,out var p)||!CanDrop(p,type,out var wire))return;
        RestoreFocus();
        var q=World(p);
        Emit(wire==null?new DiagramGesture(DiagramGestureKind.CreateNode,x:q.x,y:q.y,text:type.Id):
            WireRequest(wire,DiagramGestureKind.InsertNode,p,type:type.Id));
        data.Use();
    }
    public override void OnPointerExit(PointerEventData data)
    {
        base.OnPointerExit(data);
        if(data.pointerEnter!=null&&data.pointerEnter.transform.IsChildOf(transform))return;
        ClearDrop();
        if(drag==DragKind.None&&popup==null)Highlight(null);
    }
    public void OnPointerMove(PointerEventData data)
    {
        if(!Allowed()||drag!=DragKind.None||!Point(data,out var p))return;
        lastPoint=ClampPoint(p);
        if(data.dragging&&popup==null&&OwnsDrop(data)&&originalTemplate is {} type)
        {
            draggedTemplate=type;
            canPlace=CanDrop(p,type,out var wire);
            Highlight(canPlace?wire:null);
            gestureLayer.SetVerticesDirty();
            return;
        }
        ClearDrop();
        if(popup!=null)
        {
            int row=Row(p);
            if(row>=0&&row!=hovered){hovered=row;PickRow(row);}
            return;
        }
        if((p-hoverPoint).sqrMagnitude<12)return;
        hoverPoint=p;
        Highlight(HitNode(p)==null?HitWire(p,out _,out _):null);
    }
    private Vector2 hoverPoint;
    private void Highlight(DiagramLink? wire)
    {
        if(hotWire==wire)return;
        hotWire=wire;
        foreach(var layer in layers)if(layer.transform.parent==edgesRoot)layer.SetVerticesDirty();
    }
    private void ScrollMenu(float dy)
    {
        int inc=dy>0?1:-1;
        if(commit==null){PickRow(selection-inc);return;}
        if(!Numeric)return;
        var value=Step(Typed,inc);
        if(value==Typed)return;
        if(input!=null&&input.isFocused)input.text=value;
        if(sampleInput!=null&&sampleInput.isFocused)sampleInput.text=value;
    }
    private void MenuKeys()
    {
        if(Time.frameCount==pressFrame)return;
        if(KeyDown(KeyCode.Escape))
        {
            consumedBack=Time.frameCount;
            Dismiss(true);
            return;
        }
        if(KeyDown(KeyCode.Return)||KeyDown(KeyCode.KeypadEnter)){Activate();return;}
        if(commit==null)
        {
            if(KeyDown(KeyCode.DownArrow))PickRow(selection+1);
            else if(KeyDown(KeyCode.UpArrow))PickRow(selection-1);
        }
        var selected=EventSystem.current?.currentSelectedGameObject;
        if(selected!=null&&selected!=gameObject&&!selected.transform.IsChildOf(transform))Dismiss(false);
    }
}
