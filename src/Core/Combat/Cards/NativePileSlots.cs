#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Witch.UI.Window;

namespace Aura.Core.Combat.Cards
{
    internal sealed partial class NativeCombatCards
    {
        private sealed class Slot
        {
            internal DataConfig Data=null!;
            internal string Id="";
        }
        private readonly List<Slot> drawSlots=new List<Slot>(),discardSlots=new List<Slot>();
        private readonly List<Slot> roster=new List<Slot>();
        private readonly Dictionary<DataConfig,List<string>> transit=new Dictionary<DataConfig,List<string>>();
        private readonly Dictionary<DataConfig,string> queuedIds=new Dictionary<DataConfig,string>();
        private readonly Stack<(DataConfig data,string id)> leaving=new Stack<(DataConfig,string)>();
        private readonly Dictionary<string,DataConfig> removedInstances=new Dictionary<string,DataConfig>(StringComparer.Ordinal);
        private string? supplying;
        private void ObserveRoster()
        {
            var live=FightCardManager.Instance.FightcardList;
            if(roster.Count==live.Count && !roster.Where((s,i)=>!ReferenceEquals(s.Data,live[i])).Any())return;
            var before=roster.ToArray();var used=new HashSet<string>(StringComparer.Ordinal);roster.Clear();
            for(int i=0;i<live.Count;i++)
            {
                var data=live[i];var prior=before.FirstOrDefault(s=>ReferenceEquals(s.Data,data)&&!used.Contains(s.Id));
                string id=prior?.Id??Identity(data);
                if(used.Contains(id))id="battle-"+Guid.NewGuid().ToString("N");used.Add(id);
                roster.Add(new Slot{Data=data,Id=id});
            }
        }
        // Pile bindings and the roster are independent observations. Reconcile physical slots, never card names.
        // A temporarily unplaced member stays readable without making it a legal hand/pile mutation target.
        private void BindRoster(CardBoard board,Dictionary<string,CardRecord> byId,Action<DataConfig,string> addUnplaced)
        {
            bool matched=true;
            foreach(var slot in roster)
            {
                if(byId.TryGetValue(slot.Id,out var row))row.InBattleDeck=row.Zone!=CardZone.Removed;
                else if(!removedInstances.ContainsKey(slot.Id))matched=false;
            }
            if(matched)return;
            var assigned=new HashSet<string>(StringComparer.Ordinal);
            foreach(var slot in roster)if(byId.ContainsKey(slot.Id))assigned.Add(slot.Id);
            var loose=board.Cards.Where(c=>c.Zone!=CardZone.Removed&&!assigned.Contains(c.Id)&&known.ContainsKey(c.Id))
                .GroupBy(c=>known[c.Id]).ToDictionary(g=>g.Key,g=>g.OrderBy(c=>c.Id,StringComparer.Ordinal).ToArray());
            foreach(var group in roster.GroupBy(s=>s.Data))
            {
                var missing=group.Where(s=>!assigned.Contains(s.Id)).ToArray();
                if(loose.TryGetValue(group.Key,out var matches))
                {
                    if(matches.Length>missing.Length){board.RosterComplete=false;continue;}
                    for(int i=0;i<matches.Length;i++)
                    {
                        missing[i].Id=matches[i].Id;assigned.Add(matches[i].Id);
                    }
                }
                foreach(var slot in group)
                {
                    if(byId.TryGetValue(slot.Id,out var current))
                    {
                        current.InBattleDeck=current.Zone!=CardZone.Removed;
                        continue;
                    }
                    if(removedInstances.ContainsKey(slot.Id))continue;
                    known[slot.Id]=slot.Data;
                    addUnplaced(slot.Data,slot.Id);
                    board.BetweenZones[board.BetweenZones.Count-1].InBattleDeck=true;
                }
            }
        }
        private bool StillBound(DataConfig data)
        {
            var deck=FightCardManager.Instance;
            return FightUI.cardItemList.Any(c=>c!=null&&ReferenceEquals(c.dataConfig,data))||FightUI.WaitCard.Any(c=>c!=null&&ReferenceEquals(c.dataConfig,data))||
                deck.cardList.Contains(data)||deck.usedCardList.Contains(data)||deck.nascentList.Contains(data)||deck.FightcardList.Contains(data)||
                creating.Contains(data)||(UI?.createCardQueue.Contains(data)??false);
        }

