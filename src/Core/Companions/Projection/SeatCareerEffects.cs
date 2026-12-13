#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Combat.Careers;

namespace Aura.Core.Companions;

internal sealed partial class NativeCompanions
{
    internal static string? SeatCareer(IStatusManager body)=>active?.world.ReadSeatCareer(body);
    internal static bool TryCreditSeat(IStatusManager body,int amount)=>active?.world.CreditSeat(body,amount)==true;
    internal static void TagSeatHands(IEnumerable<string> tags,IReadOnlyCollection<string> once)=>active?.world.TagHands(tags,once);
}

internal sealed partial class CompanionProjectionService
{
    internal Func<string,(int Gold,int Truth)[]>? SeatWalletTerms;
    private RoleDeck? LiveSeatDeck(IStatusManager unit)
    {
        if(unit is not StatusManager body||!scopes.IsAuthority||!OwnsSeat(body)||
            Battle is not {} scope||!scopes.IsLive(scope)||!ReferenceEquals(body,RoleBody(body.InstanceId))||
            !actors.TryGetValue((scope,body.InstanceId),out var actor)||actor.Data.Retired||
            !roleDecks.TryGetValue((scope,actor.Data.Token),out var deck)||!ReferenceEquals(deck.Body,actor.Seat))return null;
        return deck;
    }
    internal string? ReadSeatCareer(IStatusManager unit)=>LiveSeatDeck(unit)?.Career;
    internal void RefillSeats()
    {
        foreach(var body in ownedSeats.ToArray())
            if(body.CurHp>0&&LiveSeatDeck(body) is {} deck&&deck.Round>0&&deck.Energy<deck.MaxEnergy)
            {deck.Energy=deck.MaxEnergy;deck.Revision++;}
    }
    internal bool GrantSeatEnergy(IStatusManager unit,int amount)
    {
        if(amount<=0||LiveSeatDeck(unit) is not {} deck)return false;
        deck.Energy=(int)Math.Min(int.MaxValue,(long)deck.Energy+amount);
        deck.Revision++;
        return true;
    }
    internal bool CreditSeat(IStatusManager unit,int amount)
    {
        if(amount<0||LiveSeatDeck(unit) is not {} deck)return false;
        deck.State.Gold=CareerScriptBridge.Current?.SeatGoldAfter(deck.Career,deck.State.Values,deck.State.Gold,amount,deck.State.MoneyMultiplier)
            ??(int)Math.Min(int.MaxValue,(long)deck.State.Gold+amount);
        deck.Revision++;
        return true;
    }
    internal void TagHands(IEnumerable<string> tags,IReadOnlyCollection<string> once)
    {
        var additions=tags.Except(once,StringComparer.Ordinal).ToArray();
        foreach(var body in ownedSeats.ToArray())
        {
            if(LiveSeatDeck(body) is not {} deck)continue;
            foreach(var held in deck.Hand)
            {
                held.InstanceTags=held.InstanceTags.Concat(additions).Distinct(StringComparer.Ordinal).ToArray();
                held.OnceTags.UnionWith(once);
                RoleTags(held);
            }
            deck.Revision++;
        }
    }
}
