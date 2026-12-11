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
            var page=ui.cardPackUI;
            if(page==null)return;
            var info=World.LocalOptions();var existing=page.transform.Find("AuraModeStartOptions");
            if(!info.IsSuccess||info.Value.Mode.Provider=="Game"||info.Value.Locked||RoleTable.Instance?.IsStarted==true){if(existing!=null)existing.gameObject.SetActive(false);return;}
            var snap=info.Value;var rows=snap.Mode.Spec.StartFields.Where(f=>f.PlayerMayChoose&&f.Options.Count!=0).ToArray();
            if(rows.Length==0){if(existing!=null)existing.gameObject.SetActive(false);return;}
            RectTransform group;
            if(existing==null)
            {
                var root=new GameObject("AuraModeStartOptions",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));root.transform.SetParent(page.transform,false);
                root.GetComponent<Image>().color=new Color(.07f,.09f,.13f,.92f);
                group=(RectTransform)root.transform;group.anchorMin=group.anchorMax=new Vector2(.5f,0);group.pivot=new Vector2(.5f,0);group.anchoredPosition=new Vector2(0,12);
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
                    var choices=World.MenuChoices;if(choices==null||choices.HasPendingInput)return;
                    var options=available.OrderByDescending(o=>o.Id==cur).Select(o=>new Aura.Core.Api.Presentation.ChoiceOption(o.Id,AdventureModeService.Theme(active.Value.Mode,field.Slot,o.Id)?.Title??o.Id));
                    var pick=choices.Request(new Aura.Core.Api.Presentation.ChoiceRequest("ModeField."+field.Slot,active.Value.Scope,"选择起始"+SlotName(field.Slot),options,allowInspection:false),id=>{
                        if(page==null||!page.gameObject.activeInHierarchy)return Aura.Core.Api.Operations.Result<Aura.Core.Api.Operations.Unit>.Failure(Aura.Core.Api.Operations.CoreErrorCode.ScopeClosed,"战备页面已关闭。");
                        var result=World.SelectFromPanel(active.Value,field.Slot,id);
                        if(result.IsSuccess){if(World.HostAccess.IsAuthority)RefreshPanel(ui);else button.GetComponentInChildren<TextMeshProUGUI>().text=SlotName(field.Slot)+"　等待主机";}
                        return result;
                    });if(!pick.IsSuccess)UIManager.Instance.ShowTip(pick.Error.Message);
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
