using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation.Library;

// The native root also owns HouseItem and its dictionary click handler. Only reuse its artwork.
internal sealed class ArchiveRibbon : Button
{
    private CanvasGroup? normal, highlighted;
    private TMP_Text[] captions=Array.Empty<TMP_Text>();

    internal static ArchiveRibbon Create(RectTransform original,string id,int index)
    {
        var root=new GameObject("Archive."+id,typeof(RectTransform));
        root.SetActive(false);
        try
        {
            root.layer=original.gameObject.layer;
            var rect=(RectTransform)root.transform;
            rect.SetParent(original.parent,false);
            rect.anchorMin=original.anchorMin;
            rect.anchorMax=original.anchorMax;
            rect.pivot=original.pivot;
            rect.localScale=original.localScale;
            rect.sizeDelta=original.sizeDelta;
            rect.anchoredPosition=original.anchoredPosition-Vector2.up*(101+91*index);
            var hit=root.AddComponent<Image>();
            hit.color=Color.clear;
            var entry=root.AddComponent<ArchiveRibbon>();
            entry.targetGraphic=hit;
            entry.transition=Transition.None;
            foreach(string part in new[]{"Background","Normal","Highlighted"})
            {
                var template=original.Find(part);
                if(template==null) throw new InvalidOperationException("Missing ribbon visual "+part);
                var visual=Instantiate(template,rect,false);
                visual.name=part;
                visual.gameObject.SetActive(true);
                foreach(var graphic in visual.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget=false;
            }
            entry.normal=rect.Find("Normal").GetComponent<CanvasGroup>();
            entry.highlighted=rect.Find("Highlighted").GetComponent<CanvasGroup>();
            entry.captions=root.GetComponentsInChildren<TMP_Text>(true);
            if(!entry.normal || !entry.highlighted || entry.captions.Length==0)
                throw new InvalidOperationException("Incomplete ribbon visuals");
            entry.DoStateTransition(SelectionState.Normal,true);
            return entry;
        }
        catch { Destroy(root); throw; }
    }
    internal void SetText(string text)
    {
        foreach(var label in captions)
        {
            if(label==null)continue;
            label.richText=false;
            label.textWrappingMode=TextWrappingModes.NoWrap;
            label.enableAutoSizing=true;
            label.fontSizeMin=18;
            label.fontSizeMax=27;
            label.text=text;
        }
    }
    protected override void DoStateTransition(SelectionState state,bool instant)
    {
        if(normal==null || highlighted==null)return;
        bool focus=state==SelectionState.Highlighted || state==SelectionState.Pressed || state==SelectionState.Selected;
        normal.alpha=focus?0:1;
        highlighted.alpha=focus?1:0;
    }
}
