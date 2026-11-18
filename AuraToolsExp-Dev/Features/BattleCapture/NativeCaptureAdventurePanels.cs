using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Data.Save;
using UnityEngine;
using Witch;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;
internal sealed partial class NativeCapturePass
{
    private T? ActivePanel<T>()where T:MonoBehaviour=>UnityEngine.Object.FindObjectsByType<T>(FindObjectsSortMode.None).SingleOrDefault(x=>x.gameObject.activeInHierarchy);
    private long PanelRecord(object owner,string key,string type,Dictionary<string,StateValue> fields)
    {var id=identities.GetPart(owner,key);entities[id]=new StateEntity(id,EntityKind.StateBlock,"aura:adventure-"+type+"/v1",1,StateLifetime.Adventure,fields);return id;}
    private void CaptureAdventurePanels(object role)
    {
        var reward=UnityEngine.Object.FindObjectsByType<BattleRewardsUI>(FindObjectsSortMode.None).SingleOrDefault();var shop=ActivePanel<ShopUI>();var choice=ActivePanel<CardChoiceUI>();var story=ActivePanel<EventUI>();var map=ActivePanel<MapSelectUI>();var rest=ActivePanel<BreaksUI>();var exit=ActivePanel<GameExitUI>();
        var inBattle=battle.TryGetValue("ui/present",out var fight)&&fight.AsBoolean();var stage=inBattle?"battle":choice!=null?"card-choice":shop!=null?"shop":story!=null?"event":reward!=null&&reward.gameObject.activeInHierarchy?"rewards":rest!=null?"rest":map!=null?(adventure["map/normal/_level"].AsInt32()%6==0&&adventure["map/normal/_level"].AsInt32()<30?"map-layout":"map-ready"):"prepare-map";
        adventure[NativeAdventureContract.Stage]=StateValue.Text(stage);adventure[NativeAdventureContract.Options]=StateValue.References(Array.Empty<long>());adventure["adventure/captureVersion"]=StateValue.Int32(1);adventure["event/config"]=StateValue.Reference(0);
        if(reward!=null)adventure["reward/items"]=StateValue.References(CaptureRewardItems(reward));
        if(choice!=null)
        {
            var cards=new List<long>();foreach(var name in new[]{"Item1","Item2","Item3"})if(ReadField(choice,name) is GameObject view&&view.GetComponent<CardChoiceItem>() is CardChoiceItem item&&ReadField(item,"dataConfig") is DataConfig card)cards.Add(Data(card,EntityKind.Card,1));
            if(cards.Count!=3)Gap("incomplete-card-reward","CardChoiceUI","Three actual card identities were not captured.");adventure["reward/cards"]=StateValue.References(cards);
        }
        if(shop!=null)
        {
            adventure["shop/view"]=StateValue.Reference(CaptureShop(shop));var pooled=new List<long>();var objectPool=ReadField(typeof(Singleton<ObjectPool>),"Instance");var nativePool=objectPool==null?null:ReadField(objectPool,"Pool")as IDictionary;var prefab=ReadField(shop,"ItemPrefab");
            if(nativePool!=null&&prefab!=null&&nativePool.Contains(prefab))foreach(var value in Items(nativePool[prefab],"shop/pool"))if(value is GameObject pooledObject&&pooledObject!=null){var component=pooledObject.GetComponent<ShopItem>();var poolFields=new Dictionary<string,StateValue>{["canUpdate"]=StateValue.Boolean(component!=null&&ReadField(component,"canUpdate")is true),["firstBuy"]=StateValue.Boolean(component==null||ReadField(component,"firstBuy")is true)};pooled.Add(PanelRecord(pooledObject,"shop","shop-item",poolFields));}adventure["shop/pool"]=StateValue.References(pooled);
            PutScalar(adventure,"shop/refreshed",ReadField(shop,"flushedCount"));PutScalar(adventure,"shop/maximumRefresh",ReadField(shop,"maxFlushedCount"));PutScalar(adventure,"shop/refreshIncrease",ReadField(shop,"flushmoneychange"));adventure["shop/kind"]=StateValue.Text(shop is CardEnchUI?"enchant":shop is DestinyTreeUI?"destiny":"shop");
            var rows=new List<long>();foreach(var item in shop.GetComponentsInChildren<ShopItem>(false))
            {
                var config=ReadField(item,"dataConfig");if(config==null)continue;var fields=new Dictionary<string,StateValue>{["config"]=StateValue.Reference(Data(config,EntityKind.StateBlock,1)),["kind"]=StateValue.Text((string)ReadField(item,"ItemType")!),["sold"]=StateValue.Boolean(false)};PutScalar(fields,"price",ReadField(item,"itemPrice"));PutScalar(fields,"firstBuy",ReadField(item,"firstBuy"));PutScalar(fields,"canUpdate",ReadField(item,"canUpdate"));rows.Add(PanelRecord(item,"shop","shop-item",fields));
            }
            adventure["shop/items"]=StateValue.References(rows);if(shop is DestinyTreeUI){PutScalar(adventure,"destiny/baseCost",ReadField(shop,"InitCost"));PutScalar(adventure,"destiny/increase",ReadField(shop,"Increasing"));}
        }
        var blessingButtons=UnityEngine.Object.FindObjectsByType<Michsky.MUIP.ButtonManager>(FindObjectsSortMode.None).Where(button=>button.gameObject.activeInHierarchy).SelectMany(button=>UiCallbacks(ReadField(button,"onClick")).Select(callback=>(button,callback))).Where(pair=>pair.callback.Method.Module.Assembly==typeof(BlessingChoiceGenerator).Assembly&&pair.callback.Method.DeclaringType?.FullName?.StartsWith("Witch.UI.Window.BlessingChoiceGenerator+",StringComparison.Ordinal)==true).ToArray();
        foreach(var pair in blessingButtons)
        {
            if(ClosureField(pair.callback.Target,"choices",0) is not List<Tuple<List<DataConfig>,List<DataConfig>>> groups||ClosureField(pair.callback.Target,"canGet",0) is not true)continue;
            var options=new List<long>();for(var i=0;i<groups.Count;i++)options.Add(PanelRecord(pair.callback.Target!,"bless/"+i,"bless-choice",new Dictionary<string,StateValue>{["configs"]=StateValue.References(groups[i].Item1.Concat(groups[i].Item2).Select(config=>Data(config,EntityKind.Blessing,1)))}));adventure["reward/blessingOptions"]=StateValue.References(options);adventure["reward/blessReturn"]=StateValue.Text(shop!=null?"shop":"rewards");adventure[NativeAdventureContract.Stage]=StateValue.Text("bless-choice");break;
        }
        if(story!=null)
        {
            var config=ReadField(story,"dataConfig")??throw new NotSupportedException("Native event has no configuration.");adventure["event/config"]=StateValue.Reference(Data(config,EntityKind.StateBlock,1));PutScalar(adventure,"event/closed",ReadField(story,"hasClosed"));adventure["event/chosen"]=StateValue.Text("");var choices=new List<long>();var ordinal=0;
            foreach(var row in Items(ReadField(story,"choiceList"),"event/choices"))
            {
                var index=(string)row.GetType().GetProperty("Item1")!.GetValue(row,null)!;var available=(string)row.GetType().GetProperty("Item2")!.GetValue(row,null)!;var button=story.transform.Find("Windows/Map0/Content/Selector/option"+(++ordinal))?.GetComponent<Michsky.MUIP.ButtonManager>();
                var disabled=available=="2"||button!=null&&!UiCallbacks(ReadField(button,"onClick")).Any();choices.Add(PanelRecord(story,"option/"+index,"event-choice",new Dictionary<string,StateValue>{["phase"]=StateValue.Text(index+"Script"),["disabled"]=StateValue.Boolean(disabled)}));
            }
            adventure["event/options"]=StateValue.References(choices);
        }
        if(map!=null)
        {
            var current=ReadField(ReadField(ReadField(typeof(GameSaveManager),"NowSave")!,"mapTree")!,"currentNode");var nodes=new List<long>();var seen=new HashSet<object>();while(current!=null&&seen.Add(current)){nodes.Add(MapNode(current));var children=ReadField(current,"childrens")as Array;current=children?.Length>0?children.GetValue(0):null;}
            adventure["map/layout"]=StateValue.References(nodes);PutScalar(adventure,"map/layoutVisualCount",map.transform.Find("Map/NodeContent")?.childCount);
            var perSegment=8-int.Parse(adventure[NativeDifficultyPrograms.GameVarPrefix+"ExDeleteDes"].AsText(),System.Globalization.CultureInfo.CurrentCulture);adventure["map/available"]=StateValue.References(adventure["map/selected"].AsReferences().Skip(perSegment*(adventure["map/normal/_level"].AsInt32()/6)).Take(perSegment));
            var content=map.transform.Find("Map/NodeContent");for(var i=0;i<nodes.Count&&content!=null&&i<content.childCount;i++){var item=content.GetChild(i).GetComponentInChildren<MapItem>();if(item!=null&&ReadField(item,"node") is object selectedNode)entities[nodes[i]]=entities[nodes[i]].WithField("placedFrom",StateValue.Reference(MapNode(selectedNode)));var fixedSlot=i==0||i==nodes.Count-1||i>=6-(2+int.Parse(adventure[NativeDifficultyPrograms.GameVarPrefix+"ExLockDes"].AsText(),System.Globalization.CultureInfo.CurrentCulture));entities[nodes[i]]=entities[nodes[i]].WithField("fixed",StateValue.Boolean(fixedSlot));}
        }
        if(exit!=null){var loss=ReadField(typeof(GameExitUI),"loss")is true;var terminal=PanelRecord(exit,"terminal","terminal",new Dictionary<string,StateValue>{["outcome"]=StateValue.Symbol(loss?OutcomeKind.AdventureDefeated.ToString():OutcomeKind.AdventureCleared.ToString()),["cause"]=StateValue.Text("observed-native-GameExitUI"),["source"]=StateValue.Reference(1),["level"]=adventure["map/normal/_level"]});adventure["adventure/terminal"]=StateValue.Reference(terminal);}
    }
    private IReadOnlyList<long> CaptureRewardItems(BattleRewardsUI reward)
    {
        var list = ReadField(reward, "itemList") as Transform ?? throw new NotSupportedException("Missing native reward item list.");
        var template = ReadField(reward, "item1");
        var pendingMoney = (int)(ReadField(reward, "Money") ?? throw new NotSupportedException("Missing native money reward total."));
        var pendingCards = (int)(ReadField(reward, "CardCount") ?? throw new NotSupportedException("Missing native card reward count."));
        var pendingRelics = Items(ReadField(reward, "RelicRewardList"), "rewards/relics").ToArray();
        var records = new List<long>();
        var relics = new List<object>();
        var money = 0;
        var cards = 0;
        foreach (var item in list.GetComponentsInChildren<PointUse>(true).Where(item =>
                     item.gameObject.activeSelf && !ReferenceEquals(item.gameObject, template)))
        {
            var button = item.GetComponent<Michsky.MUIP.ButtonManager>();
            var claim = UiCallbacks(ReadField(button, "onClick")).SingleOrDefault(callback =>
                callback.Method.DeclaringType?.DeclaringType == typeof(BattleRewardsUI));
            if (claim?.Target == null || !ReferenceEquals(ReadField(claim.Target, "obj"), item.gameObject))
                throw new NotSupportedException("The native reward view does not own its reviewed claim callback.");
            Dictionary<string, StateValue> fields;
            switch (claim.Method.Name)
            {
                case "<SetMoney>b__0":
                    var amount = (int)(ReadField(claim.Target, "count") ?? throw new NotSupportedException("Missing native money reward amount."));
                    money = unchecked(money + amount);
                    fields = RewardFields("money", amount);
                    break;
                case "<RandomSetCard>b__0":
                    cards++;
                    fields = RewardFields("card");
                    break;
                case "<RandomSetRelic>b__0":
                    var relic = ReadField(claim.Target, "dataConfig") ?? throw new NotSupportedException("Missing native relic reward configuration.");
                    relics.Add(relic);
                    fields = RewardFields("take-relic", 0, Data(relic, EntityKind.Relic, 1));
                    break;
                case "<RandomAddBless>b__0":
                    fields = RewardFields("bless");
                    break;
                default:
                    throw new NotSupportedException("Unbound native reward claim: " + claim.Method.Name);
            }
            records.Add(PanelRecord(item, "item", "reward", fields));
        }
        if (money != pendingMoney || cards != pendingCards || !relics.SequenceEqual(pendingRelics))
            throw new NotSupportedException("Wait for the in-flight reward view to finish before capturing.");
        return records;
    }
    private static Dictionary<string,StateValue> RewardFields(string kind,int amount=0,long config=0)=>new(){["kind"]=StateValue.Text(kind),["amount"]=StateValue.Int32(amount),["config"]=StateValue.Reference(config),["consumed"]=StateValue.Boolean(false)};
    private IEnumerable<Delegate> UiCallbacks(object? value,int depth=0)
    {
        if(value==null||depth>5)yield break;if(value is Delegate callback){foreach(var part in callback.GetInvocationList())yield return part;yield break;}
        if(value is IEnumerable sequence&&NativeFieldReader.IsFrameworkCollection(value)){foreach(var item in sequence)foreach(var nested in UiCallbacks(item,depth+1))yield return nested;yield break;}
        foreach(var name in new[]{"m_Calls","m_RuntimeCalls","m_ExecutingCalls","Delegate"})if(NativeFieldReader.TryRead(value,name,out var field)&&field!=null)foreach(var nested in UiCallbacks(field,depth+1))yield return nested;
    }
}
