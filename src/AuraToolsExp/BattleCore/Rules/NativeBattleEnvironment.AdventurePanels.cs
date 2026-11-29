using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private int DestinyCost=>unchecked(Int(adventure,"destiny/baseCost")+Int(adventure,"role/BuyBlessCount")*(Int(adventure,"role/BuyBlessCount")>9?70:Int(adventure,"role/BuyBlessCount")>6?50:40));
    private StateValue? AdventurePanelStep(string key,IReadOnlyList<StateValue>a)
    {
        var input=a.Count>0&&a[0].Kind==StateValueKind.EntityReference?a[0].AsReference():0;
        switch(key)
        {
            case "shop-setup":
                Write(adventure,"shop/kind",a[0]);Write(adventure,"shop/refreshed",StateValue.Int32(0));Write(adventure,"shop/maximumRefresh",StateValue.Int32(GameInt("RefreshCount")));Write(adventure,"shop/refreshIncrease",StateValue.Int32(Math.Max(0,Int(adventure,"account/gain/flushmoneychange"))));Write(adventure,"shop/items",StateValue.References(Array.Empty<long>()));Write(adventure,"shop/pool",StateValue.References(Array.Empty<long>()));OpenShopObserver();AdventureStageSet("shop");return null;
            case "shop-select":return StateValue.References(SelectShopRows());
            case "shop-item-create":
                var type=Field(input,"kind").AsText();var pool=Field(adventure,"shop/pool").AsReferences().ToList();var item=pool.Count>0?pool[0]:AdventureObject("shop-item",new Dictionary<string,StateValue>{["canUpdate"]=StateValue.Boolean(false),["firstBuy"]=StateValue.Boolean(true)});if(pool.Count>0)pool.RemoveAt(0);Write(adventure,"shop/pool",StateValue.References(pool));
                var config=NewConfig(Field(input,"definition").AsText(),type,PersistentCardOwner,false);Write(item,"config",StateValue.Reference(config));Write(item,"kind",StateValue.Text(type));Write(item,"sold",StateValue.Boolean(false));Write(adventure,"shop/items",StateValue.References(Field(adventure,"shop/items").AsReferences().Concat(new[]{item})));return StateValue.Reference(item);
            case "shop-item-price":
                // A reused ShopItem already has canUpdate set, so Item.Init's virtual DataUpdate computes a price before ShopItem.Init computes it again.
                if(Bool(input,"canUpdate"))PriceShopItem(input);Write(input,"canUpdate",StateValue.Boolean(true));PriceShopItem(input);return null;
            case "shop-refresh-count":Write(adventure,"shop/refreshed",StateValue.Int32(unchecked(Int(adventure,"shop/refreshed")+1)));return null;
            case "destiny-buy-prepare":
                Write(adventure,"destiny/pendingPrice",StateValue.Int32(DestinyCost));Write(adventure,"role/BuyBlessCount",StateValue.Int32(unchecked(Int(adventure,"role/BuyBlessCount")+1)));RemoveFields(adventure,k=>k.StartsWith("reward/blessingCache/",StringComparison.Ordinal));Write(adventure,"reward/blessReturn",StateValue.Text("shop"));RequestBlessingEntropy();return StateValue.Reference(MakeMoneyList(Array.Empty<int>()));
            case "destiny-buy-finish":return null;
            case "bless-payment":var amount=state.Entities[adventure].Fields.TryGetValue("destiny/pendingPrice",out var price)?unchecked(-price.AsInt32()):0;RemoveFields(adventure,k=>k=="destiny/pendingPrice");return StateValue.Reference(MakeMoneyList(amount==0?Array.Empty<int>():new[]{amount}));
            case "enchant-attach":
                var card=OptionSubject(input);var ench=Ref(Ref(input,"target"),"config");var identity=Field(card,"vars/InstanceID").AsText();if(state.Entities[adventure].Fields.ContainsKey("role/enchantment/"+identity))throw new InvalidOperationException("Card was already enchanted.");Write(adventure,"role/enchantment/"+identity,StateValue.Reference(ench));Write(adventure,"role/enchantmentOrder",StateValue.References(Field(adventure,"role/enchantmentOrder").AsReferences().Concat(new[]{ench})));NativeCilPrimitives.Write(state,card,"Tag",StateValue.Text(Field(card,"vars/Tag").AsText()+","+Field(ench,"vars/Tag").AsText().Replace(" ","")));return StateValue.Reference(ench);
            case "enchant-price":return StateValue.Reference(MakeMoneyList(new[]{unchecked(-Int(Ref(input,"target"),"price"))}));
            case "enchant-finish":Write(Ref(input,"target"),"sold",StateValue.Boolean(true));AdventureStageSet("shop");return null;
            case "relic-move-remove":var relic=OptionSubject(input);var from=a[1].AsBoolean()?"unarmedRelics":"relics";var list=Field(adventure,from).AsReferences().ToList();if(!list.Remove(relic))throw new InvalidOperationException("Relic moved before the external decision.");ReplaceRoleRelics(from,list);return StateValue.Reference(relic);
            case "food-request":
                if(Bool(adventure,"rest/foodCreated"))return null;Write(adventure,"rest/foodCreated",StateValue.Boolean(true));var rows=AcquisitionPool("Food",false,false).ToArray();var request=NativeAdventureEntropy.Request(state,"PlayerManager.SelectFoods",rows.Length);Write(request,"rows",StateValue.Text(string.Join("|",rows.Select(d=>(string)d["hash"]!))));AdventureStageSet("generate-food");return null;
            case "food-generate":
                var entropy=Ref(adventure,"adventure/entropyReady");var text=Field(entropy,"rows").AsText();var foodRows=text.Length==0?Array.Empty<JObject>():text.Split('|').Select(hash=>definitions[hash]).ToArray();var order=foodRows.Select((row,index)=>(row,index,key:NativeAdventureEntropy.Next(state,entropy))).OrderBy(p=>p.key).ThenBy(p=>p.index);var budget=10;var foods=new List<long>();foreach(var entry in order){var rarity=int.Parse((string)entry.row["fields"]!["Rarity"]!,culture);if(rarity>budget)continue;foods.Add(NewConfig((string)entry.row["id"]!,"Food",adventure,false));budget-=rarity;if(budget<=0||foods.Count>=8)break;}Write(adventure,"rest/foods",StateValue.References(foods));Write(adventure,"adventure/entropyReady",StateValue.Reference(0));AdventureStageSet("rest");return null;
            case "food-revive":var dead=Bool(adventure,"role/isDead");if(dead)Write(adventure,"role/isDead",StateValue.Boolean(false));return StateValue.Boolean(dead);
            case "food-san":var hp=int.Parse((string)Definition(OptionSubject(input))["Hp"]!,culture);var san=Int(adventure,"role/san");return StateValue.Int32(unchecked(san+NativeCombatNumbers.UncheckedInt((double)(float)unchecked(hp*san)/100f)+5));
            case "food-max":return StateValue.Int32(unchecked(Int(adventure,"role/maxSan")+2*int.Parse((string)Definition(OptionSubject(input))["HPPercent"]!,culture)));
            case "food-consume":var remaining=Field(adventure,"rest/foods").AsReferences().ToList();remaining.Remove(OptionSubject(input));Write(adventure,"rest/foods",StateValue.References(remaining));return null;
            default:throw new NotSupportedException(key);
        }
    }
    private IReadOnlyList<long> SelectShopRows()
    {
        var kind=Field(adventure,"shop/kind").AsText();var pool=Field(adventure,"shop/pool").AsReferences().Concat(Field(adventure,"shop/items").AsReferences().Where(id=>!Bool(id,"sold"))).ToArray();Write(adventure,"shop/pool",StateValue.References(kind=="enchant"?Array.Empty<long>():pool));Write(adventure,"shop/items",StateValue.References(Array.Empty<long>()));
        var rows=new List<JObject>();if(kind=="shop")
        {var relics=AcquisitionPool("Relic").Where(d=>(string?)d["fields"]!["Rarity"]!="4"&&!state.Entities[adventure].Fields.ContainsKey("role/relicGets/"+(string)d["id"]!)).ToArray();rows.AddRange(NativeAcquisition.Draw(state,relics,"map",Math.Min(3,relics.Length),"rarity"));rows.AddRange(NativeAcquisition.Draw(state,AcquisitionPool("Card").Where(d=>(string?)d["fields"]!["Type"]!="诅咒"),"map",3,"rarity"));}
        else if(kind=="enchant")rows.AddRange(NativeAcquisition.Draw(state,AcquisitionPool("EnchTag"),"map",6,"rarity"));
        else if(kind=="destiny")
        {rows.AddRange(NativeAcquisition.Draw(state,AcquisitionPool("Bless").Where(d=>int.Parse((string)d["fields"]!["Rarity"]!,culture)<3&&(string?)d["id"]!="blessing_21"),"map",Int(adventure,"role/BuyBlessCount")+3,"rarity"));var advanced=AcquisitionPool("Bless").Where(d=>(string?)d["fields"]!["Rarity"]=="3").ToArray();if(advanced.Length>0)rows.AddRange(NativeAcquisition.Draw(state,advanced,"map",1,"rarity"));}
        else throw new NotSupportedException("Unknown ordinary shop.");
        return rows.Select(row=>AdventureObject("shop-definition",new Dictionary<string,StateValue>{["definition"]=StateValue.Text((string)row["id"]!),["kind"]=StateValue.Text((string)row["type"]!)})).ToArray();
    }
    private void PriceShopItem(long item)
    {
        var row=Definition(Ref(item,"config"));var type=Field(item,"kind").AsText();var rarityText=(string?)row["Rarity"];var rarity=string.IsNullOrEmpty(rarityText)?1:int.Parse(rarityText,culture);var factors=new[]{1f,1.3f,1.6f,3.5f,4.5f,6f,8f,10f};
        var basis=type=="Relic"?150:type=="Card"?50:type=="EnchTag"?80:type=="Bless"?(rarity==3?100:unchecked(20*int.Parse((string)row["Weight"]!,culture)-15)):0;
        var priced=NativeCombatNumbers.UncheckedInt((double)(float)basis*factors[rarity]);priced=NativeCombatNumbers.UncheckedInt((double)(float)unchecked(priced*GameInt("PriceMul"))/100f);priced=unchecked(priced+NativeDiceState.Roll(state,"map",-rarity*5,rarity*5));if(Bool(adventure,"role/InHighTide"))priced=unchecked(priced*6)/5;Write(item,"price",StateValue.Int32(priced));
    }
}
