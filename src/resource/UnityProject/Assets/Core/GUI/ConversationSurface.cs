#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Aura.Core.Presentation.SceneSurface;
using Face=Aura.Core.Presentation.ConversationInk.Face;
using Mark=Aura.Core.Api.GUI.ConversationSheet.Mark;
using static Aura.Core.Presentation.ConversationInk;

namespace Aura.Core.Presentation
{
    /// <summary>One retained composer, a bounded feed and a movable, non-blocking launcher.</summary>
    public sealed class ConversationSurface : MonoBehaviour
    {
        const int Gold=0xffdb97,Soft=0xbcb6d9,White=0xf6f3ff,Sea=0x94e8d0,Lilac=0xc3b5fc;
        TMP_FontAsset? font;
        Font? preview;
        RectTransform root=null!,panel=null!,port=null!,body=null!,thumb=null!,launcher=null!,tip=null!,emblem=null!,
            title=null!,status=null!,collapse=null!,grip=null!,bar=null!,compose=null!,send=null!,prompt=null!,draft=null!,latest=null!;
        ScrollRect scroll=null!;
        TMP_InputField? input;
        ConversationSheet? model;
        Action<string,string?> emit=null!;
        Action<Vector4>? save;
        readonly List<RectTransform> rows=new(),buttons=new();
        Vector4 layout;
        bool automatic;
        Vector2 lastSize;
        bool dragging,reflowing;
        float width,height;
        string paintedThread="";
        float savedOffset;
        bool savedFollow=true;
        bool folded;
        RectTransform hover=null!,hoverLabel=null!;
        float paintedWidth,paintedHeight;
        readonly List<ConversationSheet.Item> painted=new List<ConversationSheet.Item>();
        public static readonly Vector4 Default=new Vector4(.068f,.56f,454,550);
        public static Vector4 FirstPlacement(Vector2 extent)=>extent.y<900||extent.x<1520?
            new Vector4(.056f,.57f,Mathf.Clamp(extent.x*.238f,302,362),Mathf.Clamp(extent.y*.516f,354,464)):Default;
        public static ConversationSurface Create(Transform parent,TMP_FontAsset? font,Action<string,string?> emit,
            Vector4 placement,Action<Vector4>? persist,Font? preview=null)
        {
            var rect=Child(parent,"PrivateDialog");
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMax=rect.offsetMin=Vector2.zero;
            var view=rect.gameObject.AddComponent<ConversationSurface>();
            view.root=rect;view.emit=emit;view.layout=placement;view.automatic=placement==Default;view.save=persist;view.font=font;view.preview=preview;
            view.Initialize();return view;
        }
        RectTransform Label(RectTransform parent,string name,string value,int size,int tone,bool center=false,bool wrap=false)
        {
            var r=Child(parent,name);
            if(preview!=null)
            {
                var t=r.gameObject.AddComponent<Text>();t.font=preview;t.raycastTarget=false;t.supportRichText=false;
                t.fontSize=size;t.color=SceneFrame.Tint(tone);t.alignment=center?TextAnchor.MiddleCenter:TextAnchor.MiddleLeft;
                t.horizontalOverflow=wrap?HorizontalWrapMode.Wrap:HorizontalWrapMode.Overflow;
                t.verticalOverflow=VerticalWrapMode.Truncate;t.text=value;
                if(!wrap)r.gameObject.AddComponent<RectMask2D>();
            }
            else
            {
                var t=r.gameObject.AddComponent<TextMeshProUGUI>();if(font!=null)t.font=font;
                t.fontSize=size;t.color=SceneFrame.Tint(tone);t.raycastTarget=false;t.richText=false;
                t.alignment=center?TextAlignmentOptions.Center:TextAlignmentOptions.MidlineLeft;
                t.textWrappingMode=wrap?TextWrappingModes.Normal:TextWrappingModes.NoWrap;
                t.overflowMode=TextOverflowModes.Ellipsis;t.text=value;
            }
            return r;
        }
        static void Value(RectTransform label,string text)
        {
            if(label.TryGetComponent<TMP_Text>(out var t)){if(t.text!=text)t.text=text;}
            else label.GetComponent<Text>().text=text;
        }
        static float TextWidth(RectTransform t)
        {
            if(t.TryGetComponent<TMP_Text>(out var tmp))return Mathf.Ceil(tmp.GetPreferredValues(tmp.text).x);
            return Mathf.Ceil(t.GetComponent<Text>().preferredWidth);
        }
        static float Measure(RectTransform t,float width)
        {
            if(t.TryGetComponent<TMP_Text>(out var tmp))return Mathf.Ceil(tmp.GetPreferredValues(tmp.text,width,100000).y)+6;
            t.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,width);
            return Mathf.Ceil(t.GetComponent<Text>().preferredHeight)+6;
        }
        static void Fill(RectTransform r,float x=0,float y=0)
        {
            r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.pivot=Vector2.one*.5f;
            r.offsetMin=new Vector2(x,y);r.offsetMax=new Vector2(-x,-y);
        }
        RectTransform Button(RectTransform parent,string name,string text,Action click,Face face=Face.Tool,int size=16,
            Mark icon=Mark.None,Face? mark=null)
        {
            var r=Child(parent,name);
            Graphic surface;
            if(parent==root)
            {
                var frame=Frame(r,SceneFrame.Kind.Button,true);
                surface=frame;
            }
            else surface=Paint(r,face,true);
            var b=r.gameObject.AddComponent<Button>();b.targetGraphic=surface;b.transition=Selectable.Transition.None;
            if(surface is SceneFrame art)art.Track(b);
            b.onClick.AddListener(()=>click());
            var tone=face==Face.Submit?0x35213a:face==Face.Link?Lilac:White;
            var caption=Label(r,"Caption",text,size,tone,true);
            Fill(caption,1,0);
            if(icon!=Mark.None||mark.HasValue)
            {
                var glyph=Child(r,"Icon");
                Paint(glyph,mark??Face.Symbol,false,icon,mark.HasValue?Lilac:icon==Mark.Star?Gold:Lilac);
                // Center the icon and title as one unit. Narrow layouts may keep the title alone.
                AlignIcon(r);
            }
            return r;
        }
        static void AlignIcon(RectTransform r)
        {
            if(r.childCount<2)return;
            var cap=(RectTransform)r.GetChild(0);var icon=(RectTransform)r.GetChild(1);
            float labelWidth=TextWidth(cap),span=labelWidth+23;
            bool show=r.rect.width>=span+4;
            icon.gameObject.SetActive(show);
            cap.offsetMin=new Vector2(show?24:1,0);
            icon.anchorMin=icon.anchorMax=icon.pivot=Vector2.one*.5f;
            icon.anchoredPosition=new Vector2(Mathf.Round(-span*.5f+9),0);
            icon.sizeDelta=new Vector2(18,18);
        }
        void Drag(RectTransform r,bool resize)
        {
            var area=r.gameObject.AddComponent<ConversationDrag>();
            Vector2 origin=default;Vector4 start=default;
            bool Local(PointerEventData e,out Vector2 v)=>RectTransformUtility.ScreenPointToLocalPointInRectangle(root,e.position,e.pressEventCamera,out v);
            area.Begin=e=>{dragging=Local(e,out origin);start=layout;};
            area.Move=e=>
            {
                if(!dragging||!Local(e,out var p)||model==null)return;
                automatic=false;var delta=p-origin;
                if(resize)
                {
                    layout.z=Mathf.Clamp(start.z+delta.x,302,Mathf.Min(720,lastSize.x-16));
                    layout.w=Mathf.Clamp(start.w-delta.y,354,Mathf.Min(880,lastSize.y-16));
                    layout.x=Mathf.Clamp01(start.x*(lastSize.x-16-start.z)/Mathf.Max(1,lastSize.x-16-layout.z));
                    layout.y=Mathf.Clamp01(start.y*(lastSize.y-16-start.w)/Mathf.Max(1,lastSize.y-16-layout.w));
                }
                else
                {
                    layout.x=Mathf.Clamp01(start.x+delta.x/Mathf.Max(1,lastSize.x-16-(model.Open?width:68)));
                    layout.y=Mathf.Clamp01(start.y-delta.y/Mathf.Max(1,lastSize.y-16-(model.Open?height:68)));
                }
                Position(false);
            };
            area.End=()=>{if(!dragging)return;dragging=false;if(resize&&model?.Open==true)Reflow(false);save?.Invoke(layout);};
        }
        void Initialize()
        {
            launcher=Button(root,"Launch","",()=>emit("Consult",null),Face.Tool,26);
            Emblem((RectTransform)launcher.GetChild(0));
            Drag(launcher,false);
            tip=Button(root,"Alert","",()=>emit("Consult",null),Face.Tool,17);
            var message=tip.GetChild(0);
            if(message.TryGetComponent<TMP_Text>(out var bubble))bubble.textWrappingMode=TextWrappingModes.Normal;
            else message.GetComponent<Text>().horizontalOverflow=HorizontalWrapMode.Wrap;
            panel=Child(root,"Panel");Paint(panel,Face.Window,true);
            var handle=Child(panel,"Heading");Frame(handle,SceneFrame.Kind.Clear,true);Drag(handle,false);
            emblem=Child(handle,"Emblem");Paint(emblem,Face.Badge);
            var badge=Child(emblem,"Book");Fill(badge,3,3);Frame(badge,SceneFrame.Kind.Glyph,false,"Book");
            title=Label(handle,"Title","",22,Gold);
            Paint(Child(handle,"StatusDot"),Face.Dot,false,tone:Sea);
            status=Label(handle,"Scope","",15,Soft);
            collapse=Button(panel,"Collapse","收起",()=>emit("Consult",null),Face.Tool,15,mark:Face.Minimize);
            Paint(Child(panel,"Rule"),Face.Rule);
            Paint(Child(panel,"Divider"),Face.Rule,false,tone:0x3d3659);
            port=Child(panel,"Messages");Frame(port,SceneFrame.Kind.Clear,true);port.gameObject.AddComponent<RectMask2D>();
            scroll=port.gameObject.AddComponent<ScrollRect>();scroll.horizontal=false;scroll.viewport=port;scroll.movementType=ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity=36;
            body=Child(port,"Thread");scroll.content=body;Place(body,0,0,10,10);
            thumb=Child(panel,"ScrollPosition");Paint(thumb,Face.Dot,false,tone:0x9283ad);
            latest=Button(panel,"Latest","回到最新",()=>{scroll.StopMovement();scroll.verticalNormalizedPosition=0;},Face.Jump);
            scroll.onValueChanged.AddListener(_=>UpdateJump());
            bar=Child(panel,"Actions");
            compose=Child(panel,"Compose");var back=Paint(compose,Face.Field,true);
            var viewport=Child(compose,"Viewport");Fill(viewport,15,5);viewport.offsetMax=new Vector2(-88,-5);viewport.gameObject.AddComponent<RectMask2D>();
            prompt=Label(viewport,"Placeholder","",16,0xa49ec3);Fill(prompt);
            draft=Label(viewport,"Text","",18,White);Fill(draft);
            if(preview==null)
            {
                input=compose.gameObject.AddComponent<TMP_InputField>();
                input.textViewport=viewport;input.textComponent=draft.GetComponent<TMP_Text>();input.targetGraphic=back;input.transition=Selectable.Transition.None;
                input.caretColor=SceneFrame.Tint(Gold);input.customCaretColor=true;
                input.placeholder=prompt.GetComponent<Graphic>();input.characterLimit=1200;input.richText=false;
                input.lineType=TMP_InputField.LineType.SingleLine;input.restoreOriginalTextOnEscape=false;
                input.onValueChanged.AddListener(t=>emit("Draft",t));
                input.onSubmit.AddListener(t=>{if(input!=null&&!input.wasCanceled&&isActiveAndEnabled)emit("Send",t);});
            }
            send=Button(panel,"Send","发送",()=>emit("Send",input?.text??model!.Draft),Face.Submit,17);
            grip=Child(panel,"Grip");Frame(grip,SceneFrame.Kind.Clear,true);Drag(grip,true);
            hover=Child(panel,"CardInfo");Paint(hover,Face.Window);
            hoverLabel=Label(hover,"Detail","",17,Gold,false,true);
            hover.gameObject.SetActive(false);
            var handleMark=Child(grip,"Mark");Paint(handleMark,Face.Grip,tone:0x9283ad);
            Place(handleMark,2,1,16,16);
        }
        static void Emblem(RectTransform label)
        {
            var r=Child(label,"Book");Fill(r,6,6);Frame(r,SceneFrame.Kind.Glyph,false,"Book");
        }
        public void Bind(ConversationSheet sheet)
        {
            var old=model;
            if(old?.Open==true&&!sheet.Open)
            {
                savedOffset=body.anchoredPosition.y;
                savedFollow=body.rect.height-port.rect.height-savedOffset<18;folded=true;
            }
            model=sheet;
            launcher.gameObject.SetActive(!sheet.Open);
            panel.gameObject.SetActive(sheet.Open);
            tip.gameObject.SetActive(!sheet.Open&&sheet.Alert.Length!=0);
            Value((RectTransform)tip.GetChild(0),sheet.Alert);
            Value(title,sheet.Title);Value(status,sheet.Status);
            compose.gameObject.SetActive(sheet.Editable);send.gameObject.SetActive(sheet.Editable);
            Value((RectTransform)send.GetChild(0),sheet.Submit);
            Value(prompt,sheet.Placeholder);
            if(input!=null)
            {
                input.interactable=sheet.Editable;
                if(input.text!=sheet.Draft)input.SetTextWithoutNotify(sheet.Draft);
            }
            else{Value(draft,sheet.Draft);prompt.gameObject.SetActive(sheet.Draft.Length==0);}
            bool newThread=paintedThread!=sheet.Thread;
            bool changed=newThread||old==null||old.Editable!=sheet.Editable||old.Menu!=sheet.Menu||old.Lines.Count!=sheet.Lines.Count||!old.Lines.Zip(sheet.Lines,Same).All(x=>x);
            bool tools=old==null||old.Thread!=sheet.Thread||old.Actions.Count!=sheet.Actions.Count||!old.Actions.Zip(sheet.Actions,Same).All(x=>x);
            if(tools)
            {
                Clear(buttons);
                foreach(var a in sheet.Actions)
                    buttons.Add(Button(bar,a.Key,a.Text,()=>emit(a.Key,null),Face.Tool,16,a.Icon));
            }
            Position(false);
            if(sheet.Open&&(changed||old?.Open!=true))Reflow(newThread);
            if(sheet.Open)folded=false;
        }
        static bool Same(ConversationSheet.Item a,ConversationSheet.Item b)=>
            a.Text==b.Text&&a.Key==b.Key&&a.Action==b.Action&&a.Own==b.Own&&a.Dim==b.Dim&&
            a.ObjectKey==b.ObjectKey&&a.ObjectAction==b.ObjectAction&&a.Subject==b.Subject&&a.Detail==b.Detail&&a.ObjectName==b.ObjectName&&a.ObjectDetail==b.ObjectDetail&&a.Icon==b.Icon&&
            a.Readings.Count==b.Readings.Count&&a.Readings.Zip(b.Readings,(x,y)=>x.Label==y.Label&&x.Icon==y.Icon&&x.Before==y.Before&&x.After==y.After).All(x=>x);
        static void Clear(List<RectTransform> list,int keep=0)
        {
            for(int i=list.Count-1;i>=keep;i--)
            {
                var row=list[i];row.gameObject.SetActive(false);
                if(Application.isPlaying)Destroy(row.gameObject);else DestroyImmediate(row.gameObject);
            }
            list.RemoveRange(keep,list.Count-keep);
        }
        void OnRectTransformDimensionsChange()
        {
            if(root!=null&&model!=null&&root.rect.size!=lastSize)Position(true);
        }
        void LateUpdate()
        {
            if(model!=null&&root.rect.size!=lastSize)Position(true);
        }
        void Position(bool resize)
        {
            if(model==null||reflowing)return;
            lastSize=root.rect.size;
            if(lastSize.x<256||lastSize.y<300)return;
            if(automatic)layout=FirstPlacement(lastSize);
            float w=Mathf.Max(1,lastSize.x-16),h=Mathf.Max(1,lastSize.y-16);
            width=Mathf.Min(w,Mathf.Clamp(layout.z,302,720));height=Mathf.Min(h,Mathf.Clamp(layout.w,354,880));
            var x=(w-68)*layout.x+8;var y=(h-68)*layout.y+8;
            Place(launcher,x,y,68,68);
            float tipWidth=Mathf.Min(310,Mathf.Max(x-16,w-x-76));
            Place(tip,layout.x>.5f?x-tipWidth-8:x+76,y,tipWidth,68);
            Place(panel,Mathf.Round(8+(w-width)*layout.x),Mathf.Round(8+(h-height)*layout.y),width,height);
            bool compact=height<450;
            float header=compact?59:71,footer=model.Editable?(compact?90:106):(compact?48:56);
            var heading=(RectTransform)title.parent;
            Place(heading,14,0,width-106,header);
            float badge=compact?38:46;
            Place(emblem,2,(header-badge)*.5f,badge,badge);
            float tx=badge+14;
            Place(title,tx,Mathf.Floor(header*.5f)-25,width-tx-100,29);
            // Keep the action buttons in the title row. The second line can use the full remaining width.
            float actionsY=Mathf.Floor(header*.5f)-25;
            Place((RectTransform)heading.Find("StatusDot"),tx+1,header*.5f+11,7,7);
            Place(status,tx+14,Mathf.Floor(header*.5f)+5,width-tx-46,20);
            Place(collapse,Mathf.Round(width-83),actionsY,70,30);AlignIcon(collapse);
            Place((RectTransform)panel.Find("Rule"),16,header-4,width-32,8);
            Place((RectTransform)panel.Find("Divider"),16,height-footer-1,width-32,2);
            Place(port,16,header+6,width-32,Mathf.Max(1,Mathf.Round(height-header-footer-12)));
            Value((RectTransform)latest.GetChild(0),width<400?"最新":"回到最新");
            if(width<400)Place(latest,Mathf.Round(width-138),actionsY,54,30);
            else Place(latest,width-179,actionsY,92,30);
            float toolHeight=compact?34:40;
            float toolbarWidth=width-(model.Editable?24:36);
            Place(bar,12,Mathf.Round(height-footer+(model.Editable?2:(footer-toolHeight)*.5f)),toolbarWidth,toolHeight);
            float span=toolbarWidth/Mathf.Max(1,buttons.Count);
            float used=0,need=0;
            bool distribute=model.Menu;
            foreach(var b in buttons)
            {
                float natural=TextWidth((RectTransform)b.GetChild(0));
                need+=natural+8;
                if(natural+14>span)distribute=true;
            }
            foreach(var b in buttons)
            {
                float bw=distribute&&need<=toolbarWidth?TextWidth((RectTransform)b.GetChild(0))+8+Mathf.Max(0,toolbarWidth-need)/buttons.Count:span;
                Place(b,Mathf.Round(used),0,Mathf.Round(used+bw)-Mathf.Round(used),toolHeight);AlignIcon(b);used+=bw;
            }
            float fieldHeight=compact?42:49;
            Place(compose,14,Mathf.Round(height-footer+toolHeight+4),width-31,fieldHeight);
            float sendWidth=width<360?59:74;
            var viewport=(RectTransform)compose.Find("Viewport");
            viewport.offsetMax=new Vector2(-sendWidth-15,-5);
            Place(send,Mathf.Round(width-22-sendWidth),-compose.anchoredPosition.y+5,sendWidth,fieldHeight-10);
            Place(grip,width-21,height-21,21,21);
            if(resize&&model.Open)Reflow(false);
        }
        void Reflow(bool reset)
        {
            if(model==null||reflowing)return;
            reflowing=true;
            paintedThread=model.Thread;
            try
            {
                hover.gameObject.SetActive(false);
                float offset=Mathf.Max(0,body.anchoredPosition.y);
                bool follow=reset?!model.Menu:body.rect.height-port.rect.height-offset<18;
                if(folded&&!reset){offset=savedOffset;follow=savedFollow;}
                int keep=0;
                if(!reset&&Math.Abs(paintedWidth-width)<.1f&&Math.Abs(paintedHeight-height)<.1f)
                    while(keep<painted.Count&&keep<model.Lines.Count&&Same(painted[keep],model.Lines[keep]))keep++;
                bool expanding=!reset&&keep<model.Lines.Count&&keep<painted.Count&&model.Lines[keep].Detail.Length>0&&
                    painted[keep].Detail.Length==0&&model.Lines[keep].Text==painted[keep].Text;
                Clear(rows,keep);painted.RemoveRange(keep,painted.Count-keep);paintedWidth=width;paintedHeight=height;scroll.StopMovement();
                float gap=model.Menu?(height<450?6:10):(width<360?9:16);
                float y=keep==0?5:-rows[keep-1].anchoredPosition.y+rows[keep-1].rect.height+gap,w=Mathf.Max(140,width-32);
                foreach(var line in model.Lines.Skip(keep))
                {
                    painted.Add(line);
                    var r=Child(body,"Line");rows.Add(r);
                    if(model.Menu&&line.Key.Length>0&&line.Action.Length>0&&line.ObjectKey.Length==0&&
                        line.Readings.Count==0&&line.Detail.Length==0)
                    {
                        float size=MenuChoice(r,line,w);
                        Place(r,0,y,w,size);y+=size+gap;
                        continue;
                    }
                    bool own=line.Own&&!model.Menu,answer=!model.Menu&&!line.Own;
                    float left=answer?25:13;
                    float limit=own?w-30:w;
                    int fontSize=width<360||model.Menu?16:18;
                    int split=answer&&!line.Dim?line.Text.IndexOf('\n'):-1;
                    bool highlight=split>0&&split<=56;
                    string head=highlight?line.Text.Substring(0,split):line.Text;
                    var label=Label(r,"Message",head,fontSize,line.Dim?Soft:highlight?Gold:White,false,true);
                    if(own)
                    {
                        Paint(r,Face.Bubble);
                        limit=Mathf.Min(limit,Mathf.Max(48,TextWidth(label)+2*left+5));
                    }
                    else if(model.Menu)Paint(r,line.Own?Face.Bubble:Face.Tile);
                    else
                    {
                        var icon=Child(r,"Advisor");
                        Paint(icon,Face.Symbol,false,Mark.Star,line.Dim?0x988faf:Gold);
                        Place(icon,0,5,18,18);
                    }
                    float available=limit-left-(answer?1:left);
                    if(highlight&&TextWidth(label)>available)
                    {
                        int clause=head.IndexOf('，');
                        if(clause>=4&&clause<head.Length-4)Value(label,head.Insert(clause+1,"\n"));
                    }
                    float h=Mathf.Max(22,Measure(label,available));
                    float high=answer?0:width<360?5:9;
                    Place(label,left,high,available,h);
                    high+=h;
                    if(highlight)
                    {
                        string rest=line.Text.Substring(split+1).TrimStart('\n');
                        if(rest.Length>0)
                        {
                            var detail=Label(r,"Message",rest,fontSize,White,false,true);
                            float dh=Measure(detail,available);
                            Place(detail,left,high+1,available,dh);high+=dh+1;
                        }
                    }
                    if(line.Readings.Count>0)high=Readings(r,line,left,high,available);
                    if(line.Key.Length!=0||line.ObjectKey.Length!=0)
                    {
                        float x=left-5;
                        high+=width<360?1:5;
                        if(line.Key.Length!=0)
                        {
                            var action=Button(r,line.Key,line.Action,()=>{if(r&&r.gameObject.activeInHierarchy)emit(line.Key,null);},Face.Link,15,mark:Face.Arrow);
                            float bw=Mathf.Min(available,TextWidth((RectTransform)action.GetChild(0))+36);
                            Place(action,x,high,bw,30);AlignIcon(action);x+=bw+6;
                        }
                        if(line.ObjectKey.Length!=0)
                        {
                            if(limit-x<92){x=left-5;high+=30;}
                            var chip=Button(r,line.ObjectKey,line.ObjectAction==""?"定位手牌":line.ObjectAction,()=>{if(r&&r.gameObject.activeInHierarchy)emit(line.ObjectKey,null);},Face.Link,15,mark:line.ObjectAction==""?Face.Locate:Face.Arrow);
                            Place(chip,x,high,Mathf.Min(limit-x,99),30);AlignIcon(chip);
                            chip.gameObject.AddComponent<ConversationHint>().Show=active=>
                            {
                                if(hover==null)return;
                                hover.gameObject.SetActive(active);
                                if(!active)return;
                                Value(hoverLabel,line.ObjectName+"\n"+line.ObjectDetail);
                                var size=Mathf.Min(height*.40f,Measure(hoverLabel,width-60)+28);
                                bool above=panel.InverseTransformPoint(chip.position).y < -height*.5f;
                                Place(hover,14,above?12:height-size-12,width-28,size);
                                Place(hoverLabel,16,10,width-60,size-20);
                            };
                        }
                        high+=30;
                    }
                    if(line.Detail.Length>0)
                    {
                        var backdrop=Child(r,"Details");Paint(backdrop,Face.Tile);
                        var notes=Label(backdrop,"Message",line.Detail,width<360?15:16,0xddd7f1,false,true);
                        float dh=Measure(notes,available-20);
                        Place(backdrop,left,high+4,available,dh+16);
                        Place(notes,10,8,available-20,dh);high+=dh+20;
                    }
                    if(!answer)high+=width<360?5:9;
                    Place(r,own?Mathf.Round(w-limit):0,y,limit,high);y+=high+gap;
                }
                float length=Mathf.Max(0,y-gap+(width<360?5:10));
                if(!model.Menu&&length>port.rect.height)
                {
                    // At the bottom, keep a stray button or half line from the previous reply offscreen.
                    float from=length-port.rect.height;
                    for(int i=rows.Count-1;i>0;i--)
                    {
                        float start=-rows[i].anchoredPosition.y;
                        if(start<from)break;
                        if(start-from>gap&&start-from<=40)length+=start-from-5;
                    }
                }
                body.sizeDelta=new Vector2(w,length);
                var max=Mathf.Max(0,body.rect.height-port.rect.height);
                float top=follow?max:reset?0:Mathf.Min(offset,max);
                if(expanding)
                {
                    float start=-rows[keep].anchoredPosition.y;
                    var detail=(RectTransform)rows[keep].Find("Details");
                    if(detail&&port.rect.height<260)start+=Mathf.Max(0,-detail.anchoredPosition.y-36);
                    top=Mathf.Clamp(start-3,0,max);
                }
                else if(follow&&rows.Count>0&&rows[rows.Count-1].rect.height>port.rect.height)
                    top=Mathf.Clamp(-rows[rows.Count-1].anchoredPosition.y-3,0,max);
                body.anchoredPosition=new Vector2(0,top);
                UpdateJump();
            }
            finally{reflowing=false;}
        }
        float MenuChoice(RectTransform row,ConversationSheet.Item item,float w)
        {
            var surface=Paint(row,Face.Tile,true);
            var button=row.gameObject.AddComponent<Button>();button.targetGraphic=surface;button.transition=Selectable.Transition.None;
            button.onClick.AddListener(()=>{if(row&&row.gameObject.activeInHierarchy)emit(item.Key,null);});
            var action=Label(row,"Action",item.Action,16,White,false,true);
            var summary=Label(row,"Message",item.Text,15,Soft,false,true);
            var arrow=Child(row,"Arrow");Paint(arrow,Face.Arrow,false,tone:Lilac);
            float aw=Mathf.Min(Mathf.Max(100,TextWidth(action)+4),w*.46f);
            float space=w-aw-54;
            float sw=Mathf.Min(TextWidth(summary)+3,space);
            float h=Mathf.Max(Measure(action,aw),Measure(summary,sw));
            float size=height<450?Mathf.Max(32,h+4):Mathf.Max(54,h+12);
            Place(action,13,0,aw,size);
            Place(summary,w-32-sw,0,sw,size);
            Place(arrow,w-25,Mathf.Floor(size/2)-8,16,16);
            return size;
        }
        float Readings(RectTransform row,ConversationSheet.Item item,float left,float y,float available)
        {
            float x=0,lineHeight=0;y+=5;
            if(item.Subject.Length>0)
            {
                var owner=Label(row,"Subject",item.Subject,15,Soft);
                float sw=Mathf.Min(available,TextWidth(owner)+4);
                Place(owner,left,y,sw,32);
                x=sw+5;
            }
            foreach(var value in item.Readings)
            {
                var card=Child(row,"Reading");Paint(card,Face.Meter);
                int color=item.Dim?Soft:value.Icon switch {Mark.Shield=>0x91defb,Mark.Heart=>0xffafab,_=>0xd1b6ff};
                bool showIcon=value.Icon!=Mark.None&&width>=360;
                string text=$"{value.Label} {value.Before} → {value.After}";
                var label=Label(card,"Value",text,width<360?15:16,color,false,true);
                float indent=showIcon?30:9;
                float w=Mathf.Min(available,TextWidth(label)+indent+12);
                float h=Mathf.Max(32,Measure(label,w-indent-8)+4);
                if(x>0&&x+w>available){x=0;y+=Mathf.Max(32,lineHeight)+5;lineHeight=0;}
                Place(card,left+x,y,w,h);
                if(showIcon)
                {
                    var icon=Child(card,"Icon");Paint(icon,Face.Symbol,false,value.Icon,color);
                    Place(icon,7,h*.5f-9,18,18);
                }
                Place(label,indent,0,w-indent-8,h);
                x+=w+6;lineHeight=Mathf.Max(lineHeight,h);
            }
            return y+lineHeight+2;
        }
        void UpdateJump()
        {
            float viewport=port.rect.height,overflow=body.rect.height-viewport;
            thumb.gameObject.SetActive(overflow>1);
            if(overflow>1)
            {
                float length=Mathf.Clamp(viewport*viewport/body.rect.height,20,viewport);
                Place(thumb,width-11,-port.anchoredPosition.y+Mathf.Round((viewport-length)*Mathf.Clamp01(body.anchoredPosition.y/overflow)),3,length);
            }
            bool show=model?.Menu==false&&overflow-body.anchoredPosition.y>36;
            latest.gameObject.SetActive(show);
            if(width<400)title.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,
                (show?width-142:width-86)-title.anchoredPosition.x-14);
        }
    }

    internal sealed class ConversationHint:MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,ISelectHandler,IDeselectHandler
    {
        internal Action<bool>? Show;
        public void OnPointerEnter(PointerEventData e)=>Show?.Invoke(true);
        public void OnPointerExit(PointerEventData e)=>Show?.Invoke(false);
        public void OnSelect(BaseEventData e)=>Show?.Invoke(true);
        public void OnDeselect(BaseEventData e)=>Show?.Invoke(false);
        private void OnDisable()=>Show?.Invoke(false);
    }

    internal sealed class ConversationDrag:MonoBehaviour,IBeginDragHandler,IDragHandler,IEndDragHandler
    {
        internal Action<PointerEventData>? Begin,Move;
        internal Action? End;
        public void OnBeginDrag(PointerEventData e){e.eligibleForClick=false;Begin?.Invoke(e);}
        public void OnDrag(PointerEventData e)=>Move?.Invoke(e);
        public void OnEndDrag(PointerEventData e)=>End?.Invoke();
    }
}
