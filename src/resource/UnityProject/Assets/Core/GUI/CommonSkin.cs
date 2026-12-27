#nullable disable
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    public enum ControlFace
    {
        Ordinary, Primary, Danger, Close, Clear, Search, Input, Switch, Check, Segment,
        Category, Decrease, Increase, Number, Heading, Section, AcceptEdit, CancelEdit,
        ToolGear, ToolRestore, ToolEntry, ToolDisclosure, DetailEntry, DetailDisclosure, DetailBack, DetailLink
    }

    // Own no Unity assets here. The common prefab pool (or the editor project) owns
    // the inactive theme and its sprites. Detached windows borrow that same theme.
    public sealed class CommonTheme
    {
        readonly Dictionary<string,Image> layers=new Dictionary<string,Image>(StringComparer.Ordinal);
        public CommonTheme(Transform palette)
        {
            foreach(Transform item in palette)
            {
                var image=item.GetComponent<Image>();
                if(!image||!image.sprite||image.sprite.name!=item.name||image.raycastTarget)
                    throw new InvalidOperationException("Invalid theme layer "+item.name);
                layers.Add(item.name,image);
            }
        }
        internal Sprite Sprite(string id)=>layers[id].sprite;
        internal Image Layer(string id,Transform parent)
        {
            var part=UnityEngine.Object.Instantiate(layers[id],parent,false);
            part.name=id;
            part.gameObject.layer=parent.gameObject.layer;
            part.gameObject.SetActive(true);
            return part;
        }
        public CommonSkin Bind(Image plate,ControlFace face,bool selected=false)
        {
            if(plate.TryGetComponent<CommonSkin>(out var previous))return previous;
            var skin=plate.gameObject.AddComponent<CommonSkin>();
            skin.Initialize(this,face,plate,selected);
            return skin;
        }
    }

    // Visual-only instance. It never invokes an action, changes focus or owns a setting.
    // Both the editor samples and the in-game feedback controller drive these layers.
    [ExecuteAlways,DisallowMultipleComponent]
    public sealed class CommonSkin : MonoBehaviour
    {
        public const int Small=44, Standard=52, Large=64;
        public const int TrackWidth=92, TrackHeight=44;
        public ControlFace Face {get;private set;}
        public bool Selected {get;private set;}
        public bool Mixed {get;private set;}
        CommonTheme theme;
        Image plate,line,hover,shade,mark,choice,track,gem,handle,focus,socket,symbol,partial,fillet;
        Vector4 margins;
        bool waiting,preference;
        TMP_Text label;
        RectTransform caption;
        Vector2 home,iconHome;
        float captionWidth;
        bool ready;
        CanvasGroup dimmer;
        static Color Gold=>new Color32(229,214,163,255);
        static Color Bright=>new Color32(255,233,166,255);
        bool IsInput=>Face is ControlFace.Input or ControlFace.Search or ControlFace.Number;
        bool IsButton=>Face is ControlFace.Ordinary or ControlFace.Primary or ControlFace.Danger or ControlFace.DetailBack or ControlFace.DetailLink;
        public Graphic FeedbackTarget=>Face switch
        {
            ControlFace.Check=>socket,
            ControlFace.Switch=>handle,
            ControlFace.Segment or ControlFace.Category when Selected=>choice,
            ControlFace.Clear or ControlFace.ToolGear or ControlFace.ToolEntry or ControlFace.ToolRestore or ControlFace.ToolDisclosure=>symbol,
            _=>plate
        };
        public void Waiting(bool active)
        {
            if(waiting==active||!label)return;
            waiting=active;
            var inset=margins;
            if(Face==ControlFace.Primary&&transform.Find("LeadingFloret") is {} ornament)
                ornament.gameObject.SetActive(!active);
            if(active)
            {
                if(IsButton)inset.x=Mathf.Max(inset.x,44);
                else inset.z=Mathf.Max(inset.z,40);
            }
            label.margin=inset;
        }
        static void Fit(RectTransform r,float x,float y,float w,float h,float ax=.5f,float ay=.5f)
        {
            r.anchorMin=r.anchorMax=new Vector2(ax,ay);
            r.pivot=Vector2.one*.5f;r.sizeDelta=new Vector2(w,h);
            r.anchoredPosition=new Vector2(x,y);
        }
        static void Fill(RectTransform r,float margin=0)
        {
            r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;
            r.offsetMin=Vector2.one*margin;r.offsetMax=Vector2.one*-margin;
        }
        Image Slot(string path)=>transform.Find(path)?.GetComponent<Image>();
        // Keep the structural prefab, including its fallback outline, editable.
        static void HideEdges(Image image,string keep=null)
        {
            if(!image)return;
            foreach(Transform part in image.transform)
                if(part.name!=keep)part.gameObject.SetActive(false);
            if(image.TryGetComponent<CanvasGroup>(out var group))group.alpha=1;
        }
        Image Set(Image target,string id)
        {
            target.sprite=theme.Sprite(id);
            target.type=target.sprite.border==Vector4.zero?Image.Type.Simple:Image.Type.Sliced;
            target.preserveAspect=false;
            target.color=Color.white;
            target.enabled=true;
            if(target!=plate)target.gameObject.SetActive(true);
            return target;
        }
        Image Add(string id,Transform parent=null)
        {
            var image=theme.Layer(id,parent?parent:transform);
            Fill(image.rectTransform);
            return image;
        }
        public void SetSwitch(float position)
        {
            if(!handle)return;
            handle.rectTransform.anchorMin=handle.rectTransform.anchorMax=new Vector2(position,.5f);
            handle.rectTransform.anchoredPosition=Vector2.zero;
            gem.sprite=theme.Sprite(position>=.5f?"SwitchGemOn":"SwitchGemOff");
        }
        public void SetCheck(bool selected,bool mixed=false)
        {
            Selected=selected;Mixed=mixed;
            mark.gameObject.SetActive(!mixed&&selected);
            partial.gameObject.SetActive(mixed);
        }
        internal void Initialize(CommonTheme source,ControlFace face,Image target,bool selected)
        {
            theme=source;Face=face;plate=target;
            preference=GetComponentInParent<PreferenceGroup>(true)!=null;
            caption=transform.Find("Label") as RectTransform;
            label=caption?caption.GetComponent<TMP_Text>():null;
            if(face is ControlFace.Heading or ControlFace.Section)
            {
                Title(face==ControlFace.Heading);
                return;
            }
            if(IsInput)
            {
                bool number=face==ControlFace.Number;
                Set(plate,number?"StepWell":"SearchWell");
                line=Slot("Frame");
                HideEdges(line);
                Set(line,"InputLight");
                Fill(line.rectTransform);
                Slot("Focus")?.gameObject.SetActive(false);
                var viewport=(RectTransform)transform.Find("Viewport");
                viewport.offsetMin=new Vector2(face==ControlFace.Search?52:10,0);
                viewport.offsetMax=new Vector2(face==ControlFace.Search?-48:-10,0);
                if(face==ControlFace.Search)
                {
                    var lens=Set(Slot("Icon"),"SearchLens");
                    Fit(lens.rectTransform,26,0,28,28,0);
                }
                foreach(var text in viewport.GetComponentsInChildren<TMP_Text>(true))
                {
                    text.fontSize=24;text.margin=Vector4.zero;
                    text.alignment=number?TextAlignmentOptions.Midline:TextAlignmentOptions.MidlineLeft;
                    text.color=text.name=="Hint"?new Color32(174,169,192,255):new Color32(241,237,219,255);
                }
                ready=true;Paint(false,false,false,false,false);
                return;
            }
            focus=Slot("Focus");
            HideEdges(focus);Set(focus,"FocusCorners");Fill(focus.rectTransform,-4);
            var busy=Slot("Busy");
            bool showBusy=busy.gameObject.activeSelf;
            HideEdges(busy);Set(busy,"BusyGem");Fit(busy.rectTransform,-22,0,24,24,1);
            busy.rectTransform.localRotation=Quaternion.identity;
            if(IsButton)Fit(busy.rectTransform,24,0,24,24,0);
            busy.gameObject.SetActive(showBusy);
            choice=Slot("Selection");
            HideEdges(choice);
            choice.transform.SetAsFirstSibling();
            if(face is ControlFace.DetailEntry or ControlFace.DetailDisclosure)
            {
                plate.color=Color.clear;
                hover=Add("HoverLight");
                shade=Add("PressedShade");
                if(label)label.margin=Vector4.zero;
                if(face==ControlFace.DetailDisclosure)
                {
                    symbol=Add("ToolDisclosure");
                    Fit(symbol.rectTransform,-18,0,24,22,1);
                    Set(plate,"SearchWell");
                    plate.color=Color.white;
                    if(label)
                    {
                        label.margin=new Vector4(16,4,48,2);
                        label.alignment=TextAlignmentOptions.MidlineLeft;
                        label.fontSize=22;
                    }
                }
            }
            else if(face is ControlFace.ToolEntry or ControlFace.ToolGear or ControlFace.ToolRestore or ControlFace.ToolDisclosure)
            {
                plate.color=Color.clear;
                if(face!=ControlFace.ToolDisclosure)
                {
                    hover=Add("ToolActionHover");
                    shade=Add("ToolActionDown");
                }
                symbol=Add(face.ToString());
                symbol.name="ToolGlyph";
                var box=symbol.sprite.rect.size*.5f;
                Fit(symbol.rectTransform,face==ControlFace.ToolEntry?-14:0,0,box.x,box.y,face==ControlFace.ToolEntry?1:.5f);
                if(face==ControlFace.ToolDisclosure)ToolCardSurface.Point(symbol,selected);
            }
            else if(IsButton)
            {
                var style=face==ControlFace.Primary?"Primary":face==ControlFace.Danger?"Danger":"Button";
                if(preference&&face==ControlFace.DetailLink)
                {
                    Set(plate,"SubtleSheet");
                    plate.color=new Color(1,1,1,.45f);
                }
                else{Set(plate,style+"Face");Add(style+"Rim");}
                hover=Add(face==ControlFace.Danger?"DangerLight":"HoverLight");
                shade=Add("PressedShade");
                if(face is ControlFace.DetailBack or ControlFace.DetailLink)
                {
                    bool back=face==ControlFace.DetailBack;
                    symbol=Add("ToolEntry");
                    Fit(symbol.rectTransform,back?22:-22,0,18,20,back?0:1);
                    if(back)symbol.rectTransform.localRotation=Quaternion.Euler(0,0,180);
                }
                if(face==ControlFace.Primary)
                {
                    var left=Add("PrimaryFloret");
                    left.name="LeadingFloret";
                    var right=Add("PrimaryFloret");
                    Fit(left.rectTransform,20,0,17,18,0);
                    Fit(right.rectTransform,-20,0,17,18,1);
                    right.rectTransform.localScale=new Vector3(-1,1,1);
                }
                if(label)
                {
                    int pad=face==ControlFace.Primary?33:12;
                    label.margin=new Vector4(pad,3,pad,3);
                    if(face is ControlFace.DetailBack or ControlFace.DetailLink)
                    {
                        label.margin=face==ControlFace.DetailBack?new Vector4(36,3,8,3):new Vector4(10,3,36,3);
                        label.fontSize=22;
                        if(preference&&face==ControlFace.DetailLink)
                            label.alignment=transform.parent.TryGetComponent<PreferenceGroup>(out _)
                                ?TextAlignmentOptions.MidlineLeft:TextAlignmentOptions.MidlineRight;
                    }
                    label.color=face==ControlFace.Primary?Bright:face==ControlFace.Danger?new Color32(255,178,156,255):Gold;
                    label.fontStyle=face==ControlFace.Primary?FontStyles.Bold:FontStyles.Normal;
                }
            }
            else if(face is ControlFace.Segment or ControlFace.Category)
            {
                Slot("Frame").gameObject.SetActive(false);
                if(preference){plate.sprite=null;plate.color=Color.clear;}
                else Set(plate,"SegmentWell");
                Set(choice,"SegmentSelected");
                Fill(choice.rectTransform);
                if(face==ControlFace.Segment)
                {
                    mark=Add("SelectedLozenge",choice.transform);
                    captionWidth=Measure();
                    Fit(mark.rectTransform,-captionWidth*.5f-4,0,14,16);
                    if(label)label.margin=new Vector4(4,2,4,2);
                }
                else if(GetComponentInParent<DetailLayout>(true))
                {
                    mark=Add("SelectedLozenge",choice.transform);
                    Fit(mark.rectTransform,26,0,14,16,0);
                    if(label)label.margin=new Vector4(50,3,12,3);
                }
            }
            else if(face==ControlFace.Switch)
            {
                plate.color=Color.clear;
                track=Slot("Track");handle=Slot("Track/Travel/Handle");gem=Slot("Track/Travel/Handle/Gem");
                HideEdges(track,"Travel");HideEdges(handle,"Gem");HideEdges(gem);
                Set(track,"SwitchTrack");Set(handle,"SwitchHandle");Set(gem,"SwitchGemOff");
                var r=track.rectTransform;
                bool right=caption&&caption.gameObject.activeSelf;
                Fit(r,right?-54:0,0,TrackWidth,TrackHeight,right?1:.5f);
                r.localScale=Vector3.one;
                Fit((RectTransform)r.Find("Travel"),0,0,48,40);
                Fit(handle.rectTransform,0,0,40,40,0);
                gem.rectTransform.localRotation=Quaternion.identity;
                Fit(gem.rectTransform,0,0,28,28);
                hover=Add("HoverLight",r);hover.transform.SetAsFirstSibling();
                Fit(focus.rectTransform,right?-54:0,0,100,52,right?1:.5f);
                SetSwitch(selected?1:0);
            }
            else if(face==ControlFace.Check)
            {
                plate.color=Color.clear;
                socket=Slot("Check")??Add("CheckSocket");
                Set(socket,"CheckSocket");Fit(socket.rectTransform,24,0,32,32,0);
                hover=Add("InputLight");
                Fit(hover.rectTransform,24,0,32,32,0);
                mark=Slot("Checkmark")??Add("CheckMark");
                Set(mark,"CheckMark");Fit(mark.rectTransform,29,3,36,36,0);
                partial=Slot("Empty")??Add("CheckPartial");
                Set(partial,"CheckPartial");Fit(partial.rectTransform,24,0,22,8,0);
                Fit(focus.rectTransform,28,3,50,48,0);
                if(label)
                {
                    label.alignment=TextAlignmentOptions.MidlineLeft;
                    label.margin=new Vector4(52,0,2,0);
                    if(transform.parent.TryGetComponent<DetailStepper>(out _))
                    {
                        label.enableAutoSizing=true;label.fontSizeMax=23;label.fontSizeMin=16;
                    }
                    label.color=new Color32(241,237,219,255);
                }
                SetCheck(selected);
            }
            else
            {
                bool close=face==ControlFace.Close,clear=face==ControlFace.Clear;
                if(clear)plate.color=Color.clear;
                else Set(plate,close?"CloseFrame":face is ControlFace.Increase or ControlFace.CancelEdit?"StepRight":"StepLeft");
                if(caption)caption.gameObject.SetActive(false);
                symbol=Set(Slot("Icon"),close?"Close":clear||face==ControlFace.CancelEdit?"Clear":
                    face==ControlFace.AcceptEdit?"CheckMark":face==ControlFace.Increase?"Plus":"Minus");
                int size=close?36:clear?22:face==ControlFace.AcceptEdit?28:24;
                Fit(symbol.rectTransform,0,0,size,size);
                if(close){hover=Add("HoverLight");shade=Add("PressedShade");symbol.transform.SetAsLastSibling();}
            }
            if(caption){home=caption.anchoredPosition;caption.SetAsLastSibling();}
            if(label){margins=label.margin;Waiting(showBusy);}
            if(symbol)iconHome=symbol.rectTransform.anchoredPosition;
            busy.transform.SetAsLastSibling();
            focus.transform.SetAsLastSibling();
            ready=true;
            Paint(selected,false,false,false,false);
        }

        void Title(bool heading)
        {
            bool page=heading&&GetComponentInParent<DetailLayout>(true);
            var emblem=Set(Slot("Emblem"),heading?"TitleCrest":"SectionLozenge");
            HideEdges(emblem);
            emblem.rectTransform.localRotation=Quaternion.identity;
            emblem.preserveAspect=true;
            Fit(emblem.rectTransform,heading?28:12,0,heading?40:20,heading?46:24,0);
            if(page)
            {
                Fit(emblem.rectTransform,30,0,58,68,0);
                plate.color=Color.clear;
            }
            else if(heading)Set(plate,"TitlePlate");
            else plate.color=Color.clear;
            if(label)
            {
                Fill(caption);
                label.margin=new Vector4(page?74:heading?54:34,0,10,0);
                titleInset=label.margin.x;
                if(page)label.fontSize=35;
                label.alignment=TextAlignmentOptions.MidlineLeft;
                label.color=heading?Bright:Gold;
                label.fontStyle=FontStyles.Bold;
            }
            if(heading){fillet=Add("TitleFillet");UpdateTitle();}
            else if(GetComponentInParent<DetailLayout>(true)){fillet=Add("SectionLine");UpdateTitle();}
            ready=true;
        }
        float Measure()=>!label?0:label.font?label.GetPreferredValues(label.text).x:
            (label.text??"").Length*label.fontSize;
        public void UpdateTitle(float measured=-1)
        {
            if(!fillet&&Face!=ControlFace.Segment)return;
            captionWidth=measured>=0?measured:Measure();
            if(mark&&Face==ControlFace.Segment)Fit(mark.rectTransform,-captionWidth*.5f-4,0,14,16);
            LayoutMarks();
        }
        float titleInset,titleTail;
        internal float TitleLength=>titleInset+captionWidth;
        internal void TitleTail(float length){titleTail=length;LayoutMarks();}
        void OnRectTransformDimensionsChange(){if(ready)LayoutMarks();}
        void LayoutMarks()
        {
            float width=plate.rectTransform.rect.width;
            if(fillet)
            {
                float start=TitleLength+titleTail+26;
                bool fits=width-start>=92;
                // Layout can run under CanvasUpdateRegistry. Do not unregister a Graphic mid-pass.
                fillet.canvasRenderer.SetAlpha(fits?1:0);
                if(fits)Fit(fillet.rectTransform,start+(width-start-14)*.5f,0,width-start-14,Face==ControlFace.Section?2:20,0);
            }
            if(Face==ControlFace.Segment&&mark)
            {
                bool fits=Selected&&width>=captionWidth+32;
                mark.canvasRenderer.SetAlpha(fits?1:0);
                if(caption)caption.anchoredPosition=home+new Vector2(fits?11:0,0);
            }
        }

        public void Paint(bool selected,bool over,bool pressed,bool focused,bool disabled,bool animate=false)
        {
            if(!ready)return;
            if(disabled&&!dimmer&&!TryGetComponent(out dimmer))dimmer=gameObject.AddComponent<CanvasGroup>();
            bool current=selected&&Face is ControlFace.Segment or ControlFace.Category;
            float opacity=disabled?(current?.92f:waiting?.73f:.46f):1;
            if(dimmer&&dimmer.alpha!=opacity)dimmer.alpha=opacity;
            Selected=selected;
            over&=!disabled;pressed&=!disabled;focused&=!disabled;
            if(IsInput)
            {
                line.gameObject.SetActive(focused||over);
                line.color=new Color(1,1,1,focused?1:.42f);
                return;
            }
            if(preference&&Face is ControlFace.Category or ControlFace.Segment)
            {
                plate.color=over||pressed?new Color(.46f,.43f,.75f,pressed?.45f:.25f):Color.clear;
                if(label)label.color=current?Bright:over?Color.white:new Color32(205,201,226,255);
            }
            if(focus)focus.gameObject.SetActive(focused);
            if(hover)hover.gameObject.SetActive(over&&!pressed);
            if(shade)shade.gameObject.SetActive(pressed);
            if(choice)choice.gameObject.SetActive(selected&&(IsButton||Face is ControlFace.Segment or ControlFace.Category));
            if(Face==ControlFace.Check&&!Mixed)SetCheck(selected);
            if(Face==ControlFace.DetailDisclosure)ToolCardSurface.Point(symbol,selected);
            if(Face==ControlFace.Switch&&!animate)SetSwitch(selected?1:0);
            if(Face==ControlFace.Segment)LayoutMarks();
            else if(caption&&Face!=ControlFace.DetailEntry)caption.anchoredPosition=home+(pressed&&IsButton?Vector2.down*2:Vector2.zero);
            if(symbol&&Face!=ControlFace.ToolDisclosure)symbol.rectTransform.anchoredPosition=iconHome+(pressed?Vector2.down*2:Vector2.zero);
            if(!hover||Face is ControlFace.Check or ControlFace.Switch)
            {
                var tint=pressed?new Color(.65f,.61f,.73f):over?new Color(1,.91f,.75f):Color.white;
                FeedbackTarget.CrossFadeColor(tint,animate?.075f:0,true,false);
            }
        }
    }
}