        private bool InPile(string id)=>drawSlots.Any(s=>s.Id==id)||discardSlots.Any(s=>s.Id==id);
        private string NewSlotId(DataConfig d)
        {
            string? id=supplying;
            if(id==null && leaving.Count>0 && ReferenceEquals(leaving.Peek().data,d))id=leaving.Peek().id;
            if(id==null && Active() is { } attempt && ReferenceEquals(attempt.Item.dataConfig,d))id=ControlId(attempt.Item);
            if(transit.TryGetValue(d,out var from) && from.Count>0)
            {
                if(id==null)id=from[0];
                from.Remove(id);if(from.Count==0)transit.Remove(d);
            }
            id??=Identity(d);
            if(InPile(id) || FightUI.cardItemList.Any(c=>c!=null&&c.dataConfig!=null&&bindings.TryGetValue(c.gameObject,out var held)&&held==id))
                id="battle-"+Guid.NewGuid().ToString("N");
            known[id]=d;
            return id;
        }
        private void InitializeSlots(List<Slot> slots,ObservableCollection<DataConfig>? pile)
        {
            var previous=slots.ToArray();slots.Clear();if(pile==null)return;
            var taken=new HashSet<string>(StringComparer.Ordinal);
            foreach(var d in pile)
            {
                var old=previous.FirstOrDefault(s=>ReferenceEquals(s.Data,d) && !taken.Contains(s.Id));
                string id=old?.Id??NewSlotId(d);taken.Add(id);slots.Add(new Slot{Data=d,Id=id});
            }
            foreach(var old in previous.Where(s=>!taken.Contains(s.Id)))
            {
                if(!transit.TryGetValue(old.Data,out var todo))transit.Add(old.Data,todo=new List<string>());
                if(!todo.Contains(old.Id))todo.Add(old.Id);
            }
        }
        private void TrackChange(List<Slot> positions,NotifyCollectionChangedEventArgs change,ObservableCollection<DataConfig> native)
        {
            if(change.Action==NotifyCollectionChangedAction.Reset){InitializeSlots(positions,native);return;}
            if(change.Action==NotifyCollectionChangedAction.Move)
            {var old=positions[change.OldStartingIndex];positions.RemoveAt(change.OldStartingIndex);positions.Insert(change.NewStartingIndex,old);return;}
            if(change.OldItems!=null)
                foreach(DataConfig d in change.OldItems)
                {
                    int i=change.OldStartingIndex;
                    if(i<0 || i>=positions.Count || !ReferenceEquals(positions[i].Data,d)){InitializeSlots(positions,native);return;}
                    var old=positions[i];positions.RemoveAt(i);
                    if(!transit.TryGetValue(d,out var items))transit.Add(d,items=new List<string>());items.Add(old.Id);
                }
            if(change.NewItems!=null)
            {
                int i=change.NewStartingIndex;
                foreach(DataConfig d in change.NewItems)positions.Insert(i++,new Slot{Data=d,Id=NewSlotId(d)});
            }
        }
        private string? PileId(CardZone zone,int index)
        {var slots=zone==CardZone.DrawPile?drawSlots:discardSlots;return index>=0&&index<slots.Count?slots[index].Id:null;}
        private void DetachPhysical(string id,DataConfig data)
        {
            var deck=FightCardManager.Instance;
            int draw=drawSlots.FindIndex(s=>s.Id==id);if(draw>=0)deck.cardList.RemoveAt(draw);
            int discard=discardSlots.FindIndex(s=>s.Id==id);if(discard>=0)deck.usedCardList.RemoveAt(discard);
            deck.nascentList.Remove(data);
        }
        private void Receive(string id,DataConfig data)
        {
            if(!transit.TryGetValue(data,out var waiting))return;
            waiting.Remove(id);if(waiting.Count==0)transit.Remove(data);
        }
        private string Incoming(DataConfig data)
        {
            if(queuedIds.TryGetValue(data,out var id))return id;
            if(transit.TryGetValue(data,out var ids) && ids.Count!=0)return ids[0];
            return Identity(data);
        }
        private DataConfig DistinctBinding(string id,DataConfig data)
        {
            if(!FightUI.cardItemList.Any(x=>x!=null && ReferenceEquals(x.dataConfig,data) && ControlId(x)!=id) &&
                !creating.Contains(data) && !(UI?.createCardQueue.Contains(data)??false))return data;
            // The host rejects the *same reference* twice. Only split the new hand binding when two
            // independently transformed battle cards still share that backing object.
            var detached=(DataConfig)data.Clone();detached.Vars["InstanceID"]=data.InstanceID;
            if(FightCardManager.Instance.CardTags.TryGetValue(data,out var tags))FightCardManager.Instance.CardTags[detached]=new HashSet<string>(tags);
            identities[detached]=id;known[id]=detached;
            return detached;
        }
        private void WithSupply(string id,Action action)
        {var previous=supplying;supplying=id;try{action();}finally{supplying=previous;}}
    }
}
