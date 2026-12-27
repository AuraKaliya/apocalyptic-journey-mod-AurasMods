#nullable disable
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // The declaration lives under its field for reconciliation. Only the window owns the pixels.
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class ChoicePopup : MonoBehaviour
    {
        const int Row=48, Gap=4, Edge=8, MaxRows=6;
        RectTransform layer,box,anchor,content;
        ScrollRect scroll;
        PreferenceScroll indicator;
        Button trigger;
        readonly Vector3[] corners=new Vector3[4];
        bool opened;
        int lastCount=-1,focused=-1;
        public RectTransform Panel=>box;
        public RectTransform Trigger=>anchor;
        static RectTransform Rect(string name,Transform parent)
        {
            var rect=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
            rect.SetParent(parent,false);
            rect.gameObject.layer=parent.gameObject.layer;
            return rect;
        }
        public static Transform Attach(Transform owner,CommonTheme theme,Transform window)
        {
            var popup=owner.gameObject.AddComponent<ChoicePopup>();
            var frame=owner.GetComponentInParent<DetailLayout>(true);
            popup.anchor=(RectTransform)owner.parent.GetChild(0);
            popup.trigger=popup.anchor.GetComponent<Button>();
            var cover=popup.layer=Rect("ChoiceLayer",frame?frame.transform:window);
            cover.gameObject.AddComponent<LayoutElement>().ignoreLayout=true;
            DetailSurface.Anchor(cover,0,0,1,1,0,0,0,0);
            var shield=cover.gameObject.AddComponent<Image>();
            shield.color=Color.clear;
            var cancel=cover.gameObject.AddComponent<Button>();
            cancel.transition=Selectable.Transition.None;
            cancel.navigation=new Navigation{mode=Navigation.Mode.None};
            cancel.onClick.AddListener(popup.Dismiss);
            var panel=popup.box=Rect("Options",cover);
            panel.anchorMin=panel.anchorMax=panel.pivot=new Vector2(0,1);
            var background=panel.gameObject.AddComponent<Image>();
            background.color=new Color(.07f,.06f,.16f,1);
            DetailSurface.Paint(background,theme,"SearchWell");
            var viewport=Rect("Viewport",panel);
            DetailSurface.Anchor(viewport,0,0,1,1,Edge,Edge,-Edge,-Edge);
            viewport.gameObject.AddComponent<RectMask2D>();
            var body=popup.content=Rect("Choices",viewport);
            body.anchorMin=new Vector2(0,1);body.anchorMax=Vector2.one;body.pivot=new Vector2(.5f,1);
            body.anchoredPosition=body.sizeDelta=Vector2.zero;
            body.gameObject.AddComponent<PreferenceGroup>();
            var rows=body.gameObject.AddComponent<VerticalLayoutGroup>();
            rows.spacing=Gap;rows.childForceExpandHeight=false;
            rows.childControlHeight=rows.childControlWidth=rows.childForceExpandWidth=true;
            var list=popup.scroll=panel.gameObject.AddComponent<ScrollRect>();
            list.viewport=viewport;list.content=body;list.horizontal=false;
            list.movementType=ScrollRect.MovementType.Clamped;list.scrollSensitivity=Row;
            PreferenceScroll.Attach(body);
            popup.indicator=panel.GetComponent<PreferenceScroll>();
            return body;
        }
        public void Dismiss()
        {
            if(trigger&&trigger.isActiveAndEnabled&&trigger.IsInteractable())trigger.onClick.Invoke();
        }
        void OnEnable()
        {
            if(layer)layer.gameObject.SetActive(true);
            Canvas.preWillRenderCanvases+=Refresh;
        }
        void OnDisable()
        {
            Canvas.preWillRenderCanvases-=Refresh;
            if(!layer)return;
            var es=Application.isPlaying?EventSystem.current:null;
            if(es&&es.currentSelectedGameObject&&es.currentSelectedGameObject.transform.IsChildOf(layer)&&
               trigger&&trigger.isActiveAndEnabled&&!es.alreadySelecting)es.SetSelectedGameObject(trigger.gameObject);
            layer.gameObject.SetActive(false);opened=false;
        }
        void OnDestroy()
        {
            if(!layer)return;
            if(Application.isPlaying)Destroy(layer.gameObject);
            else DestroyImmediate(layer.gameObject);
        }
        public void Refresh()
        {
            if(!anchor||!layer||!content||!box||!isActiveAndEnabled)return;
            int n=content.childCount;
            if(n==0)return;
            if(layer.GetSiblingIndex()!=layer.parent.childCount-1)layer.SetAsLastSibling();
            anchor.GetWorldCorners(corners);
            Vector2 bottom=layer.InverseTransformPoint(corners[0]),top=layer.InverseTransformPoint(corners[2]);
            var bounds=layer.rect;
            float below=bottom.y-bounds.yMin-2*Edge,above=bounds.yMax-top.y-2*Edge;
            float desired=2*Edge+(Row+Gap)*Mathf.Min(n,MaxRows)-Gap;
            bool up=below<desired&&above>below;
            float height=Mathf.Min(desired,Mathf.Max(Row+2*Edge,up?above:below));
            float width=Mathf.Min(top.x-bottom.x,bounds.width-2*Edge);
            if(width<1||bounds.height<1)return;
            float left=Mathf.Clamp(bottom.x,bounds.xMin+Edge,bounds.xMax-Edge-width);
            float y=Mathf.Clamp(up?top.y+Edge+height:bottom.y-Edge,bounds.yMin+Edge+height,bounds.yMax-Edge);
            var size=new Vector2(width,height);
            bool resized=box.sizeDelta!=size;
            if(resized)box.sizeDelta=size;
            box.anchoredPosition=new Vector2(left-bounds.xMin,y-bounds.yMax);
            if(n!=lastCount||resized)
            {
                lastCount=n;
                content.sizeDelta=new Vector2(0,n*(Row+Gap)-Gap);
                LayoutRebuilder.ForceRebuildLayoutImmediate(content);
                indicator.Measure();
            }
        }
        public void Navigate(bool changed)
        {
            if(!Application.isPlaying||!content||!trigger||!layer)return;
            var es=EventSystem.current;
            if(!es||es.alreadySelecting||content.childCount==0)return;
            bool inside=es.currentSelectedGameObject&&es.currentSelectedGameObject.transform.IsChildOf(content);
            if(!opened||changed||!inside)
            {
                opened=true;focused=-1;
                Refresh();
                var choices=System.Array.FindAll(content.GetComponentsInChildren<Selectable>(),
                    s=>s.transform.parent==content&&s.IsInteractable());
                if(choices.Length==0)return;
                var first=choices[0];
                for(int i=0;i<choices.Length;i++)
                {
                    var b=choices[i];
                    b.navigation=new Navigation{mode=Navigation.Mode.Explicit,
                        selectOnUp=choices[(i+choices.Length-1)%choices.Length],selectOnDown=choices[(i+1)%choices.Length]};
                    if(b.GetComponent<CommonSkin>() is {} skin&&skin.Selected)first=b;
                }
                if(!inside)es.SetSelectedGameObject(first.gameObject);
            }
            var focus=es.currentSelectedGameObject;
            if(!focus||focus.transform.parent!=content||focused==focus.transform.GetSiblingIndex())return;
            focused=focus.transform.GetSiblingIndex();
            float start=focused*(Row+Gap);
            float current=content.anchoredPosition.y;
            scroll.StopMovement();
            content.anchoredPosition=new Vector2(0,Mathf.Clamp(current,start+Row-scroll.viewport.rect.height,start));
        }
    }
}
