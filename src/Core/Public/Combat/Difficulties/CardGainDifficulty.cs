using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Difficulties;

public sealed class CardGainTier
{
    public string Buff {get;}
    public IReadOnlyList<int> TemporaryCurseAt {get;}
    public int CostAt {get;}
    public int EndTurnAt {get;}
    public bool DedicatedRoundCounter {get;}
    public CardGainTier(string buff,IEnumerable<int> temporaryCurseAt,int costAt=0,int endTurnAt=0,bool dedicatedRoundCounter=false)
    {Buff=buff;TemporaryCurseAt=Array.AsReadOnly(temporaryCurseAt.ToArray());CostAt=costAt;EndTurnAt=endTurnAt;DedicatedRoundCounter=dedicatedRoundCounter;}
}

/// <summary>One tier per copy of a selected native Hard. Physical gains are counted on the actual owner during its original personal turn.</summary>
public sealed class CardGainDifficulty
{
    public string LocalId {get;}
    public string Version {get;}
    public string NativeDifficulty {get;}
    public int NextCardCost {get;}
    public IReadOnlyList<CardGainTier> Tiers {get;}
    public CardGainDifficulty(string localId,string version,string nativeDifficulty,int nextCardCost,IEnumerable<CardGainTier> tiers)
    {LocalId=localId;Version=version;NativeDifficulty=nativeDifficulty;NextCardCost=nextCardCost;Tiers=Array.AsReadOnly(tiers.ToArray());}
}
public interface ICardGainDifficultyApi
{
    Result<Revision> RegisterCardGain(CardGainDifficulty rule);
    Result<Revision> UpdateCardGain(CardGainDifficulty rule,Revision expected);
    Result<Unit> WithdrawCardGain(string localId,Revision expected);
}
