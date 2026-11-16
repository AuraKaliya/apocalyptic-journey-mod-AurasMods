using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private long CaptureShop(ShopUI value)
    {
        var id=identities.Get(value);if(entities.ContainsKey(id))return id;var fields=new Dictionary<string,StateValue>{["destroyed"]=StateValue.Boolean(value==null)};CopyScalars(value!,fields,"","shopBackpackDirty","shopBackpackRefreshScheduled");entities[id]=new StateEntity(id,EntityKind.StateBlock,"native:ShopUI",1,StateLifetime.Instance,fields);fields["baseCardList"]=StateValue.References(Items(ReadField(value!,"baseCardList"),"shop/base-cards").Select(card=>Data(card,EntityKind.Card,1)));entities[id]=new StateEntity(id,EntityKind.StateBlock,"native:ShopUI",1,StateLifetime.Instance,fields);return id;
    }
    private long CaptureTopBar(TopBarUI value)
    {
        var id = identities.Get(value); if (entities.ContainsKey(id)) return id;
        var fields = new Dictionary<string, StateValue> { ["destroyed"] = StateValue.Boolean(value == null) };
        CopyScalars(value!, fields, "", "ConnectMode", "sanDirty", "relicDirty", "moneyDirty", "varsDirty", "topBarRefreshScheduled");
        entities[id]=new StateEntity(id,EntityKind.StateBlock,"native:TopBarUI",0,StateLifetime.Instance,fields);
        var views=new List<long>();foreach(var item in value!.GetComponentsInChildren<RelicItemConfig>(true))
        {
            var config=ReadField(item,"dataConfig");if(config==null)continue;var viewId=identities.Get(item);views.Add(viewId);
            entities[viewId]=new StateEntity(viewId,EntityKind.StateBlock,"native:RelicView",id,StateLifetime.Instance,new Dictionary<string,StateValue>{["config"]=StateValue.Reference(Data(config,EntityKind.Relic,1)),["destroyed"]=StateValue.Boolean(false),["equipped"]=StateValue.Boolean(ReadField(item,"ifEquipped") is true)});
        }fields["relicViews"]=StateValue.References(views);
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:TopBarUI", 0, StateLifetime.Instance, fields); return id;
    }
}
