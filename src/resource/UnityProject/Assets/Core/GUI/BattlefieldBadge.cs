#nullable enable
using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if UNITY_EDITOR
using BadgeText=UnityEngine.UI.Text;
using BadgeFont=UnityEngine.Font;
#else
using BadgeText=TMPro.TMP_Text;
using BadgeFont=TMPro.TMP_FontAsset;
#endif

namespace Aura.Core.Presentation
{
    // One battlefield status next to the measured roster. The host owns and recycles every roster entry.
    public sealed class BattlefieldBadge : MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,ISelectHandler,IDeselectHandler
    {
        const int Size=76,Height=100,Gap=12,PanelWidth=468,PanelHeight=174;
        readonly Vector3[] corners=new Vector3[4];
        RectTransform host=null!,solo=null!,roster=null!,buttons=null!,badge=null!,hint=null!;
        Func<Transform,bool> member=null!;
        BadgeText count=null!,heading=null!,rule=null!,stat=null!,effect=null!,note=null!;
        RectTransform line=null!;
        CanvasGroup visibility=null!;
        Selectable focus=null!;
        SceneFrame tile=null!;
        readonly Image[] edges=new Image[4];
        RectTransform plaque=null!,counter=null!;
        BadgeText caption=null!;
        BadgeText? fallback;
        Color accent;
        float flashUntil,captionUntil;
        bool full;
        public bool Single=>!counter.gameObject.activeSelf;
        bool hovered,focused;
        public bool Wrapped {get;private set;}
        public bool HintVisible=>hint.gameObject.activeSelf;
        public static BattlefieldBadge Create(RectTransform parent,RectTransform soloHealth,RectTransform party,
            RectTransform menu,Func<Transform,bool> isMember,Sprite? emblem,BadgeFont? font)
        {
            var root=SceneSurface.Child(parent,"Aura.BattlefieldStatus");
            root.gameObject.SetActive(false);
            try{return Build(root,parent,soloHealth,party,menu,isMember,emblem,font);}
            catch
            {
                if(Application.isPlaying)Destroy(root.gameObject);else DestroyImmediate(root.gameObject);
                throw;
            }
        }
        static BattlefieldBadge Build(RectTransform root,RectTransform parent,RectTransform soloHealth,RectTransform party,
            RectTransform menu,Func<Transform,bool> isMember,Sprite? emblem,BadgeFont? font)
        {
            var view=root.gameObject.AddComponent<BattlefieldBadge>();
            view.host=parent;view.solo=soloHealth;view.roster=party;view.buttons=menu;view.member=isMember;
            view.badge=root;
            SceneSurface.Place(root,0,0,Size,Height);
            var face=root.gameObject.AddComponent<Image>();face.color=Color.clear;face.raycastTarget=true;
            view.visibility=root.gameObject.AddComponent<CanvasGroup>();
            var focus=view.focus=root.gameObject.AddComponent<Selectable>();focus.targetGraphic=face;
            focus.transition=Selectable.Transition.None;
            RectTransform Part(Transform owner,string name,int x,int y,int w,int h)
            {
                var rect=SceneSurface.Child(owner,name);SceneSurface.Place(rect,x,y,w,h);return rect;
            }
            var tile=view.tile=SceneSurface.Frame(Part(root,"Frame",0,0,Size,Size),SceneFrame.Kind.Tile,true);
            tile.Track(focus);
            var icon=Part(root,"Emblem",6,6,64,64).gameObject.AddComponent<Image>();
            icon.raycastTarget=false;icon.sprite=emblem;
            Image Edge(int i,int x,int y,int w,int h)
            {
                var edge=Part(root,"Rim"+i,x,y,w,h).gameObject.AddComponent<Image>();
                edge.raycastTarget=false;return edge;
            }
            view.edges[0]=Edge(0,6,2,64,2);view.edges[1]=Edge(1,6,72,64,2);
            view.edges[2]=Edge(2,2,6,2,64);view.edges[3]=Edge(3,72,6,2,64);
            var counter=view.counter=Part(root,"Counter",7,70,62,30);
            SceneSurface.Frame(counter,SceneFrame.Kind.Tile,true);
            BadgeText Label(RectTransform rect,int size,int rgb,TextAlignmentOptions align,bool bold=false)
            {
#if UNITY_EDITOR
                // The clean GUI project has no host TMP assets. Keep one live label for updates
                // to counters and short notices, including captions that start out empty.
                var text=rect.gameObject.AddComponent<BadgeText>();
                text.font=font;text.raycastTarget=false;text.supportRichText=false;
                text.fontSize=size;text.resizeTextForBestFit=true;text.resizeTextMinSize=15;text.resizeTextMaxSize=size;
                text.alignment=align==TextAlignmentOptions.Center?TextAnchor.MiddleCenter:
                    align==TextAlignmentOptions.MidlineRight?TextAnchor.MiddleRight:TextAnchor.MiddleLeft;
                if(bold)text.fontStyle=FontStyle.Bold;
#else
                var text=rect.gameObject.AddComponent<TextMeshProUGUI>();
                text.raycastTarget=false;text.richText=false;text.alignment=align;
                if(font!=null)text.font=font;
                text.fontSize=size;text.enableAutoSizing=true;text.fontSizeMin=15;text.fontSizeMax=size;
                if(bold)text.fontStyle=FontStyles.Bold;
#endif
                text.color=SceneFrame.Tint(rgb);return text;
            }
            if(emblem==null)
            {
                icon.enabled=false;
                view.fallback=Label(Part(root,"FieldName",5,5,66,62),21,0xffdf9b,TextAlignmentOptions.Center,true);
            }
            view.count=Label(Part(counter,"Value",3,0,56,30),19,0xffdf9b,TextAlignmentOptions.Center,true);
            view.plaque=Part(root,"Notice",Size+Gap,13,192,50);
            SceneSurface.Frame(view.plaque,SceneFrame.Kind.Tile);
            view.caption=Label(Part(view.plaque,"Caption",8,1,176,48),23,0xffdf9b,TextAlignmentOptions.Center,true);
            view.plaque.gameObject.SetActive(false);
            view.hint=Part(root,"Hint",Size+Gap,0,PanelWidth,PanelHeight);
            SceneSurface.Frame(view.hint,SceneFrame.Kind.Panel);
            view.heading=Label(Part(view.hint,"Field",18,6,296,38),24,0xffdf9b,TextAlignmentOptions.MidlineLeft,true);
            view.stat=Label(Part(view.hint,"Status",316,6,134,38),19,0xffb569,TextAlignmentOptions.MidlineRight);
            view.line=Part(view.hint,"Line",18,49,432,2);
            SceneSurface.Frame(view.line,SceneFrame.Kind.Rule);
            view.rule=Label(Part(view.hint,"Rule",18,54,432,36),20,0xfff3e8,TextAlignmentOptions.MidlineLeft);
            view.effect=Label(Part(view.hint,"Effect",18,90,432,36),21,0xffb569,TextAlignmentOptions.MidlineLeft,true);
            view.note=Label(Part(view.hint,"Note",18,126,432,36),18,0xd3cde3,TextAlignmentOptions.MidlineLeft);
            view.hint.gameObject.SetActive(false);
            return view;
        }

