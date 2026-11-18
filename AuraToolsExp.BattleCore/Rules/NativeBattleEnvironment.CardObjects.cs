using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string,RulePrimitive>> CardObjectBindings=>new[]{"config","data","executor","tags","tag","reverse","equal","not-equal","payload-card","new-config","clone","effect-add","hand","deck","used","permanent","relics","ench","tag-check","create","burn-config","epoch","burn-delay","refresh-tags","transform-self","transform-begin","transform-finish","destroy-native-owner","destroy-view","float-text"}
        .Concat(new[]{"data-config","burn-pile","instance-equal","matching-view","detached-burn-begin","detached-burn-finish","as-config","buff-id","starts-with"}).Select(key=>new KeyValuePair<string,RulePrimitive>("native.card-object."+key,(s,a)=>new NativeBattleEnvironment(s,this).CardObjectStep(key,a)));
    private IEnumerable<KeyValuePair<string,RulePrimitive>> PayloadBindings=>programs.Values.SelectMany(p=>p.Instructions).Where(i=>i.Code==RuleCode.Invoke&&i.Key.StartsWith("native.payload.",StringComparison.Ordinal)).Select(i=>i.Key).Distinct().Select(key=>new KeyValuePair<string,RulePrimitive>(key,(s,a)=>s.Entities[a[0].AsReference()].Fields["field/"+key.Substring(15)]));
    private long CardView(long config)=>state.Entities[config].Fields.TryGetValue("hand/viewIdentity",out var live)?live.AsInt64():Field(config,"inPlay/viewIdentity").AsInt64();
    private long CloneConfig(long original)
    {
        var source=state.Entities[original];var clone=NewConfig(Field(original,"definitionId").AsText(),Field(original,"dataType").AsText(),source.OwnerId,false);var identity=Field(clone,"vars/InstanceID");
        foreach(var field in source.Fields.Where(p=>p.Key.StartsWith("vars/",StringComparison.Ordinal)))Write(clone,field.Key,field.Value);Write(clone,"vars/InstanceID",identity);
        var executor=Ref(clone,"executor");RemoveFields(executor,k=>k.StartsWith("program/",StringComparison.Ordinal));foreach(var field in state.Entities[Ref(original,"executor")].Fields.Where(p=>p.Key.StartsWith("program/",StringComparison.Ordinal)))Write(executor,field.Key,field.Value);
        return clone;
    }
    private long ViewList()
    {
        if(state.Entities[battle].Fields.TryGetValue("collections/hand",out var known))return known.AsReference();var id=CilHeap.Next(state);
        state.Entities[id]=new StateEntity(id,EntityKind.StateBlock,NativeCollections.Alias,battle,StateLifetime.Battle,new Dictionary<string,StateValue>{["source"]=StateValue.Reference(battle),["itemsField"]=StateValue.Text("unused"),["versionField"]=StateValue.Text("hand/version"),["zone"]=StateValue.Int32((int)CardZoneKind.Hand),["actor"]=StateValue.Reference(player),["views"]=StateValue.Boolean(true)});Write(battle,"collections/hand",StateValue.Reference(id));return id;
    }
    private StateValue? CardObjectStep(string op,IReadOnlyList<StateValue>a)
    {
        var id=a.Count>0&&a[0].Kind==StateValueKind.EntityReference?a[0].AsReference():0;
        bool Null(long value) => NativeActorPrimitives.IsNull(state, value);
        switch(op)
        {
            case "as-config":return StateValue.Reference(id!=0&&state.Entities[id].Fields.ContainsKey("definitionId")&&state.Entities[id].Fields.ContainsKey("executor")?id:0);
            case "buff-id":return Field(id,"BuffId");
            case "starts-with":return StateValue.Boolean(culture.CompareInfo.IsPrefix(a[0].AsText(),a[1].AsText()));
            case "config":return Field(id,"config");
            case "data":return ExtensionStep("definition",new[]{Field(id,"config")});
            case "executor":return Field(Ref(id,"config"),"executor");
            case "tags":var tagged=Ref(id,"config");if(Bool(tagged,"tagsCached"))return StateValue.Reference(tagged);var emptySet=CilHeap.Next(state);state.Entities[emptySet]=new StateEntity(emptySet,EntityKind.StateBlock,"aura:empty-tag-set/v1",0,StateLifetime.Instance,new Dictionary<string,StateValue>());return StateValue.Reference(emptySet);
            case "tag":return StateValue.Boolean(state.Entities[id].Fields.TryGetValue("cachedTag/"+a[1].AsText(),out var hasTag)&&hasTag.AsBoolean());
            case "reverse":return Field(id,"isReverse");
            case "equal":case "not-equal":var same=Null(id)&&Null(a[1].AsReference())||id==a[1].AsReference();return StateValue.Boolean(op=="equal"?same:!same);
            case "payload-card":return Field(id,"field/data");
            case "new-config":return StateValue.Reference(NewConfig(a[0].AsText(),Field(battle,"dataType/"+a[1].AsInt32()).AsText(),player,false));
            case "clone":return StateValue.Reference(CloneConfig(id));
            case "hand":return StateValue.Reference(ViewList());
            case "deck":case "used":case "permanent":return StateValue.Reference(NativeCollections.Create(state,Cards(op=="deck"?CardZoneKind.Draw:op=="used"?CardZoneKind.Discard:CardZoneKind.PermanentDeck)));
            case "relics":return StateValue.Reference(NativeCollections.Create(state,Field(adventure,"relics").AsReferences()));
            case "ench":var source=a[a.Count-1].AsReference();return source!=0&&state.Entities[adventure].Fields.TryGetValue("role/enchantment/"+Field(source,"vars/InstanceID").AsText(),out var enchantment)?enchantment:StateValue.Reference(0);
            case "tag-check":return StateValue.Boolean(CardTag(a[1].AsReference(),a[2].AsText()));
            case "create":
                var original=a[1].AsReference();var created=CloneConfig(original);if(state.Entities[adventure].Fields.TryGetValue("role/enchantment/"+Field(original,"vars/InstanceID").AsText(),out var ench))Write(adventure,"role/enchantment/"+Field(created,"vars/InstanceID").AsText(),ench);RequestCreatedCard(created);return null;
            case "effect-add":
                var root=NativeCollections.Resolve(state,id);var buff=root.Owner;var effect=a[1].AsReference();Write(buff,root.Items,StateValue.References(Field(buff,root.Items).AsReferences().Concat(new[]{effect})));Write(buff,root.Version,StateValue.Int32(unchecked(Int(buff,root.Version)+1)));var owner=state.Entities[buff].OwnerId;Write(owner,"effects",StateValue.References(Field(owner,"effects").AsReferences().Concat(new[]{Ref(effect,"config")})));NativeBuffPresentation.Apply(state,"effects-changed",buff,buffCatalogue,Enqueue);return null;
            case "burn-pile":return StateValue.References(Cards((CardZoneKind)a[0].AsInt32()));
            case "instance-equal":return StateValue.Boolean(NativeCardRequest.SameInstance(state,id,a[1].AsReference()));
            case "matching-view":
                var match=Cards((CardZoneKind)a[0].AsInt32()).FirstOrDefault(c=>NativeCardRequest.SameInstance(state,c,a[1].AsReference()));
                return StateValue.Reference(match==0?0:CardView(match));
            case "detached-burn-begin":
                var detached=CilHeap.Next(state);state.Entities[detached]=new StateEntity(detached,EntityKind.StateBlock,"aura:detached-card-view/v1",id,StateLifetime.Continuation,
                    new Dictionary<string,StateValue>{["config"]=a[0],["destroyed"]=StateValue.Boolean(false),["burning"]=StateValue.Boolean(true)});return StateValue.Reference(detached);
            case "detached-burn-finish":NativePresentationTimeline.Request(state,id,"burn-deck-card",GameDuration(1.8f),NativeSkillEffectsPrograms.Prefix+"destroy-detached-view");return null;
            case "data-config":return StateValue.Reference(NativeCardRequest.DataUpdateConfig(state,id));
            case "burn-config":return StateValue.Reference(Null(id)?0:Ref(id,"config"));
            case "epoch":return StateValue.Int64(state.Entities.Keys.Max());
            case "burn-delay":foreach(var work in NativePresentationTimeline.Read(state).Where(work=>work>a[2].AsInt64()).ToArray()){var timeline=state.Entities[work];if(timeline.Fields["recipe"].AsText()=="burn-card"&&state.Entities[timeline.OwnerId].OwnerId==id)Write(work,"duration",StateValue.Float32(timeline.Fields["duration"].AsFloat32()+GameDuration(a[1].AsFloat32())));}return null;
            case "refresh-tags":RefreshCardTags(id);return null;
            case "float-text":return StateValue.Text(a[0].AsFloat32().ToString("G7",culture));
            case "transform-self":Write(Ref(id,"executor"),"Self",StateValue.Reference(player));return null;
            case "transform-begin":
                var old=Ref(id,"config");var next=a[1].AsReference();var type=NativeCardControllers.Configured(state.Entities[next],transform:true);
                var replacement=Field(id,"controller").AsText()!=type;var view=replacement?CilHeap.Next(state):id;var fields=state.Entities[id].Fields.ToDictionary(p=>p.Key,p=>p.Value);fields["config"]=a[1];fields["controller"]=StateValue.Text(type);fields["destroyed"]=StateValue.Boolean(false);if(replacement)fields["enchantment"]=StateValue.Reference(0);
                state.Entities[view]=new StateEntity(view,EntityKind.StateBlock,"native:CardView",player,StateLifetime.Instance,fields);foreach(var pair in state.Entities[old].Fields.Where(p=>p.Key.StartsWith("hand/",StringComparison.Ordinal)).ToArray())Write(next,pair.Key,pair.Value);
                Write(next,"hand/viewIdentity",StateValue.Int64(view));Write(next,"hand/view",StateValue.Reference(view));Write(next,"hand/enchantmentExecutor",fields["enchantment"]);Write(next,"hand/enabled",StateValue.Boolean(false));
                var hand=Cards(CardZoneKind.Hand);var at=hand.IndexOf(old);if(at>=0){hand[at]=next;Zone(CardZoneKind.Hand,hand);}if(old!=next)RemoveFields(old,k=>k.StartsWith("hand/",StringComparison.Ordinal));
                if(replacement&&state.Entities[interaction].Fields.TryGetValue("selection/viewList",out var selectedList)){var selectedId=selectedList.AsReference();Write(selectedId,"items",StateValue.References(NativeCollections.Items(state,selectedId).Select(item=>item==id?view:item)));Write(selectedId,"version",StateValue.Int32(unchecked(Int(selectedId,"version")+1)));}
                var context=CilHeap.Next(state);state.Entities[context]=new StateEntity(context,EntityKind.StateBlock,"aura:transform-card/v1",view,StateLifetime.Continuation,new Dictionary<string,StateValue>{["oldView"]=a[0],["view"]=StateValue.Reference(view),["config"]=a[1],["replacement"]=StateValue.Boolean(replacement),["enabled"]=state.Entities[id].Fields["enabled"]});return StateValue.Reference(context);
            case "transform-finish":
                var target=Ref(id,"config");var result=Ref(id,"view");RefreshCardTags(target);if(Field(result,"controller").AsText()=="CommonCardItem"){NativeCilPrimitives.Write(state,target,"HasBurn",StateValue.Text("False"));var enemies=Field(battle,"roster/enemies").AsReferences();if(enemies.Count>0)Write(Ref(target,"executor"),"Target",StateValue.Reference(enemies[0]));}
                if(Bool(id,"replacement")){Write(target,"hand/enabled",Field(id,"enabled"));Write(result,"enabled",Field(id,"enabled"));Write(Ref(id,"oldView"),"enabled",StateValue.Boolean(false));NativePresentationTimeline.Request(state,Ref(id,"oldView"),"destroy-card-component",0,NativeCardObjectPrograms.Prefix+"destroy-view");}return StateValue.Reference(result);
            case "destroy-native-owner":return StateValue.Int64(id);
            case "destroy-view":Write(id,"destroyed",StateValue.Boolean(true));return null;
            default:throw new NotSupportedException(op);
        }
    }
}
