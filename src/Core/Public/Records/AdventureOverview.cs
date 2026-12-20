using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Records;

/// <summary>Names are optional observations from the local lobby. Player and Career are stable identities.</summary>
public sealed class RecordedParticipant
{
    public string Player {get;}
    public string Name {get;}
    public string Career {get;}
    internal RecordedParticipant(string player,string name,string career){Player=player;Name=name;Career=career;}
}
public sealed class RecordedBattleLink
{
    public string Id {get;internal set;}="";
    public string StartedUtc {get;internal set;}="";
    public string Stage {get;internal set;}="";
    /// <summary>Observed native outcome: Win, Loss or Escape. Empty when no result was captured.</summary>
    public string Result {get;internal set;}="";
    public string Detail {get;internal set;}="";
    public bool Favorite {get;internal set;}
    /// <summary>Complete replay evidence is still present for this battle.</summary>
    public bool ReplayRetained {get;internal set;}
    public int Rounds {get;internal set;}
    public IReadOnlyList<RecordedParticipant> Members {get;internal set;}=Array.Empty<RecordedParticipant>();
    public string Enemy {get;internal set;}="";
    internal RecordedBattleLink(){}
}
public class AdventureRunSummary
{
    public string StartedUtc {get;internal set;}="";
    public string Stage {get;internal set;}="";
    public string Status {get;internal set;}="";
    /// <summary>Latest observed battle result for this adventure, or empty.</summary>
    public string Result {get;internal set;}="";
    public long? DurationMilliseconds {get;internal set;}
    public bool DurationPartial {get;internal set;}
    public bool Favorite {get;internal set;}
    public bool HasFavorites {get;internal set;}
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
public sealed class AdventureGrowthChange
{
    public string TimeUtc {get;internal set;}="";
    public string Event {get;internal set;}="";
    public string Title {get;internal set;}="";
    public string Container {get;internal set;}="";
    public string Definition {get;internal set;}="";
    public string Instance {get;internal set;}="";
    public int Before {get;internal set;}
    public int After {get;internal set;}
    internal AdventureGrowthChange(){}
}
public sealed class AdventureGrowth
{
    public IReadOnlyList<AdventureGrowthChange> Changes {get;internal set;}=Array.Empty<AdventureGrowthChange>();
    public bool HasMore {get;internal set;}
    public long? PlayedMilliseconds {get;internal set;}
    public bool PartialDuration {get;internal set;}
    public int? Wallet {get;internal set;}
    public int? DeckSize {get;internal set;}
    public int? EquippedRelics {get;internal set;}
    internal AdventureGrowth(){}
}
/// <summary>Read an original local perspective or sealed snapshot. Missing evidence remains unknown.</summary>
public interface IAdventureOverviewApi
{
    Result<AdventureOverview> ReadOverview(string recordId);
    Result<AdventureJournalPage> ReadTimeline(string recordId,int skip,int count);
    Result<AdventureGrowth> ReadGrowth(string recordId,int skip=0,int count=32);
}
