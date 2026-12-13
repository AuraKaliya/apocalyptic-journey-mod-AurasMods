using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

public sealed class FamiliarLife
{
    public int Cycle {get;}
    public int Level {get;}
    public int Aptitude {get;}
    public IReadOnlyList<FamiliarBlessingOption> Blessings {get;}
    internal FamiliarLife(int cycle,int level,int aptitude,IEnumerable<FamiliarBlessingOption> blessings)
    {Cycle=cycle;Level=level;Aptitude=aptitude;Blessings=Array.AsReadOnly(blessings.ToArray());}
}
public sealed class FamiliarGuideEntry
{
    public FamiliarBlessingOption Blessing {get;}
    public string Category {get;}
    public int Tier {get;}
    public int MinimumLevel {get;}
    public bool SpeciesAllowed {get;}
    internal FamiliarGuideEntry(FamiliarBlessingOption blessing,string category,int tier,int minimum,bool allowed)
    {Blessing=blessing;Category=category;Tier=tier;MinimumLevel=minimum;SpeciesAllowed=allowed;}
}
/// <summary>Optional on IFamiliarTrainingApi. Only the current local profile may read its past cycles.
/// Only recorded cycles are included. Species compatibility alone never grants a choice.</summary>
public interface IFamiliarHistoryApi
{
    Result<IReadOnlyList<FamiliarLife>> History(ScopeRef scope,string plan,string partner);
    Result<IReadOnlyList<FamiliarGuideEntry>> Guide(ScopeRef scope,string plan,string partner);
}