        public void Bind(string title,string description,string field,int stacks,int maximum,string color,int percent=0,int bonus=0)
        {
            if(!ColorUtility.TryParseHtmlString(color,out accent))accent=SceneFrame.Tint(0xffdf9b);
            counter.gameObject.SetActive(maximum>1);
            badge.sizeDelta=new Vector2(Size,Single?Size:Height);
            if(fallback!=null)fallback.text=title;
            heading.text=title;count.text=Single?"":stacks+" / "+maximum;
            full=!Single&&stacks>=maximum;
            caption.color=effect.color=stat.color=accent;
            Rim(0);
            tile.Bind(SceneFrame.Kind.Tile,full||focused||hovered);
            stat.text=Single?field:field+"   "+count.text;
            string[] lines=description.Replace("{n}",stacks.ToString()).Replace("{percent}",percent.ToString())
                .Replace("{bonus}",bonus.ToString()).Split('\n');
            rule.text=lines[0];effect.text=lines.Length>1?lines[1]:"";note.text=lines.Length>2?lines[2]:"";
        }

        void Rim(float glow)
        {
            var tone=Color.Lerp(accent,Color.white,glow*.6f);
            count.color=Color.Lerp(full?accent:SceneFrame.Tint(0xffdf9b),Color.white,glow);
            tone.a=full?1:glow;
            foreach(var edge in edges)edge.color=tone;
        }

        public void Notice(string label,bool animate)
        {
            if(!string.IsNullOrEmpty(label))
            {
                ShowCaption(label);
            }
            if(animate){flashUntil=Time.unscaledTime+.42f;Rim(1);}
            else if(flashUntil>0){flashUntil=0;Rim(0);}
        }
        void ShowCaption(string label)
        {
            caption.text=label;captionUntil=Time.unscaledTime+1.5f;
            plaque.gameObject.SetActive(!hovered&&!focused);
        }
        public void ClearNotice()
        {
            captionUntil=flashUntil=0;plaque.gameObject.SetActive(false);Rim(0);
        }
        void Update()
        {
            float now=Time.unscaledTime;
            if(flashUntil>0)
            {
                Rim(Mathf.Clamp01((flashUntil-now)/.42f));
                if(now>=flashUntil)flashUntil=0;
            }
            if(captionUntil>0&&now>=captionUntil)
            {
                captionUntil=0;plaque.gameObject.SetActive(false);
            }
        }
        void OnEnable(){Reflow();Canvas.willRenderCanvases+=Reflow;}
        void OnDisable()
        {
            Canvas.willRenderCanvases-=Reflow;
            hovered=focused=false;if(hint!=null){hint.gameObject.SetActive(false);ClearNotice();}
        }
        public void OnPointerEnter(PointerEventData e){hovered=true;ShowHint();}
        public void OnPointerExit(PointerEventData e){hovered=false;ShowHint();}
        public void OnSelect(BaseEventData e){focused=!(e is PointerEventData);ShowHint();}
        public void OnDeselect(BaseEventData e){focused=false;ShowHint();}
        void ShowHint()
        {
            tile.Bind(SceneFrame.Kind.Tile,full||focused||hovered);
            hint.gameObject.SetActive(visibility.interactable&&(hovered||focused));
            plaque.gameObject.SetActive(!hovered&&!focused&&captionUntil>Time.unscaledTime);
        }
        void SetVisible(bool show)
        {
            if(visibility.interactable==show)return;
            visibility.interactable=visibility.blocksRaycasts=show;
            visibility.alpha=show?1:0;
            focus.interactable=show;
            if(!show){hovered=focused=false;ShowHint();}
        }
        void FitHint(float width)
        {
            if(width==hint.sizeDelta.x)return;
            hint.sizeDelta=new Vector2(width,PanelHeight);
            float right=width-36;
            SceneSurface.Place(heading.rectTransform,18,6,width-150,38);
            SceneSurface.Place(stat.rectTransform,width-132,6,114,38);
            SceneSurface.Place(line,18,49,right,2);
            SceneSurface.Place(rule.rectTransform,18,54,right,36);
            SceneSurface.Place(effect.rectTransform,18,90,right,36);
            SceneSurface.Place(note.rectTransform,18,126,right,36);
        }

