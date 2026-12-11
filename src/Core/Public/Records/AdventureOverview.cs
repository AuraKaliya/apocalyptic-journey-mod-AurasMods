using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Records;

public sealed class RecordedBattleLink
{
    public string Id {get;internal set;}="";
    public string StartedUtc {get;internal set;}="";
    public string Stage {get;internal set;}="";
    internal RecordedBattleLink(){}
}
public class AdventureRunSummary
{
    public string StartedUtc {get;internal set;}="";
    public string Stage {get;internal set;}="";
    public string Status {get;internal set;}="";
    public int? Wallet {get;internal set;}
    public int? DeckSize {get;internal set;}
    public int? EquippedRelics {get;internal set;}
    public IReadOnlyList<RecordedBattleLink> Battles {get;internal set;}=Array.Empty<RecordedBattleLink>();
    internal AdventureRunSummary(){}
}
public sealed class AdventureOverview : AdventureRunSummary
{
    // Version 0.1.142 exposed an optional product ranking. New clients evaluate the evidence in the consuming MOD.
    public string? Mvp=>null;
    public long? BestHit {get;internal set;}
    public ContributionSummary Players {get;internal set;}=null!;
    internal AdventureOverview(){}
}
public sealed class RecordedHit
{
    public long Sequence {get;}
    public int HealthLost {get;}
    public int ShieldAbsorbed {get;}
    internal RecordedHit(long sequence,int health,int shield){Sequence=sequence;HealthLost=health;ShieldAbsorbed=shield;}
}
public sealed class AdventureDamageEvidence
{
    public ContributionSummary Players {get;}
    public IReadOnlyList<RecordedHit> Hits {get;}
    internal AdventureDamageEvidence(ContributionSummary players,IReadOnlyList<RecordedHit> hits){Players=players;Hits=hits;}
}
public interface IAdventureEvidenceApi
{
    Result<AdventureRunSummary> ReadRunSummary(string recordId);
    Result<AdventureDamageEvidence> ReadDamageEvidence(string recordId);
}
/// <summary>Read an original local perspective or sealed snapshot. Missing evidence remains unknown.</summary>
public interface IAdventureOverviewApi
{
    Result<AdventureOverview> ReadOverview(string recordId);
    Result<AdventureJournalPage> ReadTimeline(string recordId,int skip,int count);
}
