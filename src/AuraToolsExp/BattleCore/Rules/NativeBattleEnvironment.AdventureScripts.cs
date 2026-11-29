using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private static readonly string[] AdventureScriptOperations={"get-game-var","set-game-var","truth","set-truth","default-roll","reward","set-reward","relic-count","card-count","set-self","config-executor","instance-id","ench-card","remove-card","remove-bless","permanent-add","copy-card","string-replace","main-origin","random-definitions","out-deck-context","out-deck-result","moon-context","is-new","end-game","get-temp-wisdom","get-temp-lucky","set-temp-wisdom","set-temp-lucky","combat-add-card","concat","resentment-targets","resentment-pool","resentment-choice","without-reference","remaining-text","random-card-delivery"};
    private IEnumerable<KeyValuePair<string,RulePrimitive>> AdventureScriptBindings=>AdventureScriptOperations.Select(key=>new KeyValuePair<string,RulePrimitive>("native.adventure-script."+key,(s,a)=>new NativeBattleEnvironment(s,this).AdventureScript(key,a)));
    private StateValue? AdventureScript(string key,IReadOnlyList<StateValue>a)
    {
        var id=a.Count>0&&a[0].Kind==StateValueKind.EntityReference?a[0].AsReference():0;
        switch(key)
        {
            case "without-reference":return StateValue.References(a[0].AsReferences().Where(value=>value!=a[1].AsReference()));case "remaining-text":return StateValue.Text(unchecked(a[0].AsInt32()-a[1].AsInt32()).ToString(culture));
            case "get-game-var":return StateValue.Text(GameVar(a[0].AsText()));
            case "set-game-var":if(a[0].AsText()=="Branch"&&GameVar("Branch")!=a[1].AsText())Write(adventure,"achievement/branchChosen",StateValue.Boolean(true));SetGameVar(a[0].AsText(),a[1].AsText());return null;
            case "truth":return Field(adventure,"account/Truth");case "set-truth":Write(adventure,"account/Truth",a[0]);return null;
            case "default-roll":return StateValue.Int32(NativeDiceState.Roll(state,"map",0,99));
            case "reward":return Field(adventure,"role/Reward");case "set-reward":Write(adventure,"role/Reward",a[0]);return null;
            case "relic-count":return StateValue.Int32(Field(adventure,"relics").AsReferences().Count);
            case "card-count":return StateValue.Int32(Cards(CardZoneKind.PermanentDeck).Count+Cards(CardZoneKind.Reserve).Count);
            case "get-temp-wisdom":case "get-temp-lucky":return Bool(battle,"fight/present")?Field(battle,"temporaryAttributes/"+(key.EndsWith("wisdom",StringComparison.Ordinal)?"Wisdom":"Lucky")):StateValue.Int32(0);
            case "set-temp-wisdom":case "set-temp-lucky":if(Bool(battle,"fight/present"))Write(battle,"temporaryAttributes/"+(key.EndsWith("wisdom",StringComparison.Ordinal)?"Wisdom":"Lucky"),a[0]);return null;
            case "set-self":Write(id,"Self",a[1]);return null;
            case "config-executor":return Field(id,"executor");case "instance-id":return Field(id,"vars/InstanceID");
            case "ench-card":var config=Ref(id,"config");foreach(var entry in state.Entities[adventure].Fields.Where(p=>p.Key.StartsWith("role/enchantment/",StringComparison.Ordinal)&&p.Value.AsReference()==config)){var identity=entry.Key.Substring("role/enchantment/".Length);var card=Cards(CardZoneKind.PermanentDeck).FirstOrDefault(c=>Field(c,"vars/InstanceID").AsText()==identity);if(card!=0)return StateValue.Reference(card);}return StateValue.Reference(0);
            case "remove-card":
                if(a[0].AsText() is "all" or "All"){Zone(CardZoneKind.PermanentDeck,Array.Empty<long>());if(Field(battle,"fight/fightType").AsInt64()!=0)Zone(CardZoneKind.Draw,Array.Empty<long>());return null;}
                var remove=Cards(CardZoneKind.PermanentDeck).Concat(Cards(CardZoneKind.Reserve)).FirstOrDefault(c=>Field(c,"definitionId").AsText()==a[0].AsText()||Field(c,"vars/InstanceID").AsText()==a[0].AsText());if(remove==0||Field(remove,"vars/Tag").AsText().Contains("Eternal"))return null;foreach(var zone in new[]{CardZoneKind.PermanentDeck,CardZoneKind.Reserve}){var cards=Cards(zone);cards.Remove(remove);Zone(zone,cards);}return null;
            case "remove-bless":var blessings=Field(adventure,"blessings").AsReferences().ToList();var blessing=blessings.FirstOrDefault(c=>Field(c,"definitionId").AsText()==a[0].AsText());if(blessing!=0){blessings.Remove(blessing);ReplaceRoleRelics("blessings",blessings);}return null;
            case "random-card-delivery":var mode=a[1].AsText();var delivered=NewConfig(a[0].AsText(),"Card",PersistentCardOwner,false);var permanent=mode=="RandomcardByRarity"||mode=="RandomAddCardByDeck"&&Cards(CardZoneKind.PermanentDeck).Count<Int(adventure,"role/CardTopCount");if(permanent||Cards(CardZoneKind.Reserve).Count<Int(adventure,"role/MaxAlCardCount")){var zone=permanent?CardZoneKind.PermanentDeck:CardZoneKind.Reserve;Zone(zone,Cards(zone).Concat(new[]{delivered}));RecordCardAcquisition(delivered);}if(mode!="RandomcardByRarity"&&Field(battle,"fight/fightType").AsInt64()!=0)Zone(CardZoneKind.Draw,Cards(CardZoneKind.Draw).Concat(new[]{delivered}));return null;
            case "permanent-add":Zone(CardZoneKind.PermanentDeck,Cards(CardZoneKind.PermanentDeck).Concat(new[]{id}));RecordCardAcquisition(id);return null;
            case "copy-card":var original=Cards(CardZoneKind.PermanentDeck).FirstOrDefault(c=>Field(c,"vars/InstanceID").AsText()==a[0].AsText());if(original==0)return StateValue.Reference(0);var clone=CloneConfig(original);if(state.Entities[adventure].Fields.TryGetValue("role/enchantment/"+a[0].AsText(),out var sourceEnch)){var enchClone=CloneConfig(sourceEnch.AsReference());Write(adventure,"role/enchantment/"+Field(clone,"vars/InstanceID").AsText(),StateValue.Reference(enchClone));Write(adventure,"role/enchantmentOrder",StateValue.References(Field(adventure,"role/enchantmentOrder").AsReferences().Concat(new[]{enchClone})));}return StateValue.Reference(clone);
            case "concat":return StateValue.Text(string.Concat(a.Select(value=>value.Kind==StateValueKind.EntityReference&&value.AsReference()==0?null:value.AsText())));
            case "combat-add-card":var created=NewConfig(a[0].AsText(),"Card",PersistentCardOwner,false);var tags=a[1].AsText();if(tags.Contains("Zero")){NativeCilPrimitives.Write(state,created,"TotalExCost",StateValue.Text("-999"));tags=tags.Replace("Zero","");}var tagText=Field(created,"vars/Tag").AsText();if(tags.Length>0)tagText+=","+tags;tagText=tagText.Replace(" ","");NativeCilPrimitives.Write(state,created,"Tag",StateValue.Text(tagText));Zone(CardZoneKind.Draw,Cards(CardZoneKind.Draw).Concat(new[]{created}));foreach(var tag in tagText.Split('|',',','，',' ',';','；'))if(!a[2].AsBoolean()||tag.Length>0)Write(created,"cachedTag/"+tag,StateValue.Boolean(true));Write(created,"tagsCached",StateValue.Boolean(true));return null;
            case "string-replace":return StateValue.Text(a[0].AsText().Replace(a[1].AsText(),a[2].AsText()));
            case "main-origin":return StateValue.Text(RoleSequence("role/chooseVars").FirstOrDefault(name=>!string.IsNullOrEmpty(name))??"Strength");
            case "random-definitions":return StateValue.References(RandomAdventureDefinitions(a[0].AsText(),a[1].AsText()));
            case "resentment-targets":return StateValue.References(NativeStatusLists.Read(state,NativeStatusLists.ObjectList(state,id)));
            case "resentment-pool":return StateValue.References(AcquisitionPool("Buff",false,false).Where(row=>(string?)row["fields"]!["Type"]=="负面"&&!new[]{"buff_oblivion","buff_chaos","buff_cripple"}.Contains((string)row["id"]!)&&!Field(id,"buffs").AsReferences().Any(buff=>Field(buff,"BuffId").AsText()==(string)row["id"]!)).Select(row=>AdventureObject("buff-definition",new Dictionary<string,StateValue>{["definition"]=StateValue.Text((string)row["id"]!)})));
            case "resentment-choice":var pool=a[0].AsReferences();var definitionsPool=pool.Select(item=>definitions.Values.Single(row=>(string)row["id"]! ==Field(item,"definition").AsText())).Where(row=>!IsLocked(row)&&(string?)row["fields"]!["Rarity"]!="7");var chosen=NativeAcquisition.Draw(state,definitionsPool,"fight/default",1);return StateValue.Reference(pool.First(item=>Field(item,"definition").AsText()==(string)chosen[0]["id"]!));
            case "out-deck-context":
                var source=NativeCollections.Items(state,a[2].AsReference());var context=SkillStep("selection-context",new[]{Field(id,"config"),StateValue.Text("external"),StateValue.References(source),StateValue.Float32(0)})!.AsReference();Write(context,"maximum",StateValue.Int32(Math.Min(NativeCombatNumbers.TextToInt(a[1].AsText(),culture),source.Count)));Write(context,"externalCallback",a[3]);Write(context,"externalSource",a[2]);return StateValue.Reference(context);
            case "out-deck-result":return StateValue.Reference(NativeCollections.Create(state,Field(id,"selected").AsReferences()));
            case "is-new":return StateValue.Boolean(a[0].Kind==StateValueKind.Boolean?a[0].AsBoolean():a[0].AsInt32()!=0);
            case "moon-context":var isNew=a[1].Kind==StateValueKind.Boolean?a[1].AsBoolean():a[1].AsInt32()!=0;var previous=isNew?"buff_eclipsedmoon":"buff_newmoon";var self=Ref(id,"Self");var buff=self==0?0:Field(self,"buffs").AsReferences().FirstOrDefault(b=>Field(b,"BuffId").AsText()==previous);var level=buff==0?0:Int(buff,"level");return StateValue.Reference(AdventureObject("moon",new Dictionary<string,StateValue>{["previous"]=StateValue.Text(previous),["next"]=StateValue.Text(isNew?"buff_newmoon":"buff_eclipsedmoon"),["amount"]=StateValue.Text(unchecked(level+1).ToString(culture)),["power"]=StateValue.Boolean(isNew&&level!=0)}));
            case "end-game":AdventureTerminal(OutcomeKind.AdventureCleared,"native-script-EndTheGame",Ref(id,"config"));return null;
            default:throw new NotSupportedException(key);
        }
    }
    private IReadOnlyList<long> RandomAdventureDefinitions(string operation,string value)
    {
        var type=operation is "RandomrelicByRarity"?"Relic":operation=="Goodbless"?"Bless":"Card";var count=operation.EndsWith("ByRarity",StringComparison.Ordinal)?1:int.Parse(value,culture);IEnumerable<JObject> pool;
        pool=AcquisitionPool(type);if(type=="Card")pool=pool.Where(d=>!((string)d["fields"]!["Tag"]!).Contains("Curse"));if(operation.EndsWith("ByRarity",StringComparison.Ordinal))pool=pool.Where(d=>(string?)d["fields"]!["Rarity"]==value);if(operation=="Goodbless")pool=pool.Where(d=>(string?)d["fields"]!["Type"]=="正面"&&int.Parse((string)d["fields"]!["Weight"]!,culture)<=5);
        return NativeAcquisition.Draw(state,pool,"map",count,operation=="Goodbless"?"uniform":"rarity").Select(row=>AdventureObject("random-item",new Dictionary<string,StateValue>{["definition"]=StateValue.Text((string)row["id"]!),["entry"]=StateValue.Symbol(type=="Card"?NativeAdventureScriptPrograms.Prefix+"deliver-"+operation:type=="Relic"?NativeCombatExtensionPrograms.Prefix+"add-unarmed":NativeSkillEffectsPrograms.Prefix+"add-blessing")})).ToArray();
    }
}
