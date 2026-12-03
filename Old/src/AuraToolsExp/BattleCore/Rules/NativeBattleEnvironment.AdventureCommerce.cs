using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private long AddReward(string kind,int amount=0,long config=0)
    {
        var id=AdventureObject("reward",new Dictionary<string,StateValue>{["kind"]=StateValue.Text(kind),["amount"]=StateValue.Int32(amount),["config"]=StateValue.Reference(config),["consumed"]=StateValue.Boolean(false)});
        Write(adventure,"reward/items",StateValue.References(Field(adventure,"reward/items").AsReferences().Concat(new[]{id})));return id;
    }
    private void AddRelicReward(bool high,List<long> initialized)
    {
        var all=AcquisitionPool("Relic",false,false).ToArray();var predicate=all.Where(d=>((string?)d["fields"]!["Rarity"]=="4")==high).ToArray();
        var rows=AcquisitionPool("Relic").Where(d=>((string?)d["fields"]!["Rarity"]=="4")==high&&!state.Entities[adventure].Fields.ContainsKey("role/relicGets/"+(string)d["id"]!)).ToArray();
        if(state.Entities[adventure].Fields.Keys.Count(k=>k.StartsWith("role/relicGets/",StringComparison.Ordinal))==all.Length)rows=predicate.Where(d=>!IsLocked(d)&&(string?)d["fields"]!["Rarity"]!="7").ToArray();
        var selected=NativeAcquisition.Draw(state,rows,"map",3,"rarity");if(selected.Count==0){AddReward("card");return;}
        var config=NewConfig((string)selected[0]["id"]!,"Relic",PersistentCardOwner,false);AddReward("take-relic",0,config);initialized.Add(config);
    }
    private IReadOnlyList<long> CreateBattleRewards()
    {
        Write(adventure,"reward/items",StateValue.References(Array.Empty<long>()));var initialized=new List<long>();var count=unchecked(2+Int(adventure,"role/Reward"));Write(adventure,"role/Reward",StateValue.Int32(0));
        AddReward("money",unchecked(Int(battle,"win/rewardMultiplier")*35+10+NativeDiceState.Roll(state,"map",-10,10)+GameInt("Difficulty")*2));var hasBless=false;var high=Bool(adventure,"role/InHighTide");
        for(var i=0;i<count;i++){var roll=NativeDiceState.Roll(state,"map",0,9);if(roll<7||hasBless||high)AddReward("card");else{hasBless=true;AddReward("bless");}}
        if(high){AddRelicReward(true,initialized);AddReward("bless");}
        var note=Field(battle,"enemy/levelNote").AsText();if(note=="精英"||(note is "boss" or "无名")&&!high)AddRelicReward(false,initialized);AdventureStageSet("rewards");return initialized;
    }
    private StateValue? AdventureCommerceStep(string key,IReadOnlyList<StateValue>a)
    {
        var input=a.Count>0&&a[0].Kind==StateValueKind.EntityReference?a[0].AsReference():0;
        switch(key)
        {
            case "rewards-create":return StateValue.References(CreateBattleRewards());
            case "reward-money-prepare":var money=OptionSubject(input);var context=MakeMoneyList(new[]{Int(money,"amount")});Write(context,"reward",StateValue.Reference(money));return StateValue.Reference(context);
            case "reward-money-finish":Write(Ref(input,"reward"),"consumed",StateValue.Boolean(true));return null;
            case "reward-card":
                Write(OptionSubject(input),"consumed",StateValue.Boolean(true));var cards=NativeAcquisition.Draw(state,AcquisitionPool("Card").Where(d=>(string?)d["fields"]!["Type"]!="诅咒"),"map",3,"rarity");if(cards.Count<3)throw new NativeRuleFaultException("Native card choice cannot index three candidates.",typeof(ArgumentOutOfRangeException).FullName!);
                Write(adventure,"reward/cards",StateValue.References(cards.Select(row=>NewConfig((string)row["id"]!,"Card",PersistentCardOwner,false))));AdventureStageSet("card-choice");return null;
            case "reward-take-card-prepare":if(Cards(CardZoneKind.Reserve).Count>=Int(adventure,"role/MaxAlCardCount"))return StateValue.Reference(0);return StateValue.Reference(AcquisitionContext(new[]{OptionSubject(input)},"card-reserve","rewards"));
            case "reward-skip-card":AdventureStageSet("rewards");return null;
            case "reward-take-relic-prepare":
                var reward=OptionSubject(input);if(Bool(reward,"consumed"))throw new InvalidOperationException("Relic reward was already claimed.");Write(reward,"consumed",StateValue.Boolean(true));return StateValue.Reference(AcquisitionContext(new[]{Ref(reward,"config")},Field(adventure,"relics").AsReferences().Count>6?"relic-unarmed":"relic-equipped","rewards"));
            case "reward-bless":Write(OptionSubject(input),"consumed",StateValue.Boolean(true));Write(adventure,"reward/blessReturn",StateValue.Text("rewards"));RequestBlessingEntropy();return null;
            case "reward-take-bless-prepare":return StateValue.Reference(AcquisitionContext(Field(OptionSubject(input),"configs").AsReferences(),"blessing-add",Field(adventure,"reward/blessReturn").AsText()));
            case "reward-close-prepare":
                var pending=Field(adventure,"reward/items").AsReferences().Where(id=>!Bool(id,"consumed")).ToArray();var skipped=pending.Count(id=>Field(id,"kind").AsText()=="card");if(skipped>0)Write(adventure,"achievement/cardRewardSkipped",StateValue.Boolean(true));
                var deltas=pending.Where(id=>Field(id,"kind").AsText()=="take-relic").Select(id=>unchecked(70*int.Parse((string)Definition(Ref(id,"config"))["Rarity"]!,culture))).ToList();deltas.Add(unchecked(pending.Where(id=>Field(id,"kind").AsText()=="money").Sum(id=>Int(id,"amount"))+skipped*10));return StateValue.Reference(MakeMoneyList(deltas));
            case "reward-close-finish":
                Write(adventure,"role/InHighTide",StateValue.Boolean(false));foreach(var rewardItem in Field(adventure,"reward/items").AsReferences())Write(rewardItem,"consumed",StateValue.Boolean(true));NativeCapturedRandom.UnityRange(state,0,100);AdventureStageSet("prepare-map");return null;
            case "shop-refresh-prepare":return StateValue.Reference(MakeMoneyList(new[]{unchecked(-(Int(adventure,"shop/refreshed")*Int(adventure,"shop/refreshIncrease")+20))}));
            case "shop-refresh-finish":return null;
            case "shop-buy-prepare":
                var item=OptionSubject(input);if(Bool(item,"sold")||Int(adventure,"role/money")<Int(item,"price"))return StateValue.Reference(0);var type=Field(item,"kind").AsText();if(type=="EnchTag"){Write(adventure,"shop/enchantItem",StateValue.Reference(item));AdventureStageSet("enchant-choice");return StateValue.Reference(0);}if(type=="Card"&&Cards(CardZoneKind.Reserve).Count>=Int(adventure,"role/MaxAlCardCount"))return StateValue.Reference(0);
                if(type=="Relic"&&Bool(item,"firstBuy")&&Field(adventure,"relics").AsReferences().Count>=6){Write(item,"firstBuy",StateValue.Boolean(false));Write(adventure,"shop/confirmItem",StateValue.Reference(item));AdventureStageSet("shop-confirm");return StateValue.Reference(0);}
                Write(item,"sold",StateValue.Boolean(true));return StateValue.Reference(AcquisitionContext(new[]{Ref(item,"config")},type=="Card"?"card-reserve":type=="Relic"?"relic-unarmed":"blessing-add","shop",unchecked(-Int(item,"price"))));
            case "sell-card-prepare":
                var card=OptionSubject(input);foreach(var zone in new[]{CardZoneKind.PermanentDeck,CardZoneKind.Reserve}){var list=Cards(zone);list.Remove(card);Zone(zone,list);}return StateValue.Reference(MakeMoneyList(new[]{unchecked(20*int.Parse((string?)Definition(card)["Rarity"]??"1",culture))}));
            case "sell-card-finish":return null;
            default:return AdventurePanelStep(key,a);
        }
    }
}
