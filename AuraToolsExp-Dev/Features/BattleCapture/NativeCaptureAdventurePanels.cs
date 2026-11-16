using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Data.Save;
using UnityEngine;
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
        if(reward!=null)
        {
            var records=new List<long>();var money=ReadField(reward,"Money");if(money is int count&&count!=0)records.Add(PanelRecord(reward,"money","reward",RewardFields("money",count)));
            var cardCount=(int)(ReadField(reward,"CardCount")??throw new NotSupportedException("Missing native reward count."));for(var i=0;i<cardCount;i++)records.Add(PanelRecord(reward,"card/"+i,"reward",RewardFields("card")));
            var relicIndex=0;foreach(var relic in Items(ReadField(reward,"RelicRewardList"),"rewards/relics"))records.Add(PanelRecord(reward,"relic/"+relicIndex++,"reward",RewardFields("take-relic",0,Data(relic,EntityKind.Relic,1))));
            var blessingCount=0;foreach(var button in reward.GetComponentsInChildren<Michsky.MUIP.ButtonManager>(true))
                if(button.gameObject.activeInHierarchy&&UiCallbacks(ReadField(button,"onClick")).Any(callback=>callback.Method.Module.Assembly==typeof(BattleRewardsUI).Assembly&&callback.Method.Name.Contains("RandomAddBless")))records.Add(PanelRecord(button,"bless","reward",RewardFields("bless",blessingCount++)));
            adventure["reward/items"]=StateValue.References(records);
        }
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
    private static Dictionary<string,StateValue> RewardFields(string kind,int amount=0,long config=0)=>new(){["kind"]=StateValue.Text(kind),["amount"]=StateValue.Int32(amount),["config"]=StateValue.Reference(config),["consumed"]=StateValue.Boolean(false)};
    private IEnumerable<Delegate> UiCallbacks(object? value,int depth=0)
    {
        if(value==null||depth>5)yield break;if(value is Delegate callback){foreach(var part in callback.GetInvocationList())yield return part;yield break;}
        if(value is IEnumerable sequence&&NativeFieldReader.IsFrameworkCollection(value)){foreach(var item in sequence)foreach(var nested in UiCallbacks(item,depth+1))yield return nested;yield break;}
        foreach(var name in new[]{"m_Calls","m_RuntimeCalls","m_ExecutingCalls","Delegate"})if(NativeFieldReader.TryRead(value,name,out var field)&&field!=null)foreach(var nested in UiCallbacks(field,depth+1))yield return nested;
    }
}
