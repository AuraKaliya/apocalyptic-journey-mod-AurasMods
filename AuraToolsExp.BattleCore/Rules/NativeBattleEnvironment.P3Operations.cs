using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string,RulePrimitive>> P3OperationBindings=>new[]{"add-card-id","require-ui","cards-by-rarity","add-damage-filter","received-damage","arguments","clear-status","route","immediate-owner","set-power","shuffle-hand","shuffle-without-used","money-total","money-value","money-debt","at-least","damage-filter","damage-calculate","reverse","destroy-actions","update-relic-show","available-cards","save-card-context","save-animation-context","restore-card-context","use-animation-init","use-animation"}.Select(key=>new KeyValuePair<string,RulePrimitive>("native.p3."+key,(s,a)=>new NativeBattleEnvironment(s,this).P3Operation(key,a)));
    private long SaveCardContext(long config)
    {
        var executor=Ref(config,"executor");var id=CilHeap.Next(state);state.Entities[id]=new StateEntity(id,EntityKind.StateBlock,"aura:card-executor-context/v1",executor,StateLifetime.Continuation,new Dictionary<string,StateValue>{["Self"]=Field(executor,"Self"),["Target"]=Field(executor,"Target"),["Object"]=StateValue.References(NativeStatusLists.Read(state,NativeStatusLists.ObjectList(state,executor)))});return id;
    }
    private StateValue? P3Operation(string key,IReadOnlyList<StateValue>a)
    {
        var id=a.Count>0&&a[0].Kind==StateValueKind.EntityReference?a[0].AsReference():0;
        switch(key)
        {
            case "arguments":var args=CilHeap.Next(state);var fields=a.Select((value,index)=>new KeyValuePair<string,StateValue>(index.ToString(),value)).ToDictionary(p=>p.Key,p=>p.Value);fields["length"]=StateValue.Int32(a.Count);state.Entities[args]=new StateEntity(args,EntityKind.StateBlock,"native:ScriptArguments",0,StateLifetime.Continuation,fields);return StateValue.Reference(args);
            case "clear-status":Write(id,"status",StateValue.Reference(0));return null;
            case "route":return StateValue.Boolean(TrySendOnline(id,a[1].AsText(),Enumerable.Range(0,Int(a[2].AsReference(),"length")).Select(index=>Field(a[2].AsReference(),index.ToString()).AsText()).ToArray()));
            case "immediate-owner":var buff=Field(id,"buffs").AsReferences().FirstOrDefault(b=>Field(b,"BuffId").AsText()==a[1].AsText());return StateValue.Reference(buff==0?0:Ref(buff,"executor"));
            case "require-ui": if (!Bool(battle,"ui/present")) throw new NullReferenceException(); return null;
            case "add-card-id":
                var cleaned=NativeCardRequest.NormalizeId(NativeCilPrimitives.Text(a[0]));
                if(string.IsNullOrEmpty(cleaned)||!definitions.Values.Any(d=>(string?)d["type"]=="Card"&&(string?)d["id"]==cleaned))return StateValue.Boolean(false);
                var appended=NewConfig(cleaned!,"Card",player,false);Zone(CardZoneKind.Draw,Cards(CardZoneKind.Draw).Concat(new[]{appended}));
                foreach(var tag in NativeCardRequest.IdRequestTags(Field(appended,"vars/Tag").AsText()))Write(appended,"cachedTag/"+tag,StateValue.Boolean(true));
                Write(appended,"tagsCached",StateValue.Boolean(true));return StateValue.Boolean(true);
            case "set-power":SetPlayerPower(NativeCombatNumbers.TextToInt(a[0].AsText(),culture));return null;
            case "shuffle-hand":foreach(var card in Cards(CardZoneKind.Hand).ToArray()){RemoveHandCard(card);BeginCardExit(card,false);Zone(CardZoneKind.Draw,Cards(CardZoneKind.Draw).Concat(new[]{card}));}return null;
            case "shuffle-without-used":var draw=Cards(CardZoneKind.Draw);Zone(CardZoneKind.Draw,draw.Where(card=>!CardTag(card,"Inherent")).Concat(draw.Where(card=>CardTag(card,"Inherent"))));NativePresentationTimeline.Request(state,battle,"shuffle",1f,NativeTurnCardPrograms.Prefix+"shuffle-finish");return null;
            case "money-total":return StateValue.Int64((long)Int(adventure,"role/money")+NativeCombatNumbers.TextToInt(a[0].AsText(),culture));
            case "money-value":return StateValue.Int32((int)Math.Max(0,Math.Min(int.MaxValue,a[0].AsInt64())));
            case "money-debt":return a[0].AsInt64()<0&&a[1].AsText()=="true"?StateValue.Text(a[0].AsInt64().ToString(culture)):StateValue.Reference(0);
            case "at-least":return StateValue.Boolean(a[0].AsInt32()>=a[1].AsInt32());
            case "received-damage": return StateValue.Int32(NativeCombatNumbers.Received(a[1].AsInt32(), Dynamic(id,"AttackedDefaultDamage",0), Dynamic(id,"AttackedPercentDamage",1)));
            case "add-damage-filter":
                var source=Ref(id,"Self");var filterKey=NativeCilPrimitives.Text(a[1]);if(source==0||string.IsNullOrEmpty(filterKey))return null;
                var previous=state.Entities[source].Fields.TryGetValue("status/damageFilter/"+filterKey,out var filterValue)?filterValue.AsFloat32():0f;
                var sum=StateValue.Float32((float)((double)previous+a[2].AsFloat32()));Write(source,"status/damageFilter/"+filterKey,sum);Enqueue("DamageFilterSync",source,new Dictionary<string,StateValue>{["key"]=a[1],["value"]=sum});return null;
            case "damage-filter":var self=Ref(id,"Self");if(self==0||string.IsNullOrEmpty(a[1].AsText()))return null;Write(self,"status/damageFilter/"+a[1].AsText(),a[2]);Enqueue("DamageFilterSync",self,new Dictionary<string,StateValue>{["key"]=a[1],["value"]=a[2]});return null;
            case "damage-calculate":return StateValue.Int32(NativeCombatNumbers.Damage(a[1].AsInt32(),a[2].Kind==StateValueKind.Boolean?a[2].AsBoolean():a[2].AsInt32()!=0,Bool(id,"unit/isFightPlayer"),Int(battle,"temporaryAttributes/Strength"),Dynamic(id,"PercentDamage",1),Dynamic(id,"DefaultDamage",0),Dynamic(id,"TruePercentDamage",1)));
            case "reverse":Write(id,"isReverse",StateValue.Boolean(!Bool(id,"isReverse")));var reversed=Ref(id,"config");if(state.Entities[reversed].Fields.ContainsKey("hand/isReverse"))Write(reversed,"hand/isReverse",Field(id,"isReverse"));return null;
            case "destroy-actions":foreach(var target in NativeStatusLists.Read(state,NativeStatusLists.ObjectList(state,id)).ToArray()){if(target==0||!Bool(target,"unit/isEnemy")||Bool(target,"unit/destroyed"))continue;var count=Field(target,"intent/CardList").AsReferences().Count;for(var index=0;index<count;index++)Enqueue("ActionChange",target,new Dictionary<string,StateValue>{["index"]=StateValue.Int32(index)});}return null;
            case "update-relic-show":Trace("native:relic-count-refresh");return null;
            case "cards-by-rarity":
            case "available-cards":
                var cards = NativeCatalogueQueries.Cards(definitions.Values, RoleSequence("account/enabledPacks"), RoleSequence("account/unlocks"),
                    Int(battle,"network/connectionCount") >= 2, culture, key == "cards-by-rarity", key == "cards-by-rarity" ? NativeCilPrimitives.Text(a[1]) : null, key == "cards-by-rarity" ? NativeCilPrimitives.Text(a[2]) : null);
                return StateValue.Reference(NativeCollections.Create(state, cards.Select(DefinitionMap)));
            case "save-card-context":var config=a[1].AsReference();var saved=SaveCardContext(config);var exec=Ref(config,"executor");Write(exec,"Self",Field(id,"Self"));Write(exec,"Target",Field(id,"Target"));NativeStatusLists.ReplaceContents(state,NativeStatusLists.ObjectList(state,exec),Ref(id,"Target")==0?Array.Empty<long>():new[]{Ref(id,"Target")});return StateValue.Reference(saved);
            case "save-animation-context":return StateValue.Reference(SaveCardContext(id));
            case "restore-card-context":var executor=state.Entities[id].OwnerId;Write(executor,"Self",Field(id,"Self"));Write(executor,"Target",Field(id,"Target"));NativeStatusLists.ReplaceContents(state,NativeStatusLists.ObjectList(state,executor),Field(id,"Object").AsReferences());return null;
            case "use-animation-init":return Reward("card-animation",new[]{a[0],StateValue.Boolean(true)});
            case "use-animation":ScheduleActionPresentation(id,Ref(id,"executor"));return null;
            default:throw new NotSupportedException(key);
        }
    }
}
