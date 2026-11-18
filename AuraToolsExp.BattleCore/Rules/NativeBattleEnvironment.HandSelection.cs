using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string,RulePrimitive>> HandSelectionBindings=>new[]{"burn-request","burning","request","alive","busy","open","candidates","commit","selected-list","discard-order","finish"}.Select(key=>new KeyValuePair<string,RulePrimitive>("native.hand-selection."+key,(s,a)=>new NativeBattleEnvironment(s,this).HandSelection(key,a)));
    private bool IsBurnSelection(long context) => state.Entities[context].Fields.TryGetValue("burning",out var value)&&value.AsBoolean();
    private long SelectedHandViews()
    {
        if(state.Entities[interaction].Fields.TryGetValue("selection/viewList",out var saved))return saved.AsReference();
        var list=NativeCollections.Create(state,Array.Empty<long>());Write(interaction,"selection/viewList",StateValue.Reference(list));return list;
    }
    private StateValue? HandSelection(string key,IReadOnlyList<StateValue>a)
    {
        var context=a.Count>0?a[0].AsReference():0;
        switch(key)
        {
            case "burning":return StateValue.Boolean(IsBurnSelection(context));
            case "burn-request":
                var request=HandSelection("request",a)!;if(request.AsReference()!=0)Write(request.AsReference(),"burning",StateValue.Boolean(true));return request;
            case "request":
                if(Bool(battle,"ui/isWin")||!a[4].AsBoolean()&&a[2].AsReference()==0)return StateValue.Reference(0);
                Write(interaction,"card/canUse",StateValue.Boolean(false));var id=CilHeap.Next(state);state.Entities[id]=new StateEntity(id,EntityKind.PendingEffect,NativeHandSelectionPrograms.Definition,player,StateLifetime.Continuation,new Dictionary<string,StateValue>{["executor"]=a[0],["count"]=a[1],["callback"]=a[2],["type"]=a[3],["throwing"]=a[4],["flow/destroyToken"]=Field(battle,"flow/destroyToken")});return StateValue.Reference(id);
            case "alive":return StateValue.Boolean(!Bool(battle,"ui/isWin"));
            case "busy":return StateValue.Boolean(Bool(interaction,"ui/InIEn")||Cards(CardZoneKind.PendingCreation).Count>0);
            case "open":
                var throwing=Bool(context,"throwing");var optional=Field(context,"type").AsText()=="2";var hand=Cards(CardZoneKind.Hand);var count=unchecked(Int(interaction,"ui/SpecialCount")+int.Parse(Field(context,"count").AsText(),culture));
                var automatic=throwing&&count>=hand.Count&&!optional;var candidates=hand.Where(card=>!throwing||!CardTag(card,"Froze")).Select(CardView).ToArray();
                var maximum=Math.Max(0,Math.Min(count,candidates.Length));Write(context,"maximum",StateValue.Int32(maximum));Write(context,"minimum",StateValue.Int32(optional?0:maximum));Write(context,"automatic",StateValue.Boolean(automatic));
                Write(interaction,"ui/InIEn",StateValue.Boolean(true));Write(interaction,"ui/selectConfirmed",StateValue.Boolean(false));Write(interaction,"ui/CanBeforeEnd",StateValue.Boolean(optional));Write(interaction,"ui/SelectType",StateValue.Text(IsBurnSelection(context)?"Burn":throwing?"Throw":"CardToAction"));RemoveFields(interaction,k=>k=="ui/SelectType/isNull");Write(interaction,"ui/SpecialCount",StateValue.Int32(count));Write(interaction,"selection/handContext",a[0]);
                SelectedHandViews();if(automatic){Write(context,"automaticCards",StateValue.References(hand));Write(interaction,"ui/SpecialCount",StateValue.Int32(0));}
                else Write(interaction,"ui/SpecialCount",StateValue.Int32(maximum));
                return StateValue.Boolean(automatic||hand.Count==0||throwing&&candidates.Length==0);
            case "candidates":return StateValue.References(Cards(CardZoneKind.Hand).Where(card=>!Bool(context,"throwing")||!CardTag(card,"Froze")).Select(CardView));
            case "commit":
                var selected=a[1].AsReferences();var current=Cards(CardZoneKind.Hand).Select(CardView).ToArray();
                if(selected.Any(view=>!current.Contains(view)||!Bool(view,"enabled")||Bool(context,"throwing")&&CardTag(Ref(view,"config"),"Froze")))throw new InvalidOperationException("The hand selection changed before confirmation.");
                var list=SelectedHandViews();if(!NativeCollections.Items(state,list).SequenceEqual(selected))throw new InvalidOperationException("The queued hand selection changed before its callback.");Write(interaction,"ui/SpecialCount",StateValue.Int32(Int(context,"maximum")-selected.Count));Write(interaction,"ui/selectConfirmed",StateValue.Boolean(true));return null;
            case "selected-list":return StateValue.Reference(SelectedHandViews());
            case "discard-order":if(Bool(context,"automatic"))return IsBurnSelection(context)?StateValue.References(Field(context,"automaticCards").AsReferences().Where(c=>!CardTag(c,"Froze"))):Field(context,"automaticCards");var views=NativeCollections.Items(state,SelectedHandViews());var order=Cards(CardZoneKind.Hand).AsEnumerable();if(!Bool(context,"automatic"))order=order.Reverse();return StateValue.References(order.Where(card=>views.Contains(CardView(card))));
            case "finish":
                var active=SelectedHandViews();Write(active,"items",StateValue.References(Array.Empty<long>()));Write(active,"version",StateValue.Int32(unchecked(Int(active,"version")+1)));TurnCardStep("selection-finish",Array.Empty<StateValue>());RemoveFields(interaction,k=>k=="selection/handContext");Write(context,"finished",StateValue.Boolean(true));return null;
            default:throw new NotSupportedException(key);
        }
    }
}
