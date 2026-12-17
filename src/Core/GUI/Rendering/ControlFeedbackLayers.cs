using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class ControlFeedback
{
    // The editable corner and frame slots contain several images. Fade their group as a unit.
    private struct Layer
    {
        internal Graphic? Image;
        private CanvasGroup? group;
        private Tween? fade;
        private float target;

        internal void Bind(Graphic? image)
        {
            Stop();
            target=-1;
            Image=image;
            if(image==null)return;
            image.raycastTarget=false;
            group=image.GetComponent<CanvasGroup>();
            if(group!=null)group.interactable=group.blocksRaycasts=false;
        }

        internal void Show(float amount,bool instant)
        {
            if(Image==null||!instant&&target==amount)return;
            target=amount;
            Stop();
            var item=Image.gameObject;
            if(!item.activeSelf)
            {
                if(amount==0)return;
                if(group!=null)group.alpha=0;
                else Image.canvasRenderer.SetAlpha(0);
                item.SetActive(true);
            }
            var slot=group;
            if(slot==null)Image.CrossFadeAlpha(amount,instant?0:.1f,true);
            else if(instant)slot.alpha=amount;
            else if(slot.alpha!=amount)
                fade=DOVirtual.Float(slot.alpha,amount,.1f,value=>{if(slot!=null)slot.alpha=value;})
                    .SetUpdate(true).SetRecyclable(false);
        }

        internal void Stop(){fade?.Kill();fade=null;}
    }

    private Layer focus,selection,border;
    private CommonSkin? skin;
    private Graphic? resultLayer;
    private Graphic? surface,check,label,handle,track,gem,busy;
    private FeedbackTint surfaceTint,detailTint;
    private bool switchOn;
    private Tween? slide;

    private void BindLayers(Graphic? corners,Graphic? fill,Graphic? waiting,Graphic? frame,Graphic? caption,
        Graphic? thumb,Graphic? rail,Graphic? jewel)
    {
        surface=control!.targetGraphic;
        skin=control.GetComponent<CommonSkin>();
        if(corners!=surface)focus.Bind(corners);
        if(fill!=surface)
        {
            if(fill!=null)fill.transform.SetAsFirstSibling();
            selection.Bind(fill);
        }
        if(waiting!=null&&waiting!=surface)
        {
            busy=waiting;
            busy.raycastTarget=false;
            busy.gameObject.SetActive(false);
        }
        switch(state.Kind)
        {
            case FeedbackKind.Input:
            case FeedbackKind.Tab:
            case FeedbackKind.Segment:
                border.Bind(frame!=null&&frame!=surface?frame:Outline(false));
                break;
            case FeedbackKind.Checkbox:
                check=frame;
                label=caption;
                break;
            case FeedbackKind.Switch:
                handle=thumb;track=rail;gem=jewel;
                if(handle==null)FallbackSwitch();
                break;
        }
    }

    private void Paint(ControlAppearance appearance,bool instant)
    {
        if(skin!=null)
        {
            skin.Waiting(state.Waiting);
            skin.Paint(state.Selected,state.Hovered,state.Pressed,state.Focused,!Interactive||state.Waiting,!instant);
            var tint=appearance.Surface is FeedbackTint.Success or FeedbackTint.Failure?appearance.Surface:
                appearance.Detail is FeedbackTint.Success or FeedbackTint.Failure?appearance.Detail:FeedbackTint.Plain;
            var visible=skin.FeedbackTarget;
            if(visible!=resultLayer&&resultLayer!=null)Tint(resultLayer,FeedbackTint.Plain,true);
            if(tint!=FeedbackTint.Plain||surfaceTint!=tint)Tint(visible,tint,instant);
            resultLayer=tint==FeedbackTint.Plain?null:visible;
            surfaceTint=tint;
            if(handle!=null&&(instant||switchOn!=state.Selected))
            {
                switchOn=state.Selected;
                if(instant){StopSlide();skin.SetSwitch(switchOn?1:0);}
                else Slide(handle.rectTransform.anchorMin.x,switchOn);
            }
            return;
        }
        if(instant||surfaceTint!=appearance.Surface)
        {
            surfaceTint=appearance.Surface;
            Tint(surface,surfaceTint,instant);
        }
        if(instant||detailTint!=appearance.Detail)
        {
            detailTint=appearance.Detail;
            Tint(check,detailTint,instant);
            Tint(label,detailTint,instant);
            Tint(handle,detailTint,instant);
            Tint(gem,detailTint,instant);
            var dim=detailTint==FeedbackTint.Disabled?FeedbackTint.Disabled:FeedbackTint.Plain;
            Tint(track,dim,instant);
        }
        if(appearance.Corners&&focus.Image==null)focus.Bind(Outline(true));
        if(appearance.Selection&&selection.Image==null)
        {
            var fill=Decoration("Selection",new Color(.94f,.84f,.61f,.14f));
            fill.transform.SetAsFirstSibling();
            Stretch(fill.rectTransform);
            fill.canvasRenderer.SetAlpha(0);
            selection.Bind(fill);
        }
        focus.Show(appearance.Corners?1:0,instant);
        selection.Show(appearance.Selection?1:0,instant);
        border.Show(appearance.Frame,instant);
        if(handle!=null&&(instant||switchOn!=state.Selected))
        {
            switchOn=state.Selected;
            if(instant){StopSlide();PositionHandle(switchOn?1:0);}
            else Slide(handle.rectTransform.anchorMin.x,switchOn);
        }
    }

    private static void Tint(Graphic? item,FeedbackTint tint,bool instant)
    {
        if(item==null)return;
        var color=tint switch
        {
            FeedbackTint.Normal=>new Color(.84f,.81f,.82f),
            FeedbackTint.Press=>new Color(.68f,.61f,.55f),
            FeedbackTint.Disabled=>new Color(.55f,.55f,.58f,.72f),
            FeedbackTint.Failure=>new Color(1,.53f,.46f),
            FeedbackTint.Success=>new Color(.71f,1,.84f),
            _=>Color.white
        };
        float duration=tint==FeedbackTint.Press ? .06f : .1f;
        item.CrossFadeColor(color,instant?0:duration,true,true);
    }

    internal void AlignSwitchRight()
    {
        if(track==null)return;
        var rect=track.rectTransform;
        rect.anchorMin=rect.anchorMax=new Vector2(1,.5f);
        rect.anchoredPosition=new Vector2(-54,0);
    }

    private void PositionHandle(float position)
    {
        if(skin!=null){skin.SetSwitch(position);return;}
        if(handle==null)return;
        var rect=handle.rectTransform;
        rect.anchorMin=rect.anchorMax=new Vector2(position,.5f);
        rect.anchoredPosition=Vector2.zero;
        if(gem!=null)gem.color=Color.Lerp(new Color32(102,86,112,255),new Color32(80,216,176,255),position);
    }

    private void Slide(float from,bool selected)
    {
        if(handle==null)return;
        StopSlide();
        float to=selected?1:0;
        PositionHandle(from);
        if(from==to)return;
        slide=DOVirtual.Float(from,to,.15f,PositionHandle).SetEase(ease:Ease.OutCubic)
            .SetUpdate(true).SetRecyclable(false);
        if(slide==null)PositionHandle(to);
    }

    private void StopSlide(){slide?.Kill();slide=null;}
    private void ReleaseLayers()
    {
        StopSlide();
        focus.Stop();selection.Stop();border.Stop();
        if(busy!=null)busy.canvasRenderer.SetAlpha(0);
        if(!gameObject.activeInHierarchy)return;
        if(skin!=null)
        {
            Tint(resultLayer,FeedbackTint.Plain,true);resultLayer=null;surfaceTint=FeedbackTint.Plain;
            skin.Paint(state.Selected,false,false,false,false);
            return;
        }
        focus.Show(0,true);
        selection.Show(0,true);
        border.Show(.65f,true);
        Tint(surface,FeedbackTint.Plain,true);
        Tint(check,FeedbackTint.Plain,true);
        Tint(label,FeedbackTint.Plain,true);
        Tint(handle,FeedbackTint.Plain,true);
        Tint(track,FeedbackTint.Plain,true);
        Tint(gem,FeedbackTint.Plain,true);
        PositionHandle(state.Selected?1:0);
    }
}
