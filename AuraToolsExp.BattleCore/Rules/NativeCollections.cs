using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeCollections
{
    public const string List = "aura:reference-list/v1", Alias = "aura:reference-list-alias/v1", Array = "aura:reference-array/v1", Enumerator = "aura:list-enumerator/v1";
    public const string Where="aura:where-sequence/v1",WhereIterator="aura:where-iterator/v1";
    public const string Sequence="aura:enumerable-sequence/v1",SequenceIterator="aura:enumerable-iterator/v1";
    private static StateValue Unbox(SnapshotBuilder state,long value)=>value!=0&&state.Entities[value].Definition=="aura:string-cell/v1"?state.Entities[value].Fields["value"]:StateValue.Reference(value);
    private static long Box(SnapshotBuilder state,StateValue value)
    {
        if(value.Kind==StateValueKind.EntityReference)return value.AsReference();
        var id=CilHeap.Next(state);state.Entities[id]=new StateEntity(id,EntityKind.StateBlock,"aura:string-cell/v1",0,StateLifetime.Instance,new Dictionary<string,StateValue>{["value"]=value});return id;
    }
    public static long Create(SnapshotBuilder state, IEnumerable<long> values, bool array = false)
    {
        var id = CilHeap.Next(state); state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, array ? Array : List, 0, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["items"] = StateValue.References(values), ["version"] = StateValue.Int32(0) }); return id;
    }
    public static (long Owner, string Items, string Version) Resolve(SnapshotBuilder state, long list)
    {
        if (list == 0) throw new NullReferenceException(); var row = state.Entities[list];
        return row.Definition == Alias ? (row.Fields["source"].AsReference(), row.Fields["itemsField"].AsText(), row.Fields["versionField"].AsText()) : (list, "items", "version");
    }
    public static IReadOnlyList<long> Items(SnapshotBuilder state, long list)
    {
        var alias=state.Entities[list];if(alias.Fields.TryGetValue("zone",out var zone)){var cards=state.Zones.Single(z=>z.OwnerId==alias.Fields["actor"].AsReference()&&z.Kind==(CardZoneKind)zone.AsInt32()).Cards;
            return alias.Fields["views"].AsBoolean()?cards.Select(card=>state.Entities[card].Fields.TryGetValue("hand/viewIdentity",out var view)?view.AsInt64():state.Entities[card].Fields["inPlay/viewIdentity"].AsInt64()).ToArray():cards;}
        var root = Resolve(state, list); return state.Entities[root.Owner].Fields[root.Items].AsReferences();
    }
    private static void Replace(SnapshotBuilder state,long id,IEnumerable<long> values)
    {
        var alias=state.Entities[id];var root=Resolve(state,id);var owner=state.Entities[root.Owner];var items=values.ToArray();
        if(alias.Fields.TryGetValue("zone",out var zone)){var actor=alias.Fields["actor"].AsReference();var index=state.Zones.FindIndex(z=>z.OwnerId==actor&&z.Kind==(CardZoneKind)zone.AsInt32());state.Zones[index]=new CardZone(actor,(CardZoneKind)zone.AsInt32(),alias.Fields["views"].AsBoolean()?items.Select(view=>state.Entities[view].Fields["config"].AsReference()):items);}
        else owner=owner.WithField(root.Items,StateValue.References(items));
        state.Entities[root.Owner]=owner.WithField(root.Version,StateValue.Int32(unchecked(owner.Fields[root.Version].AsInt32()+1)));
    }
    private static long Iterate(SnapshotBuilder state,long id,int depth=0)
    {
        if(depth>64)throw new NotSupportedException("Enumerable nesting exceeded.");var source=state.Entities[id];var context=CilHeap.Next(state);
        if(source.Definition==Where||source.Definition==Sequence){var inner=Iterate(state,source.Fields["source"].AsReference(),depth+1);state.Entities[context]=new StateEntity(context,EntityKind.StateBlock,source.Definition==Where?WhereIterator:SequenceIterator,0,StateLifetime.Continuation,new Dictionary<string,StateValue>{["inner"]=StateValue.Reference(inner),["predicate"]=source.Fields.TryGetValue("predicate",out var predicate)?predicate:StateValue.Reference(0),["operation"]=source.Definition==Where?StateValue.Text("where"):source.Fields["operation"],["seen"]=StateValue.Reference(Create(state,System.Array.Empty<long>())),["ready"]=StateValue.Boolean(false),["current"]=StateValue.Reference(0)});}
        else{var root=Resolve(state,id);state.Entities[context]=new StateEntity(context,EntityKind.StateBlock,Enumerator,0,StateLifetime.Continuation,new Dictionary<string,StateValue>{["list"]=StateValue.Reference(id),["version"]=state.Entities[root.Owner].Fields[root.Version],["index"]=StateValue.Int32(0),["current"]=StateValue.Reference(0)});}
        return context;
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new[] { "count", "at", "copy", "remove-at", "enumerator", "move-next", "current", "effect-list", "effect-callback", "buffs", "array-at", "array-count" }
        .Concat(new[]{"to-array","new-reference","new-string","new-status","add","add-string","at-string","where","where-iterator","set-current","effect-create","clear","remove","contains","select","distinct","reverse","sequence-kind","distinct-accept","reverse-ready","contains-value","remove-value","add-range","copy-status"}).Select(key => new KeyValuePair<string, RulePrimitive>("native.collection." + key, (s,a) => Apply(s,key,a)));
    private static StateValue Apply(SnapshotBuilder state, string key, IReadOnlyList<StateValue> a)
    {
        if(key=="to-array")return StateValue.Reference(Create(state,Items(state,a[0].AsReference()),array:true));
        if(key.StartsWith("new-",StringComparison.Ordinal)){var fresh=Create(state,System.Array.Empty<long>());if(key=="new-status"){var row=state.Entities[fresh];state.Entities[fresh]=new StateEntity(row.Id,row.Kind,NativeStatusLists.Definition,row.OwnerId,row.Lifetime,row.Fields);}return StateValue.Reference(fresh);}
        var id = a[0].AsReference();
        if (key == "enumerator" && id == 0) throw new ArgumentNullException("source");
        if(key=="select"||key=="distinct"||key=="reverse"){var sequence=CilHeap.Next(state);state.Entities[sequence]=new StateEntity(sequence,EntityKind.StateBlock,Sequence,0,StateLifetime.Continuation,new Dictionary<string,StateValue>{["source"]=a[0],["operation"]=StateValue.Text(key),["predicate"]=a.Count>1?a[1]:StateValue.Reference(0)});return StateValue.Reference(sequence);}
        if(key=="sequence-kind")return StateValue.Text(state.Entities[id].Fields.TryGetValue("operation",out var operation)?operation.AsText():"list");
        if(key=="distinct-accept")
        {
            var seen=state.Entities[id].Fields["seen"].AsReference();var value=a[1];
            bool Equal(StateValue x)=>x.Kind==value.Kind&&(x.Kind==StateValueKind.EntityReference?x.AsReference()==value.AsReference():x.Kind==StateValueKind.Text?x.AsText()==value.AsText():throw new NotSupportedException("Unbound distinct comparer."));
            if(Items(state,seen).Any(item=>Equal(Unbox(state,item))))return StateValue.Boolean(false);
            Replace(state,seen,Items(state,seen).Concat(new[]{Box(state,value)}));return StateValue.Boolean(true);
        }
        if(key=="reverse-ready"){var row=state.Entities[id];var buffer=row.Fields["seen"].AsReference();Replace(state,buffer,Items(state,buffer).Reverse());state.Entities[id]=row.WithField("ready",StateValue.Boolean(true)).WithField("inner",StateValue.Reference(Iterate(state,buffer)));return StateValue.Reference(0);}
        if(key=="where"){var filtered=CilHeap.Next(state);state.Entities[filtered]=new StateEntity(filtered,EntityKind.StateBlock,Where,0,StateLifetime.Continuation,new Dictionary<string,StateValue>{["source"]=a[0],["predicate"]=a[1]});return StateValue.Reference(filtered);}
        if(key=="enumerator")return StateValue.Reference(Iterate(state,id));
        if(key=="where-iterator")return StateValue.Boolean(state.Entities[id].Definition==WhereIterator);
        if(key=="set-current"){state.Entities[id]=state.Entities[id].WithField("current",a[1]);return a[1];}
        if(key=="current"&&(state.Entities[id].Definition==WhereIterator||state.Entities[id].Definition==SequenceIterator))return state.Entities[id].Fields["current"];
        if(key=="effect-create"){var effect=CilHeap.Next(state);state.Entities[effect]=new StateEntity(effect,EntityKind.PendingEffect,"native:BuffEffect",0,StateLifetime.Instance,new Dictionary<string,StateValue>{["config"]=a[0],["callback"]=a[1]});return StateValue.Reference(effect);}
        if (key == "effect-list")
        {
            var buff = state.Entities[id]; if (buff.Fields.TryGetValue("effects/list", out var known)) return known;
            var alias = CilHeap.Next(state); state.Entities[alias] = new StateEntity(alias, EntityKind.StateBlock, Alias, id, StateLifetime.Instance, new Dictionary<string, StateValue> { ["source"] = a[0], ["itemsField"] = StateValue.Text("effects"), ["versionField"] = StateValue.Text("effects/version") });
            state.Entities[id] = state.Entities[id].WithField("effects/list", StateValue.Reference(alias)); return StateValue.Reference(alias);
        }
        if (key == "effect-callback") return state.Entities[id].Fields["callback"];
        if (key == "buffs") return StateValue.Reference(Create(state, state.Entities[id].Fields["buffs"].AsReferences(), true));
        if (key == "move-next" || key == "current")
        {
            var iterator = state.Entities[id]; if (iterator.Definition != Enumerator) throw new InvalidOperationException("Unknown list enumerator.");
            if (key == "current") return iterator.Fields["current"];
            var source = Resolve(state, iterator.Fields["list"].AsReference()); var row = state.Entities[source.Owner];
            if (row.Fields[source.Version].AsInt32() != iterator.Fields["version"].AsInt32()) throw new NativeRuleFaultException("Collection was modified during enumeration.", typeof(InvalidOperationException).FullName!);
            var index = iterator.Fields["index"].AsInt32(); var values = Items(state,iterator.Fields["list"].AsReference()); var more = index < values.Count;
            state.Entities[id] = iterator.WithField("index", StateValue.Int32(more ? index + 1 : values.Count + 1)).WithField("current", more?Unbox(state,values[index]):StateValue.Reference(0)); return StateValue.Boolean(more);
        }
        var root = Resolve(state, id); var list = state.Entities[root.Owner]; var items = Items(state,id);
        switch (key)
        {
            case "add-range":Replace(state,id,items.Concat(Items(state,a[1].AsReference())));return StateValue.Reference(0);
            case "contains-value":case "remove-value":
                var found=items.Select((item,index)=>(value:Unbox(state,item),index)).FirstOrDefault(p=>p.value.Kind==a[1].Kind&&(p.value.Kind==StateValueKind.Text?p.value.AsText()==a[1].AsText():p.value.AsReference()==a[1].AsReference()));
                if(found.value==null)return StateValue.Boolean(false);if(key=="remove-value"){var changed=items.ToList();changed.RemoveAt(found.index);Replace(state,id,changed);}return StateValue.Boolean(true);
            case "count": case "array-count": return StateValue.Int32(items.Count);
            case "at": case "array-at": var index = a[1].AsInt32(); if (index < 0 || index >= items.Count) { if (key == "array-at") throw new IndexOutOfRangeException(); throw new ArgumentOutOfRangeException("index"); } return key == "array-at" ? Unbox(state,items[index]) : StateValue.Reference(items[index]);
            case "copy-status":var clone=Create(state,items);var cloned=state.Entities[clone];state.Entities[clone]=new StateEntity(clone,cloned.Kind,NativeStatusLists.Definition,cloned.OwnerId,cloned.Lifetime,cloned.Fields);return StateValue.Reference(clone);
            case "copy": return StateValue.Reference(Create(state, items));
            case "remove-at": var copy = items.ToList(); copy.RemoveAt(a[1].AsInt32());Replace(state,id,copy); return StateValue.Reference(0);
            case "add":Replace(state,id,items.Concat(new[]{Box(state,a[1])}));return StateValue.Reference(0);
            case "clear":Replace(state,id,System.Array.Empty<long>());return StateValue.Reference(0);
            case "remove":var removed=items.ToList();var success=removed.Remove(a[1].AsReference());if(success)Replace(state,id,removed);return StateValue.Boolean(success);
            case "contains":return StateValue.Boolean(items.Contains(a[1].AsReference()));
            case "add-string":var text=CilHeap.Next(state);state.Entities[text]=new StateEntity(text,EntityKind.StateBlock,"aura:string-cell/v1",0,StateLifetime.Instance,new Dictionary<string,StateValue>{["value"]=a[1]});Replace(state,id,items.Concat(new[]{text}));return StateValue.Reference(0);
            case "at-string":return state.Entities[items[a[1].AsInt32()]].Fields["value"];
            case "enumerator":
                var next = CilHeap.Next(state); state.Entities[next] = new StateEntity(next, EntityKind.StateBlock, Enumerator, 0, StateLifetime.Continuation, new Dictionary<string, StateValue> {
                    ["list"] = a[0], ["version"] = list.Fields[root.Version], ["index"] = StateValue.Int32(0), ["current"] = StateValue.Reference(0) }); return StateValue.Reference(next);
            default: throw new NotSupportedException(key);
        }
    }
}
