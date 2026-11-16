using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string,RulePrimitive>> AdventureUiBindings=>new[]{"schedule-view","flush-start","card-diff","cards-finished"}.Select(key=>new KeyValuePair<string,RulePrimitive>("native.adventure-ui."+key,(s,a)=>new NativeBattleEnvironment(s,this).AdventureUi(key,a)));
    private StateValue? AdventureUi(string key,IReadOnlyList<StateValue>a)
    {
        var id=a[0].AsReference();switch(key)
        {
            case "schedule-view":
                if(!state.Entities[id].Fields.TryGetValue("callback",out var callback))return StateValue.Reference(0);var view=Ref(callback.AsReference(),"target");if(state.Entities[view].Definition!="native:ShopUI"||Bool(view,"shopBackpackRefreshScheduled"))return StateValue.Reference(0);Write(view,"shopBackpackRefreshScheduled",StateValue.Boolean(true));Write(view,"flow/destroyToken",StateValue.Reference(0));return StateValue.Reference(view);
            case "flush-start":Write(id,"shopBackpackRefreshScheduled",StateValue.Boolean(false));var ready=!Bool(id,"destroyed")&&Bool(id,"shopBackpackDirty");if(ready)Write(id,"shopBackpackDirty",StateValue.Boolean(false));return StateValue.Boolean(ready);
            case "card-diff":
                IEnumerable<long> Sort(CardZoneKind kind)=>Cards(kind).OrderBy(card=>(string)Definition(card)["Expend"]!,StringComparer.Create(culture,false)).ThenBy(card=>(string?)definitions[state.Entities[card].Definition]["localizedName"]??(string)Definition(card)["Name"]!,StringComparer.Create(culture,false));
                var current=Sort(CardZoneKind.PermanentDeck).Concat(Sort(CardZoneKind.Reserve)).ToArray();Write(id,"pendingBaseCardList",StateValue.References(current));return StateValue.References(current.Except(Field(id,"baseCardList").AsReferences()));
            case "cards-finished":Write(id,"baseCardList",Field(id,"pendingBaseCardList"));RemoveFields(id,k=>k=="pendingBaseCardList");return null;
            default:throw new NotSupportedException(key);
        }
    }
    private void OpenShopObserver()
    {
        var view=AdventureObject("native-shop-view",new Dictionary<string,StateValue>{["destroyed"]=StateValue.Boolean(false),["shopBackpackDirty"]=StateValue.Boolean(false),["shopBackpackRefreshScheduled"]=StateValue.Boolean(false),["baseCardList"]=StateValue.References(Array.Empty<long>()),["flow/destroyToken"]=StateValue.Reference(0)});var row=state.Entities[view];state.Entities[view]=new StateEntity(view,row.Kind,"native:ShopUI",adventure,StateLifetime.Instance,row.Fields);Write(adventure,"shop/view",StateValue.Reference(view));
        var callback=AdventureObject("native-shop-callback",new Dictionary<string,StateValue>{["target"]=StateValue.Reference(view),["static"]=StateValue.Boolean(false),["assembly"]=StateValue.Text("Witch"),["method"]=StateValue.Text("Witch.UI.Window.ShopUI.OnRoleTableChanged")});row=state.Entities[callback];state.Entities[callback]=new StateEntity(callback,row.Kind,"native:Delegate",0,StateLifetime.Instance,row.Fields);
        var handler=AdventureObject("native-shop-subscription",new Dictionary<string,StateValue>{["callback"]=StateValue.Reference(callback)});row=state.Entities[handler];state.Entities[handler]=new StateEntity(handler,row.Kind,NativeRoleWatchers.HandlerDefinition,adventure,StateLifetime.Adventure,row.Fields);Write(view,"subscription",StateValue.Reference(handler));Write(adventure,NativeRoleWatchers.Subscriptions,StateValue.References(Field(adventure,NativeRoleWatchers.Subscriptions).AsReferences().Concat(new[]{handler})));
    }
    private void CloseShopObserver()
    {
        if(!state.Entities[adventure].Fields.TryGetValue("shop/view",out var reference))return;var view=reference.AsReference();Write(view,"destroyed",StateValue.Boolean(true));var subscriptions=Field(adventure,NativeRoleWatchers.Subscriptions).AsReferences().ToList();var index=subscriptions.FindLastIndex(id=>state.Entities[id].Fields.TryGetValue("callback",out var callback)&&state.Entities[callback.AsReference()].Fields.TryGetValue("target",out var target)&&target.AsReference()==view);if(index>=0)subscriptions.RemoveAt(index);Write(adventure,NativeRoleWatchers.Subscriptions,StateValue.References(subscriptions));
    }
}
