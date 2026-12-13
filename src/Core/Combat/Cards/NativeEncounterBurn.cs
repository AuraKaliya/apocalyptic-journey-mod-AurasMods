using System;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Fight.ActionCommand;
using Witch.UI.Window;

namespace Aura.Core.Combat.Cards
{
    internal sealed partial class NativeCombatCards
    {
        internal bool BurnEncounterCard(string physical,CardZone original,bool selected=false)
        {
            var board=Read(world.Player);
            if(board.Find(physical)?.Zone!=original||!known.TryGetValue(physical,out var data)||UI==null)return false;
            if(original==CardZone.Hand)return BurnEncounterHand(physical,data,selected);
            if(original!=CardZone.DrawPile&&original!=CardZone.Discard)return false;
            var positions=original==CardZone.DrawPile?drawSlots:discardSlots;
            int index=positions.FindIndex(s=>s.Id==physical);if(index<0)return false;
            var pile=original==CardZone.DrawPile?FightCardManager.Instance.cardList:FightCardManager.Instance.usedCardList;
            if(index>=pile.Count||!ReferenceEquals(pile[index],data))return false;
            // This operation targets one physical slot. Native BurnCardByData scans both piles by InstanceID.
            pile.RemoveAt(index);
            UI.DoCardUseAnimation(new UseCard.CardUseData{cardData=data,isBurning=true},toThrow:false,needInit:true);
            var final=Read(world.Player).Find(physical);
            if(final!=null&&final.Zone!=CardZone.Removed)return false;
            Receive(physical,data);removedInstances[physical]=data;return true;
        }
        private bool BurnEncounterHand(string physical,DataConfig data,bool internalBurn=false)
        {
            var card=ControlById(physical);if(card==null||card.hasDone||!internalBurn&&card.Tags.Contains("Froze"))return false;
            var deck=FightCardManager.Instance.FightcardList;
            var original=roster.ToArray();
            int intended=Array.FindIndex(original,s=>s.Id==physical),first=deck.FindIndex(d=>ReferenceEquals(d,data));
            if(intended>=0&&first>=0&&first!=intended)
            {
                // Native InternalBurning removes the first identical reference. Put the accepted physical slot there for this synchronous call.
                deck.RemoveAt(intended);deck.Insert(first,data);var held=roster[intended];roster.RemoveAt(intended);roster.Insert(first,held);
            }
            try{if(internalBurn)card.InternalBurning();else card.Burning();}
            finally
            {
                if(intended>=0&&first>=0&&first!=intended)
                {
                    var after=original.Where(s=>s.Id!=physical).ToArray();
                    if(card.hasDone&&deck.SequenceEqual(after.Select(s=>s.Data)))
                    {roster.Clear();roster.AddRange(after);}
                    else if(!card.hasDone&&deck.SequenceEqual(roster.Select(s=>s.Data))&&roster.FindIndex(s=>s.Id==physical)==first)
                    {deck.RemoveAt(first);deck.Insert(intended,data);var held=roster[first];roster.RemoveAt(first);roster.Insert(intended,held);}
                }
            }
            var final=Read(world.Player).Find(physical);
            if(!card.hasDone)return false;
            if(final!=null&&final.Zone!=CardZone.Removed)return internalBurn&&final.Zone!=CardZone.Hand;
            Receive(physical,data);removedInstances[physical]=data;return true;
        }
    }
}
