using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using TMPro;
using UnityEngine.EventSystems;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;
using Object=UnityEngine.Object;

namespace Aura.Core.GUI;

/// <summary>Owned children only. Repeated Init and DataUpdate reuse the same card and the same click target.</summary>
internal sealed class ModeCards : IDisposable
{
    internal sealed class Card
    {
        internal readonly Button Button;
        internal readonly string Subject;
        private readonly TMP_Text title;
        private readonly Image artwork;
        private readonly Image background;
        internal string Lease="";
        internal Card(Transform list,ModePlan mode,Action<string> choose)
        {
            Subject=mode.ModeId;
            var template=list.Find("NormalMode") as RectTransform;
            var root=new GameObject(Subject,typeof(RectTransform),typeof(Image),typeof(Button));
            root.layer=list.gameObject.layer;
            var rect=(RectTransform)root.transform;rect.SetParent(list,false);
            // ModeList uses a HorizontalLayoutGroup that leaves both child dimensions to the card.
            var size=template!=null?template.rect.size:Vector2.zero;
            rect.sizeDelta=size.x>0&&size.y>0?size:new Vector2(355,1080);
            background=root.GetComponent<Image>();background.color=new Color(.2f,.25f,.3f,1);
            Button=root.GetComponent<Button>();Button.onClick.AddListener(()=>{if(Button!=null&&Button.isActiveAndEnabled)choose(Subject);});
            RectTransform Layer(string name)
            {
                var child=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
                child.gameObject.layer=root.layer;child.SetParent(rect,false);child.anchorMin=Vector2.zero;child.anchorMax=Vector2.one;
                child.offsetMin=child.offsetMax=Vector2.zero;return child;
            }
            artwork=Layer("Cover").gameObject.AddComponent<Image>();artwork.raycastTarget=false;artwork.preserveAspect=true;
            title=Layer("Name").gameObject.AddComponent<TextMeshProUGUI>();title.fontSize=23;title.alignment=TextAlignmentOptions.Center;
            title.raycastTarget=false;title.richText=false;
            if(template!=null&&template.GetComponentInChildren<TMP_Text>(true) is {} text)title.font=text.font;
            Clear();
        }
        internal void Rename(string name){if(title.text!=name)title.text=name;}
        internal void SetCover(Sprite normal,Sprite? highlight)
        {
            artwork.sprite=normal;artwork.enabled=true;title.enabled=false;
            Button.targetGraphic=artwork;Button.transition=Selectable.Transition.SpriteSwap;
            var focus=highlight??normal;
            Button.spriteState=new SpriteState{highlightedSprite=focus,selectedSprite=focus,pressedSprite=focus,disabledSprite=normal};
        }
        internal void Clear()
        {
            if(Button==null)return;
            Button.transition=Selectable.Transition.ColorTint;Button.targetGraphic=background;Button.spriteState=default;
            artwork.sprite=null;artwork.overrideSprite=null;artwork.enabled=false;title.enabled=true;
        }
        internal void Retire()
        {
            if(Button==null)return;
            Button.interactable=false;Button.gameObject.SetActive(false);Object.Destroy(Button.gameObject);
        }
    }
    private readonly Dictionary<string,Card> cards=new(StringComparer.Ordinal);
    private ModeRowScroll? scroll;
    internal IEnumerable<Card> Items=>cards.Values;
    internal long Revision {get;private set;}
    internal void Sync(ModeChoiceUI ui,IReadOnlyList<ModePlan> modes,Action<string> choose)
    {
        var list=ui.transform.Find("ModeList");
        if(list==null){Dispose();return;}
        foreach(var item in cards.ToArray())
            if(item.Value.Button==null||item.Value.Button.transform.parent!=list||!modes.Any(p=>p.ModeId==item.Key))
            {item.Value.Retire();cards.Remove(item.Key);Revision++;}
        int external=list.childCount-cards.Count;
        foreach(var mode in modes.OrderBy(p=>p.Spec.MenuOrder).ThenBy(p=>p.ModeId,StringComparer.Ordinal))
        {
            if(!cards.TryGetValue(mode.ModeId,out var card))
            {card=new Card(list,mode,choose);cards.Add(mode.ModeId,card);Revision++;}
            card.Rename(mode.Spec.Title);
            if(card.Button.transform.GetSiblingIndex()!=external)card.Button.transform.SetSiblingIndex(external);
            external++;
        }
        if(scroll!=null&&(scroll.content!=list||cards.Count==0))ReleaseScroll();
        if(cards.Count>0&&scroll==null)
        {
            scroll=ui.gameObject.AddComponent<ModeRowScroll>();
            scroll.Bind((RectTransform)list);
        }
    }
    private void ReleaseScroll()
    {
        if(scroll!=null){scroll.Release();Object.Destroy(scroll);}
        scroll=null;
    }
    public void Dispose(){ReleaseScroll();foreach(var card in cards.Values)card.Retire();cards.Clear();Revision++;}
}

// Keep ModeList directly under ModeChoiceUI. Native localisation and button listeners use that path.
internal sealed class ModeRowScroll : ScrollRect
{
    private Vector2 original;
    private bool initial;
    private GameObject? focused;
    internal void Bind(RectTransform row)
    {
        content=row;viewport=(RectTransform)transform;original=row.anchoredPosition;
        horizontal=true;vertical=false;movementType=MovementType.Clamped;scrollSensitivity=85;initial=true;
    }
    protected override void OnEnable(){base.OnEnable();initial=true;focused=null;}
    protected override void LateUpdate()
    {
        if(content==null)return;
        base.LateUpdate();
        if(initial){horizontalNormalizedPosition=0;initial=false;}
        var target=EventSystem.current?.currentSelectedGameObject;
        if(target==focused)return;
        focused=target;
        if(target==null||!target.transform.IsChildOf(content))return;
        Transform card=target.transform;
        while(card.parent!=content&&card.parent!=null)card=card.parent;
        var rect=(RectTransform)card;
        float overflow=content.rect.width*Mathf.Abs(content.localScale.x)-viewport.rect.width;
        if(overflow<=0)return;
        float left=viewport.InverseTransformPoint(rect.TransformPoint(rect.rect.min)).x;
        float right=viewport.InverseTransformPoint(rect.TransformPoint(rect.rect.max)).x;
        float delta=left<viewport.rect.xMin?left-viewport.rect.xMin:Mathf.Max(0,right-viewport.rect.xMax);
        if(delta!=0){StopMovement();horizontalNormalizedPosition=Mathf.Clamp01(horizontalNormalizedPosition+delta/overflow);}
    }
    internal void Release(){enabled=false;if(content!=null)content.anchoredPosition=original;content=null;}
}
