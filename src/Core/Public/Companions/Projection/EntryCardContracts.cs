using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>The original holder can read the physical card, authoritative entry, exchange cost and actual local zone.</summary>
public interface ICompanionEntryCardApi
{
    Result<IReadOnlyList<CompanionEntryCard>> GetEntryCards(ScopeRef battle);
}
public sealed class CompanionEntryCard
{
    public string Rule { get; }
    public string Individual { get; }
    public string Origin { get; }
    public string Stage { get; }
    public string? PhysicalId { get; }
    public CardZone? Zone { get; }
    public int Withdrawals { get; }
    public int ExtraCost { get; }
    public string? LastOperation { get; }
    public string Detail { get; }
    internal CompanionEntryCard(string rule,string individual,string origin,string stage,string? physical,CardZone? zone,int withdrawals,int extra,string? last,string detail)
    {Rule=rule;Individual=individual;Origin=origin;Stage=stage;PhysicalId=physical;Zone=zone;Withdrawals=withdrawals;ExtraCost=extra;LastOperation=last;Detail=detail;}
}
