#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Combat.Careers;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    // Exclude operation IDs and attempt counters. A zero-cost recycle that changes the
    // target, a cooldown or a different physical card is still a new position.
    private static string SeatConditions(RoleDeck deck,RoleProgramFrame frame)
    {
        static string Counters<T>(Dictionary<string,T> values)=>
            string.Join("/",values.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(x=>x.Key+"="+x.Value));
        string Units(IEnumerable<IStatusManager> units)=>string.Join(";",units.Select(x=>
            x.InstanceId+"="+x.CurHp+"/"+x.MaxHp+"/"+x.Defend+"/"+x.state+"/"+
            string.Join(",",x.GetBuffs().Where(b=>b?.buffConfig!=null).Select(b=>b.buffConfig.BuffId+"="+b.buffConfig.Level))));
        return Hash(deck.Career,Invariant(deck.Energy),Invariant(deck.MaxEnergy),Invariant(deck.State.Gold),
            Counters(deck.State.Text),Counters(deck.State.Values),Counters(deck.SkillTime),Units(frame.Allies),Units(frame.Opponents));
    }

    private static string SeatPosition(RoleDeck deck,string conditions,Func<RoleDeckCard,int> price)
    {
        string Zone(IEnumerable<RoleDeckCard> cards,bool hand=false)=>string.Join(";",cards.Select(c=>
            c.VirtualId+"/"+c.Id+"/"+(hand?price(c):c.Price)+"/"+c.FixedCost+"/"+c.Held+"/"+c.Unavailable+"/"+
            string.Join(",",c.Tags.OrderBy(t=>t,StringComparer.Ordinal))));
        return Hash(conditions,Zone(deck.Hand,true),Zone(deck.Draw),Zone(deck.Discard),deck.State.Guide?.Id??"");
    }

    private static bool CanOfferCard(RoleDeck deck,RoleDeckCard card)
    {
        if(card.Held||card.Unavailable||card.Passive||
            card.UsesClock&&(!deck.SkillTime.TryGetValue(card.Id,out int time)||time>0)||
            card.Config?.Vars.GetValueOrDefault("Usable","True") is "False" or "0")return false;
        return CareerScriptBridge.Current?.AllowsSeatCard(deck.Career,card.Id,
            deck.Hand.Count(c=>!c.Held&&!c.Unavailable&&(ReferenceEquals(c,card)||!c.Tags.Contains("Froze"))))!=false;
    }

}
