using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Combat.Careers;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.EventSystems;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;
using Face=Aura.Core.Presentation.GuidanceInk.Face;

namespace Aura.Core.Presentation;

// Geometry stays in Core. Never add children to a native card, change a sprite, or select a control.
internal sealed class BattleHintLayer:MonoBehaviour
{
    private readonly List<GuidanceInk> pool=new();
    private RectTransform panel=null!;
    private FightUI fight=null!;
    private string actor="",choice="";
    private Func<CardItem,string?> identity=null!;
    private BattleMark[] marks=Array.Empty<BattleMark>();
    private readonly Dictionary<BattleMark,RectTransform> slots=new();
    private readonly Vector3[] corners=new Vector3[4];
    private int used,selection;
    // Zero indicates no live choice. Minus one is a pending native window.
    internal static int Selection(string expected)
    {
        if(!FightUI.InIEn)return CardItem.canUse?0:-1;
        var fight=UIManager.Instance?.GetUI<FightUI>("FightUI");
        if(fight==null||fight.instance==null||FightUI.SelectType!=expected||FightUI.SpecialCount<=0)return 0;
        return fight.instance.GetInstanceID();
    }
    internal static BattleHintLayer? Bind(BattleHintLayer? layer,Func<CardItem,string?> identity,string actor,string choice,int window,BattleMark[] marks)
    {
        var fight=UIManager.Instance?.GetUI<FightUI>("FightUI");
        if(fight==null||!fight.isActiveAndEnabled||marks.Length==0)
        {
            if(layer!=null)layer.Release();
            return null;
        }
        if(layer==null||layer.fight!=fight)
        {
            if(layer!=null)layer.Release();
            var rect=SceneSurface.Child(fight.transform,"TacticalGuidance");
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
            layer=rect.gameObject.AddComponent<BattleHintLayer>();
            layer.panel=rect;layer.identity=identity;layer.fight=fight;
        }
        layer.actor=actor;layer.choice=choice;layer.selection=window;layer.marks=marks;
        layer.slots.Clear();
        foreach(var m in marks)
            if(layer.Resolve(m) is RectTransform t&&t!=null)layer.slots[m]=t;
        return layer;
    }
    internal void Release(){marks=Array.Empty<BattleMark>();gameObject.SetActive(false);Destroy(gameObject);}
    private Transform? Resolve(BattleMark m)
    {
        switch(m.Anchor)
        {
            case BattleAnchor.Hand:
                var card=FightUI.cardItemList.FirstOrDefault(x=>x!=null&&identity(x)==m.Instance);
                return card==null?null:card.transform;
            case BattleAnchor.Skill:
                return CareerRuleService.CurrentSkills(actor).FirstOrDefault(x=>x.dataConfig.data.GetValueOrDefault("Id","")==m.Instance)?.transform;
            case BattleAnchor.EndTurn:return fight.turnButton==null?null:fight.turnButton.transform;
            case BattleAnchor.DrawPile:return fight.transform.Find("Left/Card");
            case BattleAnchor.DiscardPile:return fight.transform.Find("ClockBoard/弃牌堆");
            case BattleAnchor.Relic:
                var bar=UIManager.Instance?.GetUI<TopBarUI>("TopBarUI");
                if(bar==null||bar.RelicList==null)return null;
                return bar.RelicList.GetComponentsInChildren<RelicItemConfig>().FirstOrDefault(x=>
                    x.dataConfig?.data?.GetValueOrDefault("Id","")==m.Instance)?.transform;
            case BattleAnchor.Unit:
            case BattleAnchor.Status:
                string[] id=m.Instance.Split('/');
                if(FightManager.Instance==null||!FightManager.Instance.statuses.TryGetValue(id[0],out var raw)||
                    raw is not StatusManager unit||unit.statusBarObj==null)return null;
                if(m.Anchor==BattleAnchor.Unit)return unit.statusBarObj.transform;
                var buffs=unit.statusBarObj.GetComponentInChildren<BuffBarUI>();
                return id.Length==2&&buffs!=null&&buffs.BuffDic.TryGetValue(id[1],out var buff)&&buff!=null?buff.transform:null;
            default:return null;
        }
    }
    private GuidanceInk Next()
    {
        if(used==pool.Count)pool.Add(GuidanceInk.Create(panel));
        var ink=pool[used++];
        if(!ink.gameObject.activeSelf)ink.gameObject.SetActive(true);
        return ink;
    }
    private void LateUpdate()
    {
        used=0;
        try
        {
            bool selecting=choice.Length>0;
            if(fight==null||!fight.isActiveAndEnabled||FightUI.IsReset||!UnityViewHost.AllowsGuidance(selecting)||
                selecting&&(selection==0||selection!=Selection(choice))||!selecting&&!CardItem.canUse||
                RoleTable.Instance==null||RoleTable.Instance.Id!=actor)return;
            float scale=Mathf.Max(.3f,panel.rect.width/1920f);
            // Use the native event system's single topmost hit, including any window covering the hand.
            var hit=EventSystem.current?.currentInputModule is InputSystemUIInputModule events&&Mouse.current is {} mouse?
                events.GetLastRaycastResult(mouse.deviceId).gameObject:null;
            string hover="";Vector2 start=default;
            foreach(var m in marks)
            {
                if(!slots.TryGetValue(m,out var r)||r==null||!r.gameObject.activeInHierarchy)continue;
                if(m.Anchor==BattleAnchor.Hand)
                {
                    var card=r.GetComponent<CardItem>();
                    if(card==null||!FightUI.cardItemList.Contains(card)||identity(card)!=m.Instance||card.hasUse||
                        selecting&&(!card.enabled||card.Tags.Contains("Froze")||FightUI.SelectedCard.Contains(card)))continue;
                }
                if(m.Ink==BattleInk.Target&&(hover==""||hover!=m.LinkFrom))continue;
                r.GetWorldCorners(corners);
                Vector2 a=panel.InverseTransformPoint(corners[1]),b=panel.InverseTransformPoint(corners[2]);
                float width=(a-b).magnitude;
                Vector2 center=(a+b)*.5f+Vector2.up*22*scale;
                if(m.Anchor==BattleAnchor.Unit)center+=Vector2.up*6*scale;
                if(m.Anchor is BattleAnchor.Status or BattleAnchor.Relic)center+=Vector2.up*6*scale;
                if(!panel.rect.Contains(center))continue;
                bool hot=hit!=null&&hit.transform.IsChildOf(r);
                if(hot&&m.Number>0){hover=m.Instance;start=center+Vector2.up*36*scale;}
                var style=m.Ink switch{
                    BattleInk.Next=>Face.Lead,BattleInk.Later=>Face.Later,BattleInk.Target=>Face.Target,
                    BattleInk.Keep=>Face.Keep,BattleInk.Choose=>Face.Choose,BattleInk.Risk=>Face.Risk,_=>Face.Focus};
                Next().Place(style,m.Number,center,width,scale,hot,m.Ink==BattleInk.Target?start:null);
            }
        }
        finally
        {
            for(int i=used;i<pool.Count;i++)if(pool[i].gameObject.activeSelf)pool[i].gameObject.SetActive(false);
        }
    }
}
