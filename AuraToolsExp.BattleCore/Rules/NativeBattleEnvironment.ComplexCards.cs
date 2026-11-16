using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string,RulePrimitive>> ComplexCardBindings=>new[]{"flag-burn","flag-remove","flag-instant","flag-combo","flag-return","flag-throw","return-card","return-visual","instant-count","instant-append","player","combo-swap","combo-needs-buff","combo-check"}
        .Select(key=>new KeyValuePair<string,RulePrimitive>("native.complex-card."+key,(s,a)=>new NativeBattleEnvironment(s,this).ComplexCardStep(key,a)));
    private StateValue? ComplexCardStep(string key,IReadOnlyList<StateValue>a)
    {
        var card=a.Count==0?0:a[0].AsReference();
        if(key.StartsWith("flag-",StringComparison.Ordinal))return Field(battle,Prefix+"callback/"+key.Substring(5));
        switch(key)
        {
            case "player":return StateValue.Reference(player);
            case "return-card":var hand=Cards(CardZoneKind.Hand);hand.Remove(card);Zone(CardZoneKind.Hand,hand);var active=Cards(CardZoneKind.InPlay);active.Remove(card);Zone(CardZoneKind.InPlay,active);var pile=Cards(CardZoneKind.Draw);pile.Add(card);Zone(CardZoneKind.Draw,pile);return null;
            case "return-visual":BeginCardExit(card,false);return null;
            case "instant-count":
                var repeats=unchecked(NativeCombatNumbers.UncheckedInt(Dynamic(player,"UseCount",1))+Variable(card,"ExUseCount")+Int(interaction,"card/ExUseCount"));Write(interaction,"card/UseCount",StateValue.Int32(repeats));Write(player,"status/dynamic/UseCount",StateValue.Float32(1));
                Enqueue("DynamicVariableSync",player,new Dictionary<string,StateValue>{["key"]=StateValue.Text("UseCount"),["value"]=StateValue.Float32(1)});NativeCilPrimitives.Write(state,card,"OnceExCost",StateValue.Text("0"));return StateValue.Int32(repeats);
            case "instant-append":
                var buff=Field(player,"buffs").AsReferences().First(id=>Field(id,"BuffId").AsText()=="buff_timelock");var context=CilHeap.Next(state);
                state.Entities[context]=new StateEntity(context,EntityKind.StateBlock,"aura:instant-card-context/v1",card,StateLifetime.Continuation,new Dictionary<string,StateValue>{["view"]=StateValue.Reference(CardView(card))});
                var callback=CilHeap.CreateDelegate(state,programs[NativeComplexCardPrograms.Prefix+"instant-execute"],context,0);var effect=CilHeap.Next(state);
                state.Entities[effect]=new StateEntity(effect,EntityKind.PendingEffect,"native:BuffEffect",player,StateLifetime.Instance,new Dictionary<string,StateValue>{["config"]=a[0],["callback"]=StateValue.Reference(callback)});
                Write(buff,"effects",StateValue.References(Field(buff,"effects").AsReferences().Concat(new[]{effect})));Write(buff,"effects/version",StateValue.Int32(unchecked(Int(buff,"effects/version")+1)));Write(player,"effects",StateValue.References(Field(player,"effects").AsReferences().Concat(new[]{card})));NativeBuffPresentation.Apply(state,"effects-changed",buff,buffCatalogue,Enqueue);return null;
            case "combo-needs-buff":var self=Ref(card,"Self");return StateValue.Boolean(self!=0&&!Field(self,"buffs").AsReferences().Any(id=>Field(id,"BuffId").AsText()=="buff_revelation"));
            case "combo-check":if(Ref(card,"Self")==0)return StateValue.Boolean(false);var last=Ref(battle,"action/lastCard");return StateValue.Boolean(last==0||CardTag(last,"Combo"));
            case "combo-swap":
                var draw=Cards(CardZoneKind.Draw);var index=0;var found=false;
                foreach(var item in draw)if(Bool(item,"tagsCached")){if(CardTag(item,"Combo")){found=true;break;}index++;}
                if(!found)return StateValue.Boolean(false);var tail=draw[draw.Count-1];draw[draw.Count-1]=draw[index];draw[index]=tail;Zone(CardZoneKind.Draw,draw);return StateValue.Boolean(Bool(battle,"ui/present"));
            default:throw new NotSupportedException(key);
        }
    }
}
