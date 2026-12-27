using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aura.Core.Presentation;

internal sealed partial class JourneyWindow
{
    TravelWorldView.Carousel? carousel;
    float selectionDeadline;
    bool choiceArmed;
    static bool SubmitHeld()=>Keyboard.current?.enterKey.isPressed==true||Keyboard.current?.numpadEnterKey.isPressed==true||
        Keyboard.current?.spaceKey.isPressed==true||Gamepad.current?.buttonSouth.isPressed==true;
    Texture Layer(string key)=>Art(Definition.Gallery.Folder+key+".png");
    void DrawSelection()
    {
        var source=view;
        int born=Time.frameCount;
        choiceArmed=false;
        // Enter and controller A are owned by the focused EventSystem button.
        // A held intro skip or Space (pause) cannot submit this screen as well.
        view.SuppressSubmit=()=>!choiceArmed||Time.frameCount==born||Keyboard.current?.spaceKey.isPressed==true;
        view.MotionOwnsAxis=()=>Mathf.Abs(MoveInput().x)>.1f||(Gamepad.current?.dpad.x.ReadValue()??0)!=0;
        var cards=Definition.Gallery.Cards;
        var gallery=cards.Select(c=>new TravelWorldView.CastingCard(Layer("Card"+c.Id),Layer("Focus"+c.Id),
            T(c.Name),c.Id.ToUpperInvariant())).ToArray();
        int enabled=cards.ToList().FindIndex(c=>c.Id==Definition.Hero);
        carousel=new TravelWorldView.Carousel(view,Layer,gallery,enabled,
            L("角色选取","角色選取","Choose","キャラ選択"),EnterLabel,
            L("暂未开放","暫未開放","Preview only","未開放"),
            L("返回","返回","Back to ","戻る · ")+T(Definition.HeroName),
            OnPage(EnterAccount),OnPage(Back),OnPage(()=>Notify(
                L("左右切换角色，空格暂停轮播。当前可用","左右切換角色，空格暫停輪播。當前可用",
                "Left / Right to browse. Space to pause. Play as ","左右で切替、スペースで一時停止。使用可能 · ")+T(Definition.HeroName))),
            ()=>view==source&&Open&&screen==Page.Role&&interactive&&!dirty&&choiceArmed&&selectionDeadline<=0&&CanInteract());
    }
    void Browse()
    {
        if(carousel==null||dirty)return;
        if(!choiceArmed)choiceArmed=!SubmitHeld();
        if(selectionDeadline>0)
        {
            if(Time.unscaledTime>=selectionDeadline)Problem("sync");
            return;
        }
        if(!choiceArmed)return;
        var keys=Keyboard.current;var pad=Gamepad.current;
        if(keys?.aKey.wasPressedThisFrame==true||keys?.leftArrowKey.wasPressedThisFrame==true||
            pad?.dpad.left.wasPressedThisFrame==true||pad?.leftShoulder.wasPressedThisFrame==true||
            pad?.leftStick.left.wasPressedThisFrame==true)carousel.Step(-1);
        else if(keys?.dKey.wasPressedThisFrame==true||keys?.rightArrowKey.wasPressedThisFrame==true||
            pad?.dpad.right.wasPressedThisFrame==true||pad?.rightShoulder.wasPressedThisFrame==true||
            pad?.leftStick.right.wasPressedThisFrame==true)carousel.Step(1);
        else if(keys?.digit1Key.wasPressedThisFrame==true)carousel.Pick(0);
        else if(keys?.digit2Key.wasPressedThisFrame==true)carousel.Pick(1);
        else if(keys?.digit3Key.wasPressedThisFrame==true)carousel.Pick(2);
        else if(keys?.digit4Key.wasPressedThisFrame==true)carousel.Pick(3);
        else if(keys?.spaceKey.wasPressedThisFrame==true||pad?.buttonNorth.wasPressedThisFrame==true)carousel.Toggle();
        if(!dirty)carousel.Tick(Mathf.Min(.1f,Time.unscaledDeltaTime));
    }
}
