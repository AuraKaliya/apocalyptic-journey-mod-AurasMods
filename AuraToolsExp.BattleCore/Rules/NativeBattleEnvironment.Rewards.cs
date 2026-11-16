using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string,RulePrimitive>> RewardBindings=>new[]{"delay-context","delay","add-card","direct-equip","equipped-create","relic-got","overflow-context","remove-relic","remove-unarmed-match","remove-card-candidates","remove-random-card","replace-context","replace-remove-equipped","replace-remove-unarmed","replacement-pool","replacement-draw","overflow-remove","overflow-unarmed","buff-pool","add-fight-card","card-animation"}.Select(key=>new KeyValuePair<string,RulePrimitive>("native.reward."+key,(s,a)=>new NativeBattleEnvironment(s,this).Reward(key,a)));
    private long RewardContext(Dictionary<string,StateValue> fields,int frames)
    {
        var id=CilHeap.Next(state);fields["frames"]=StateValue.Int32(Math.Max(1,frames));fields["flow/destroyToken"]=StateValue.Reference(0);state.Entities[id]=new StateEntity(id,EntityKind.PendingEffect,"aura:reward-work/v1",adventure,StateLifetime.Continuation,fields);return id;
    }
    private void ReplaceRoleRelics(string key,IEnumerable<long> list)
    {Write(adventure,key,StateValue.References(list));var version=key+"/version";Write(adventure,version,StateValue.Int32(unchecked((state.Entities[adventure].Fields.TryGetValue(version,out var old)?old.AsInt32():0)+1)));}
    private StateValue? Reward(string key,IReadOnlyList<StateValue>a)
    {
        var id=a.Count>0&&a[0].Kind==StateValueKind.EntityReference?a[0].AsReference():0;
        switch(key)
        {
            case "delay-context":return StateValue.Reference(RewardContext(new Dictionary<string,StateValue>{["definition"]=a[0],["entry"]=StateValue.Symbol(NativeRewardPrograms.Prefix+"Add"+a[2].AsText())},a[1].AsInt32()));
            case "delay":return StateValue.Reference(FlowDelay(id,0,NativeDelayKind.Frames,Int(id,"frames")));
            case "add-card":
                var card=NewConfig(a[0].AsText(),"Card",player,false);var permanent=Cards(CardZoneKind.PermanentDeck);var reserve=Cards(CardZoneKind.Reserve);var zone=permanent.Count<Int(adventure,"role/CardTopCount")?CardZoneKind.PermanentDeck:CardZoneKind.Reserve;
                if(zone==CardZoneKind.PermanentDeck||reserve.Count<Int(adventure,"role/vars/Wisdom")/2+2)
                {
                    Zone(zone,Cards(zone).Concat(new[]{card}));var definition=Field(card,"definitionId").AsText();Write(adventure,"account/items/Card/"+definition,StateValue.Boolean(true));
                    if(!state.Entities[adventure].Fields.ContainsKey("role/GetCard/"+definition)){Write(adventure,"role/GetCard/"+definition,StateValue.Text((string)Definition(card)["Name"]!));var reward="role/GetCardReward/"+(string)Definition(card)["Rarity"]!;Write(adventure,reward,StateValue.Int32(unchecked(Int(adventure,reward)+1)));}
                }
                if(Field(battle,"fight/fightType").AsInt64()!=0){Zone(CardZoneKind.Draw,Cards(CardZoneKind.Draw).Concat(new[]{card}));RemoveFields(card,k=>k.StartsWith("cachedTag/",StringComparison.Ordinal));foreach(var tag in Field(card,"vars/Tag").AsText().Split('|',',','，',' ',';','；'))Write(card,"cachedTag/"+tag,StateValue.Boolean(true));Write(card,"tagsCached",StateValue.Boolean(true));}return null;
            case "direct-equip":return StateValue.Boolean(Field(adventure,"relics").AsReferences().Count<6&&!Bool(battle,"scene/breaks")&&!Bool(battle,"scene/gameEntry")&&!Bool(adventure,"role/IsMoveOn"));
            case "equipped-create":if(!Bool(battle,"role/relicListenersExact"))throw new NotSupportedException("Native relic listeners differ.");var relic=NewConfig(a[0].AsText(),"Relic",player,false);ReplaceRoleRelics("relics",Field(adventure,"relics").AsReferences().Concat(new[]{relic}));return StateValue.Reference(relic);
            case "relic-got":Write(adventure,"role/relicGets/"+Field(id,"definitionId").AsText(),StateValue.Boolean(true));return null;
            case "overflow-context":return StateValue.Reference(Field(adventure,"relics").AsReferences().Count>6?RewardContext(new Dictionary<string,StateValue>{["config"]=a[0]},2):0);
            case "remove-relic":
                var before=Field(adventure,"relics").AsReferences().ToList();var all=a[0].AsText() is "all" or "All";var found=before.FirstOrDefault(config=>Field(config,"definitionId").AsText()==a[0].AsText());if(!all&&found==0)return StateValue.Reference(0);if(all)before.Clear();else before.Remove(found);ReplaceRoleRelics("relics",before);return StateValue.Reference(RewardContext(new Dictionary<string,StateValue>{["config"]=StateValue.Reference(found)},1));
            case "remove-unarmed-match":
                var removed=Ref(id,"config");var unarmed=Field(adventure,"unarmedRelics").AsReferences().ToList();var didRemove=removed!=0&&unarmed.Remove(removed);if(didRemove)ReplaceRoleRelics("unarmedRelics",unarmed);return StateValue.Boolean(didRemove);
            case "remove-card-candidates":return StateValue.References(Cards(CardZoneKind.PermanentDeck));
            case "remove-random-card":
                var cards=a[0].AsReferences();var picked=cards[NativeDiceState.Roll(state,"map",0,cards.Count-1)];var deck=Cards(CardZoneKind.PermanentDeck);deck.Remove(picked);Zone(CardZoneKind.PermanentDeck,deck);if(Field(battle,"fight/fightType").AsInt64()!=0){var draw=Cards(CardZoneKind.Draw);draw.Remove(picked);Zone(CardZoneKind.Draw,draw);}return null;
            case "replace-context":return StateValue.Reference(RewardContext(new Dictionary<string,StateValue>{["config"]=Field(id,"config"),["excluded"]=Field(Ref(id,"config"),"definitionId"),["count"]=StateValue.Int32(Math.Max(0,NativeCombatNumbers.TextToInt(a[1].AsText(),culture)))},2));
            case "replace-remove-equipped":case "replace-remove-unarmed":
                var collection=key=="replace-remove-equipped"?"relics":"unarmedRelics";var entries=Field(adventure,collection).AsReferences().ToList();var original=Ref(id,"config");var match=entries.Contains(original)?original:entries.FirstOrDefault(item=>Field(item,"vars/InstanceID").AsText()==Field(original,"vars/InstanceID").AsText());if(match==0)return StateValue.Boolean(false);entries.Remove(match);ReplaceRoleRelics(collection,entries);return StateValue.Boolean(true);
            case "replacement-pool":
                var names=Field(adventure,"relics").AsReferences().Select(config=>Field(config,"definitionId").AsText()).ToList();var unlocked=new HashSet<string>(RoleSequence("account/unlocks"));if(names.Count==0)names=definitions.Values.Where(d=>(string?)d["type"]=="Relic"&&(string?)d["id"]!=Field(id,"excluded").AsText()&&(!(bool)d["locked"]!||unlocked.Contains((string)d["id"]!))).OrderBy(d=>(int)d["ordinal"]!).Select(d=>(string)d["id"]!).ToList();var pool=new List<long>();foreach(var name in names)pool.Add(RewardContext(new Dictionary<string,StateValue>{["definition"]=StateValue.Text(name)},1));return StateValue.References(pool);
            case "replacement-draw":var candidates=a[0].AsReferences();return Field(candidates[NativeCapturedRandom.UnityRange(state,0,candidates.Count)],"definition");
            case "overflow-remove":var config=Ref(id,"config");var equipped=Field(adventure,"relics").AsReferences().ToList();if(equipped.Count<=6||!equipped.Remove(config))return StateValue.Boolean(false);ReplaceRoleRelics("relics",equipped);return StateValue.Boolean(true);
            case "overflow-unarmed":var moving=Ref(id,"config");var stored=Field(adventure,"unarmedRelics").AsReferences();if(stored.Contains(moving))return StateValue.Boolean(false);ReplaceRoleRelics("unarmedRelics",stored.Concat(new[]{moving}));return StateValue.Boolean(true);
            case "buff-pool":return StateValue.References(DrawBuffReward(a[0].AsText(),a[1].AsText()));
            case "add-fight-card":
                var self=Ref(id,"Self");if(self==0||!Bool(self,"unit/isFightPlayer")||Bool(self,"unit/destroyed"))return StateValue.Boolean(false);var used=a[2].Kind==StateValueKind.Boolean?a[2].AsBoolean():a[2].AsInt32()!=0;var pileKind=used?CardZoneKind.Discard:CardZoneKind.Draw;var pile=Cards(pileKind);pile.Add(a[1].AsReference());if(!used){var index=NativeDiceState.Roll(state,"fight/default",0,pile.Count-1);pile[pile.Count-1]=pile[index];pile[index]=a[1].AsReference();}Zone(pileKind,pile);return StateValue.Boolean(true);
            case "card-animation":var view=CilHeap.Next(state);state.Entities[view]=new StateEntity(view,EntityKind.StateBlock,"aura:detached-card-view/v1",id,StateLifetime.Continuation,new Dictionary<string,StateValue>{["config"]=a[0],["destroyed"]=StateValue.Boolean(false),["toUsed"]=a[1]});NativePresentationTimeline.Request(state,view,"created-card-exit",GameDuration(1.8f),NativeSkillEffectsPrograms.Prefix+"destroy-detached-view");return null;
            default:throw new NotSupportedException(key);
        }
    }
    private IReadOnlyList<long> DrawBuffReward(string countText,string type)
    {
        var count=NativeCombatNumbers.TextToInt(countText,culture);var unlocked=new HashSet<string>(RoleSequence("account/unlocks"));var rows=definitions.Values.Where(d=>(string?)d["type"]=="Buff"&&(string?)d["fields"]!["Type"]==(type=="1"?"正面":"负面")&&(string?)d["fields"]!["Rarity"]!="7"&&(!(bool)d["locked"]!||unlocked.Contains((string)d["id"]!))).OrderBy(d=>(int)d["ordinal"]!).ToArray();
        var result=new List<long>();if(count<=0||rows.Length==0)return result;var grouped=new Dictionary<string,int>();
        for(var n=0;n<count;n++){var row=rows[NativeDiceState.Roll(state,"fight/default",0,rows.Length-1)];var name=(string)row["id"]!;grouped[name]=(grouped.TryGetValue(name,out var old)?old:0)+1;}
        foreach(var group in grouped)result.Add(RewardContext(new Dictionary<string,StateValue>{["definition"]=StateValue.Text(group.Key),["amount"]=StateValue.Text(group.Value.ToString(culture))},1));return result;
    }
}
