using System;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation;

/// <summary>A read-only marker. Recycled and no longer held cards immediately lose it.</summary>
internal sealed class CardPointer:MonoBehaviour
{
    private Func<bool>? stillHeld;
    private float until;
    internal static bool Show(string id,Func<CardItem,string?> identity)
    {
        var card=FightUI.cardItemList.FirstOrDefault(x=>x!=null&&identity(x)==id);
        if(card==null||!card.gameObject.activeInHierarchy)return false;
        var previous=card.GetComponentInChildren<CardPointer>(true);
        if(previous!=null){previous.until=Time.unscaledTime+1.6f;return true;}
        var root=SceneSurface.Child(card.transform,"AdvicePointer");
        root.anchorMin=root.anchorMax=new Vector2(.5f,1);root.anchoredPosition=new Vector2(0,13);
        root.sizeDelta=new Vector2(24,24);
        var mark=root.gameObject.AddComponent<CardPointer>();
        mark.stillHeld=()=>card!=null&&FightUI.cardItemList.Contains(card)&&identity(card)==id;
        mark.until=Time.unscaledTime+1.6f;
        var diamond=SceneSurface.Child(root,"Diamond");SceneSurface.Place(diamond,3,3,18,18);
        diamond.localRotation=Quaternion.Euler(0,0,45);
        var img=diamond.gameObject.AddComponent<Image>();img.raycastTarget=false;img.color=SceneFrame.Tint(0xffdf91);
        return true;
    }
    private void Update(){if(Time.unscaledTime>until||stillHeld?.Invoke()!=true)Destroy(gameObject);}
    private void OnDisable(){if(stillHeld!=null)Destroy(gameObject);}
}
