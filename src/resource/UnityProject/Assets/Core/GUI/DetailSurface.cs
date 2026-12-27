#nullable disable
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    public sealed class LabeledControlRow : MonoBehaviour {}
    public sealed class PreferenceGroup : MonoBehaviour {}

    // A passive position indicator. The existing ScrollRect keeps wheel, drag and focus ownership.
    public sealed class PreferenceScroll : MonoBehaviour,ILayoutSelfController
    {
        ScrollRect list;
        Image track,thumb;
        float ratio;
        internal static void Attach(Transform group)
        {
            var list=group.GetComponentInParent<ScrollRect>(true);
            if(!list||list.verticalScrollbar||list.TryGetComponent<PreferenceScroll>(out _))return;
            var indicator=list.gameObject.AddComponent<PreferenceScroll>();
            indicator.list=list;
            Image Strip(string name,Transform parent,Color32 color)
            {
                var go=new GameObject(name,typeof(RectTransform),typeof(Image),typeof(LayoutElement));
                go.layer=parent.gameObject.layer;go.transform.SetParent(parent,false);
                go.GetComponent<LayoutElement>().ignoreLayout=true;
                var image=go.GetComponent<Image>();image.color=color;image.raycastTarget=false;
                return image;
            }
            indicator.track=Strip("ScrollTrack",list.transform,new Color32(190,178,215,53));
            DetailSurface.Anchor(indicator.track.rectTransform,1,0,1,1,-12,20,-8,-20);
            indicator.thumb=Strip("ScrollPosition",indicator.track.transform,new Color32(234,211,157,204));
            list.onValueChanged.AddListener(indicator.Position);
            indicator.track.enabled=indicator.thumb.enabled=false;
        }
        void OnDestroy(){if(list)list.onValueChanged.RemoveListener(Position);}
        // Measure after the immediate parent has sized this viewport, including a list inside a fixed pane.
        public void SetLayoutHorizontal(){}
        public void SetLayoutVertical()=>Measure();
        internal void Measure()
        {
            if(!list||!list.content||!track)return;
            float visible=((RectTransform)transform).rect.height;
            float total=LayoutUtility.GetPreferredHeight(list.content);
            track.enabled=thumb.enabled=visible>44&&total>visible+1;
            if(!track.enabled)return;
            ratio=Mathf.Clamp(visible/total,.06f,1);
            Position(new Vector2(0,1-list.content.anchoredPosition.y/(total-visible)));
        }
        void Position(Vector2 scroll)
        {
            if(!thumb||!thumb.enabled)return;
            float bottom=Mathf.Clamp01(scroll.y)*(1-ratio);
            DetailSurface.Anchor(thumb.rectTransform,0,bottom,1,bottom+ratio,0,0,0,0);
        }
    }
    public sealed class DetailFooter : MonoBehaviour {}
    public sealed class DetailSheet : VerticalLayoutGroup
    {
        internal RectTransform Subgroup;
        public override void SetLayoutHorizontal()
        {
            base.SetLayoutHorizontal();
            if(!Subgroup||!rectChildren.Contains(Subgroup))return;
            const float indent=40;
            SetChildAlongAxis(Subgroup,0,padding.left+indent,Mathf.Max(1,rectTransform.rect.width-padding.horizontal-indent));
        }
    }
    public sealed class DetailStrip : HorizontalLayoutGroup
    {
        public string Kind;
        public static bool Uses(string key)=>key is "detail.title" or "detail.filters" or "detail.caption" or "gui.detail-tools" or "detail.inventory-title";
        public override void SetLayoutHorizontal()
        {
            float w=rectTransform.rect.width;
            void Place(int i,float x,float width)=>SetChildAlongAxis(rectChildren[i],0,x,Mathf.Max(1,width));
            if(Kind=="detail.inventory-title"&&rectChildren.Count==3)
            {
                float reserved=Mathf.Min(w*.48f,385);
                Place(0,0,w-reserved-12);Place(1,w-reserved,reserved*.46f);
                Place(2,w-reserved*.54f,reserved*.54f);
                return;
            }
            if(Kind=="detail.title"&&rectChildren.Count>0&&rectChildren[0].TryGetComponent<CommonSkin>(out var skin))
            {
                bool status=rectChildren.Count>1;
                float title=skin.TitleLength;
                if(!status||title+200<w)
                {
                    skin.TitleTail(status?160:0);
                    Place(0,0,w);
                    if(status)Place(1,title+32,130);
                    return;
                }
                skin.TitleTail(0);
            }
            if(Kind=="detail.filters"&&rectChildren.Count==2&&w>460)
            {
                Place(0,0,Mathf.Min(520,w-308));
                Place(1,w-284,284);
                return;
            }
            if(Kind=="gui.detail-tools"&&rectChildren.Count==3&&w>620)
            {
                Place(0,0,256);
                Place(1,284,Mathf.Min(w-476,720));
                Place(2,w-168,168);
                return;
            }
            if(Kind=="detail.caption"&&rectChildren.Count==3&&w>=1150)
            {
                float middle=w*.5f;
                Place(0,middle-346,410);
                Place(1,middle+94,210);
                Place(2,w-192,192);
                return;
            }
            base.SetLayoutHorizontal();
        }
    }
    // The title spans the full frame. Tools stay on the same axis as the body.
    public sealed class DetailHeaderStack : VerticalLayoutGroup
    {
        public override void SetLayoutHorizontal()
        {
            float w=rectTransform.rect.width;
            var owner=GetComponentInParent<DetailLayout>(true);
            if(owner&&owner.ContentLimit==1536)
            {
                // The outer frame has already received the canvas width. Resolve spacing
                // before this header measures its preferred height on an ultrawide screen.
                float height=((RectTransform)owner.transform).rect.height;
                m_Spacing=height<990?14:36;
            }
            for(int i=0;i<rectChildren.Count;i++)
            {
                float length=i==0||!owner||owner.ContentLimit==0?w:Mathf.Min(w,owner.ContentLimit);
                SetChildAlongAxis(rectChildren[i],0,(w-length)*.5f,length);
            }
        }
    }

    // The same measured roles are bound by the editor and player. No business
    // keys or texture paths belong in this layer.
    public static class DetailSurface
    {
        public static void Anchor(RectTransform r,float x,float y,float X,float Y,float l,float b,float right,float t)
        {
            r.anchorMin=new Vector2(x,y);r.anchorMax=new Vector2(X,Y);
            r.offsetMin=new Vector2(l,b);r.offsetMax=new Vector2(right,t);
        }
        public static void Paint(Image image,CommonTheme theme,string id)
        {
            if(theme==null)return;
            image.sprite=theme.Sprite(id);
            image.type=image.sprite.border==Vector4.zero?Image.Type.Simple:Image.Type.Sliced;
            image.color=Color.white;
        }
        public static Image Layer(CommonTheme theme,string id,Transform parent)
        {
            var image=theme.Layer(id,parent);
            if(!image.TryGetComponent<LayoutElement>(out var cell))cell=image.gameObject.AddComponent<LayoutElement>();
            cell.ignoreLayout=true;image.raycastTarget=false;
            return image;
        }

        public static void Frame(DetailLayout group,Image surface,CommonTheme theme)
        {
            if(theme==null)return;
            Paint(surface,theme,"WindowField");
            var trim=Layer(theme,"WindowFrame",surface.transform);
            Anchor(trim.rectTransform,0,0,1,1,0,0,0,0);
            trim.gameObject.AddComponent<RectMask2D>();
            for(int i=0;i<2;i++)
            {
                var dial=Layer(theme,"AstralDial",trim.transform);
                dial.preserveAspect=true;dial.color=new Color(1,.9f,.85f,.10f);
                float d=i==0?32:-32;
                Anchor(dial.rectTransform,i,i,i,i,d-368,d-368,d+368,d+368);
                var dust=Layer(theme,"StarTrail",trim.transform);
                dust.color=new Color(1,1,1,.32f);dust.preserveAspect=true;
                Anchor(dust.rectTransform,i,0,i,1,i==0?14:-410,12,i==0?410:-14,-12);
            }
            if(group.FooterHint)
            {
                var line=Layer(theme,"FieldLine",trim.transform);
                Anchor(line.rectTransform,0,0,1,0,24,83,-24,85);
            }
        }
        public static void ReturnHint(DetailLayout group,string caption)
        {
            if(!group.FooterHint||group.Art==null||string.IsNullOrWhiteSpace(caption))return;
            if(group.Hint)
            {
                var text=group.Hint.transform.Find("BackHint").GetComponent<TMP_Text>();
                if(text&&text.text!=caption)text.text=caption;
                return;
            }
            var host=new GameObject("ReturnHint",typeof(RectTransform),typeof(CanvasGroup));
            host.layer=group.gameObject.layer;
            group.Hint=host.GetComponent<CanvasGroup>();
            var trim=(RectTransform)host.transform;
            trim.SetParent(group.transform.Find("WindowFrame"),false);
            Anchor(trim,0,0,1,1,0,0,0,0);
            var cap=Layer(group.Art,"KeyCap",trim);
            Anchor(cap.rectTransform,0,0,0,0,30,36,86,67);
            var font=group.GetComponentInChildren<TMP_Text>(true)?.font;
            void Label(string name,string text,int left,int right)
            {
                var go=new GameObject(name,typeof(RectTransform));
                go.layer=group.gameObject.layer;
                go.transform.SetParent(trim,false);
                var label=go.AddComponent<TextMeshProUGUI>();
                label.raycastTarget=false;
                if(font)label.font=font;
                label.fontSize=19;label.richText=false;
                label.color=left==30?new Color32(255,229,166,255):new Color32(201,194,216,255);
                label.alignment=left==30?TextAlignmentOptions.Center:TextAlignmentOptions.MidlineLeft;
                label.text=text;
                Anchor(label.rectTransform,0,0,0,0,left,27,right,76);
            }
            Label("Escape","Esc",30,86);
            Label("BackHint",caption,102,340);
        }

        static LayoutElement Size(GameObject go)
        {
            if(!go.TryGetComponent<LayoutElement>(out var cell))cell=go.AddComponent<LayoutElement>();
            cell.layoutPriority=7;
            return cell;
        }
        static void Width(LayoutElement cell,int width,int flex=0)
        {
            cell.minWidth=0;cell.preferredWidth=width;cell.flexibleWidth=flex;
        }
        static void Height(LayoutElement cell,int height)
        {
            cell.minHeight=height;cell.preferredHeight=-1;cell.flexibleHeight=0;
        }
        public static void Picture(GameObject go,CommonTheme theme)
        {
            var parent=go.transform.parent;
            string kind=parent.TryGetComponent<DetailCard>(out var card)?card.Kind:
                parent.TryGetComponent<DetailPanes>(out var panes)?panes.Portrait?"portrait":"preview":
                parent.TryGetComponent<DetailLayout>(out _)?"preview":null;
            if(kind==null)return;
            if(!go.TryGetComponent<Image>(out var plate))plate=go.AddComponent<Image>();
            plate.color=Color.clear;
            go.AddComponent<DetailPicture>().Setup(plate,theme,kind);
        }

        public static void Multiline(TMP_InputField field,LayoutElement size)
        {
            field.lineType=TMP_InputField.LineType.MultiLineNewline;
            field.richText=false;field.characterLimit=8192;
            var text=field.textComponent;
            text.alignment=TextAlignmentOptions.TopLeft;text.textWrappingMode=TextWrappingModes.Normal;
            text.overflowMode=TextOverflowModes.Masking;
            text.enableAutoSizing=false;text.fontSize=22;
            Anchor(field.textViewport,0,0,1,1,16,10,-16,-10);
            Anchor(text.rectTransform,0,0,1,1,0,0,0,0);
            text.margin=Vector4.zero;
            size.layoutPriority=8;size.minHeight=size.preferredHeight=150;size.flexibleHeight=0;
        }

        public static void Panel(string key,HorizontalOrVerticalLayoutGroup group,Image fill,CommonTheme theme)
        {
            var frame=group.GetComponentInParent<DetailLayout>(true);
            if(group==frame||!frame&&key is not ("detail.select" or "detail.dropdown" or "detail.catalog-row"))return;
            if(group is DetailStrip strip)strip.Kind=key;
            if(group is DetailCard card)
            {
                card.Setup(key,fill,theme);
                return;
            }
            if(fill.TryGetComponent<ScrollRect>(out _)&&(frame.Sheet||frame.FooterHint))
            {
                fill.color=Color.clear;group.padding=new RectOffset();group.spacing=14;
            }
            if(key!="settings.row"&&key!="settings.segments"&&key!="gui.detail-header"&&key!="gui.detail-tools"&&
               (string.IsNullOrEmpty(key)||!key.StartsWith("detail.",System.StringComparison.Ordinal)))return;
            if(key=="settings.row"&&!frame.Sheet&&!group.transform.parent.TryGetComponent<HorizontalLayoutGroup>(out _))return;
            var size=Size(fill.gameObject);
            group.childControlHeight=group.childControlWidth=true;
            group.childForceExpandHeight=false;
            group.childForceExpandWidth=group is VerticalLayoutGroup;
            group.childAlignment=group is VerticalLayoutGroup?TextAnchor.UpperLeft:TextAnchor.MiddleLeft;
            group.padding=new RectOffset();
            group.spacing=16;
            // A transparent native dialog sprite still contributes Image.preferredHeight in a layout group.
            // Empty form containers take their size from the caption and control only.
            if(key is "detail.preference" or "detail.preferences" or "detail.select" or "detail.preference-nav" or "detail.dropdown")
                fill.sprite=null;
            fill.color=Color.clear;
            if(key.StartsWith("detail.media-",System.StringComparison.Ordinal))fill.sprite=null;
            if(key.StartsWith("detail.media-art/",System.StringComparison.Ordinal))
            {
                Paint(fill,theme,"Inset");
                string symbol=key.Substring("detail.media-art/".Length);
                if(symbol!="Poster")MediaSymbol.Place(group.transform,symbol);
                group.padding=new RectOffset(12,12,12,12);
                group.childForceExpandHeight=true;
                return;
            }
            switch(key)
            {
                case "detail.context":
                    fill.sprite=null;group.spacing=12;group.childAlignment=TextAnchor.MiddleRight;
                    Height(size,56);break;
                case "detail.fold":
                case "detail.result":
                    fill.sprite=null;
                    Paint(fill,theme,key=="detail.fold"?"Inset":"SubtleSheet");
                    group.spacing=10;group.padding=new RectOffset(20,20,14,14);
                    Height(size,0);break;
                case "detail.media-library":
                case "detail.media-stage":
                    bool stage=key=="detail.media-stage";
                    Paint(fill,theme,stage?"Sheet":"SubtleSheet");
                    group.padding=stage?new RectOffset(34,34,24,28):new RectOffset(24,24,24,24);
                    group.spacing=stage?14:12;
                    break;
                case "detail.media-tools":
                case "detail.media-field":
                case "detail.media-current":
                    group.spacing=16;
                    Height(size,key=="detail.media-current"?52:56);
                    break;
                case "detail.media-caption":
                    group.spacing=4;
                    Height(size,88);
                    break;
                case "detail.media-transport":
                    group.childAlignment=TextAnchor.MiddleCenter;
                    group.spacing=18;
                    Height(size,62);
                    break;
                case "detail.preference-nav":
                case "detail.preferences":
                    bool sidebar=key=="detail.preference-nav";
                    group.gameObject.AddComponent<PreferenceGroup>();
                    var list=group.GetComponentInParent<ScrollRect>(true);
                    if(list&&list.GetComponentInParent<DetailPanes>(true)&&list.TryGetComponent<Image>(out var panel))
                    {
                        // A scroll owner's frame never belongs to the ContentSizeFitter or moves with the content.
                        frame.FixedNavigation=true;
                        Paint(panel,theme,sidebar?"SubtleSheet":"Sheet");
                        panel.raycastTarget=true;
                        if(theme!=null)
                        {
                            var dial=Layer(theme,"AstralDial",panel.transform);
                            dial.rectTransform.SetAsFirstSibling();
                            dial.preserveAspect=true;dial.color=new Color(1,.93f,.82f,sidebar?.095f:.044f);
                            float side=sidebar?222:300;
                            Anchor(dial.rectTransform,1,0,1,0,-side-26,28,-26,28+side);
                        }
                        PreferenceScroll.Attach(group.transform);
                    }
                    else Paint(fill,theme,"Sheet");
                    group.padding=sidebar?new RectOffset(18,18,24,24):new RectOffset(34,34,24,26);
                    group.spacing=sidebar?7:8;
                    Height(size,0);
                    break;
                case "detail.select":
                    group.spacing=0;Height(size,52);break;
                case "detail.dropdown":
                    size.ignoreLayout=true;
                    fill.raycastTarget=false;
                    break;
                case "detail.catalog-row":group.spacing=12;group.childForceExpandWidth=true;Height(size,80);break;
                case "detail.catalog-nav":group.spacing=10;Height(size,52);break;
                case "detail.filter-row":group.spacing=12;group.childForceExpandWidth=true;Height(size,52);break;
                case "detail.selection-row":group.spacing=14;group.childForceExpandWidth=true;Height(size,120);break;
                case "detail.checks":group.childForceExpandWidth=true;group.spacing=8;break;
                case "detail.preference-pair":group.spacing=12;group.childAlignment=TextAnchor.MiddleRight;break;
                case "detail.preference":
                    group.spacing=0;group.childAlignment=TextAnchor.MiddleLeft;
                    break;
                case "detail.sheet":
                case "detail.navigation":
                    bool nav=key=="detail.navigation";
                    Paint(fill,theme,nav?"SubtleSheet":"Sheet");
                    int x=nav?22:frame.Log?48:56;
                    group.padding=new RectOffset(x,x,28,28);
                    group.spacing=nav?14:frame.Log?16:18;
                    Height(size,frame.Log?604:584);
                    break;
                case "detail.subgroup":
                    Paint(fill,theme,"Inset");
                    if(group.transform.parent.TryGetComponent<DetailSheet>(out var sheet))sheet.Subgroup=fill.rectTransform;
                    group.padding=new RectOffset(28,28,18,18);
                    if(theme!=null)
                    {
                        var branch=Layer(theme,"Branch",group.transform);
                        Anchor(branch.rectTransform,0,1,0,1,-28,-34,0,18);
                    }
                    break;
                case "detail.setting-row":
                case "settings.row":
                    group.gameObject.AddComponent<LabeledControlRow>();
                    Height(size,68);
                    if(group.GetComponentInParent<PreferenceGroup>(true))
                    {
                        group.spacing=15;
                        Height(size,54);
                        if(theme!=null)
                        {
                            var line=Layer(theme,"FieldLine",group.transform);
                            line.color=new Color(1,1,1,.52f);
                            Anchor(line.rectTransform,0,0,1,0,0,-5,0,-3);
                        }
                    }
                    break;
                case "settings.segments":
                    if(group.GetComponentInParent<PreferenceGroup>(true))
                    {
                        Paint(fill,theme,"Inset");
                        group.padding=new RectOffset(5,5,5,5);
                    }
                    group.spacing=8;group.childForceExpandWidth=true;
                    break;
                case "gui.detail-header": Height(size,72);break;
                case "detail.header":group.spacing=frame.ContentLimit==1536?36:22;break;
                case "detail.policy":
                    Paint(fill,theme,"SubtleSheet");
                    group.padding=new RectOffset(28,28,12,12);
                    Height(size,96);break;
                case "detail.sync":group.childAlignment=TextAnchor.MiddleRight;break;
                case "detail.media-pane":case "detail.inspector":
                    Paint(fill,theme,"SubtleSheet");
                    group.padding=new RectOffset(28,28,24,24);
                    break;
                case "detail.actions":
                    group.padding=new RectOffset(0,0,20,0);
                    if(theme!=null)
                    {
                        var line=Layer(theme,"FieldLine",group.transform);
                        Anchor(line.rectTransform,0,1,1,1,0,-2,0,0);
                    }
                    break;
                case "detail.inventory-actions":
                    group.gameObject.AddComponent<DetailFooter>();
                    group.childAlignment=TextAnchor.MiddleRight;
                    Height(size,56);break;
                case "detail.pages":case "detail.caption":
                    group.gameObject.AddComponent<DetailFooter>();
                    group.childAlignment=TextAnchor.MiddleCenter;break;
                case "detail.filters":Height(size,84);break;
            }
        }

        public static void Cell(string parent,string key,GameObject item,int index,bool selected,bool toggle)
        {
            if(!item.activeSelf)return;
            var t=item.transform;
            if(key=="detail.selection/Catalog")
            {
                var line=Size(item);
                if(parent=="detail.catalog-row")Width(line,0,1);
                Height(line,80);line.preferredHeight=80;line.layoutPriority=9;
                SelectionCard.Attach(item,selected,"Catalog");
                return;
            }
            if(t.parent.TryGetComponent<DetailCard>(out var card))
            {
                card.BindCell((RectTransform)t,index,key,selected);return;
            }
            var frame=item.GetComponentInParent<DetailLayout>(true);
            if(!frame&&parent is not ("detail.select" or "detail.dropdown" or "detail.catalog-row"))return;
            var cell=Size(item);
            switch(parent)
            {
                case "detail.context":
                    Width(cell,index==0?0:key=="detail.select"?228:214,index==0?1:0);
                    break;
                case "detail.fold":
                case "detail.result":
                    if(key=="detail.disclosure")Height(cell,52);
                    else if(item.TryGetComponent<TMP_InputField>(out _))Height(cell,54);
                    break;
                case "detail.media-art/Poster":
                    cell.minHeight=cell.preferredHeight=0;cell.flexibleHeight=1;cell.layoutPriority=10;
                    break;
                case "detail.media-library":
                case "detail.media-stage":
                    if(item.TryGetComponent<ScrollRect>(out _)||key.StartsWith("detail.media-art/",System.StringComparison.Ordinal))
                    {
                        cell.minHeight=64;cell.preferredHeight=0;cell.flexibleHeight=1;cell.layoutPriority=10;
                        if(item.TryGetComponent<ScrollRect>(out var scroll))
                        {
                            if(item.TryGetComponent<Image>(out var image)){image.sprite=null;image.color=Color.clear;}
                            PreferenceScroll.Attach(scroll.content);
                            if(scroll.content.TryGetComponent<VerticalLayoutGroup>(out var layout))layout.padding.right=22;
                        }
                    }
                    else if(key=="settings.segments"||item.GetComponentInChildren<TMP_InputField>(true))
                    {
                        Height(cell,54);cell.preferredHeight=54;
                    }
                    break;
                case "detail.media-field":
                    if(key=="detail.media-count")
                    {
                        Width(cell,122);
                        var count=item.GetComponentInChildren<TMP_Text>(true);
                        if(count){count.alignment=TextAlignmentOptions.MidlineRight;count.fontSize=20;count.color=SceneFrame.Tint(0xc5bedc);}
                    }
                    else if(index==0&&key=="settings.name")Width(cell,132);
                    else Width(cell,0,1);
                    break;
                case "detail.media-current":
                case "detail.media-tools":
                    Width(cell,index==0?0:218,index==0?1:0);
                    if(index==0&&parent=="detail.media-current"&&item.GetComponentInChildren<TMP_Text>(true) is {} current)
                    {
                        current.fontSize=22;current.color=SceneFrame.Tint(0xd4cce3);
                        current.maxVisibleLines=1;current.overflowMode=TextOverflowModes.Ellipsis;
                    }
                    break;
                case "detail.media-transport":
                    Width(cell,index==0?236:300);Height(cell,58);break;
                case "detail.media-caption":
                    bool title=index==0;
                    int height=title?46:36;
                    Height(cell,height);cell.preferredHeight=height;
                    var description=item.GetComponentInChildren<TMP_Text>(true);
                    if(description)
                    {
                        description.alignment=TextAlignmentOptions.Midline;
                        description.fontSize=title?32:21;
                        description.enableAutoSizing=true;
                        description.fontSizeMin=title?22:17;description.fontSizeMax=title?32:21;
                        description.color=SceneFrame.Tint(title?0xffdf9d:0xc8c0db);
                        description.maxVisibleLines=1;description.overflowMode=TextOverflowModes.Ellipsis;
                    }
                    break;
                case "detail.inventory-title":
                    if(index==0){Height(cell,72);break;}
                    var tag=item.GetComponentInChildren<TMP_Text>();
                    if(tag)
                    {
                        tag.alignment=TextAlignmentOptions.Midline;
                        tag.enableAutoSizing=true;tag.fontSizeMin=16;tag.fontSizeMax=22;
                        tag.color=index==1?new Color32(201,195,218,255):new Color32(104,224,209,255);
                    }
                    Height(cell,50);return;
                case "detail.inventory-actions":
                    if(index==0)
                    {
                        Width(cell,0,1);
                        var status=item.GetComponentInChildren<TMP_Text>();
                        if(status)
                        {
                            status.fontSize=20;status.color=new Color32(196,188,212,255);
                            status.alignment=TextAlignmentOptions.MidlineRight;status.margin=new Vector4(10,0,12,0);
                            status.overflowMode=TextOverflowModes.Ellipsis;
                        }
                        Height(cell,54);
                    }
                    else Width(cell,index==2||t.parent.childCount==2?288:204);
                    return;
                case "detail.select":
                case "detail.dropdown":
                    if(item.GetComponentInChildren<TMP_Text>(true) is {} choice)
                    {
                        choice.textWrappingMode=TextWrappingModes.NoWrap;
                        choice.overflowMode=TextOverflowModes.Ellipsis;
                        choice.maxVisibleLines=1;
                    }
                    if(parent=="detail.dropdown"){Height(cell,48);cell.preferredHeight=48;cell.layoutPriority=9;break;}
                    if(index==0){Height(cell,52);cell.preferredHeight=52;cell.layoutPriority=9;}
                    break;
                case "detail.catalog-nav":
                    Width(cell,index==0?0:index==2?118:142,index==0?1:0);Height(cell,52);break;
                case "detail.filter-row":Width(cell,0,1);Height(cell,52);break;
                case "detail.catalog-row":
                    Width(cell,0,1);Height(cell,80);cell.preferredHeight=80;cell.layoutPriority=9;
                    return;
                case "detail.selection-row":
                    Width(cell,0,1);Height(cell,120);cell.layoutPriority=9;
                    if(key.StartsWith("detail.selection/"))SelectionCard.Attach(item,selected,key.Substring("detail.selection/".Length));
                    return;
                case "detail.checks":Width(cell,0,1);Height(cell,50);break;
                case "detail.preference-nav":if(index>0)Height(cell,58);break;
                case "detail.navigation":if(index>0)Height(cell,64);break;
                case "detail.check":Width(cell,index==0?0:40,index==0?1:0);break;
                case "detail.title":Width(cell,index==0?0:142,index==0?1:0);break;
                case "detail.media-pane":case "detail.inspector":cell.flexibleHeight=index==0?1:0;break;
                case "detail.actions":cell.flexibleHeight=0;break;
                case "detail.buttons":Width(cell,index==0?204:276,index==0?0:1);break;
                case "detail.pages":Width(cell,index==1?110:150);break;
                case "detail.caption":
                    Width(cell,index==0?410:200);
                    if(index<2&&item.GetComponentInChildren<TMP_Text>(true) is {} text)
                    {
                        text.alignment=index==0?TextAlignmentOptions.MidlineRight:TextAlignmentOptions.MidlineLeft;
                        text.color=index==0?new Color32(255,229,161,255):new Color32(201,194,216,255);
                        text.fontSize=index==0?23:20;
                    }
                    break;
                case "detail.header":Height(cell,index==0?72:key=="detail.policy"?96:key=="detail.filters"?84:52);break;
                case "detail.filters":Width(cell,index==0?520:284,index==0?1:0);break;
                case "detail.policy":Width(cell,0,1);break;
                case "detail.sync":Width(cell,index==0?142:key=="tool.restore"?40:390);break;
                case "detail.preference-pair":Width(cell,index==0?212:160);break;
                case "settings.segments":Width(cell,0,1);break;
                case "detail.setting-row":
                case "settings.row":
                    if(toggle&&item.GetComponentInChildren<TMP_Text>(true) is {} redundant)redundant.gameObject.SetActive(false);
                    if(item.GetComponentInParent<PreferenceGroup>(true))
                    {
                        if(index==0)Width(cell,0,1);
                        else if(toggle)Width(cell,108);
                        else if(key=="settings.segments")Width(cell,408);
                        else if(key=="gui.stepper")Width(cell,item.transform.childCount>3?324:216);
                        else if(key=="tool.restore")Width(cell,40);
                        else if(key=="detail.value")Width(cell,80);
                        else if(key=="detail.aside")Width(cell,0,1);
                        else if(key=="detail.select")Width(cell,568);
                        else if(key=="detail.disclosure")Width(cell,416);
                        else if(key=="detail.preference-pair")Width(cell,384);
                        else if(item.TryGetComponent<TMP_InputField>(out _))Width(cell,item.GetComponentInParent<DetailGridLayout>()?148:568);
                        else Width(cell,key=="detail.link"?336:208);
                        break;
                    }
                    DetailLayout.AlignField(cell,index,key=="settings.segments");
                    if(index==1&&toggle)Width(cell,108);
                    else if(index==1&&item.TryGetComponent<TMP_InputField>(out _))Width(cell,480,1);
                    else if(frame.Sheet&&index==1&&key!="settings.segments"&&key!="gui.stepper")Width(cell,240);
                    else if(!frame.Sheet&&frame.FooterHint&&index==0)Width(cell,180);
                    break;
            }
            if(key=="detail.prompt"&&item.GetComponentInChildren<TMP_Text>(true) is {} prompt)
            {
                prompt.textWrappingMode=TextWrappingModes.Normal;prompt.richText=false;prompt.fontSize=22;
                prompt.alignment=TextAlignmentOptions.TopLeft;prompt.margin=new Vector4(14,8,12,8);
                prompt.color=new Color32(219,214,232,255);
                Height(cell,64);
                if(!item.TryGetComponent<FloatingCaptionLayout>(out _))DetailLayout.MeasureCaption(item,prompt,true);
                return;
            }
            if(key is not ("detail.aside" or "detail.status" or "detail.warning" or "detail.hint" or "settings.name"))return;
            var label=item.GetComponentInChildren<TMP_Text>(true);
            if(!label)return;
            bool field=key=="settings.name";
            label.fontSize=field?24:20;
            label.alignment=TextAlignmentOptions.MidlineLeft;
            label.color=field?new Color32(242,238,227,255):key=="detail.warning"?new Color32(246,205,142,255):new Color32(196,188,212,255);
            label.margin=new Vector4(key=="detail.hint"&&parent=="detail.sheet"?288:0,0,0,0);
            label.textWrappingMode=TextWrappingModes.Normal;
            Height(cell,parent=="detail.preference"?(field?31:26):field?34:key=="detail.warning"?52:32);
            if(key=="detail.aside")Width(cell,0,1);
            if(key=="detail.warning"&&frame.Art!=null)
            {
                label.margin=new Vector4(28,0,0,0);
                if(t.Find("FieldLine"))return;
                var rule=Layer(frame.Art,"FieldLine",t);
                Anchor(rule.rectTransform,0,1,1,1,0,0,0,2);
                var marker=Layer(frame.Art,"SelectedLozenge",t);
                Anchor(marker.rectTransform,0,.5f,0,.5f,0,-8,14,8);
            }
        }
    }
}
