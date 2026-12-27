using System;
using System.Collections.Generic;
using Aura.Core.Adventure.Worlds;
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aura.Core.Presentation;

internal sealed partial class JourneyWindow
{
    float zoom=1;
    Vector2 offset;
    Vector2 heldDirection;
    Vector2? destination;
    readonly WorldWalkIntent walk=new();
    readonly TravelMotor motor=new();
    float arrived,doorUntil;
    long doorStage=-1;
    string approach="";
    WorldSite? area;
    Action? interact,passage;
    string route="";
    static readonly Vector2 Arch=new(.917f,.918f);
    Vector2 objective;
    float guideUntil;
    bool gamepadHints;
    readonly List<(TMPro.TMP_Text Label,string Keys,string Pad)> hints=new();
    void Hint(UnityEngine.UI.Button button,string keys,string pad)
    {
        var label=button.GetComponentInChildren<TMPro.TMP_Text>(true);
        hints.Add((label,keys,pad));
        label.text=gamepadHints?pad:keys;
    }
    void ReadDevice()
    {
        var pad=Gamepad.current;
        bool wasPad=gamepadHints;
        var mouse=Mouse.current;
        if(pad==null||Keyboard.current?.anyKey.wasPressedThisFrame==true||
            mouse!=null&&(mouse.leftButton.wasPressedThisFrame||mouse.delta.ReadValue().sqrMagnitude>9))
            gamepadHints=false;
        else if(pad.leftStick.ReadValue().sqrMagnitude>.05f||pad.dpad.ReadValue().sqrMagnitude>.05f||
            pad.buttonSouth.wasPressedThisFrame||pad.buttonWest.wasPressedThisFrame||pad.buttonNorth.wasPressedThisFrame||
            pad.startButton.wasPressedThisFrame||pad.buttonEast.wasPressedThisFrame)
            gamepadHints=true;
        if(wasPad==gamepadHints||dirty)return;
        view?.KeyboardShortcuts(!gamepadHints);
        foreach(var hint in hints)if(hint.Label!=null)hint.Label.text=gamepadHints?hint.Pad:hint.Keys;
    }
    void ShowWay()
    {
        CancelApproach();
        guideUntil=Time.unscaledTime+3.8f;
        sounds?.Play(WorldCue.Chime,.25f,1.47f);
    }
    readonly Dictionary<string,Vector2> positions=new();
    internal bool NavigationChanged {get;set;}
    void ResetTravel()
    {
        guardCancelUntil=0;doorStage=-1;
        walk.Clear();CancelApproach();interact=null;area=null;
        positions.Clear();passage=null;guideUntil=0;route="";zoom=1;offset=Vector2.zero;confirmingRetreat=false;
    }
    void Zoom(float delta,Vector2 anchor=default)
    {
        float before=zoom;
        zoom=Mathf.Clamp(zoom+delta,1,2.5f);
        offset=anchor+(offset-anchor)*(zoom/before);
        FitMap();
    }
    void FitMap()
    {
        offset=view.PlaceMap(zoom,offset);
        NavigationChanged=true;
    }
    static Vector2 NetworkPoint(TravelMember p)=>new(p.X*.001f,p.Y*.001f);
    void Approach(string action)
    {
        if(area==null||Frame.Target!=""||Frame.Round>0)return;
        if(doorStage>=0||approach==action)return;
        // The mirror becomes the exit after alignment. A second tap must not spend travel time.
        if(action=="next"&&mirrorAt>=0&&Time.unscaledTime-mirrorAt<TravelWorldView.AlignmentDuration)return;
        if(Me.Room!=""){Run("room");return;}
        guideUntil=0;arrived=0;approach=action;
        heldDirection=MoveInput();
        destination=action=="next"?objective:new Vector2(area.ApproachX,area.ApproachY)*.001f;
    }
    bool MotionOwnsAxis()
    {
        if(screen!=Page.Play||current==null||Frame.Target!=""||bookOpen||confirmingRetreat||
            Me.Room!=""||doorStage>=0||Me.Waiting||Me.NextRound||Me.Health<=0||
            Frame.Round!=0&&(!Frame.Running||Frame.Held||!Me.Played))return false;
        var pad=Gamepad.current;
        if(pad!=null&&pad.dpad.ReadValue().sqrMagnitude>.05f)return false;
        return Frame.Site==""?zoom>1&&pad!=null&&pad.rightStick.ReadValue().sqrMagnitude>.04f:MoveInput()!=Vector2.zero;
    }
    static Vector2 MoveInput()
    {
        var keys=Keyboard.current;
        var move=Gamepad.current?.leftStick.ReadValue()??Vector2.zero;
        if(keys!=null)
        {
            if(keys.aKey.isPressed||keys.leftArrowKey.isPressed)move.x--;
            if(keys.dKey.isPressed||keys.rightArrowKey.isPressed)move.x++;
            if(keys.sKey.isPressed||keys.downArrowKey.isPressed)move.y--;
            if(keys.wKey.isPressed||keys.upArrowKey.isPressed)move.y++;
        }
        return TravelMotor.Stick(move);
    }
    void CancelApproach()
    {
        if(approach=="room"&&arrived>0&&view!=null&&view.Root!=null&&view.Walkers.TryGetValue(link.Local,out var actor))
            actor.Door(-1);
        guideUntil=0;approach="";destination=null;heldDirection=Vector2.zero;arrived=0;motor.Halt();
    }
    void Motion()
    {
        if(Frame.Target!=""||confirmingRetreat||dirty)return;
        var pad=Gamepad.current;
        var keys=Keyboard.current;
        bool cycle=keys?.tabKey.wasPressedThisFrame==true;
        if(pad?.startButton.wasPressedThisFrame==true||cycle&&keys!.leftShiftKey.isPressed==false&&!keys.rightShiftKey.isPressed)
        {
            if(bookOpen)ShutBook();else OpenBook(0);
            return;
        }
        if(cycle)
        {
            var currentButton=UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
            view.CycleAction(currentButton,true)?.Select();
            return;
        }
        if(bookOpen)return;
        if(Frame.Round>0)
        {
            if(!Frame.Running)
            {
                if(keys?.qKey.wasPressedThisFrame==true){OpenBook(2);return;}
                if(Host&&Frame.AllPlanned&&keys?.rKey.wasPressedThisFrame==true){Guard(()=>Run("release"));return;}
                int slot=keys?.digit1Key.wasPressedThisFrame==true?0:keys?.digit2Key.wasPressedThisFrame==true?1:
                    keys?.digit3Key.wasPressedThisFrame==true?2:-1;
                if(slot>=0&&!Me.Waiting&&Me.Health>0&&!Me.Played)
                {
                    if(CanCast(Me.Cards[slot]))Guard(()=>Run("cast",Me.Cards[slot]));
                    else Notify(L("生命不足","生命不足","Not enough HP","HP不足"));
                    return;
                }
            }
            if(Frame.Held)return;
            if(!Frame.Running)
            {
                view.Idle(Time.unscaledTime,Time.unscaledDeltaTime);
                AnimateTrial();return;
            }
        }
        if(Frame.Site=="")
        {
            var pan=pad?.rightStick.ReadValue()??Vector2.zero;
            if(zoom>1&&pan.sqrMagnitude>.04f){offset-=pan*(Time.unscaledDeltaTime*910);FitMap();}
            if(pad?.rightShoulder.wasPressedThisFrame==true)Zoom(.25f);
            if(pad?.leftShoulder.wasPressedThisFrame==true)Zoom(-.25f);
            return;
        }
        if(area==null)return;
        if(!positions.TryGetValue(link.Local,out var position))position=Vector2.one*.5f;
        float dt=Mathf.Min(.06f,Time.unscaledDeltaTime);
        bool guiding=Frame.Round==0&&Me.Room==""&&(interact!=null||passage!=null);
        if(guiding&&(keys?.gKey.wasPressedThisFrame==true||pad?.buttonNorth.wasPressedThisFrame==true))ShowWay();
        // A repeated confirm keeps the same destination. A direct click can still change it.
        if(approach==""&&(keys?.eKey.wasPressedThisFrame==true||pad?.buttonWest.wasPressedThisFrame==true))
        {
            Vector2? focused=Time.unscaledTime<guideUntil?objective:view.Highlighted;
            bool take=passage!=null&&(interact==null||(focused.HasValue?focused.Value==objective:
                TravelMotor.Ground(position-objective).sqrMagnitude<
                TravelMotor.Ground(position-new Vector2(area.ApproachX,area.ApproachY)*.001f).sqrMagnitude));
            Guard(()=>(take?passage:interact)?.Invoke());if(dirty)return;
        }
        if(guiding)view.Guide(Time.unscaledTime<guideUntil?objective:approach!=""?destination:null);
        if(Host&&Frame.Round==0&&Frame.EveryoneSelected&&keys?.mKey.wasPressedThisFrame==true){Guard(()=>Run("gather"));return;}
        if(Me.Room==""&&doorStage<0&&!Me.Waiting&&Me.Health>0&&(Frame.Round==0||Me.Played))
        {
            Vector2 move=MoveInput();
            if(move==Vector2.zero)heldDirection=Vector2.zero;
            if(approach!=""&&Vector2.Dot(heldDirection.normalized,move.normalized)>.8f)move=Vector2.zero;
            if(move!=Vector2.zero&&(destination.HasValue||approach!=""||
                Time.unscaledTime<guideUntil&&Vector2.Dot(move,TravelMotor.Ground(objective-position))<0))CancelApproach();
            var actor=view.Walkers[link.Local];
            var before=position;
            bool sprint=keys?.leftShiftKey.isPressed==true||keys?.rightShiftKey.isPressed==true;
            float tilt=move!=Vector2.zero&&pad!=null?pad.leftStick.ReadValue().magnitude:0;
            position=motor.Advance(position,move,destination,view.Post,dt,TravelMotor.Pace(Frame.Round>0,sprint,tilt));
            if(destination.HasValue&&position==destination.Value)destination=null;
            var heading=TravelMotor.Direction(TravelMotor.Ground(position-before),actor.Facing);
            bool arriving=approach!=""&&!destination.HasValue;
            if(arriving&&arrived==0)
            {
                arrived=Time.unscaledTime+.18f;
                heading=WorldFacing.Back;
            }
            else if(arriving)heading=WorldFacing.Back;
            if(position!=before||heading!=actor.Facing)
            {
                var point=area.Footing(Mathf.RoundToInt(position.x*1000),Mathf.RoundToInt(position.y*1000));
                if(Host&&Frame.Running)link.Party!.TrackHost(point.X,point.Y,heading);
                else walk.Aim(point.X,point.Y,heading);
            }
            positions[link.Local]=position;
            actor.Pose(position,dt,Time.unscaledTime,heading);
            if(arriving&&approach=="room")actor.Door(1-Mathf.Clamp01((arrived-Time.unscaledTime)/.18f));
            bool deadline=Frame.Running&&(Frame.Elapsed+Mathf.Min(.12f,Time.unscaledTime-clockAt)*1000>=Definition.Magic.ExecutionMs-100);
            SendPosition(deadline||walk.Urgent(Frame,Me,Definition.Magic.EchoRadius));
            if(arriving&&!walk.Pending&&Time.unscaledTime>=arrived)
            {
                string action=approach;CancelApproach();
                if(action=="next")Guard(()=>Run("gather",route));
                else Guard(()=>Run(action));
                if(dirty)return;
            }
        }
        view.Pan(Me.Room==""?position:Vector2.one*.5f,dt);
        view.Destination(destination);
        foreach(var p in Frame.Members)
        {
            if(!view.Walkers.TryGetValue(p.Id,out var actor))continue;
            if(p.Id==link.Local&&p.Room=="")continue;
            if(p.Room=="")
            {
                var goal=NetworkPoint(p);
                var now=TravelMotor.Follow(positions[p.Id],goal,view.Post,dt);
                positions[p.Id]=now;
                actor.Pose(now,dt,Time.unscaledTime,now==goal?p.Facing:null);
            }
            else actor.Pose(positions[p.Id],dt,Time.unscaledTime,WorldFacing.Front);
        }
        view.Arrange(Time.unscaledTime);
        if(Frame.Round>0)AnimateTrial();
    }
}
