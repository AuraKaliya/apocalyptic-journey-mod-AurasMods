#nullable enable
using System;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.Core;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class NativeModes
    {
        private static void LobbyChoices(ModHookContext c)=>Call(h=>
        {
            if(c.Target is GameEntryUI ui)h.RefreshPanel(ui);
        });
        internal void RefreshPanel()=>RefreshPanel(UIManager.Instance?.GetUI<GameEntryUI>("GameEntryUI"));
        private void RefreshPanel(GameEntryUI? ui)
        {
            if(ui==null||!ui.isActiveAndEnabled)return;
            var info=World.LocalOptions();var existing=ui.transform.Find("AuraModeStartOptions");
            if(!info.IsSuccess||info.Value.Mode.Provider=="Game"||info.Value.Locked){if(existing!=null)existing.gameObject.SetActive(false);return;}
            var snap=info.Value;var rows=snap.Mode.Spec.StartFields.Where(f=>f.PlayerMayChoose&&f.Options.Count!=0).ToArray();
            if(rows.Length==0){if(existing!=null)existing.gameObject.SetActive(false);return;}
            RectTransform group;
            if(existing==null)
            {
                var root=new GameObject("AuraModeStartOptions",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));root.transform.SetParent(ui.transform,false);
                root.GetComponent<Image>().color=new Color(.07f,.09f,.13f,.92f);
                group=(RectTransform)root.transform;group.anchorMin=group.anchorMax=new Vector2(1,.5f);group.pivot=new Vector2(1,.5f);group.anchoredPosition=new Vector2(-20,0);
            }
            else{group=(RectTransform)existing;existing.gameObject.SetActive(true);}
            group.sizeDelta=new Vector2(260,14+rows.Length*43);
            foreach(Transform child in group)child.gameObject.SetActive(rows.Any(f=>f.Slot.ToString()==child.name));
            for(int i=0;i<rows.Length;i++)
            {
                var field=rows[i];string key=field.Slot.ToString();var found=group.Find(key);
                var button=found!=null?found.GetComponent<Button>():MakeButton(group,key);
                var rect=(RectTransform)button.transform;rect.anchorMin=rect.anchorMax=new Vector2(.5f,1);rect.pivot=new Vector2(.5f,1);
                rect.anchoredPosition=new Vector2(0,-7-i*43);rect.sizeDelta=new Vector2(244,38);
                string selected=snap.Selected.TryGetValue(field.Slot,out var id)?id:field.DefaultOption??(field.DrawIfUnselected?"随机":"待选");
                button.GetComponentInChildren<TextMeshProUGUI>().text=SlotName(field.Slot)+"　"+(AdventureModeService.Theme(snap.Mode,field.Slot,selected)?.Title??selected);
                button.onClick.RemoveAllListeners();button.onClick.AddListener(()=>
                {
                    var active=World.LocalOptions();if(!active.IsSuccess||active.Value.Locked)return;
                    string cur=active.Value.Selected.TryGetValue(field.Slot,out var choice)?choice:field.DefaultOption??"";
                    var available=field.Options.Where(o=>AdventureModeService.LocalPack(AdventureModeService.Theme(active.Value.Mode,field.Slot,o.Id)?.RequiredPack)&&o.Definitions.All(d=>World.IsDefinition?.Invoke(field.Slot,d)!=false)).ToArray();
                    if(available.Length==0)return;
                    int pos=Array.FindIndex(available,p=>p.Id==cur);var next=available[(pos+1)%available.Length];
                    var result=World.SelectFromPanel(active.Value,field.Slot,next.Id);
                    if(result.IsSuccess){if(World.HostAccess.IsAuthority)RefreshPanel(ui);else button.GetComponentInChildren<TextMeshProUGUI>().text=SlotName(field.Slot)+"　等待主机";}
                    else UIManager.Instance.ShowTip(result.Error.Message);
                });
            }
        }
        private static string SlotName(StartSlot slot)=>slot==StartSlot.Career?"角色":slot==StartSlot.Familiar?"使魔":slot==StartSlot.Deck?"卡组":"遗物";
        private static Button MakeButton(Transform parent,string key)
        {
            var go=new GameObject(key,typeof(RectTransform),typeof(CanvasRenderer),typeof(Image),typeof(Button));go.transform.SetParent(parent,false);
            go.GetComponent<Image>().color=new Color(.2f,.25f,.3f,1);
            var name=new GameObject("Name",typeof(RectTransform),typeof(CanvasRenderer),typeof(TextMeshProUGUI));name.transform.SetParent(go.transform,false);
            var rect=(RectTransform)name.transform;rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.sizeDelta=Vector2.zero;
            var text=name.GetComponent<TextMeshProUGUI>();text.fontSize=20;text.alignment=TextAlignmentOptions.Center;text.raycastTarget=false;
            return go.GetComponent<Button>();
        }
    }
}
