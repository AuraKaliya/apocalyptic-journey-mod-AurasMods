using System;
using System.Collections;
using DG.Tweening;
using Michsky.MUIP;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Witch.UI;

namespace Aura.Core.Presentation;

/// <summary>Only the owner's generation-checked onClick can activate an action.</summary>
[DisallowMultipleComponent]
internal sealed partial class ControlFeedback : MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,
    IPointerDownHandler,IPointerUpHandler,ISelectHandler,IDeselectHandler
{
    private const string Hover="NewSounds/UI与按钮/纯色按钮-悬浮";
    private const string Click="NewSounds/UI与按钮/纯色按钮-点击";
    private const string Reject="Sounds/NewSounds/7月/费用不足弹窗音效";
    private readonly ControlFeedbackState state=new();
    private Selectable? control;
    private Action<string>? log;
    private Coroutine? pulse,flash;
    private bool native,bound,restoreNavigation;
    private int pointerRelease=-1,quietHoverUntil=-1;
    private bool Interactive=>control!=null&&isActiveAndEnabled&&control.IsActive()&&control.IsInteractable();

    internal static ControlFeedback Mount(Selectable control,Graphic? focus=null,Graphic? selection=null,
        Graphic? busy=null,Action<string>? log=null,FeedbackKind kind=FeedbackKind.Button,Graphic? frame=null,
        Graphic? label=null,Graphic? handle=null,Graphic? track=null,Graphic? gem=null)
    {
        if(!control.TryGetComponent<ControlFeedback>(out var feedback))
            feedback=control.gameObject.AddComponent<ControlFeedback>();
        feedback.log=log;
        if(feedback.control==control)return feedback;
        feedback.control=control;
        feedback.native=control.TryGetComponent<ButtonManager>(out _);
        feedback.state.Kind=control is TMP_InputField?FeedbackKind.Input:control is Slider?FeedbackKind.Slider:kind;
        if(feedback.native)return feedback;

        // Keep uGUI's selection, caret and input. Its selected tint would otherwise persist after a mouse click.
        control.transition=Selectable.Transition.None;
        if(control is TMP_InputField field)
        {
            field.customCaretColor=true;
            field.caretColor=new Color(.97f,.87f,.65f);
            field.caretWidth=Math.Max(field.caretWidth,2);
        }
        feedback.BindLayers(focus,selection,busy,frame,label,handle,track,gem);
        if(feedback.isActiveAndEnabled)feedback.Initialize();
        return feedback;
    }

    private void OnEnable()
    {
        // AddComponent on a live hierarchy invokes OnEnable before Mount has supplied the slots.
        if(control!=null&&!native)Initialize();
    }
    private void Initialize()
    {
        state.Focused=state.Kind==FeedbackKind.Input&&EventSystem.current!=null&&
            EventSystem.current.currentSelectedGameObject==gameObject;
        Draw(true);
    }
    private void OnDisable()
    {
        state.Leave();
        restoreNavigation=false;
        pointerRelease=quietHoverUntil=-1;
        StopAllCoroutines();
        pulse=flash=null;
        if(!native)ReleaseLayers();
    }
    private void OnCanvasGroupChanged()
    {
        if(control!=null)Draw(false);
    }
    private void OnApplicationFocus(bool active)
    {
        if(active||control==null)return;
        state.Pressed=state.Hovered=false;
        Draw(false);
    }

    internal void ResetBinding()
    {
        state.ResetBinding();
        bound=false;
        OnDisable();
    }
    internal void Refresh(bool selected=false,bool waiting=false)
    {
        state.Refresh(selected,waiting);
        Draw(!bound);
        bound=true;
    }

    internal void ContinueFrom(ControlFeedback previous)
    {
        if(previous==null||previous==this||previous.state.Kind!=state.Kind||native)return;
        state.ContinueFrom(previous.state);
        restoreNavigation=previous.state.Focused&&state.Kind!=FeedbackKind.Input;
        // Replacing a revised setting under a stationary pointer causes another uGUI enter event.
        if(previous.state.Hovered)quietHoverUntil=Time.frameCount+1;
        if(state.Kind==FeedbackKind.Switch&&isActiveAndEnabled&&previous.handle!=null)
            Slide(previous.handle.rectTransform.anchorMin.x,state.Selected);
    }

    private void Draw(bool instant)
    {
        if(control==null||native||!isActiveAndEnabled)return;
        bool active=Interactive;
        if(!active||state.Waiting)
        {
            state.Pressed=false;
            state.ClearResult();
            if(flash!=null){StopCoroutine(flash);flash=null;}
        }
        Paint(state.Current(active),instant);
        if(state.Waiting)
        {
            if(pulse==null)pulse=StartCoroutine(Pulse());
        }
        else
        {
            if(pulse!=null){StopCoroutine(pulse);pulse=null;}
            if(busy!=null&&busy.gameObject.activeSelf)busy.gameObject.SetActive(false);
        }
    }

    private IEnumerator Pulse()
    {
        if(busy==null)busy=WaitingMark();
        busy.gameObject.SetActive(true);
        while(busy!=null)
        {
            busy.canvasRenderer.SetAlpha(.7f+.3f*Mathf.Cos(Time.unscaledTime*7f));
            yield return null;
        }
        pulse=null;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if(state.Hovered)return;
        state.Hovered=true;
        Draw(false);
        if(state.Responds(Interactive)&&Time.frameCount>quietHoverUntil)Play(Hover);
    }
    public void OnPointerExit(PointerEventData eventData){state.Hovered=false;Draw(false);}
    public void OnPointerDown(PointerEventData eventData)
    {
        if(eventData.button!=PointerEventData.InputButton.Left||!state.Press(Interactive))return;
        Draw(false);
        if(state.Kind==FeedbackKind.Slider)Play(Click);
    }
    public void OnPointerUp(PointerEventData eventData)
    {
        if(eventData.button!=PointerEventData.InputButton.Left||!state.Pressed)return;
        pointerRelease=Time.frameCount;
        state.Pressed=false;
        Draw(false);
    }
    public void OnSelect(BaseEventData eventData)
    {
        // Initial selection, list restoration and pointer edits keep their existing scroll position.
        bool navigation=eventData is AxisEventData;
        if(navigation&&!state.Focused&&Interactive&&!state.Waiting)
        {
            if(!state.Hovered&&state.Responds(true))Play(Hover);
            var viewport=GetComponentInParent<FocusViewport>();
            if(viewport!=null)viewport.Reveal(control!);
        }
        // A modal or a restored field can be selected by the keyboard/gamepad without a move event.
        // Keep such programmatic focus silent and never turn a mouse press into a focus marker.
        bool fromKeys=eventData is not PointerEventData&&
            Math.Max(Keyboard.current?.lastUpdateTime??0,Gamepad.current?.lastUpdateTime??0)>(Mouse.current?.lastUpdateTime??0);
        state.Select(navigation||eventData is not PointerEventData&&(restoreNavigation||fromKeys));
        restoreNavigation=false;
        Draw(false);
    }
    public void OnDeselect(BaseEventData eventData){state.Focused=false;Draw(false);}

    internal bool TryActivate()
    {
        if(this==null||!state.TryActivate(Interactive,Time.unscaledTimeAsDouble))return false;
        if(flash!=null){StopCoroutine(flash);flash=null;}
        if(pointerRelease!=Time.frameCount&&EventSystem.current!=null&&
            EventSystem.current.currentSelectedGameObject==gameObject)state.Select(true);
        Draw(false);
        Play(Click);
        return true;
    }

    // Only the synchronous reply to TryActivate may flash. Waiting and selection come from Refresh.
    internal void Complete(bool success)
    {
        if(this==null||native||!Interactive||!state.Complete(success))return;
        if(!success)Play(Reject);
        Draw(false);
        flash=StartCoroutine(ClearFlash());
    }
    private IEnumerator ClearFlash()
    {
        yield return new WaitForSecondsRealtime(.23f);
        flash=null;
        state.ClearResult();
        Draw(false);
    }

    private void Play(string cue)
    {
        if(native||TryGetComponent<ButtonSound>(out var sound)&&sound.isActiveAndEnabled)return;
        try
        {
            var host=AudioManager.Instance;
            if(host!=null&&host.isActiveAndEnabled&&host.masterVolume>0&&host.EffectVolume>0)host.PlayEffect(cue);
        }
        catch(Exception error)
        {
            Diag.For(log,"gui.native.unavailable")?.Write(("surface","ControlFeedback"),("resource",cue),("reason",error.GetBaseException()));
        }
    }

    internal static void Open(RectTransform panel)
    {
        if(!panel.TryGetComponent<ControlFeedbackEntrance>(out _))panel.gameObject.AddComponent<ControlFeedbackEntrance>();
    }
}

// The shield remains full size from the first frame. Only the dialog content enters.
[DisallowMultipleComponent]
internal sealed class ControlFeedbackEntrance : MonoBehaviour
{
    private Tween? motion;
    private void OnEnable()
    {
        var panel=transform;
        var size=panel.localScale;
        motion=DOVirtual.Float(.955f,1f,.19f,progress=>panel.localScale=size*progress)
            .SetEase(ease:Ease.OutCubic).SetUpdate(true).OnKill(()=>motion=null);
        if(motion!=null)panel.localScale=size*.955f;
    }
    private void OnDisable()=>motion?.Kill(complete:true);
}
