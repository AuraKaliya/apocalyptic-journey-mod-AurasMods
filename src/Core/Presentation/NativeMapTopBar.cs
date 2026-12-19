using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation;

internal static class NativeMapTopBar
{
    internal static bool Covered(UIManager ui,UIBase map,UIBase bar,UIBase? own=null)
    {
        if(ui.GetAllUI().Any(v=>v!=null&&v.isActiveAndEnabled&&v!=map&&v!=bar&&v!=own&&
            (v.IsUpperUI||v is SettingUI or OutDeckUI or BackpackUI or DictionaryUI or FightUI or EventUI or DialogueUI or
                ShopUI or BattleRewardsUI or CardChoiceUI or SafeBoxUI)))return true;
        return ui.GetAllExitButtons().Any(button=>button!=null&&button.isActiveAndEnabled&&
            button.GetComponentInParent<UIBase>() is {} page&&page!=map&&page!=bar&&page!=own&&page.isActiveAndEnabled);
    }
    internal static TopBarUI? Visible(UIManager ui,UIBase? own=null)
    {
        var map=ui.GetUI<MapSelectUI>("MapSelectUI");
        var bar=ui.GetUI<TopBarUI>("TopBarUI");
        if(map==null||!map.isActiveAndEnabled||bar==null||!bar.isActiveAndEnabled||
            RoleTable.Instance==null||MapManager.Instance?.ModeMapManager==null||
            FightManager.Instance!=null&&FightManager.Instance.fightType!=FightType.None||
            ui.WindowObj!=null||ui.InputObj!=null||
            Covered(ui,map,bar,own))return null;
        if(bar.transform.Find("Content/Buttons/CardBack") is not RectTransform)return null;
        return bar;
    }

    // An extra reader can sit on a browsing page. Map transactions always require Visible instead.
    internal static MonoBehaviour? BrowsePage(UIManager ui,BreaksUI? rest=null)
    {
        if(ui.WindowObj!=null||ui.InputObj!=null||RoleTable.Instance==null||MapManager.Instance?.ModeMapManager==null||
            FightManager.Instance!=null&&FightManager.Instance.fightType!=FightType.None)return null;
        MonoBehaviour? candidate=rest!=null&&rest.isActiveAndEnabled?rest:null;
        foreach(var page in ui.GetAllUI())
        {
            if(page==null||!page.isActiveAndEnabled)continue;
            if(page is ShopUI or BackpackUI or DictionaryUI or OutDeckUI)
            {
                if(candidate!=null)return null;
                candidate=page;
            }
            else if(page is not (MapSelectUI or TopBarUI)&&(page.IsUpperUI||page is SettingUI or EventUI or DialogueUI or DeckUI
                or BattleRewardsUI or CardChoiceUI or FightUI or SafeBoxUI))return null;
        }
        return candidate;
    }

    internal static void Reserve(GameObject item,Transform parent)
    {
        if(parent.Find("CardBack") is not RectTransform native||item.transform is not RectTransform rect)return;
        var original=native.GetComponent<LayoutElement>();
        float width=Mathf.Max(76,original!=null&&original.preferredWidth>0?original.preferredWidth:native.rect.width);
        float height=Mathf.Max(28,native.rect.height);
        var layout=item.AddComponent<LayoutElement>();
        layout.minWidth=width;layout.preferredWidth=width;layout.flexibleWidth=0;
        layout.minHeight=height;layout.preferredHeight=height;layout.flexibleHeight=0;
        if(parent.GetComponent<LayoutGroup>() is {} group&&group.isActiveAndEnabled)return;
        rect.anchorMin=rect.anchorMax=new Vector2(1,.5f);
        rect.pivot=new Vector2(1,1);rect.sizeDelta=new Vector2(width,height);
        int siblings=0;
        for(int i=0;i<item.transform.GetSiblingIndex();i++)
            if(parent.GetChild(i).name.StartsWith("Aura.",System.StringComparison.Ordinal))siblings++;
        rect.anchoredPosition=new Vector2(-siblings*(width+4),-height*.5f);
    }
}
