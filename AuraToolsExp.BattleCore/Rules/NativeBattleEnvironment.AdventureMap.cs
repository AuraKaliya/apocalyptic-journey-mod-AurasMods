using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private int MapLevel=>Int(adventure,"map/normal/_level");
    private long NewMapNode(string type,JObject? row=null,bool sample=true)
    {
        var fields=new Dictionary<string,StateValue>{["type"]=StateValue.Text(type),["depth"]=StateValue.Int32(0),["children/isNull"]=StateValue.Boolean(true),["data/isNull"]=StateValue.Boolean(row==null)};
        if(row!=null)foreach(var property in ((JObject)row["fields"]!).Properties())fields["data/"+property.Name]=StateValue.Text((string)property.Value!);
        var node=CilHeap.Next(state);state.Entities[node]=new StateEntity(node,EntityKind.StateBlock,"native:MapNode",adventure,StateLifetime.Adventure,fields);
        if(sample){var alias="map/node/"+node;var seed=NativeDiceState.Roll(state,"map/tree",0,1000);NativeDiceState.ForkCursor(state,"map/tree",alias,seed);Write(node,"diceAlias",StateValue.Text(alias));}return node;
    }
    private long MapType(string type)
    {
        var rows=AcquisitionPool("Map",false).Where(d=>(string?)d["fields"]!["Note"]==type);
        if(type is "首领" or "精英" or "普通")rows=rows.Where(d=>int.Parse((string)d["fields"]!["Level"]!,culture)==MapLevel/12||(string?)d["fields"]!["Level"]=="-1");
        return NewMapNode(type,NativeAcquisition.Draw(state,rows,"map/tree",1,"property")[0]);
    }
    private void AddMapList(string key,long node)=>Write(adventure,key,StateValue.References(Field(adventure,key).AsReferences().Concat(new[]{node})));
    private bool IsLocked(JObject row)=>!NativeAcquisition.Unlocked(row,new HashSet<string>(RoleSequence("account/unlocks")));
    private void GenerateMapSegment()
    {
        var used=RoleSequence("map/used");var segment=MapLevel/6;if(used.Contains(segment.ToString(culture)))return;AppendRoleSequence("map/used",segment.ToString(culture));
        GenerateRandomMapNodes();
        var boss=GameVar("EndBoss");var branch=GameVar("Branch");var eventId=segment switch{0=>"event_2001",1=>"event_2002",2=>boss=="map_999"?"event_2003":boss=="map_1001"?"event_2004":"event_2005",3=>boss=="map_999"?"event_2010":boss=="map_1001"?(branch=="1"?"event_2009":"event_2008"):"event_2007",4=>boss=="map_999"?"event_2011":boss=="map_1001"?(branch=="1"?"event_2012":"event_2013"):"event_2014",5=>boss=="map_999"?"event_2018":boss=="map_1001"?(branch=="1"?"event_2016":"event_2017"):boss=="map_1002"?"event_2019":"event_2020",_=>throw new NotSupportedException("Ordinary segment is outside its native domain.")};
        var story=MapType("普通事件");Write(story,"data/NodeId",StateValue.Text(eventId));AddMapList("map/default",story);if(segment==3)AppendRoleSequence("save/eventRecord",eventId);
        long fight;
        if(segment>=4){string id;if(segment==4){var roll=NativeDiceState.Roll(state,"map/tree",0,1000);id=roll<333?"map_31":roll<666?"map_1004":"map_1005";}else id=string.IsNullOrEmpty(boss)?"map_999":boss;fight=NewMapNode("首领",definitions.Values.Single(d=>(string?)d["type"]=="Map"&&(string?)d["id"]==id));}
        else fight=MapType(segment%2==0?"精英":"首领");AddMapList("map/default",fight);
        if(segment<5)for(var i=0;i<GameInt("ExLockDes");i++)AddMapList("map/default",MapType("精英"));
    }
    private void GenerateRandomMapNodes()
    {
        var segment=MapLevel/6;if(segment>4)return;var count=7-GameInt("ExDeleteDes");var end=GameVar("EndBoss");var special=MapLevel==12&&end=="map_0"||MapLevel==24&&end=="map_1002";if(special)count--;
        var groups=new Dictionary<string,float>{{"首领",0},{"精英",.25f},{"普通",segment==4?.2f:.3f},{"普通事件",segment<=1?.1f:segment<=3?.15f:.2f},{"建筑",segment<=1?.35f:segment<=3?.3f:.35f}};
        foreach(var key in groups.Keys.ToArray())groups[key]=(float)((double)groups[key]+float.Parse(GameVar(key),culture));
        var source=AcquisitionPool("Map",false).Where(d=>!((string)d["fields"]!["NodeId"]!).Contains("Breaks")).ToArray();var types=new List<string>();
        // Empty weighted pools cannot make progress in the native while loop. Reject the non-progressing scope rather than invent a node.
        for(var i=0;i<count;i++){var choice=NativeAcquisition.Draw(state,source,"map/tree",1,"property",groups);if(choice.Count==0)throw new NotSupportedException("Native map generation cannot progress with this empty weighted pool.");var type=(string)choice[0]["fields"]!["Note"]!;types.Add(type);groups[type]=(float)((double)groups[type]*.1f);}
        var chosen=new List<JObject>();foreach(var type in types.Distinct())
        {var pool=source.Where(d=>(string?)d["fields"]!["Note"]==type);if(type is "首领" or "精英" or "普通")pool=pool.Where(d=>int.Parse((string)d["fields"]!["Level"]!,culture)==MapLevel/12||(string?)d["fields"]!["Level"]=="-1");chosen.AddRange(NativeAcquisition.Draw(state,pool,"map/tree",types.Count(t=>t==type)));}
        var events=AcquisitionPool("Event",false,false).Where(d=>!IsLocked(d)&&!((string)d["id"]!).Contains("Sub")).ToList();
        foreach(var row in chosen)
        {
            var node=NewMapNode((string)row["fields"]!["Note"]!,row,false);
            if((string?)row["fields"]!["Type"]=="Event"){var recorded=RoleSequence("save/eventRecord");if(events.Count>recorded.Count)events=events.Where(d=>!recorded.Contains((string)d["id"]!)).ToList();var id=(string)events[NativeDiceState.Roll(state,"map/tree",0,events.Count-1)]["id"]!;Write(node,"data/NodeId",StateValue.Text(id));AppendRoleSequence("save/eventRecord",id);}
            var alias="map/node/"+node;NativeDiceState.ForkCursor(state,"map/tree",alias,NativeDiceState.Roll(state,"map/tree",0,1000));Write(node,"diceAlias",StateValue.Text(alias));AddMapList("map/selected",node);
        }
        if(special){var story=MapType("普通事件");Write(story,"data/NodeId",StateValue.Text(MapLevel==12?"event_2006":"event_2015"));AddMapList("map/selected",story);}
        var breaks=AcquisitionPool("Map",false,false).First(d=>(string?)d["fields"]!["NodeId"]=="Breaks");AddMapList("map/selected",NewMapNode((string)breaks["fields"]!["Note"]!,breaks));
    }
    private void PrepareMap()
    {
        if(MapLevel>=32){AdventureTerminal(OutcomeKind.AdventureCleared,"normal-ready-level-32",adventure);return;}
        if(MapLevel%6==0)GenerateMapSegment();
        if(!Bool(adventure,"role/InHighTide")&&(MapLevel%12==11||MapLevel==29)){Write(adventure,"event/request",StateValue.Text("event_999"));AdventureStageSet("prepare-event");return;}
        if(MapLevel%6!=0&&state.Entities[adventure].Fields.TryGetValue("map/layout",out var saved)&&saved.AsReferences().Count>0){AdventureStageSet("map-ready");return;}
        var current=Ref(adventure,"map/current");if(Int(current,"depth")==0)Write(current,"depth",StateValue.Int32(-1));var count=MapLevel>=30?2:6;var slots=new List<long>();var parent=current;
        for(var i=0;i<count;i++){var child=NewMapNode("null",null,false);Write(child,"depth",StateValue.Int32(Int(parent,"depth")+1));Write(parent,"children/isNull",StateValue.Boolean(false));Write(parent,"children",StateValue.References(new[]{child,0L,0L}));slots.Add(child);parent=child;}
        Write(adventure,"map/current",StateValue.Reference(slots[0]));Write(adventure,"map/last",StateValue.Reference(slots[0]));Write(adventure,"map/layout",StateValue.References(slots));
        var locked=2+GameInt("ExLockDes");var defaults=Field(adventure,"map/default").AsReferences();CopyMapNode(defaults[locked*MapLevel/6],slots[0]);Write(slots[0],"fixed",StateValue.Boolean(true));CopyMapNode(defaults[locked*MapLevel/6+1],slots[slots.Count-1]);Write(slots[slots.Count-1],"fixed",StateValue.Boolean(true));
        if(count==6)for(var i=2;i<=Math.Min(locked-1,5)&&locked*MapLevel/6+i<defaults.Count;i++){CopyMapNode(defaults[locked*MapLevel/6+i],slots[count-i]);Write(slots[count-i],"fixed",StateValue.Boolean(true));}
        var rangeCount=8-GameInt("ExDeleteDes");Write(adventure,"map/available",StateValue.References(count==2?Array.Empty<long>():Field(adventure,"map/selected").AsReferences().Skip(rangeCount*(MapLevel/6)).Take(rangeCount)));
        CommitSafeBox();AdventureStageSet(count==2?"map-ready":"map-layout");
        // Native MapAnimation samples once per active layout transform, including cosmetic motion.
        for(var i=0;i<Int(adventure,"map/layoutVisualCount");i++)NativeCapturedRandom.UnityRange(state,-20,20);
    }
    private void CopyMapNode(long source,long target)
    {
        var node = state.Entities[source];
        RemoveFields(target, key => key.StartsWith("data/",StringComparison.Ordinal) || key == "diceAlias");
        foreach (var field in node.Fields.Where(pair => pair.Key.StartsWith("data/",StringComparison.Ordinal) || pair.Key == "diceAlias"))
            Write(target, field.Key, field.Value);
        // Captures before layout preparation encode populated native map nodes without a null flag.
        Write(target, "data/isNull", StateValue.Boolean(node.Fields.TryGetValue("data/isNull", out var missing) && missing.AsBoolean()));
        Write(target,"placedFrom",StateValue.Reference(source));
    }
    private void OfferMapPlacements()
    {
        var slots=Field(adventure,"map/layout").AsReferences();var empty=slots.Where(id=>Bool(id,"data/isNull")).ToArray();var used=slots.Where(id=>state.Entities[id].Fields.ContainsKey("placedFrom")).Select(id=>Ref(id,"placedFrom")).ToArray();
        foreach(var slot in slots.Where(id=>!state.Entities[id].Fields.TryGetValue("fixed",out var fixedSlot)||!fixedSlot.AsBoolean())){foreach(var node in Field(adventure,"map/available").AsReferences())if(!state.Entities[slot].Fields.TryGetValue("placedFrom",out var placed)||placed.AsReference()!=node)Offer("map-place",node,slot);if(!Bool(slot,"data/isNull"))Offer("map-remove",slot);}
        if(empty.Length==0)Offer("map-next");
    }
    private void ClearMapSlot(long slot){RemoveFields(slot,key=>key.StartsWith("data/",StringComparison.Ordinal)||key=="diceAlias"||key=="placedFrom");Write(slot,"data/isNull",StateValue.Boolean(true));}
    private StateValue? MapStep(string key,IReadOnlyList<StateValue>a)
    {
        var input=a.Count>0?a[0].AsReference():0;
        switch(key)
        {
            case "map-prepare":PrepareMap();return null;
            case "map-place":var source=OptionSubject(input);var destination=Ref(input,"target");var old=Field(adventure,"map/layout").AsReferences().FirstOrDefault(slot=>state.Entities[slot].Fields.TryGetValue("placedFrom",out var placed)&&placed.AsReference()==source);if(old!=0){if(state.Entities[destination].Fields.TryGetValue("placedFrom",out var displaced))CopyMapNode(displaced.AsReference(),old);else ClearMapSlot(old);}CopyMapNode(source,destination);return null;
            case "map-remove":ClearMapSlot(OptionSubject(input));return null;
            case "map-next":AdventureStageSet("map-ready");return null;
            case "map-load":
                var node=OptionSubject(input);if(node!=Ref(adventure,"map/current"))throw new InvalidOperationException("Map cursor moved.");foreach(var relic in Field(adventure,"relics").AsReferences())NativeCilPrimitives.Write(state,relic,"layersExperienced",StateValue.Text(unchecked(Variable(relic,"layersExperienced")+1).ToString(culture)));
                if(!state.Entities[node].Fields.ContainsKey("diceAlias")){var alias="map/node/"+node;NativeDiceState.ForkCursor(state,"map/tree",alias,NativeDiceState.Roll(state,"map/tree",0,1000));Write(node,"diceAlias",StateValue.Text(alias));}NativeDiceState.CopyCursor(state,Field(node,"diceAlias").AsText(),"map");Write(battle,"randomAlias/map/min",StateValue.Int32(0));Write(battle,"randomAlias/map/max",StateValue.Int32(1000));
                Write(adventure,"map/loaded",StateValue.Reference(node));Write(adventure,"map/nextLevel",StateValue.Int32(unchecked(MapLevel+1)));var type=Field(node,"data/Type").AsText().ToLowerInvariant();var id=Field(node,"data/NodeId").AsText();var load=ResolveExternalLoad(type,id);Write(adventure,"map/loadArgument",Field(load,"argument"));Write(adventure,"map/loadType",StateValue.Text(type));return Field(load,"entry");
            case "map-load-argument":return Field(adventure,"map/loadArgument");
            case "map-next-finish":Write(adventure,"map/normal/_level",Field(adventure,"map/nextLevel"));Write(adventure,"save/Level",Field(adventure,"map/nextLevel"));if(MapLevel%6!=0){var current=Ref(adventure,"map/current");var next=Bool(current,"children/isNull")?0:Field(current,"children").AsReferences()[0];Write(adventure,"map/current",StateValue.Reference(next));}return null;
            case "map-exit":AdventureTerminal(OutcomeKind.Interrupted,"player-return-home",adventure);return null;
            default:throw new NotSupportedException(key);
        }
    }
}
