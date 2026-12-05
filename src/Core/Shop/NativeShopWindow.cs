using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Shop;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;
using UObject = UnityEngine.Object;

namespace Aura.Core.Shop
{
    internal sealed class NativeShopWindow : IShopWindow
    {
        internal readonly ShopUI Ui;
        private readonly NativeShopAccount account;
        private readonly Dictionary<int,DataConfig> retiring = new Dictionary<int,DataConfig>();
        private readonly HashSet<object> selectors = new HashSet<object>();
        private DeckUI? selectorWindow;
        private Michsky.MUIP.ModalWindowManager? warehouseWindow;
        private static readonly FieldInfo FirstBuy = typeof(ShopItem).GetField("firstBuy", BindingFlags.Static|BindingFlags.NonPublic)!;
        private static readonly FieldInfo Increasing = typeof(DestinyTreeUI).GetField("Increasing", BindingFlags.Instance|BindingFlags.NonPublic)!;
        private static readonly FieldInfo Advanced = typeof(BlessingChoiceGenerator).GetField("advancedBlessings", BindingFlags.Instance|BindingFlags.NonPublic)!;
        private static readonly MethodInfo NormalOptions = typeof(BlessingChoiceGenerator).GetMethod("GenerateThreeOptions", BindingFlags.Instance|BindingFlags.NonPublic)!;
        private static readonly MethodInfo HighOptions = typeof(BlessingChoiceGenerator).GetMethod("GenerateHighOptions", BindingFlags.Instance|BindingFlags.NonPublic)!;
        internal NativeShopWindow(ShopUI ui,NativeShopAccount account){Ui=ui;this.account=account;}
        public string Name => Ui.GetType().Name;
        public bool Active => Ui != null && Ui.gameObject.activeInHierarchy && account.Player == GameRuntimeData.Instance?.PlayerId &&
            NativeShopAccount.Current()?.Adventure == account.Adventure;
        public IShopAccount Account => account;
        public int Refreshes => Ui.flushedCount;
        public int RefreshLimit => Ui.maxFlushedCount;
        public int RefreshCost => 20 + Ui.flushedCount * Ui.flushmoneychange;
        internal void BeforeRebuild()
        {
            // Enchantment uses delayed Destroy. Old rows coexist in the Transform for the rest of this frame.
            if (!(Ui is CardEnchUI) || Ui.ShopTran == null) return;
            retiring.Clear();
            foreach(var item in Ui.ShopTran.GetComponentsInChildren<ShopItem>(false))
                if(item.shop == Ui && item.dataConfig != null)retiring[item.GetInstanceID()] = item.dataConfig;
        }
        internal void Close()=>DismissPrompt();
        public void DismissPrompt()
        {
            foreach(var selector in selectors)EventCenter.Instance.RemoveEventListener("SelectCardEnd",selector);
            selectors.Clear();
            var selectorUi=selectorWindow;selectorWindow=null;
            if(selectorUi!=null&&selectorUi.isActiveAndEnabled)selectorUi.Close();
            var modal=warehouseWindow;warehouseWindow=null;
            if(modal!=null&&modal.isOn)modal.Close();
        }
        private static ShopItemKind? Kind(string type)=>type switch
        {"Card"=>ShopItemKind.Card,"Relic"=>ShopItemKind.Relic,"EnchTag"=>ShopItemKind.Enchantment,
            "Bless"=>ShopItemKind.Blessing,"RandomBlessing"=>ShopItemKind.RandomBlessing,_=>(ShopItemKind?)null};
        private static DataType TypeFor(ShopItemKind kind)=>kind switch
        {ShopItemKind.Card=>DataType.Card,ShopItemKind.Relic=>DataType.Relic,ShopItemKind.Blessing=>DataType.Bless,
            ShopItemKind.Enchantment=>DataType.EnchTag,_=>throw new InvalidOperationException("No native definition type.")};
        internal static string DataTitle(IDataConfig data) => data.data.TryGetValue("Name",out string name) ? name : data.data["Id"];
        private static string Key(UnityEngine.Component item, ShopItemKind kind,string instance)=>kind+"/"+item.GetInstanceID()+"/"+instance;
        public IReadOnlyList<ShopLine> Lines()
        {
            var lines=new List<ShopLine>();
            if(Ui.ShopTran!=null)
                foreach(var item in Ui.ShopTran.GetComponentsInChildren<ShopItem>(false))
                {
                    var kind=Kind(item.ItemType);
                    if(item.shop!=Ui || !kind.HasValue || item.gameObject==Ui.ItemPrefab ||
                        (retiring.TryGetValue(item.GetInstanceID(),out var old)&&ReferenceEquals(old,item.dataConfig)))continue;
                    bool random=kind==ShopItemKind.RandomBlessing;
                    if(!random && (item.dataConfig==null||string.IsNullOrEmpty(item.dataConfig.InstanceID)))continue;
                    string instance=random?"random":item.dataConfig!.InstanceID;
                    string definition=random?"RandomBlessing":item.dataConfig!.data["Id"];
                    string title=random?"随机祝福":string.IsNullOrEmpty(item.itemName)?DataTitle(item.dataConfig!):item.itemName;
                    lines.Add(new ShopLine(Key(item,kind.Value,instance),definition,instance,title,kind.Value,item.itemPrice,item));
                }
            if(Ui.SellCardPrefab!=null && Ui.SellCardPrefab.transform.parent!=null)
                foreach(var sell in Ui.SellCardPrefab.transform.parent.GetComponentsInChildren<SellItem>(false))
                {
                    if(sell.gameObject==Ui.SellCardPrefab||sell.shop!=Ui||sell.dataConfig==null)continue;
                    var card=sell.dataConfig;
                    if(!RoleTable.Instance.cardList.Contains(card)&&!RoleTable.Instance.UnCardList.Contains(card))continue;
                    int rarity=card.data.TryGetValue("Rarity",out var value)&&int.TryParse(value,out int parsed)?parsed:1;
                    lines.Add(new ShopLine(Key(sell,ShopItemKind.SellCard,card.InstanceID),card.data["Id"],card.InstanceID,
                        sell.itemName??DataTitle(card),ShopItemKind.SellCard,(int)(20*rarity*RoleTable.Instance.MoneyCal),sell));
                }
            return lines;
        }
        public Result<Unit> CheckChanges(IReadOnlyList<ShelfChange> changes)
        {
            foreach(var change in changes)
            {
                var c=change.Change;
                if(change.Target?.Kind==ShopItemKind.SellCard||c.Index< -1)
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"The sale inventory is owned by the player's native card zones.");
                if(c.Change!=ShopChangeKind.Insert&&c.Change!=ShopChangeKind.Replace)continue;
                if(c.Kind==ShopItemKind.SellCard || (c.Kind==ShopItemKind.Enchantment&&!(Ui is CardEnchUI)) ||
                    (c.Kind==ShopItemKind.RandomBlessing&&!(Ui is DestinyTreeUI)))
                    return Result<Unit>.Failure(CoreErrorCode.UnsupportedBoundary,"This native shop cannot display or settle that item type.");
                if(c.Kind!=ShopItemKind.RandomBlessing &&
                    (string.IsNullOrWhiteSpace(c.DefinitionId)||!GameConfigManager.Instance.DataConfigCache.ContainsKey(c.DefinitionId)||
                     GameConfigManager.Instance.GetTypeById(c.DefinitionId)!=TypeFor(c.Kind)))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Unresolved native shop definition: "+c.DefinitionId);
            }
            return Result<Unit>.Success(Unit.Value);
        }
        private static void Paint(ShopItem item,int price){item.itemPrice=price;item.UpdateItem();}
        public void ApplyChanges(IReadOnlyList<ShelfChange> changes)
        {
            // Materialize every new instance before retiring or editing any existing stock.
            var pending=new Dictionary<ShelfChange,ShopItem>();
            try
            {
                foreach(var entry in changes.Where(c=>c.Change.Change==ShopChangeKind.Insert||c.Change.Change==ShopChangeKind.Replace))
                {
                    var c=entry.Change;
                    var go=UObject.Instantiate(Ui.ItemPrefab,Ui.ShopTran);
                    var item=go.GetComponent<ShopItem>()??go.AddComponent<ShopItem>();pending.Add(entry,item);
                    item.shop=Ui;item.ItemType=c.Kind==ShopItemKind.RandomBlessing?"RandomBlessing":TypeFor(c.Kind).ToString();
                    if(c.Kind==ShopItemKind.RandomBlessing){item.Init();Paint(item,c.Price??((DestinyTreeUI)Ui).Cost);}
                    else {item.Init(new DataConfig(c.DefinitionId,TypeFor(c.Kind)));if(c.Price.HasValue)Paint(item,c.Price.Value);}
                }
            }
            catch {foreach(var item in pending.Values){item.gameObject.SetActive(false);UObject.Destroy(item.gameObject);}throw;}
            foreach(var entry in changes)
            {
                var c=entry.Change;var previous=entry.Target?.Subject as ShopItem;
                int index=c.Index<0?(previous==null?Ui.ShopTran.childCount:previous.transform.GetSiblingIndex()):
                    Math.Min(c.Index+(Ui.ItemPrefab.transform.parent==Ui.ShopTran?1:0),Ui.ShopTran.childCount);
                if(c.Change==ShopChangeKind.Remove||c.Change==ShopChangeKind.Replace){previous!.gameObject.SetActive(false);UObject.Destroy(previous.gameObject);}
                if(pending.TryGetValue(entry,out var inserted)){inserted.transform.SetSiblingIndex(index);inserted.gameObject.SetActive(true);}
                if(c.Change==ShopChangeKind.SetPrice)Paint(previous!,c.Price!.Value);
                if(c.Change==ShopChangeKind.Move)previous!.transform.SetSiblingIndex(index);
            }
        }
        public bool NeedsRelicConfirmation(ShopLine line)=>RoleTable.Instance.relicList.Count>=6&&(bool)FirstBuy.GetValue(null);
        public void AskRelic(Action confirm,Action cancel)
        {
            FirstBuy.SetValue(null,false);
            warehouseWindow=UIManager.Instance.ShowModalWindow("Tips","You have reached the maximum number of relics. If you purchase more, they will be automatically stored in the warehouse. Do you want to buy it?".Localize("ShopUI"),
                ()=>confirm(),0f,()=>cancel());
        }
        public NativeTrade Trade(ShopLine line,int price)
        {
            var role=RoleTable.Instance;
            if(line.Subject is SellItem sell)
            {
                var card=sell.dataConfig;
                bool owned=role.cardList.Contains(card)||role.UnCardList.Contains(card);
                if(!owned)return new NativeTrade(false,"The card is no longer owned.");
                sell.TrySell();
                bool sold=!role.cardList.Contains(card)&&!role.UnCardList.Contains(card);
                return sold?new NativeTrade(true,"",line.Instance):new NativeTrade(false,"The original sale rule retained this card.");
            }
            var row=(ShopItem)line.Subject;var data=row.dataConfig;
            bool Owns()=>line.Kind switch{ShopItemKind.Card=>role.UnCardList.Contains(data),ShopItemKind.Relic=>role.WithoutArmedRelicList.Contains(data),
                ShopItemKind.Blessing=>role.blessingConfigs.Contains(data),_=>false};
            if(Owns())return new NativeTrade(false,"The native item instance is already owned.");
            int previous=row.itemPrice;
            int observed=account.Money, lastDebit=0;
            void MoneyChanged(object sender,PropertyChangedEventArgs args)
            {
                if(args.PropertyName!="Money")return;
                int current=account.Money;lastDebit=observed-current;observed=current;
            }
            var wallet=(INotifyPropertyChanged)role;
            row.itemPrice=price;
            wallet.PropertyChanged+=MoneyChanged;
            try {row.TryBuy();}
            finally{wallet.PropertyChanged-=MoneyChanged;if(row!=null)row.itemPrice=previous;}
            // OwnScript on a blessing can give gold before TryBuy performs its final debit.
            return Owns()?new NativeTrade(true,"",line.Instance).WithSettlement(price==0?0:lastDebit):
                new NativeTrade(false,"The original shop capacity or delivery rule rejected this item.");
        }
        private static List<IDataConfig> Cards()
        {
            var role=RoleTable.Instance;
            return role.cardList.Cast<IDataConfig>().Concat(role.UnCardList).Where(c=>!role.enchasedDict.ContainsKey(c.InstanceID)).ToList();
        }
        public IReadOnlyList<ShopOption> EnchantTargets(ShopLine line)=>Cards().Select(c=>new ShopOption(c.InstanceID,DataTitle(c),new[]{c.data["Id"]})).ToArray();
        public void AskEnchantment(ShopLine line,Action<string> select,Action cancel)
        {
            var cards=Cards();if(cards.Count==0){cancel();return;}
            selectorWindow=UIManager.Instance.ShowUI<DeckUI>("DeckUI");
            var selected=new List<IDataConfig>();selectorWindow.CreateDeckMenuForSelect(1,selected,cards);
            var owner=new object();selectors.Add(owner);
            EventCenter.Instance.AddEventListener("SelectCardEnd",()=>{
                EventCenter.Instance.RemoveEventListener("SelectCardEnd",owner);selectors.Remove(owner);
                if(selected.Count==1)select(selected[0].InstanceID);else cancel();
            },owner);
        }
        public NativeTrade Enchant(ShopLine line,string target,int price)
        {
            var card=Cards().SingleOrDefault(c=>c.InstanceID==target);
            if(card==null)return new NativeTrade(false,"The target has left the eligible card zones.");
            var row=(ShopItem)line.Subject;var data=row.dataConfig;var role=RoleTable.Instance;
            string tag=data.Vars["Tag"].Replace(" ","");string old=card.Vars["Tag"];
            role.enchasedDict.Add(card.InstanceID,data);card.Vars["Tag"]=old+","+tag;
            data.scriptExecutor.RunScript("LoadScript");
            if(Ui.SellCardPrefab!=null)foreach(var item in Ui.SellCardPrefab.transform.parent.GetComponentsInChildren<SellItem>())item.CheckEnch();
            int beforeDebit=account.Money;account.Charge(price);UObject.Destroy(row.gameObject);
            return new NativeTrade(true,"",data.InstanceID).WithSettlement(beforeDebit-account.Money);
        }
        public void Refresh()=>Ui.Flushed();
        public ShopBundle[] DrawBlessings()
        {
            var generator=new BlessingChoiceGenerator();
            if(RoleTable.Instance.InHighTide&&((ICollection)Advanced.GetValue(generator)).Count<3)return Array.Empty<ShopBundle>();
            var method=RoleTable.Instance.InHighTide?HighOptions:NormalOptions;
            var result=(List<Tuple<List<DataConfig>,List<DataConfig>>>)method.Invoke(generator,null);
            return result.Select((bundle,index)=>{
                var assets=bundle.Item1.Concat(bundle.Item2).ToArray();
                return new ShopBundle{Id="option/"+index,Title=string.Join(" + ",assets.Select(DataTitle)),
                    Assets=assets.Select(a=>new ShopAsset{Definition=a.data["Id"],Instance=a.InstanceID,
                        Variables=new SortedDictionary<string,string>(a.Vars,StringComparer.Ordinal)}).ToArray()};
            }).Where(o=>o.Assets.Length>0).ToArray();
        }
        public void RepaintRandom()
        {
            if(!(Ui is DestinyTreeUI tree))return;
            Increasing.SetValue(tree,account.Purchases>9?70:account.Purchases>6?50:40);
            foreach(var row in Lines().Where(l=>l.Kind==ShopItemKind.RandomBlessing))Paint((ShopItem)row.Subject,tree.Cost);
        }
    }
}
