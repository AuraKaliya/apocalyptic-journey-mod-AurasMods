using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string,RulePrimitive>> TargetFlowBindings=>new[]{"prepare","key","finish"}.Select(key=>new KeyValuePair<string,RulePrimitive>("native.target-flow."+key,(s,a)=>new NativeBattleEnvironment(s,this).TargetFlow(key,a)));
    private StateValue TargetFlow(string key,IReadOnlyList<StateValue>a)
    {
        var id=a[0].AsReference();
        if(key=="prepare")
        {
            IReadOnlyList<long>? candidates=null;var count=0;NativeTargetRules.Select(state,Ref(id,"config"),a[1].AsText(),this,(items,take)=>{candidates=items.ToArray();count=take;});
            var context=CilHeap.Next(state);state.Entities[context]=new StateEntity(context,EntityKind.StateBlock,"aura:random-target-context/v1",id,StateLifetime.Continuation,new Dictionary<string,StateValue>{["random"]=StateValue.Boolean(candidates!=null),["candidates"]=StateValue.References(candidates??Array.Empty<long>()),["take"]=StateValue.Int32(count),["executor"]=a[0],["list"]=Field(id,"ObjectList")});return StateValue.Reference(context);
        }
        if(key=="key"){Write(id,"key/"+a[1].AsInt32(),a[2]);return StateValue.Reference(0);}
        var ordered=Field(id,"candidates").AsReferences().Select((candidate,index)=>new{candidate,index}).OrderBy(item=>Int(id,"key/"+item.index)).ThenBy(item=>item.index).Take(Int(id,"take")).Select(item=>item.candidate).ToArray();
        var list=NativeStatusLists.ObjectList(state,Ref(id,"executor"));NativeStatusLists.ReplaceContents(state,list,ordered);return StateValue.Reference(list);
    }
}
