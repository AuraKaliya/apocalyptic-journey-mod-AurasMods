using System;

namespace Aura.Core.Presentation;

internal enum FeedbackKind { Button,Input,Slider,Tab,Segment,Switch,Checkbox }
internal enum FeedbackTint { Plain,Normal,Hover,Press,Disabled,Success,Failure }

// The view owns selection. Navigation, pointer and result feedback may coexist with it.
internal readonly struct ControlAppearance
{
    internal readonly FeedbackTint Surface,Detail;
    internal readonly bool Corners,Selection;
    internal readonly float Frame;
    internal ControlAppearance(FeedbackTint surface,FeedbackTint detail,bool corners,bool selection,float frame)
    {Surface=surface;Detail=detail;Corners=corners;Selection=selection;Frame=frame;}
}

internal sealed class ControlFeedbackState
{
    internal FeedbackKind Kind;
    internal bool Selected { get; private set; }
    internal bool Waiting { get; private set; }
    internal bool Hovered,Focused,Pressed;
    private bool pending;
    private bool? result;
    private double nextPress;

    internal void Refresh(bool selected,bool waiting)
    {
        Selected=selected;
        Waiting=waiting;
        pending=false;
        if(waiting){Pressed=false;result=null;}
    }

    internal void Select(bool navigation)=>Focused=navigation||Kind==FeedbackKind.Input;
    internal bool Responds(bool interactable)=>interactable&&!Waiting&&Kind!=FeedbackKind.Input;
    internal bool Press(bool interactable)
    {
        if(!Responds(interactable))return false;
        Focused=false;
        Pressed=true;
        return true;
    }

    // A refreshed field can keep the repeat guard without inheriting any input or completion rights.
    internal void ContinueFrom(ControlFeedbackState previous)=>nextPress=Math.Max(nextPress,previous.nextPress);

    // Both keyboard submit and pointer release arrive here through the owner's checked onClick.
    internal bool TryActivate(bool interactable,double now)
    {
        // uGUI releases the pointer before invoking onClick. A submit while it is still held is a second input.
        if(!Responds(interactable)||Pressed||now<nextPress)return false;
        nextPress=now+.1;
        pending=true;
        result=null;
        return true;
    }

    internal bool Complete(bool success)
    {
        if(!pending)return false;
        pending=false;
        result=success;
        return true;
    }

    internal void ClearResult()=>result=null;
    internal void ResetBinding()
    {
        Leave();
        nextPress=0;
        Selected=Waiting=false;
    }
    internal void Leave()
    {
        Hovered=Focused=Pressed=pending=false;
        result=null;
    }

    internal ControlAppearance Current(bool interactable)
    {
        bool active=interactable&&!Waiting;
        bool hasSelection=Selected&&Kind is FeedbackKind.Button or FeedbackKind.Tab or FeedbackKind.Segment;
        var tone=!active?FeedbackTint.Disabled:Pressed?FeedbackTint.Press:
            result==false?FeedbackTint.Failure:result==true?FeedbackTint.Success:
            Hovered?FeedbackTint.Hover:FeedbackTint.Normal;
        var surface=Kind switch
        {
            FeedbackKind.Button or FeedbackKind.Slider=>tone,
            FeedbackKind.Tab or FeedbackKind.Segment when result==false&&active=>FeedbackTint.Failure,
            _=>active?FeedbackTint.Plain:FeedbackTint.Disabled
        };
        var detail=Kind is FeedbackKind.Checkbox or FeedbackKind.Switch?tone:FeedbackTint.Plain;
        float frame=Kind switch
        {
            FeedbackKind.Input=>!active ? .32f : Focused ? 1 : Hovered ? .85f : .65f,
            FeedbackKind.Tab or FeedbackKind.Segment=>!active ? .32f : Hovered||Selected ? 1 : .54f,
            _=>0
        };
        return new ControlAppearance(surface,detail,active&&Focused&&Kind!=FeedbackKind.Input,hasSelection,frame);
    }
}
