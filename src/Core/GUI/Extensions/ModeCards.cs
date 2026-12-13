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
        private readonly TMP_Text title,description;
        private readonly Image artwork;
        private readonly GameObject titleBand;
        private readonly Image glow;
        private readonly Image locked;
        private Sprite? normal,highlight;
        private bool translated;
        internal Card(Transform list,ModePlan mode,Action<string> choose)
        {
            Subject=mode.ModeId;
            var template=list.Find("NormalMode") as RectTransform;
            var root=new GameObject(Subject,typeof(RectTransform),typeof(Image),typeof(ModeChoiceButton));
            root.layer=list.gameObject.layer;
            var rect=(RectTransform)root.transform;rect.SetParent(list,false);
            // ModeList uses a HorizontalLayoutGroup that leaves both child dimensions to the card.
            var size=template!=null?template.rect.size:Vector2.zero;
            rect.sizeDelta=size.x>0&&size.y>0?size:new Vector2(355,1080);
            var background=root.GetComponent<Image>();background.color=new Color(.08f,.06f,.19f,1);
            var button=root.GetComponent<ModeChoiceButton>();Button=button;Button.targetGraphic=background;Button.transition=Selectable.Transition.None;
            Button.onClick.AddListener(()=>{if(Button!=null&&Button.isActiveAndEnabled)choose(Subject);});
            RectTransform Layer(string name,Transform? parent=null)
            {
                var child=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
                child.gameObject.layer=root.layer;child.SetParent(parent??rect,false);child.anchorMin=Vector2.zero;child.anchorMax=Vector2.one;
                child.offsetMin=child.offsetMax=Vector2.zero;return child;
            }
            var sourceText=template!=null?template.Find("Text/Text")?.GetComponent<TMP_Text>():null;
            TMP_Text Label(RectTransform cell,int size)
            {
                var text=cell.gameObject.AddComponent<TextMeshProUGUI>();
                if(sourceText!=null){text.font=sourceText.font;text.fontSharedMaterial=sourceText.fontSharedMaterial;text.characterSpacing=sourceText.characterSpacing;}
                text.color=sourceText!=null?sourceText.color:new Color(.92f,.82f,.53f);
                text.fontSize=size;text.enableAutoSizing=true;text.fontSizeMax=size;text.fontSizeMin=15;
                text.alignment=TextAlignmentOptions.Center;text.raycastTarget=false;text.richText=false;
                text.margin=new Vector4(9,4,9,4);
                return text;
            }
            void Native(Image target,string path)
            {
                if(template!=null&&template.Find(path)?.GetComponent<Image>() is {} source&&source.sprite!=null)
                {target.sprite=source.sprite;target.type=source.type;target.color=source.color;}
            }
            // Native "Image" is a solid white glow under the cover, never an overlay.
            var selection=Layer("Focus");selection.sizeDelta=new Vector2(66,0);
            glow=selection.gameObject.AddComponent<Image>();glow.raycastTarget=false;Native(glow,"Image");
            var baseLayer=Layer("Back").gameObject.AddComponent<Image>();baseLayer.raycastTarget=false;
            Native(baseLayer,"Back");baseLayer.color=new Color(.24f,.20f,.39f);
            artwork=Layer("Cover").gameObject.AddComponent<Image>();artwork.raycastTarget=false;artwork.preserveAspect=true;
            var band=Layer("Title");titleBand=band.gameObject;
            band.anchorMin=new Vector2(0,.84f);
            var tint=band.gameObject.AddComponent<Image>();tint.color=new Color(.045f,.026f,.125f,.96f);tint.raycastTarget=false;
            title=Label(Layer("Name",band),36);
            var footer=Layer("Text");
            footer.anchorMin=new Vector2(0,115.5f/1080);footer.anchorMax=new Vector2(1,296.5f/1080);
            if(template!=null&&template.Find("Text") is RectTransform origin&&template.rect.height>0)
            {
                footer.anchorMin=new Vector2(0,(origin.anchoredPosition.y+origin.rect.yMin-template.rect.yMin)/template.rect.height);
                footer.anchorMax=new Vector2(1,(origin.anchoredPosition.y+origin.rect.yMax-template.rect.yMin)/template.rect.height);
            }
            var panel=footer.gameObject.AddComponent<Image>();panel.raycastTarget=false;panel.color=tint.color;Native(panel,"Text");
            description=Label(Layer("Description",footer),sourceText!=null?Mathf.RoundToInt(sourceText.fontSize):26);
            locked=Layer("Lock").gameObject.AddComponent<Image>();locked.raycastTarget=false;
            locked.color=new Color(.025f,.02f,.08f,.45f);
            if(list.Find("SlotMode/Lock")?.GetComponent<Image>() is {} padlock&&padlock.sprite!=null)
            {locked.sprite=padlock.sprite;locked.color=padlock.color;}
            button.OnFocus=Paint;
            Clear();
        }
        internal void Localize(ModeSpec spec,bool allowed)
        {
            Button.interactable=allowed;locked.enabled=!allowed;
            var name=spec.MenuTitle?.Resolve(Globals.Language)??spec.Title;
            var detail=spec.MenuDescription?.Resolve(Globals.Language)??name;
            translated=name!=spec.Title;
            if(title.text!=name)title.text=name;
            if(description.text!=detail)description.text=detail;
            titleBand.SetActive(normal==null||translated);
        }
        private void Paint(bool focused)
        {
            if(glow==null||artwork==null||titleBand==null)return;
            glow.enabled=focused&&glow.sprite!=null;
            artwork.sprite=focused&&highlight!=null?highlight:normal;
            artwork.enabled=normal!=null;
            titleBand.SetActive(normal==null||translated);
        }
        internal void SetCover(Sprite normal,Sprite? highlight)
        {
            this.normal=normal;this.highlight=highlight;
            Paint(((ModeChoiceButton)Button).Focused);
        }
        internal void Clear()
        {
            if(Button==null)return;
            normal=highlight=null;Paint(((ModeChoiceButton)Button).Focused);
        }
        internal void Retire()
        {
            if(Button==null)return;
            ((ModeChoiceButton)Button).OnFocus=null;
            Button.interactable=false;Button.gameObject.SetActive(false);Object.Destroy(Button.gameObject);
        }
    }
    private readonly Dictionary<string,Card> cards=new(StringComparer.Ordinal);
    private ModeRowScroll? scroll;
    internal Action<Card>? AttachCover;
    internal IEnumerable<Card> Items=>cards.Values;
    internal long Revision {get;private set;}
    internal void Sync(ModeChoiceUI ui,IReadOnlyList<ModePlan> modes,Action<string> choose,bool canChoose)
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
            {card=new Card(list,mode,choose);cards.Add(mode.ModeId,card);Revision++;AttachCover?.Invoke(card);}
            card.Localize(mode.Spec,canChoose&&ui.canClick);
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

internal sealed class ModeChoiceButton : Button
{
    internal Action<bool>? OnFocus;
    internal bool Focused=>currentSelectionState is SelectionState.Highlighted or SelectionState.Selected or SelectionState.Pressed;
    protected override void DoStateTransition(SelectionState state,bool instant)
    {base.DoStateTransition(state,instant);OnFocus?.Invoke(Focused);}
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
