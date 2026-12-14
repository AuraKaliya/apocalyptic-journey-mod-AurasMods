using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>Snapshot of a settled individual. Missing training data keeps the name and a null level.</summary>
public sealed class CompanionIndexEntry
{
    public string Id { get; }
    public string Species { get; }
    public string Name { get; }
    public int? Level { get; }
    public string Variant {get;internal set;}="";
    /// <summary>Original captured pose, even when its training definition is unavailable.</summary>
    public string? Animation {get;internal set;}
    public string Element {get;internal set;}="";
    public int? Rank {get;internal set;}
    public int? Aptitude {get;internal set;}
    public bool Locked {get;internal set;}
    public bool Equipped {get;internal set;}
    public int? DefaultSlot { get; }
    internal CompanionIndexEntry(string id,string species,string name,int? level,int? slot)
    { Id=id; Species=species; Name=name; Level=level; DefaultSlot=slot; }
}

/// <summary>Optional on ICompanionIndexApi. Reads all filter fields from one local collection revision.
/// Rank and aptitude remain absent when the requested deployment rule or original growth is unavailable.</summary>
public interface ICompanionProfileIndexApi
{
    Result<IReadOnlyList<CompanionIndexEntry>> ReadProfiles(string collection,string deployment);
}

public interface ICompanionIndexApi
{
    /// <summary>Local settled collection and default team from one revision. No adventure changes.</summary>
    Result<IReadOnlyList<CompanionIndexEntry>> ReadIndex(string collection);
}
