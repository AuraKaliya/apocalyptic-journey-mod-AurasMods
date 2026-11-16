using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private long ResolveExternalLoad(string type,string? definition)
    {
        type=type.ToLowerInvariant();var entry=NativeAdventurePrograms.Prefix;
        if(type=="event")
        {var events=AcquisitionPool("Event",false,false).Where(d=>!IsLocked(d)&&!((string)d["id"]!).Contains("Sub")).ToArray();var selected=events[NativeDiceState.Roll(state,"map",0,events.Length-1)];if(string.IsNullOrEmpty(definition))definition=(string)selected["id"]!;entry+="event-open";}
        else if(type is "fight" or "fakefight")
        {
            if(definition==null||definition is "common" or "elite" or "boss"){var note=definition=="common"?"普通":definition=="elite"?"精英":definition=="boss"?"boss":null;var rows=AcquisitionPool("Level",false,false).Where(d=>(note==null||((string)d["fields"]!["Note"]!).Contains(note))&&(int.Parse((string)d["fields"]!["Level"]!,culture)==MapLevel/12||(string?)d["fields"]!["Level"]=="-1")).ToArray();var row=rows[NativeDiceState.Roll(state,"map",0,rows.Length-1)];definition=IsLocked(row)?"level_10001":(string)row["id"]!;}entry+="request-"+type;
        }
        else if(type=="build")entry+="building-open";
        else throw new NotSupportedException("Unknown native adventure load type: "+type);
        return AdventureObject("load",new Dictionary<string,StateValue>{["entry"]=StateValue.Symbol(entry),["argument"]=StateValue.Text(definition??"")});
    }
    private StateValue? AdventureDomainStep(string key,IReadOnlyList<StateValue>a)
    {
        if(key=="load-context")return StateValue.Reference(ResolveExternalLoad(a[0].AsText(),a[1].Kind==StateValueKind.EntityReference?null:a[1].AsText()));
        if(key.StartsWith("map-",StringComparison.Ordinal))return MapStep(key,a);
        if(key.StartsWith("food-",StringComparison.Ordinal)||key.StartsWith("enchant-",StringComparison.Ordinal)||key.StartsWith("destiny-",StringComparison.Ordinal)||key is "bless-payment" or "relic-move-remove" or "shop-setup" or "shop-select" or "shop-item-create" or "shop-item-price" or "shop-refresh-count")return AdventurePanelStep(key,a);
        if(key=="bless-generate")return StateValue.References(GenerateBlessings());
        if(key=="building-open")
        {var name=a[0].AsText().ToLowerInvariant();if(name=="random")name=new[]{"shop","tree","ench"}[NativeDiceState.Roll(state,"map",1,3)-1];return StateValue.Symbol(NativeAdventurePrograms.Prefix+(name is "break" or "breaks"?"rest-open":name=="shop"?"shop-open":name is "tree" or "destiny"?"destiny-open":name=="ench"?"enchant-open":throw new NotSupportedException("Unknown ordinary building: "+name)));}
        if(key.StartsWith("event-",StringComparison.Ordinal)||key=="start-battle"||key is "rest-open" or "close-panel")return AdventureEventStep(key,a);
        return AdventureCommerceStep(key,a);
    }
    private StateValue? AdventureEventStep(string key,IReadOnlyList<StateValue>a)
    {
        var input=a.Count>0&&a[0].Kind==StateValueKind.EntityReference?a[0].AsReference():0;
        switch(key)
        {
            case "event-create":
                var definition=a[0].AsText();var config=NewConfig(definition,"Event",adventure,false);Write(adventure,"event/config",StateValue.Reference(config));Write(adventure,"event/closed",StateValue.Boolean(false));Write(adventure,"event/chosen",StateValue.Text(""));Write(adventure,"event/options",StateValue.References(Array.Empty<long>()));Write(adventure,"account/MeetEvents/"+definition,StateValue.Boolean(true));AdventureStageSet("event");return StateValue.Reference(config);
            case "event-choices":
                var choices=new List<long>();for(var index=1;index<=10&&choices.Count<4;index++)if(NativeCilPrimitives.TryRead(state.Entities[input],"Choice"+index,out var choice)&&choice.AsText()!="0")choices.Add(AdventureObject("event-choice",new Dictionary<string,StateValue>{["phase"]=StateValue.Text(index+"Script"),["disabled"]=StateValue.Boolean(choice.AsText()=="2")}));Write(adventure,"event/options",StateValue.References(choices));return StateValue.Boolean(choices.Count==0);
            case "event-option":Write(adventure,"event/chosen",Field(input,"phase"));return Field(adventure,"event/config");
            case "event-entry":return Field(adventure,"event/config");
            case "event-entry-finish":
                if(AdventureStage=="battle-request"||(string?)Definition(input)["EntryScript"] is string script&&script.Contains("StartLevel"))return null;
                if(!Bool(battle,"scene/breaks")){Write(adventure,"event/config",StateValue.Reference(0));Write(adventure,"map/eventDone",StateValue.Int32(unchecked(Int(adventure,"map/eventDone")+1)));Write(adventure,"map/eventWait",StateValue.Int32(unchecked(Int(adventure,"map/eventWait")+1)));AdventureStageSet("prepare-map");}return null;
            case "event-continue-id":
                var current=Field(Ref(adventure,"event/config"),"definitionId").AsText();var suffix=a[0].AsText();var split=current.IndexOf('_')+1;return StateValue.Text(current.Contains("Sub")?current.Substring(0,current.LastIndexOf('_'))+"_"+suffix:current.Substring(0,split)+"Sub_"+current.Substring(split)+"_"+suffix);
            case "event-end":if(Ref(adventure,"event/config")!=0)Write(adventure,"event/closed",StateValue.Boolean(true));return null;
            case "event-lock":if(Ref(adventure,"event/config")!=0)foreach(var choice in Field(adventure,"event/options").AsReferences())if(Field(choice,"phase").AsText()==a[0].AsText()+"Script")Write(choice,"disabled",StateValue.Boolean(true));return null;
            case "event-announced":Write(adventure,"map/eventWait",StateValue.Int32(unchecked(Int(adventure,"map/eventWait")+1)));return null;
            case "event-map":if(Ref(adventure,"event/config")!=0){Write(adventure,"event/config",StateValue.Reference(0));Write(adventure,"map/eventDone",StateValue.Int32(unchecked(Int(adventure,"map/eventDone")+1)));Write(adventure,"map/eventWait",StateValue.Int32(unchecked(Int(adventure,"map/eventWait")+1)));AdventureStageSet("prepare-map");}return null;
            case "event-subtip":Write(adventure,"event/subtip",a[0]);return null;
            case "start-battle":
                Write(adventure,"adventure/battleRequest",StateValue.Reference(AdventureObject("battle-request",new Dictionary<string,StateValue>{["type"]=a[0],["definition"]=a[1],["sourceEvent"]=state.Entities[adventure].Fields.TryGetValue("event/config",out var eventConfig)?eventConfig:StateValue.Reference(0),["consumed"]=StateValue.Boolean(false)})));AdventureStageSet("battle-request");return null;
            case "rest-open":Write(battle,"scene/breaks",StateValue.Boolean(true));Write(adventure,"role/SafeBoxGetMoneyCount",StateValue.Int32(5));if(MapLevel>=(GameVar("HasSix")=="True"?32:30)){Write(adventure,"role/SafeBoxRelicCount",StateValue.Int32(1));Write(adventure,"role/SafeBoxCardCount",StateValue.Int32(1));Write(adventure,"role/SafeBoxSaveMoneyCount",StateValue.Int32(5));}AdventureStageSet("rest");return null;
            case "close-panel":
                if(AdventureStage is "shop-confirm" or "enchant-choice"){AdventureStageSet("shop");return null;}if(AdventureStage=="shop")CloseShopObserver();if(AdventureStage=="rest"){Write(battle,"scene/breaks",StateValue.Boolean(false));if(MapLevel>=(GameVar("HasSix")=="True"?32:30)){AdventureTerminal(OutcomeKind.AdventureCleared,"normal-rest-exit",adventure);return null;}}AdventureStageSet("prepare-map");return null;
            case "event-request":return Field(adventure,"event/request");
            
            default:throw new NotSupportedException(key);
        }
    }
}
