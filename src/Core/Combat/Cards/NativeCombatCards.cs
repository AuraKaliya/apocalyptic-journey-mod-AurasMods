#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Data.Save;
using Witch.Core;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Combat.Cards
{
    internal sealed partial class NativeCombatCards:ICombatCardHost,IDrawBatchHost
    {
        private static readonly FieldInfo Selected=typeof(AttackCardItem).GetField("hitEnemy",BindingFlags.Instance|BindingFlags.NonPublic)!;
        private static readonly Func<StatusManager,bool> AllowedTarget=(Func<StatusManager,bool>)typeof(AttackCardItem)
            .GetMethod("IsSelectableTarget",BindingFlags.Static|BindingFlags.NonPublic)!.CreateDelegate(typeof(Func<StatusManager,bool>));
        private static readonly Action<UnityEngine.Transform,string> DisplayCost=(Action<UnityEngine.Transform,string>)typeof(ICard)
            .GetMethod("SetCardCostVisual",BindingFlags.Static|BindingFlags.NonPublic)!.CreateDelegate(typeof(Action<UnityEngine.Transform,string>));
        internal static void PaintCost(UnityEngine.Transform face,string cost)=>DisplayCost(face,cost);
        private readonly CombatCardService world;
        private readonly Dictionary<string,DataConfig> known=new Dictionary<string,DataConfig>(StringComparer.Ordinal);
        private readonly Dictionary<DataConfig,string> identities=new Dictionary<DataConfig,string>();
        private readonly Dictionary<UnityEngine.GameObject,string> bindings=new Dictionary<UnityEngine.GameObject,string>();
        private readonly Dictionary<string,string> adventureIds=new Dictionary<string,string>(StringComparer.Ordinal);
        internal bool DrawingHand=>FightUI.InIEn||creating.Count!=0||UI?.createCardQueue.Count>0;
        private readonly HashSet<DataConfig> creating=new HashSet<DataConfig>();
        private int turn;
        internal int NativeTurnNumber => turn;
        private int managed;
        internal NativeCombatCards(CombatCardService world)=>this.world=world;
        internal string? PhysicalSource(IScriptExecutor script)
        {
            var a=Active();
            if(a?.Play!=null&&ReferenceEquals(a.Item?.scriptExecutor,script))return a.Play.Cost.InstanceId;
            var matching=FightUI.cardItemList.Where(i=>i!=null&&ReferenceEquals(i.scriptExecutor,script)).ToArray();
            return matching.Length==1?ControlId(matching[0]):null;
        }
        private static FightUI? UI=>UIManager.Instance==null?null:UIManager.Instance.GetUI<FightUI>("FightUI");
        private static string Definition(DataConfig data)=>data.data.TryGetValue("Id",out var id)?id:"";
        private string Identity(DataConfig data)
        {
            if(identities.TryGetValue(data,out var id))return id;
            id=data.InstanceID;
            // Some script-created instances carry no persistent ID, or explicitly copy the original's ID.
            // A battle alias discriminates the two controls without rewriting a persistent adventure asset.
            if(string.IsNullOrEmpty(id) || known.TryGetValue(id,out var other) && !ReferenceEquals(other,data))id="battle-"+Guid.NewGuid().ToString("N");
            identities[data]=id;known[id]=data;return id;
        }
        internal DataConfig? OriginalPhysicalCard(string physical)=>known.TryGetValue(physical,out var data)?data:null;
        internal void RegisterIssuedOriginal(DataConfig data,string physical)
        {
            if(known.ContainsKey(physical)||identities.ContainsKey(data))throw new InvalidOperationException("The issued physical card is already bound.");
            identities.Add(data,physical);
            known.Add(physical,data);
        }
        internal bool IsIssuedOriginal(DataConfig issued,string physical,DataConfig played)=>
            identities.TryGetValue(issued,out var origin)&&origin==physical&&known.TryGetValue(physical,out var live)&&ReferenceEquals(live,played)&&
            (ReferenceEquals(issued,played)||identities.TryGetValue(played,out var rebound)&&rebound==physical);
        internal string? KnownControl(CardItem item)=>item!=null && item.dataConfig!=null &&
            (FightUI.cardItemList.Contains(item) || FightUI.WaitCard.Contains(item))?ControlId(item):null;
        private string ControlId(CardItem item)
        {
            var data=item.dataConfig;
            if(!bindings.TryGetValue(item.gameObject,out var id))
            {
                id=queuedIds.TryGetValue(data,out var queued)?queued:Identity(data);
                if(bindings.Any(x=>x.Value==id && x.Key!=null && x.Key!=item.gameObject &&
                    (FightUI.cardItemList.Any(c=>c!=null && c.gameObject==x.Key) || FightUI.WaitCard.Any(c=>c!=null && c.gameObject==x.Key))))
                    id="battle-"+Guid.NewGuid().ToString("N");
                bindings[item.gameObject]=id;
                if(RoleTable.Instance?.cardList.Any(d=>ReferenceEquals(d,data) || !string.IsNullOrEmpty(data.InstanceID) && d.InstanceID==data.InstanceID)==true)
                    adventureIds[id]=data.InstanceID;
            }
            known[id]=data;return id;
        }
        internal DataConfig? PermanentSource(RoleTable role,string physical)
        {
            if(!known.TryGetValue(physical,out var data)||data.InstanceID!=physical)return null;
            var originals=role.cardList.Concat(role.UnCardList).Where(c=>c!=null&&c.InstanceID==physical).Take(2).ToArray();
            if(originals.Length!=1)return null;
            return ReferenceEquals(originals[0],data)||adventureIds.TryGetValue(physical,out var id)&&id==physical&&Definition(data)==Definition(originals[0])?originals[0]:null;
        }
        private CardItem? ControlById(string id)=>FightUI.cardItemList.FirstOrDefault(c=>c!=null && c.dataConfig!=null && ControlId(c)==id);
        private static int Int(IDictionary<string,string> vars,string field)=>vars.TryGetValue(field,out var s)&&int.TryParse(s,out var v)?v:0;
        private static bool LegalTarget(CommonCardItem item,StatusManager target)
        {
            if(!SelectableUnit(target))return false;
            if(target.InstanceId==item.status?.InstanceId && (!item.Vars.TryGetValue("CanSelf",out var self) || self=="False"))return false;
            if(target.fatherObject is Enemy && item.Vars.TryGetValue("CanEnemy",out var enemy) && enemy=="False")return false;
            return true;
        }
        internal static bool SelectableUnit(StatusManager target) => target != null && AllowedTarget(target);
        public CardBoard Read(OwnerRef player)
        {
            var fm=FightManager.Instance;var fp=FightPlayer.Instance;var ui=UI;var deck=FightCardManager.Instance;
            if(fm==null || fp==null || fp.Status==null || ui==null || deck==null)throw new InvalidOperationException("The local combat hand is unavailable.");
            ObservePiles();ObserveRoster();
            var save=GameSaveManager.GetNowSave();
            var board=new CardBoard{Energy=fp.CurPowerCount,Capacity=ui.CardTopCount,Turn=turn.ToString(CultureInfo.InvariantCulture),
                Save=save==null || string.IsNullOrEmpty(save.Name) || string.IsNullOrEmpty(save.CreatedTime)?"":AtomicFileStore.Key(save.Name+"\n"+save.CreatedTime),
                Playable=fm.fightType==FightType.Player && world.SettlementPending?.Invoke()!=true && CardItem.canUse && fp.Status.state!=IStatusManager.State.NoAction && fp.Status.state!=IStatusManager.State.Dead};
            var seen=new Dictionary<string,CardRecord>(StringComparer.Ordinal);
            var origins=new Dictionary<string,object?>(StringComparer.Ordinal);
            if(RoleTable.Instance?.cardList is {} equipped)
                foreach(var card in equipped)
                    if(card!=null && !string.IsNullOrEmpty(card.InstanceID))
                        origins[card.InstanceID]=origins.ContainsKey(card.InstanceID)?null:card;
            void Add(DataConfig? data,CardZone zone,int index,CardItem? item=null,string? physical=null)
            {
                if(data==null)return;string id=physical??(item!=null?ControlId(item):Identity(data));if(seen.ContainsKey(id))return;
                if(!string.IsNullOrEmpty(data.InstanceID) && origins.TryGetValue(data.InstanceID,out var original) &&
                    ReferenceEquals(original,data))provenOrigins[id]=data.InstanceID;
                IEnumerable<string> tags=item!=null?item.Tags:deck.CardTags.TryGetValue(data,out var active)?active:Array.Empty<string>();
                if(item==null&&world.CareerPhysicalTags!=null)tags=tags.Concat(world.CareerPhysicalTags(id)).Distinct(StringComparer.Ordinal);
                if(item==null&&world.ProjectModeTags!=null)tags=world.ProjectModeTags(id,tags);
                if(item==null && hasProperties)tags=MergeTags(id,new HashSet<string>(tags,StringComparer.Ordinal));
                var multiple=fp.Status.dynamicVariables.TryGetValue("CardCost",out var cost)?cost:1f;
                bool usable=(!data.Vars.TryGetValue("Usable",out var u)||u!="0") && !tags.Contains("Unusable") &&
                    (item==null || item is CommonCardItem && !item.hasUse && item.status!=null && item.status.state!=IStatusManager.State.Dead && item.status.state!=IStatusManager.State.NoAction);
                if(usable&&zone==CardZone.Hand&&item is CommonCardItem carry)usable=Aura.Core.Companions.NativeCompanions.CarryCardAllowed(carry);
                var record=new CardRecord{Id=id,NativeInstance=data.InstanceID,Definition=Definition(data),AdventureId=adventureIds.TryGetValue(id,out var lineage)?lineage:
                    !string.IsNullOrEmpty(data.InstanceID) && origins.ContainsKey(data.InstanceID)?data.InstanceID:"",
                    Zone=zone,Position=index,Tags=tags.OrderBy(t=>t,StringComparer.Ordinal).ToArray(),Usable=usable,
                    Baseline=(int)(Int(data.data,"Expend")*multiple),Extra=Int(data.Vars,"TotalExCost")+Int(data.Vars,"ExCost")+Int(data.Vars,"OnceExCost"),
                    NeedsTarget=item is AttackCardItem,Targets=item is AttackCardItem attack?fm.statuses.Values.Where(t=>LegalTarget(attack,t)).Select(t=>t.InstanceId)
                        .Distinct().OrderBy(x=>x,StringComparer.Ordinal).ToArray():Array.Empty<string>()};
                seen.Add(id,record);(zone==CardZone.BetweenZones?board.BetweenZones:board.Cards).Add(record);
            }
            int i=0;foreach(var c in FightUI.cardItemList)if(c!=null)Add(c.dataConfig,CardZone.Hand,i++,c);
            i=0;foreach(var c in FightUI.WaitCard)if(c!=null)Add(c.dataConfig,CardZone.Resolving,i++,c);
            i=0;foreach(var c in creating)Add(c,CardZone.QueuedHand,i++,physical:Incoming(c));foreach(var c in ui.createCardQueue)Add(c,CardZone.QueuedHand,i++,physical:Incoming(c));
            i=0;foreach(var c in deck.cardList){Add(c,CardZone.DrawPile,i,physical:PileId(CardZone.DrawPile,i));i++;}
            i=0;foreach(var c in deck.usedCardList){Add(c,CardZone.Discard,i,physical:PileId(CardZone.Discard,i));i++;}
            i=0;foreach(var c in deck.nascentList)Add(c,CardZone.Preemptive,i++);
            i=0;foreach(var c in removedInstances)Add(c.Value,CardZone.Removed,i++,physical:c.Key);
            BindRoster(board,seen,(data,id)=>Add(data,CardZone.BetweenZones,-1,physical:id));
            return board;
        }
        public bool CanGenerate(string id)=>!string.IsNullOrWhiteSpace(id) && Singleton<GameConfigManager>.Instance.GetTable(DataType.Card)?.GetOneById(id)!=null;
        internal void BurnPileCard(string physical,string owner)
        {
            if(!known.TryGetValue(physical,out var original))throw new InvalidOperationException("The original physical card is unavailable.");
            Move(physical,CardZone.Removed,PilePosition.Top);
            EventCenter.Instance.EventTrigger("BurnCard"+owner,new BurnData(original,owner));
        }
        public string? TopDraw(bool reshuffle)
        {
            var d=FightCardManager.Instance;var ui=UI;
            if(reshuffle && (d.cardList.Count==0 || d.cardList.Count<(ui?.ShouldCard??0)) && d.usedCardList.Count!=0)d.RandomIndex();
            ObservePiles();return d.cardList.Count==0?null:PileId(CardZone.DrawPile,d.cardList.Count-1);
        }
        public string Generate(string definition)
        {if(!CanGenerate(definition))throw new InvalidOperationException("Missing card "+definition);return Identity(new DataConfig(definition,DataType.Card));}
        private static CardItem? Control(DataConfig data)=>FightUI.cardItemList.FirstOrDefault(c=>c!=null&&ReferenceEquals(c.dataConfig,data));
        private void Controlled(Action action){managed++;try{action();}finally{managed--;}}
        public void Queue(string instance)
        {
            var data=known[instance];Controlled(()=>{DetachPhysical(instance,data);Receive(instance,data);removedInstances.Remove(instance);
                var binding=DistinctBinding(instance,data);queuedIds[binding]=instance;UI!.CreateCardItem(binding);
                if(FightCardManager.Instance.cardList.Contains(binding)&&!UI.createCardQueue.Contains(binding))
                    world.ReceivedInPile(instance,Definition(binding));});
        }
        // FightUI.CreateCardItem(int) wraps the batch in three event windows. The managed
        // path keeps those windows while reserving physical identities and reporting each line.
        public void DrawBatch(OwnerRef owner,int count,Action consume)
        {
            var ui=UI;
            void CheckOwner()
            {
                if(ui==null || UI!=ui || !IsLocalBattle(owner))
                    throw new InvalidOperationException("抽牌期间原生战斗主体发生变化。");
            }
            CheckOwner();
            for(int i=0;i<count;i++)
            {
                Singleton<EventCenter>.Instance.EventTrigger("ICreateCardItem"+owner.Id);
                CheckOwner();
            }
            Singleton<EventCenter>.Instance.EventTrigger("CreateCardItem"+owner.Id);
            CheckOwner();
            consume();
            CheckOwner();
            Singleton<EventCenter>.Instance.EventTrigger("EndCreateCardItem"+owner.Id);
            if(ui!=null)ui.transform.SetAsFirstSibling();
        }
        public void NativeFull(HandEntryRequest req,string? id)
        {
            // Capacity includes in-flight construction. A second numeric draw could fire listeners
            // and consume a different card. The data overload can silently drop a shared reference.
            if(req.Kind!=HandEntryKind.Draw)Move(id!,CardZone.DrawPile,PilePosition.Top);
            UIManager.Instance.ShowTip("手牌满了");
            if(req.Kind==HandEntryKind.Draw)Singleton<NarrationManager>.Instance.Play(21);
        }
        public void Move(string instance,CardZone destination,PilePosition pos)
        {
            var data=known[instance];var item=ControlById(instance);var deck=FightCardManager.Instance;
            DetachPhysical(instance,data);removedInstances.Remove(instance);
            if(item!=null && destination==CardZone.Discard)
            {
                item.InternalThrow();
                int target=discardSlots.FindIndex(slot=>slot.Id==instance);
                if(target<0)throw new InvalidOperationException("The selected physical card did not reach discard after the native drop.");
                if(pos==PilePosition.Bottom && target>0)deck.usedCardList.Move(target,0);
                return;
            }
            if(item!=null)
            {
                FightUI.cardItemList.Remove(item);FightUI.WaitCard.Remove(item);
                if(destination==CardZone.DrawPile)item.EffectOfThrowCard("Canvas/FightUI/Left/Card");
                else UnityEngine.Object.Destroy(item.gameObject);
                UI!.UpdateCardItemPos();
            }
            if(destination==CardZone.Removed)
            {
                Receive(instance,data);removedInstances[instance]=data;
                int slot=roster.FindIndex(s=>s.Id==instance);
                if(slot>=0){deck.FightcardList.RemoveAt(slot);roster.RemoveAt(slot);}
                return;
            }
            var pile=destination==CardZone.DrawPile?deck.cardList:deck.usedCardList;
            WithSupply(instance,()=>{if(pos==PilePosition.Top)pile.Add(data);else pile.Insert(0,data);});
        }
        public void Transform(string instance,string definition)
        {
            var original=known[instance];var item=ControlById(instance)??throw new InvalidOperationException("The original hand binding disappeared.");
            var replacement=new DataConfig(definition,DataType.Card);replacement.Vars["InstanceID"]=original.InstanceID;
            var deck=FightCardManager.Instance;var rebound=item.TransformToConfiguredType(replacement);
            if(rebound==null || !ReferenceEquals(rebound.dataConfig,replacement))throw new InvalidOperationException("The native type rebind failed.");
            identities[replacement]=instance;known[instance]=replacement;
            int i=roster.FindIndex(slot=>slot.Id==instance);
            if(i>=0){deck.FightcardList[i]=replacement;roster[i]=new Slot{Data=replacement,Id=instance};}
            if(!StillBound(original)){identities.Remove(original);deck.CardTags.Remove(original);}
        }
        public string Clone(string instance)
        {
            var data=(DataConfig)known[instance].Clone();
            data.data=new Dictionary<string,string>(data.data,StringComparer.Ordinal);
            data.Vars.Remove("OnceExCost");data.Vars.Remove("ExCost");data.Vars.Remove("TotalExCost");
            return Identity(data);
        }
        public void Play(string instance,string? target)
        {
            var item=ControlById(instance) as CommonCardItem??throw new InvalidOperationException("The actual hand control disappeared.");
            if(item is AttackCardItem attack)
            {
                if(target==null || !FightManager.Instance.statuses.Values.Any(s=>s.InstanceId==target && LegalTarget(attack,s)))throw new InvalidOperationException("The selected target became invalid.");
                var old=Selected.GetValue(item);try{Selected.SetValue(item,FightManager.Instance.statuses.Values.First(s=>s.InstanceId==target));attack.TrueUse();}
                finally{if(item!=null)Selected.SetValue(item,old);}
            }
            else item.TrueUse();
        }
        public void RefreshCosts()
        {
            var hand=FightUI.cardItemList.Where(i=>i!=null&&i.dataConfig!=null).ToArray();
            if(hand.Length==0)return;
            var ids=Array.ConvertAll(hand,ControlId);
            var quotes=world.HandPrices(ids);
            if(quotes==null)return;
            for(int i=0;i<hand.Length;i++)
            {
                var item=hand[i];
                if(item==null||quotes[i]==null||!FightUI.cardItemList.Contains(item)||ControlId(item)!=ids[i])continue;
                DisplayCost(item.transform,quotes[i]!.Debit.ToString(CultureInfo.InvariantCulture));
            }
        }
        private void DrawCost(CardItem item,bool restoreNative)
        {
            if(item.dataConfig==null || !FightUI.cardItemList.Contains(item))return;
            var q=world.NativeQuote(ControlId(item),null);
            if(q==null || !restoreNative && q.Contributions.Count==0)return;
            // Numeric text is converted by the game's native TMPNumberToSprite helper.
            DisplayCost(item.transform,q.Debit.ToString(CultureInfo.InvariantCulture));
        }
    }
}
