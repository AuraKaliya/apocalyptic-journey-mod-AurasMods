using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Records;

public sealed class AdventureAssetChange
{
    public string Container {get;internal set;}="";
    public string Definition {get;internal set;}="";
    public string Instance {get;internal set;}="";
    public int Before {get;internal set;}
    public int After {get;internal set;}
    internal AdventureAssetChange(){}
}
public sealed class AdventureJournalEntry
{
    public string BattleId {get;internal set;}="";
    public int? Wallet {get;internal set;}
    public int? DeckSize {get;internal set;}
    public int? EquippedRelics {get;internal set;}
    public long Order {get;internal set;}
    public string Session {get;internal set;}="";
    public long ActiveMilliseconds {get;internal set;}
    public string Event {get;internal set;}="";
    public string OriginalOperation {get;internal set;}="";
    public int? WalletBefore {get;internal set;}
    public int? WalletAfter {get;internal set;}
    public int? SettlementAmount {get;internal set;}
    public string Subject {get;internal set;}="";
    public string Title {get;internal set;}="";
    public string Choice {get;internal set;}="";
    public string TimeUtc {get;internal set;}="";
    public IReadOnlyList<AdventureAssetChange> Changes {get;internal set;}=Array.Empty<AdventureAssetChange>();
    internal AdventureJournalEntry(){}
}
public sealed class AdventureJournalPage
{
    public IReadOnlyList<AdventureJournalEntry> Entries {get;internal set;}=Array.Empty<AdventureJournalEntry>();
    public long? PlayedMilliseconds {get;internal set;}
    public bool PartialDuration {get;internal set;}
    public bool HasMore {get;internal set;}
    internal AdventureJournalPage(){}
}
public interface IAdventureJournalApi
{
    /// <summary>Read the original player's private adventure entries, newest first. A sealed record freezes both evidence and duration.</summary>
    Result<AdventureJournalPage> ReadJournal(string recordId,int skip=0,int count=16);
}
