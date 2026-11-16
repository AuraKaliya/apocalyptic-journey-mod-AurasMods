using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string,RulePrimitive>> AdventureStorageBindings=>new[]{"money-prepare","money-finish","move-prepare","move-finish","remove-relic"}.Select(key=>new KeyValuePair<string,RulePrimitive>("native.adventure-storage."+key,(s,a)=>new NativeBattleEnvironment(s,this).AdventureStorage(key,a)));
    private IReadOnlyList<long> Storage(string kind)=>Field(adventure,"account/storage/"+kind).AsReferences();
    private IReadOnlyList<long> StorageVisible(string kind)=>Storage(kind).Except(Field(adventure,"storage/out/"+kind).AsReferences()).Concat(Field(adventure,"storage/in/"+kind).AsReferences()).ToArray();
    private void StorageList(string path,IEnumerable<long> values)=>Write(adventure,path,StateValue.References(values));
    private void OfferStorage()
    {
        if(Int(adventure,"role/SafeBoxSaveMoneyCount")>0&&Int(adventure,"role/money")>=150)Offer("bank-deposit-money");if(Int(adventure,"role/SafeBoxGetMoneyCount")>0)Offer("bank-withdraw-money");
        var win=MapLevel>=(GameVar("HasSix")=="True"?32:30);
        foreach(var card in Cards(CardZoneKind.PermanentDeck).Concat(Cards(CardZoneKind.Reserve)).Distinct())
        {var fromStorage=Storage("cards").Contains(card);if(Field(card,"vars/Tag").AsText().Contains("Eternal")||MapLevel<2&&!fromStorage)continue;if(MapLevel>1&&(Int(adventure,"role/SafeBoxCardCount")>=3||!win&&Cards(CardZoneKind.PermanentDeck).Contains(card)&&Cards(CardZoneKind.PermanentDeck).Count<=Int(adventure,"role/CardBottomCount")))continue;Offer("bank-deposit-card",card);}
        foreach(var relic in Field(adventure,"relics").AsReferences().Concat(Field(adventure,"unarmedRelics").AsReferences()).Distinct())if(Int(adventure,"role/SafeBoxRelicCount")<3&&!Field(relic,"vars/Tag").AsText().Contains("Eternal"))Offer("bank-deposit-relic",relic);
        foreach(var card in StorageVisible("cards"))if(!Storage("cards").Contains(card)||!Bool(adventure,"role/GetCardInBack"))Offer("bank-withdraw-card",card);
        foreach(var relic in StorageVisible("relics"))if(!Storage("relics").Contains(relic)||!Bool(adventure,"role/GetRelic"))Offer("bank-withdraw-relic",relic);
    }
    private void ResetStoredConfig(long config)
    {
        var raw=state.Entities[config].Fields.TryGetValue("vars/RawData",out var data)?data:null;RemoveFields(config,key=>key.StartsWith("vars/",StringComparison.Ordinal));var identity=CilHeap.Next(state);NativeCilPrimitives.Write(state,config,"InstanceID",StateValue.Text("00000000-0000-4000-8000-"+identity.ToString("x12")));NativeCilPrimitives.Write(state,config,"Id",Field(config,"definitionId"));if(raw!=null)NativeCilPrimitives.Write(state,config,"RawData",raw);for(var i=1;i<=4;i++)NativeCilPrimitives.Write(state,config,"DesVal"+i,StateValue.Text(""));foreach(var name in new[]{"ThisCount","layersExperienced"})NativeCilPrimitives.Write(state,config,name,StateValue.Text("0"));if(Definition(config)["Tag"]!=null)NativeCilPrimitives.Write(state,config,"Tag",StateValue.Text((string)Definition(config)["Tag"]!));
    }
    private StateValue? AdventureStorage(string key,IReadOnlyList<StateValue>a)
    {
        var input=a[0].Kind==StateValueKind.EntityReference?a[0].AsReference():0;
        switch(key)
        {
            case "remove-relic":var removalKey=a[1].AsText();var items=Field(adventure,removalKey).AsReferences().ToList();var removed=items.Remove(input);if(removed)ReplaceRoleRelics(removalKey,items);return StateValue.Boolean(removed);
            case "money-prepare":
                var deposit=a[0].AsBoolean();var countKey=deposit?"role/SafeBoxSaveMoneyCount":"role/SafeBoxGetMoneyCount";if(Int(adventure,countKey)<=0||deposit&&Int(adventure,"role/money")<150)throw new InvalidOperationException("The native bank operation is no longer available.");Write(adventure,countKey,StateValue.Int32(Int(adventure,countKey)-1));var amount=deposit?Math.Min(100,Int(adventure,"role/money")/10):Math.Min(Math.Max(0,Int(adventure,"account/storageMoney")/10),200);var context=MakeMoneyList(new[]{deposit?-amount:amount/2});Write(context,"bankDelta",StateValue.Int32(deposit?amount:-amount));if(!deposit)Write(adventure,"account/storageMoney",StateValue.Int32(unchecked(Int(adventure,"account/storageMoney")-amount)));Write(context,"deposit",a[0]);return StateValue.Reference(context);
            case "money-finish":if(Bool(input,"deposit"))Write(adventure,"account/storageMoney",StateValue.Int32(unchecked(Int(adventure,"account/storageMoney")+Int(input,"bankDelta"))));return null;
            case "move-prepare":return StateValue.Reference(PrepareStorageMove(input,a[1].AsText()));
            case "move-finish":
                var config=Ref(input,"config");var kind=Field(input,"kind").AsText();if(Bool(input,"deposit"))ResetStoredConfig(config);else{StorageList("storage/out/"+kind,Field(adventure,"storage/out/"+kind).AsReferences().Concat(new[]{config}));var pending=Field(adventure,"storage/in/"+kind).AsReferences().ToList();pending.Remove(config);StorageList("storage/in/"+kind,pending);}return null;
            default:throw new NotSupportedException(key);
        }
    }
    private long PrepareStorageMove(long input,string operation)
    {
        var config=OptionSubject(input);var card=operation.EndsWith("card",StringComparison.Ordinal);var kind=card?"cards":"relics";var deposit=operation.StartsWith("deposit",StringComparison.Ordinal);var fromStorage=Storage(kind).Contains(config);var countKey=card?"role/SafeBoxCardCount":"role/SafeBoxRelicCount";var flag=card?"role/GetCardInBack":"role/GetRelic";var entry=NativeAdventurePrograms.Prefix+"empty";
        if(deposit)
        {
            var outItems=Field(adventure,"storage/out/"+kind).AsReferences().ToList();outItems.Remove(config);StorageList("storage/out/"+kind,outItems);if(!fromStorage)StorageList("storage/in/"+kind,Field(adventure,"storage/in/"+kind).AsReferences().Concat(new[]{config}));
            if(fromStorage&&(card||MapLevel<2)){Write(adventure,flag,StateValue.Boolean(false));Write(adventure,countKey,StateValue.Int32(Int(adventure,countKey)-1));}
            if(card){foreach(var zone in new[]{CardZoneKind.PermanentDeck,CardZoneKind.Reserve}){var list=Cards(zone);list.Remove(config);Zone(zone,list);}}
            else entry=NativeAdventurePrograms.Prefix+"storage-relic-removed";
            Write(adventure,countKey,StateValue.Int32(Int(adventure,countKey)+1));
        }
        else
        {
            if(!fromStorage)Write(adventure,countKey,StateValue.Int32(Int(adventure,countKey)-1));else{if(Bool(adventure,flag))return 0;Write(adventure,flag,StateValue.Boolean(true));}
            if(card){if(Cards(CardZoneKind.PermanentDeck).Count>=Int(adventure,"role/CardTopCount")){if(Cards(CardZoneKind.Reserve).Count>=Int(adventure,"role/MaxAlCardCount"))return 0;entry=NativeAdventurePrograms.Prefix+"card-reserve";}else entry=NativeAdventureScriptPrograms.Prefix+"add-card-data";}
            else entry=NativeAdventurePrograms.Prefix+(Field(adventure,"relics").AsReferences().Count<6?"relic-equipped":"relic-unarmed");
        }
        return AdventureObject("storage-transfer",new Dictionary<string,StateValue>{["config"]=StateValue.Reference(config),["kind"]=StateValue.Text(kind),["deposit"]=StateValue.Boolean(deposit),["entry"]=StateValue.Symbol(entry)});
    }
    private void CommitSafeBox()
    {
        foreach(var kind in new[]{"cards","relics"}){var items=Storage(kind).ToList();foreach(var item in Field(adventure,"storage/out/"+kind).AsReferences())items.Remove(item);items.AddRange(Field(adventure,"storage/in/"+kind).AsReferences());StorageList("account/storage/"+kind,items);StorageList("storage/out/"+kind,Array.Empty<long>());StorageList("storage/in/"+kind,Array.Empty<long>());}
    }
}
