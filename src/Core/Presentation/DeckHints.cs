using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Tactics;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

// Siblings of the displayed cards inherit the picker viewport mask and follow native scrolling.
internal sealed class DeckHints:IDisposable
{
    private readonly List<GameObject> nodes=new();
    internal DeckHints(NativeDeckOffer offer,DeckPick[] ranked,bool onlyFirst)
    {
        try
        {
            int i=0;
            foreach(var pick in ranked.Take(onlyFirst?1:2))
            {
                if(offer.Views[pick.Card.Index].transform.parent is not RectTransform slot)continue;
                var root=SceneSurface.Child(slot,"Aura.SelectionHint");
                nodes.Add(root.gameObject);
                root.gameObject.AddComponent<LayoutElement>().ignoreLayout=true;
                root.anchorMin=Vector2.zero;root.anchorMax=Vector2.one;root.offsetMin=root.offsetMax=Vector2.zero;
                float width=slot.rect.width>40?slot.rect.width:200;
                GuidanceInk.Create(root).Place(i==0?GuidanceInk.Face.Lead:GuidanceInk.Face.Later,i+1,
                    Vector2.up*(slot.rect.height*.3f),width*.74f,Mathf.Clamp(width/190,.6f,1.3f),i==0);
                var bar=SceneSurface.Child(root,"Reason");
                bar.anchorMin=new Vector2(.03f,0);bar.anchorMax=new Vector2(.97f,0);bar.pivot=new Vector2(.5f,0);
                bar.sizeDelta=new Vector2(0,46);bar.anchoredPosition=Vector2.up*4;
                var bg=bar.gameObject.AddComponent<Image>();bg.color=SceneFrame.Tint(0x272046);bg.raycastTarget=false;
                var label=SceneSurface.Child(bar,"Caption");
                label.anchorMin=Vector2.zero;label.anchorMax=Vector2.one;label.offsetMin=new Vector2(4,1);label.offsetMax=new Vector2(-4,-1);
                var tmp=label.gameObject.AddComponent<TextMeshProUGUI>();
                var original=slot.GetComponentsInChildren<TMP_Text>().FirstOrDefault(x=>x!=tmp&&x.font!=null);
                if(original!=null)tmp.font=original.font;
                tmp.raycastTarget=false;tmp.richText=false;tmp.alignment=TextAlignmentOptions.Center;
                tmp.enableAutoSizing=true;tmp.fontSizeMax=18;tmp.fontSizeMin=13;tmp.overflowMode=TextOverflowModes.Ellipsis;
                tmp.color=SceneFrame.Tint(i==0?0xffdc89:0xc9cbff);
                tmp.text=(i++==0?"推荐":"备选")+" · "+(pick.Verified?"入手试算":"牌面估计")+"\n"+pick.Reason;
            }
        }
        catch{Dispose();throw;}
    }
    public void Dispose()
    {
        foreach(var item in nodes)if(item!=null){item.SetActive(false);UnityEngine.Object.Destroy(item);}
        nodes.Clear();
    }
}
