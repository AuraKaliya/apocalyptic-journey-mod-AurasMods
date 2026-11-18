using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private static readonly string[] AdventureOperations={"claim-input","entry","input-complete","offer","progress-entry","settlement","map-prepare","map-place","map-remove","map-next","map-load","map-load-argument","map-next-finish","map-exit","rewards-create","reward-card","reward-bless","reward-skip-card","reward-money-prepare","reward-money-finish","reward-close-prepare","reward-close-finish","reward-take-card-prepare","reward-take-relic-prepare","reward-take-bless-prepare","shop-buy-prepare","sell-card-prepare","sell-card-finish","money-items","acquire-items","acquire-program","acquire-finish","card-reserve","blessing-add","relic-add","relic-followup","equip-card","unequip-card","event-create","event-choices","event-option","event-entry","event-entry-finish","event-continue-id","event-end","event-lock","event-announced","event-map","event-subtip","start-battle","rest-open","close-panel","event-request","load-context","bless-generate","building-open","shop-refresh-prepare","shop-refresh-finish","shop-setup","shop-select","shop-item-create","shop-item-price","shop-refresh-count","destiny-buy-prepare","destiny-buy-finish","bless-payment","enchant-attach","enchant-price","enchant-finish","relic-move-remove","food-request","food-generate","food-revive","food-san","food-max","food-consume"};
    private IEnumerable<KeyValuePair<string,RulePrimitive>> AdventureBindings=>AdventureOperations.Select(key=>new KeyValuePair<string,RulePrimitive>("native.adventure."+key,(s,a)=>new NativeBattleEnvironment(s,this).AdventureStep(key,a)));
    public NativeActionSession StartAdventure(BattleSnapshot source,string entry,long input)
    {
        if(entry!="choose"&&entry!="progress"&&entry!="battle-settlement")throw new ArgumentException("Unknown adventure driver entry.");
        return StartAdventureProgram(source, entry, StateValue.Reference(input));
    }
    internal NativeActionSession StartObservedEncounter(BattleSnapshot source, string definition)
    {
        if (!definitions.Values.Any(row => (string?)row["type"] == "Level" && (string?)row["id"] == definition))
            throw new ArgumentException("An observed encounter must name a frozen native level.", nameof(definition));
        return StartAdventureProgram(source, "request-fight", StateValue.Text(definition));
    }
    private NativeActionSession StartAdventureProgram(BattleSnapshot source, string entry, StateValue input)
    {
        var role=source.Entities.Single(e=>e.Kind==EntityKind.Adventure);if(!role.Fields.TryGetValue(NativeAdventureContract.Admitted,out var admitted)||!admitted.AsBoolean())throw new NotSupportedException("The ordinary adventure is not admitted.");
        return new NativeActionSession(this,EventRuleMachine.StartProgram(source,CapturedEventRegistry.ReadAll(source.Fork()),programSet,NativeAdventurePrograms.Prefix+entry,role.Id,new[]{input},AllBindings),DecisionBoundary.AdventureTransition,true);
    }
    internal BattleSnapshot AdmitAdventureChoices(BattleSnapshot source)
    {
        var branch=source.Fork();var environment=new NativeBattleEnvironment(branch,this);environment.AdventureOffer();branch.Boundary=NativeAdventureContract.Boundary(branch);return branch.Build();
    }
    private long PersistentCardOwner=>player==0?adventure:player;
    private string AdventureStage=>Field(adventure,NativeAdventureContract.Stage).AsText();
    private void AdventureStageSet(string stage){Write(adventure,NativeAdventureContract.Stage,StateValue.Text(stage));Write(adventure,NativeAdventureContract.Options,StateValue.References(Array.Empty<long>()));}
    private long AdventureObject(string kind,IReadOnlyDictionary<string,StateValue> fields)
    {var id=CilHeap.Next(state);state.Entities[id]=new StateEntity(id,EntityKind.StateBlock,"aura:adventure-"+kind+"/v1",adventure,StateLifetime.Adventure,fields);return id;}
    private void Offer(string operation,long subject=0,long target=0,IReadOnlyDictionary<string,StateValue>? extra=null)
    {
        if(!NativeAdventureContract.Operations.Contains(operation))throw new NotSupportedException("External operation has no declared contract: "+operation);
        var fields=extra?.ToDictionary(p=>p.Key,p=>p.Value)??new Dictionary<string,StateValue>();fields["operation"]=StateValue.Text(operation);fields["subject"]=StateValue.Reference(subject);fields["target"]=StateValue.Reference(target);fields["consumed"]=StateValue.Boolean(false);fields["stage"]=StateValue.Text(AdventureStage);
        var id=CilHeap.Next(state);state.Entities[id]=new StateEntity(id,EntityKind.StateBlock,NativeAdventureContract.Option,adventure,StateLifetime.Continuation,fields);Write(adventure,NativeAdventureContract.Options,StateValue.References(Field(adventure,NativeAdventureContract.Options).AsReferences().Concat(new[]{id})));
    }
    private IEnumerable<JObject> AcquisitionPool(string type,bool packs=true,bool locked=true)
        =>NativeAcquisition.Pool(definitions.Values,type,new HashSet<string>(RoleSequence("account/enabledPacks"),StringComparer.OrdinalIgnoreCase),new HashSet<string>(RoleSequence("account/unlocks"),StringComparer.Ordinal),Int(battle,"network/connectionCount"),packs,locked);
    private string GameVar(string name)=>state.Entities[adventure].Fields.TryGetValue(NativeDifficultyPrograms.GameVarPrefix+name,out var value)?value.AsText():"0";
    private int GameInt(string name)=>NativeCombatNumbers.TextToInt(GameVar(name),culture);
    private void SetGameVar(string name,string value)=>Write(adventure,NativeDifficultyPrograms.GameVarPrefix+name,StateValue.Text(value));
    private long OptionSubject(long option)=>Ref(option,"subject");
    private long MakeMoneyList(IEnumerable<int> deltas)=>AdventureObject("money",new Dictionary<string,StateValue>{["items"]=StateValue.References(deltas.Select(delta=>AdventureObject("money-delta",new Dictionary<string,StateValue>{["delta"]=StateValue.Int32(delta)})))});
    private long AcquisitionContext(IEnumerable<long> configs,string route,string resume,int delta=0)
    {var context=MakeMoneyList(delta==0?Array.Empty<int>():new[]{delta});Write(context,"configs",StateValue.References(configs));Write(context,"route",StateValue.Text(route));Write(context,"resume",StateValue.Text(resume));return context;}
    private void RecordCardAcquisition(long config)
    {
        var id=Field(config,"definitionId").AsText();Write(adventure,"account/items/Card/"+id,StateValue.Boolean(true));
        if(!state.Entities[adventure].Fields.ContainsKey("role/GetCard/"+id)){Write(adventure,"role/GetCard/"+id,StateValue.Text((string)Definition(config)["Name"]!));var key="role/GetCardReward/"+(string)Definition(config)["Rarity"]!;Write(adventure,key,StateValue.Int32(unchecked(Int(adventure,key)+1)));}
    }
    private void AdventureOffer()
    {
        Write(adventure,NativeAdventureContract.Options,StateValue.References(Array.Empty<long>()));
        if(state.Entities[adventure].Fields.ContainsKey("adventure/terminal")||state.Entities[adventure].Fields.TryGetValue("adventure/entropyRequest",out var entropy)&&entropy.AsReference()!=0)return;
        switch(AdventureStage)
        {
            case "rewards":
                foreach(var reward in Field(adventure,"reward/items").AsReferences().Where(id=>!Bool(id,"consumed")))Offer("reward-"+Field(reward,"kind").AsText(),reward);
                Offer("reward-close");break;
            case "card-choice":foreach(var card in Field(adventure,"reward/cards").AsReferences())if(Cards(CardZoneKind.Reserve).Count<Int(adventure,"role/MaxAlCardCount"))Offer("reward-take-card",card);Offer("reward-skip-card");break;
            case "bless-choice":foreach(var option in Field(adventure,"reward/blessingOptions").AsReferences())Offer("reward-take-bless",option);break;
            case "shop":
                if(Field(adventure,"shop/kind").AsText()=="destiny"&&Int(adventure,"role/money")>=DestinyCost)Offer("destiny-buy");
                foreach(var item in Field(adventure,"shop/items").AsReferences().Where(id=>!Bool(id,"sold")))if(Int(adventure,"role/money")>=Int(item,"price"))Offer("shop-buy",item);
                if(Int(adventure,"shop/refreshed")<Int(adventure,"shop/maximumRefresh")&&Int(adventure,"role/money")>=unchecked(Int(adventure,"shop/refreshed")*Int(adventure,"shop/refreshIncrease")+20))Offer("shop-refresh");
                foreach(var card in Cards(CardZoneKind.PermanentDeck).Concat(Cards(CardZoneKind.Reserve)).Distinct())if(!Field(card,"vars/Tag").AsText().Contains("Eternal")&&(!Cards(CardZoneKind.PermanentDeck).Contains(card)||Cards(CardZoneKind.PermanentDeck).Count>Int(adventure,"role/CardBottomCount")))Offer("sell-card",card);
                Offer("close-panel");break;
            case "shop-confirm":Offer("shop-buy",Ref(adventure,"shop/confirmItem"));Offer("close-panel");break;
            case "event":
                if(Bool(adventure,"event/closed"))Offer("event-exit");else foreach(var index in Field(adventure,"event/options").AsReferences())if(!Bool(index,"disabled"))Offer("event-choose",Ref(adventure,"event/config"),0,new Dictionary<string,StateValue>{["phase"]=Field(index,"phase")});break;
            case "map-layout":OfferMapPlacements();break;
            case "map-ready":Offer("map-load",Ref(adventure,"map/current"));break;
            case "enchant-choice":foreach(var card in Cards(CardZoneKind.PermanentDeck).Concat(Cards(CardZoneKind.Reserve)))if(!state.Entities[adventure].Fields.ContainsKey("role/enchantment/"+Field(card,"vars/InstanceID").AsText()))Offer("enchant-apply",card,Ref(adventure,"shop/enchantItem"));Offer("close-panel");break;
            case "rest":OfferStorage();foreach(var food in Field(adventure,"rest/foods").AsReferences())Offer("eat-food",food);Offer("close-panel");Offer("map-exit");break;
        }
        if(AdventureStage is "rewards" or "card-choice" or "shop" or "rest")
        {
            foreach(var card in Cards(CardZoneKind.Reserve).Distinct())if(Cards(CardZoneKind.PermanentDeck).Count<Int(adventure,"role/CardTopCount"))Offer("equip-card",card);
            foreach(var card in Cards(CardZoneKind.PermanentDeck).Distinct())if(Cards(CardZoneKind.PermanentDeck).Count>Int(adventure,"role/CardBottomCount")&&Cards(CardZoneKind.Reserve).Count<Int(adventure,"role/MaxAlCardCount"))Offer("unequip-card",card);
            foreach(var relic in Field(adventure,"unarmedRelics").AsReferences())if(Field(adventure,"relics").AsReferences().Count<6)Offer("equip-relic",relic);
            foreach(var relic in Field(adventure,"relics").AsReferences())Offer("unequip-relic",relic);
        }
    }
    private StateValue? AdventureStep(string key,IReadOnlyList<StateValue>a)
    {
        var input=a.Count>0&&a[0].Kind==StateValueKind.EntityReference?a[0].AsReference():0;
        switch(key)
        {
            case "claim-input":var receipt=state.Entities[input];if(receipt.Definition!=NativeAdventureContract.Receipt||Bool(input,"applied"))throw new InvalidOperationException("External input was already applied.");var option=Ref(input,"option");if(Field(option,"stage").AsText()!=AdventureStage||Bool(option,"consumed"))throw new InvalidOperationException("External input is stale.");Write(option,"consumed",StateValue.Boolean(true));return StateValue.Reference(option);
            case "entry":var entry=NativeAdventurePrograms.Prefix+a[0].AsText();if(!programs.ContainsKey(entry))throw new NotSupportedException("Unbound external choice: "+entry);return StateValue.Symbol(entry);
            case "input-complete":Write(input,"applied",StateValue.Boolean(true));return null;
            case "offer":AdventureOffer();return null;
            case "progress-entry":
                if(state.Entities[adventure].Fields.TryGetValue("adventure/entropyRequest",out var entropyRequest)&&entropyRequest.AsReference()!=0)throw new InvalidOperationException("Provide the requested independent randomness before progressing.");
                if(Field(adventure,NativeAdventureContract.Options).AsReferences().Count>0||NativeCoroutineState.HasBlockingWork(state))throw new InvalidOperationException("An external choice or continuation must finish first.");
                if(AdventureStage is "battle-request" or "prepare-battle")return StateValue.Symbol(NativeBattleEntryPrograms.Prefix+(AdventureStage=="battle-request"?"prepare":"initialize"));
                return StateValue.Symbol(NativeAdventurePrograms.Prefix+(AdventureStage=="prepare-map"?"map-prepare":AdventureStage=="prepare-shop"?"shop-open":AdventureStage=="prepare-rest"?"rest-open":AdventureStage=="prepare-event"?"event-dispatch":AdventureStage=="generate-bless"?"bless-generate":AdventureStage=="generate-food"?"food-generate":"empty"));
            case "settlement":return StateValue.Boolean(AdventureSettle());
            case "money-items":return Field(input,"items");
            case "acquire-items":return Field(input,"configs");
            case "acquire-program":return StateValue.Symbol(NativeAdventurePrograms.Prefix+Field(input,"route").AsText());
            case "acquire-finish":AdventureStageSet(Field(input,"resume").AsText());return null;
            case "card-reserve":Zone(CardZoneKind.Reserve,Cards(CardZoneKind.Reserve).Concat(new[]{input}));RecordCardAcquisition(input);return null;
            case "blessing-add":ReplaceRoleRelics("blessings",Field(adventure,"blessings").AsReferences().Concat(new[]{input}));Write(adventure,"account/items/Bless/"+Field(input,"definitionId").AsText(),StateValue.Boolean(true));if(Bool(battle,"fight/present")&&Field(battle,"fight/fightType").AsInt64()!=0&&player!=0)Write(Ref(input,"executor"),"Self",StateValue.Reference(player));return null;
            case "relic-add":var equipped=a[1].AsBoolean();ReplaceRoleRelics(equipped?"relics":"unarmedRelics",Field(adventure,equipped?"relics":"unarmedRelics").AsReferences().Concat(new[]{input}));Write(adventure,"role/relicGets/"+Field(input,"definitionId").AsText(),StateValue.Boolean(true));return StateValue.Boolean(!state.Entities[adventure].Fields.ContainsKey("role/relicOwnSc/"+Field(input,"vars/InstanceID").AsText()));
            case "relic-followup":
                var armed=a[1].AsBoolean();var context=armed?Reward("overflow-context",new[]{a[0]})!.AsReference():ExtensionStep("equip-allowed",new[]{a[0]})!.AsBoolean()?RewardContext(new Dictionary<string,StateValue>{["config"]=a[0]},1):0;
                if(context!=0)Write(context,"entry",StateValue.Symbol(armed?NativeRewardPrograms.Prefix+"overflow":NativeCombatExtensionPrograms.Prefix+"auto-equip"));return StateValue.Reference(context);
            case "equip-card":case "unequip-card":
                var card=OptionSubject(input);var from=key=="equip-card"?CardZoneKind.Reserve:CardZoneKind.PermanentDeck;var to=key=="equip-card"?CardZoneKind.PermanentDeck:CardZoneKind.Reserve;var source=Cards(from);if(!source.Remove(card))throw new InvalidOperationException("The card instance moved.");Zone(from,source);Zone(to,Cards(to).Concat(new[]{card}));return null;
            default:return AdventureDomainStep(key,a);
        }
    }
    private bool AdventureSettle()
    {
        if(!state.Entities[battle].Fields.TryGetValue("flow/terminal",out var terminal)||NativeCoroutineState.HasBlockingWork(state)||NativeCommandQueue.Read(state).Count!=0)throw new InvalidOperationException("The battle has not reached its authoritative settlement boundary.");
        var stamp="adventure/settled/"+state.Execution.BattleId+"/"+(state.Entities[adventure].Fields.TryGetValue("adventure/battleOrdinal",out var ordinal)?ordinal.AsInt32():0);if(state.Entities[adventure].Fields.ContainsKey(stamp))throw new InvalidOperationException("This battle settlement was already consumed.");Write(adventure,stamp,StateValue.Boolean(true));
        if(terminal.AsText()=="BattleEscaped"){AdventureStageSet("prepare-map");return false;}
        if(terminal.AsText()=="BattleLost"){AdventureTerminal(OutcomeKind.AdventureDefeated,"native-battle-loss",battle);return false;}if(terminal.AsText()!="BattleWon")throw new NotSupportedException("Unknown battle outcome.");
        AdventureStageSet("rewards");return true;
    }
    private void AdventureTerminal(OutcomeKind kind,string cause,long source)
    {
        if(kind!=OutcomeKind.AdventureCleared&&kind!=OutcomeKind.AdventureDefeated&&kind!=OutcomeKind.Interrupted)throw new ArgumentException("A battle victory is not an adventure terminal.");
        var proof=AdventureObject("terminal",new Dictionary<string,StateValue>{["outcome"]=StateValue.Symbol(kind.ToString()),["cause"]=StateValue.Text(cause),["source"]=StateValue.Reference(source),["level"]=Field(adventure,"map/normal/_level"),["hasSix"]=StateValue.Text(GameVar("HasSix")),["endBoss"]=StateValue.Text(GameVar("EndBoss")),["nativeRules"]=StateValue.Text(state.Rules.UniverseHash)});
        Write(adventure,"adventure/terminal",StateValue.Reference(proof));AdventureStageSet("terminal");
    }
}
