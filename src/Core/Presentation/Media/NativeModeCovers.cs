using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    private sealed class ModeCover
    {
        internal Button Button=null!;internal string Subject="",Lease="";internal Image? Image;
        internal Graphic? Original;internal Selectable.Transition Transition;internal SpriteState State;
        internal SpriteState Installed;internal bool Swapped,HiddenLabel;
        internal TextMeshProUGUI? Label;internal bool LabelEnabled;
    }
    private readonly Dictionary<int,ModeCover> modeCovers=new();
    private void RefreshModeCovers(bool changed)
    {
        var menu=Witch.UI.UIManager.Instance?.GetUI<ModeChoiceUI>("ModeChoiceUI");
        var list=menu!=null&&menu.isActiveAndEnabled?menu.transform.Find("ModeList"):null;
        foreach(var pair in modeCovers.ToArray())
        {
            var button=pair.Value.Button;
            if(button==null||list==null||button.transform.parent!=list||!button.isActiveAndEnabled||changed)
            {ReleaseModeCover(pair.Value);modeCovers.Remove(pair.Key);}
        }
        if(list==null||!owner.HasLocalPlayer)return;
        foreach(Transform child in list)
        {
            var button=child.GetComponent<Button>();string subject=child.name;
            if(button==null||!button.isActiveAndEnabled||!subject.StartsWith("AuraMode.",StringComparison.Ordinal)||
                modeCovers.ContainsKey(button.GetInstanceID())||!media.DeclaredSubject(PresentationSlot.ModeCover,subject))continue;
            var state=new ModeCover{Button=button,Subject=subject,Lease="mode-cover/"+Guid.NewGuid().ToString("N"),Original=button.targetGraphic,
                Transition=button.transition,State=button.spriteState,Label=button.GetComponentInChildren<TextMeshProUGUI>()};
            state.LabelEnabled=state.Label!=null&&state.Label.enabled;modeCovers.Add(button.GetInstanceID(),state);BindModeCover(state);
        }
    }
    private void BindModeCover(ModeCover state)
    {
        var scope=media.NativeScope();string lease=state.Lease;
        void Load(PresentationSlot slot,Action<Sprite?> result)
        {
            var assets=media.PersonalAssets(scope,slot,state.Subject);
            void Next(int index)
            {
                if(state.Lease!=lease||state.Button==null||!state.Button.isActiveAndEnabled||!scopes.IsLive(scope))return;
                if(index==assets.Length){result(null);return;}
                var asset=assets[index];player.Probe(asset,lease,ok=>{
                    if(state.Lease!=lease||state.Button==null||!state.Button.isActiveAndEnabled||!scopes.IsLive(scope))return;
                    if(ok&&player.SpriteFor(asset) is Sprite sprite)result(sprite);else Next(index+1);
                });
            }
            Next(0);
        }
        Load(PresentationSlot.ModeCover,normal=>{
            if(normal==null||state.Button==null||!ReferenceEquals(state.Button.targetGraphic,state.Original)||state.Button.transition!=state.Transition||
                !state.Button.spriteState.Equals(state.State))return;
            var go=new GameObject("AuraModeCover",typeof(RectTransform),typeof(CanvasRenderer),typeof(Image));
            go.transform.SetParent(state.Button.transform,false);go.transform.SetAsFirstSibling();
            var rect=(RectTransform)go.transform;rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=Vector2.zero;rect.offsetMax=Vector2.zero;
            var image=go.GetComponent<Image>();image.preserveAspect=true;image.raycastTarget=false;image.sprite=normal;
            state.Image=image;state.Button.targetGraphic=image;state.Button.transition=Selectable.Transition.SpriteSwap;
            if(state.Label!=null&&state.LabelEnabled){state.Label.enabled=false;state.HiddenLabel=true;}
            Load(PresentationSlot.ModeHighlight,highlight=>{
                if(state.Button==null||!ReferenceEquals(state.Button.targetGraphic,image)||!state.Button.spriteState.Equals(state.State))return;
                var focus=highlight??normal;state.Installed=new SpriteState{highlightedSprite=focus,selectedSprite=focus,pressedSprite=focus,disabledSprite=normal};
                state.Button.spriteState=state.Installed;state.Swapped=true;
            });
        });
    }
    private void ReleaseModeCover(ModeCover state)
    {
        var lease=state.Lease;state.Lease="";
        if(state.Button!=null&&state.Image!=null&&ReferenceEquals(state.Button.targetGraphic,state.Image))
        {
            if(state.Button.transition==Selectable.Transition.SpriteSwap)state.Button.transition=state.Transition;
            state.Button.targetGraphic=state.Original;
        }
        if(state.Button!=null&&state.Swapped&&state.Button.spriteState.Equals(state.Installed))state.Button.spriteState=state.State;
        if(state.HiddenLabel&&state.Label!=null&&!state.Label.enabled)state.Label.enabled=state.LabelEnabled;
        if(state.Image!=null)UnityEngine.Object.Destroy(state.Image.gameObject);
        player.Stop(lease);
    }
    private void ReleaseModeCovers(){foreach(var state in modeCovers.Values)ReleaseModeCover(state);modeCovers.Clear();}
}
