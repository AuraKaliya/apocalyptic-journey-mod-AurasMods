#nullable enable
using System;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using TMPro;
using Aura.Core.Api.Content;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using Aura.Core.Presentation;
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
        internal void PanelRejected()
        {
            RefreshPanel();
            if(UIManager.Instance?.GetUI<GameEntryUI>("GameEntryUI")?.isActiveAndEnabled==true)
                UIManager.Instance.ShowTip("房主未确认这次选择，请重新选择。");
        }
        internal void RefreshPanel()=>RefreshPanel(UIManager.Instance?.GetUI<GameEntryUI>("GameEntryUI"));
        private void RefreshPanel(GameEntryUI? ui)
        {
            if(ui==null||!ui.isActiveAndEnabled)return;
            var page=ui.cardPackUI;
            if(page==null)return;
            var info=World.LocalOptions();var existing=page.transform.Find("AuraModeStartOptions");
            if(!info.IsSuccess||info.Value.Mode.Provider=="Game"||info.Value.Locked||RoleTable.Instance?.IsStarted==true){if(existing!=null)existing.gameObject.SetActive(false);return;}
            var snap=info.Value;var waiting=World.PanelWait(snap);var rows=snap.Mode.Spec.StartFields.Where(f=>f.PlayerMayChoose&&f.Options.Count!=0).ToArray();
            if(rows.Length==0){if(existing!=null)existing.gameObject.SetActive(false);return;}
            RectTransform group;
            if(existing==null)
            {
                var root=new GameObject("AuraModeStartOptions",typeof(RectTransform),typeof(VerticalLayoutGroup));
                root.transform.SetParent(page.transform,false);
                var layout=root.GetComponent<VerticalLayoutGroup>();
                layout.spacing=6;layout.childControlWidth=layout.childControlHeight=true;
                layout.childForceExpandWidth=layout.childForceExpandHeight=true;
                group=(RectTransform)root.transform;group.anchorMin=group.anchorMax=new Vector2(.5f,0);group.pivot=new Vector2(.5f,0);group.anchoredPosition=new Vector2(0,12);
            }
            else{group=(RectTransform)existing;existing.gameObject.SetActive(true);}
            float width=((RectTransform)page.transform).rect.width;
            group.sizeDelta=new Vector2(width>0?Mathf.Min(width*.78f,410):380,rows.Length*54-6);
            foreach(Transform child in group)child.gameObject.SetActive(rows.Any(f=>f.Slot.ToString()==child.name));
            for(int i=0;i<rows.Length;i++)
            {
                var field=rows[i];string key=field.Slot.ToString();var found=group.Find(key);
                var button=found!=null?found.GetComponent<NativeSlotButton>():
                    NativeSlotButton.Create(page.BasicItemPrefab!=null?page.BasicItemPrefab.transform as RectTransform:null,
                        group,key,"",new ViewTheme("#F4DFA9","#100E31","#242040",22));
                button.gameObject.name=key;button.transform.SetSiblingIndex(i);
                foreach(var label in button.GetComponentsInChildren<TMP_Text>(true))
                {label.overflowMode=TextOverflowModes.Ellipsis;label.margin=new Vector4(8,2,8,2);}
                string? selected=snap.Selected.TryGetValue(field.Slot,out var id)?id:field.DefaultOption;
                var option=field.Options.FirstOrDefault(o=>o.Id==selected);
                var caption=option==null?(field.DrawIfUnselected?"随机":"待选"):Describe(snap.Mode,field,option,false);
                string heading=FieldName(snap.Mode,field);
                button.Caption(heading+"　"+(waiting==field.Slot?"等待房主确认":caption+"　›"));
                button.interactable=!waiting.HasValue;
                var feedback=ControlFeedback.Mount(button,log:World.Log);feedback.Refresh(waiting:waiting==field.Slot);
                button.onClick.RemoveAllListeners();button.onClick.AddListener(()=>
                {
                    var active=World.LocalOptions();
                    if(!active.IsSuccess||active.Value.Locked||active.Value.Mode.ModeId!=snap.Mode.ModeId||!active.Value.Mode.Revision.Equals(snap.Mode.Revision)||!active.Value.Scope.Equals(snap.Scope))return;
                    string cur=active.Value.Selected.TryGetValue(field.Slot,out var choice)?choice:field.DefaultOption??"";
                    var available=field.Options.Where(o=>AdventureModeService.LocalPack(AdventureModeService.Theme(active.Value.Mode,field.Slot,o.Id)?.RequiredPack)&&o.Definitions.All(d=>World.IsDefinition?.Invoke(field.Slot,d)!=false)).ToArray();
                    if(available.Length==0){UIManager.Instance.ShowTip("暂无可选的"+heading+"。");return;}
                    var choices=World.MenuChoices;if(choices==null||choices.HasPendingInput)return;
                    if(!feedback.TryActivate())return;
                    var options=available.OrderByDescending(o=>o.Id==cur).Select(o=>{
                        var icon=o.Definitions.LastOrDefault();
                        var kind=field.Slot switch{StartSlot.Career=>ContentKind.Career,StartSlot.Familiar=>ContentKind.Partner,
                            StartSlot.Deck=>ContentKind.Card,_=>ContentKind.Relic};
                        return new ChoiceOption(o.Id,(o.Id==cur?"当前　":"")+Describe(active.Value.Mode,field,o,true),
                            string.IsNullOrEmpty(icon)?null:new SelectionArtwork(kind,icon!),o.Id==cur);
                    });
                    var pick=choices.Request(new Aura.Core.Api.Presentation.ChoiceRequest("ModeField."+field.Slot,active.Value.Scope,"本局起始"+heading,options,allowInspection:false),id=>{
                        if(page==null||!page.gameObject.activeInHierarchy)return Aura.Core.Api.Operations.Result<Aura.Core.Api.Operations.Unit>.Failure(Aura.Core.Api.Operations.CoreErrorCode.ScopeClosed,"战备页面已关闭。");
                        var result=World.SelectFromPanel(active.Value,field.Slot,id);
                        if(result.IsSuccess)RefreshPanel(ui);
                        return result;
                    });feedback.Complete(pick.IsSuccess);if(!pick.IsSuccess)UIManager.Instance.ShowTip(pick.Error.Message);
                });
            }
        }
        private static string FieldName(ModePlan mode,StartField field)=>field.Slot switch
        {
            StartSlot.Career=>"角色",StartSlot.Familiar=>"使魔",
            StartSlot.Deck=>field.Options.Any(o=>AdventureModeService.Theme(mode,field.Slot,o.Id)!=null)?"主题牌组":"牌组",
            _=>"遗物"
        };
        private static string Describe(ModePlan mode,StartField field,StartOption option,bool preview)
        {
            string? title=AdventureModeService.Theme(mode,field.Slot,option.Id)?.Title;
            if(!preview&&!string.IsNullOrWhiteSpace(title))return title!;
            var type=field.Slot switch{StartSlot.Career=>DataType.Career,StartSlot.Familiar=>DataType.Partner,
                StartSlot.Deck=>DataType.Card,_=>DataType.Relic};
            var table=GameConfigManager.Instance?.GetTable(type);
            var lines=option.Definitions.GroupBy(id=>id,StringComparer.Ordinal).Select(group=>{
                var name=table?.GetOneById(group.Key)?.Localize("Name");
                return (string.IsNullOrWhiteSpace(name)||name==group.Key?"未命名":name)+(group.Count()>1?" ×"+group.Count():"");
            });
            string names=string.Join("、",lines);
            if(string.IsNullOrWhiteSpace(title))return names.Length==0?"暂无内容":names;
            return title+"　"+option.Definitions.Count+" 张\n"+names;
        }
    }
}
