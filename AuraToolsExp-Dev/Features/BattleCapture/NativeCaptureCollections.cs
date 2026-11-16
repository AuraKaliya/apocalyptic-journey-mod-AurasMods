using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;
internal sealed partial class NativeCapturePass
{
    private static bool IsReferenceCollection(object value)
    {
        var type=value.GetType();var element=type.IsArray?type.GetElementType():type.IsGenericType&&type.GetGenericTypeDefinition()==typeof(List<>)?type.GetGenericArguments()[0]:null;
        return element!=null&&(typeof(IDataConfig).IsAssignableFrom(element)||typeof(CardItem).IsAssignableFrom(element)||typeof(IBuffItem).IsAssignableFrom(element)||element==typeof(string)||element==typeof(Dictionary<string,string>));
    }
    private long CaptureReferenceCollection(object value,long owner,int depth)
    {
        var id=identities.Get(value);if(entities.ContainsKey(id))return id;
        if(ReferenceEquals(value,ReadField(typeof(FightUI),"cardItemList")))
        {
            entities[id]=new StateEntity(id,EntityKind.StateBlock,NativeCollections.Alias,2,StateLifetime.Battle,new Dictionary<string,StateValue>{["source"]=StateValue.Reference(2),["itemsField"]=StateValue.Text("unused"),["versionField"]=StateValue.Text("hand/version"),["zone"]=StateValue.Int32((int)CardZoneKind.Hand),["actor"]=StateValue.Reference(identities.Get(FightPlayer.Instance)),["views"]=StateValue.Boolean(true)});battle["collections/hand"]=StateValue.Reference(id);return id;
        }
        var fields=new Dictionary<string,StateValue>();var definition=value.GetType().IsArray?NativeCollections.Array:NativeCollections.List;entities[id]=new StateEntity(id,EntityKind.StateBlock,definition,0,StateLifetime.Instance,fields);
        var items=new List<long>();var index=0;foreach(var item in (IEnumerable)value)
        {
            if(item==null)items.Add(0);
            else if(item is string text){var cell=identities.GetPart(value,"element/"+index);entities[cell]=new StateEntity(cell,EntityKind.StateBlock,"aura:string-cell/v1",0,StateLifetime.Instance,new Dictionary<string,StateValue>{["value"]=StateValue.Text(text)});items.Add(cell);}
            else if(item is IBuffItem)items.Add(identities.Get(item));
            else items.Add(CapturedObject(item,owner,depth+1));index++;
        }
        fields["items"]=StateValue.References(items);fields["version"]=StateValue.Int32(value.GetType().IsArray?0:CollectionVersion(value));entities[id]=new StateEntity(id,EntityKind.StateBlock,definition,0,StateLifetime.Instance,fields);return id;
    }
}
