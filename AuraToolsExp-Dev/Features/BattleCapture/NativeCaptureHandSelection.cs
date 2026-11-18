using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;
internal sealed partial class NativeCapturePass
{
    private void CaptureHandSelection(FightUI ui,long player)
    {
        var mode=ReadField(typeof(FightUI),"SelectType") as string;if(mode!="CardToAction"&&mode!="Throw"&&mode!="Burn")return;
        if(ReadField(typeof(FightUI),"InIEn") is not true||ReadField(ui,"selectConfirmed") is true||frames.Count!=0)return;
        var iterator=NativeCoroutineCapture.ActiveHandSelection(ui,mode);if(iterator==null||ReadField(iterator,"<>1__state") is not int state||state!=2){Gap("hand-selection-owner-unmapped",mode,"The suspended native selection iterator was not observed at its choice yield.");return;}
        var throwing=mode=="Throw"||mode=="Burn";var callback=throwing?null:ReadField(iterator,"onCardSelected") as Delegate;
        if(!throwing&&(callback==null||callback.GetInvocationList().Length!=1||callback.Method.Module.Assembly.GetName().Name!="AllScripts")){Gap("hand-selection-callback-unmapped",mode,"The native hand callback must be compiled from its captured AllScripts closure.");return;}
        var selectedNative=ReadField(typeof(FightUI),"SelectedCard")!;var selected=Items(selectedNative,"hand-selection/selected").Select(view=>CaptureCardView(view,player)).ToArray();
        var candidates=Items(ReadField(typeof(FightUI),"cardItemList"),"hand-selection/candidates").Where(view=>!throwing||!((CardItem)view).Tags.Contains("Froze")).Select(view=>CaptureCardView(view,player)).ToArray();
        var remaining=(int)ReadField(typeof(FightUI),"SpecialCount")!;var maximum=Math.Max(0,remaining+selected.Length);var optional=ReadField(typeof(FightUI),"CanBeforeEnd") is true;if(maximum>candidates.Length||selected.Any(view=>!candidates.Contains(view)))return;
        var context=identities.GetPart(iterator,"hand-choice");var list=CaptureReferenceCollection(selectedNative,player,0);interaction["selection/viewList"]=StateValue.Reference(list);SelectionGraphRoots["handIterator"]=iterator;
        var locals=new Dictionary<string,StateValue>{["callback"]=StateValue.Reference(callback==null?0:CaptureDelegate(callback,player,0)),["throwing"]=StateValue.Boolean(throwing),["burning"]=StateValue.Boolean(mode=="Burn"),["selectedList"]=StateValue.Reference(list),["type"]=StateValue.Text(optional?"2":"1")};
        frames.Add(new ContinuationFrame(context,NativeHandSelectionImport.CapturedProgram,2,player,"native-frame:"+context,locals,new Dictionary<string,StateValue>(),new SelectionPrompt(context,candidates,optional?0:maximum,maximum,true,false,selected)));
        Gap("hand-selection-admission-required",mode,"The callback, selected view identity and observed iterator require transfer to the saved continuation.");
    }
}