        // Measure in top-left host coordinates after Unity's layout pass. No player count or screen-pixel assumptions.
        Rect Bounds(RectTransform r)
        {
            r.GetWorldCorners(corners);
            var box=host.rect;
            float minX=float.MaxValue,minY=minX,maxX=float.MinValue,maxY=maxX;
            for(int i=0;i<4;i++)
            {
                var p=host.InverseTransformPoint(corners[i]);
                float x=p.x-box.xMin,y=box.yMax-p.y;
                minX=Mathf.Min(x,minX);maxX=Mathf.Max(x,maxX);minY=Mathf.Min(y,minY);maxY=Mathf.Max(y,maxY);
            }
            return Rect.MinMaxRect(minX,minY,maxX,maxY);
        }
        public void Reflow()
        {
            if(!host||!buttons||!roster||!solo){SetVisible(false);return;}
            float right=0,bottom=0,limit=host.rect.width,menuBottom=0;
            float rosterBottom=0,otherRight=0;
            if(solo.gameObject.activeInHierarchy)
            {
                var bounds=Bounds(solo);right=bounds.xMax;bottom=rosterBottom=bounds.yMax;
            }
            if(roster.gameObject.activeInHierarchy)
                for(int i=0;i<roster.childCount;i++)
                {
                    var child=roster.GetChild(i) as RectTransform;
                    if(child==null||!child.gameObject.activeInHierarchy)continue;
                    var box=Bounds(child);
                    bottom=Mathf.Max(bottom,box.yMax);
                    if(member(child)){right=Mathf.Max(right,box.xMax);rosterBottom=Mathf.Max(rosterBottom,box.yMax);}
                    else otherRight=Mathf.Max(otherRight,box.xMax);
                }
            SetVisible(right>0);
            if(right<=0)return;
            if(buttons.gameObject.activeInHierarchy)
                for(int i=0;i<buttons.childCount;i++)
                {
                    var button=buttons.GetChild(i) as RectTransform;
                    if(button==null||!button.gameObject.activeInHierarchy)continue;
                    var box=Bounds(button);
                    limit=Mathf.Min(limit,box.xMin);menuBottom=Mathf.Max(menuBottom,box.yMax);
                }
            float x=Mathf.Ceil(right)+Gap,y=20;
            Wrapped=x+Size+Gap>limit;
            if(Wrapped){x=Gap;y=Mathf.Ceil(Mathf.Max(bottom,menuBottom))+Gap;}
            var pos=new Vector2(x,-y);
            if(badge.anchoredPosition!=pos)badge.anchoredPosition=pos;
            // If the adjacent gap is tight, unfold below both bars, away from their input targets.
            float available=Mathf.Floor((Wrapped?host.rect.width:limit)-x-Size-2*Gap);
            float width=available>=330?Mathf.Min(PanelWidth,available):PanelWidth;
            FitHint(width);
            // The currency strip extends below the portraits but only occupies the far left.
            float left=Mathf.Max(Gap,Mathf.Min(host.rect.width*.5f,limit-Gap)-PanelWidth);
            float below=left>=otherRight+Gap?rosterBottom:bottom;
            var tip=width<=available
                ?new Vector2(Size+Gap,0)
                :new Vector2(left-x,y-Mathf.Ceil(Mathf.Max(y+badge.sizeDelta.y,Mathf.Max(below,menuBottom)))-Gap);
            if(hint.anchoredPosition!=tip)hint.anchoredPosition=tip;
            var notice=available>=plaque.sizeDelta.x?new Vector2(Size+Gap,-13):new Vector2(
                Mathf.Clamp(x,Mathf.Max(otherRight+Gap,Gap),limit-Gap-plaque.sizeDelta.x)-x,tip.y);
            if(plaque.anchoredPosition!=notice)plaque.anchoredPosition=notice;
        }
    }
}
