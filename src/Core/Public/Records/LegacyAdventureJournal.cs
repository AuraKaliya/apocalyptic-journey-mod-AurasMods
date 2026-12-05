using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Records;

/// <summary>A page read from the original archive in one read-only transaction, newest entries first.</summary>
public sealed class HistoricalJournalPage<T>
{
    public IReadOnlyList<T> Items {get;internal set;}=Array.Empty<T>();
    public bool HasMore {get;internal set;}
    public string Notice {get;internal set;}="";
    internal HistoricalJournalPage(){}
}

public sealed class HistoricalAdventure
{
    public string Id {get;internal set;}="";
    public string StartedUtc {get;internal set;}="";
    public string Role {get;internal set;}="";
    public string Mode {get;internal set;}="";
    public string Result {get;internal set;}="";
    public string Stage {get;internal set;}="";
    public string Status {get;internal set;}="";
    public int Schema {get;internal set;}
    public long? PlayedMilliseconds {get;internal set;}
    public bool PartialDuration {get;internal set;}
    internal HistoricalAdventure(){}
}

public sealed class HistoricalJournalLine
{
    public long Sequence {get;internal set;}
    public string TimeUtc {get;internal set;}="";
    public string Kind {get;internal set;}="";
    public string Title {get;internal set;}="";
    public string Detail {get;internal set;}="";
    public string PayloadJson {get;internal set;}="";
    public IReadOnlyList<HistoricalJournalItem> Inventory {get;internal set;}=Array.Empty<HistoricalJournalItem>();
    public string Notice {get;internal set;}="";
    internal HistoricalJournalLine(){}
}

public sealed class HistoricalJournalItem
{
    public string Container {get;internal set;}="";
    public string Definition {get;internal set;}="";
    public string Provider {get;internal set;}="";
    public string Name {get;internal set;}="";
    public int Count {get;internal set;}
    internal HistoricalJournalItem(){}
}

/// <summary>The scope-bound record API authenticates the current player on every call. Record IDs never grant access.</summary>
public interface IHistoricalAdventureJournalApi
{
    Result<HistoricalJournalPage<HistoricalAdventure>> ListHistoricalAdventures(int skip=0,int count=12);
    Result<HistoricalJournalPage<HistoricalJournalLine>> ReadHistoricalEvents(string recordId,int skip=0,int count=12);
    Result<HistoricalJournalPage<HistoricalJournalLine>> ReadHistoricalSnapshots(string recordId,int skip=0,int count=4);
}
