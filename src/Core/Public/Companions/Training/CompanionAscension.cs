using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>Independent deployment-owned rank progression. Thresholds and cumulative point budgets have one entry per positive rank.</summary>
public sealed class CompanionAscensionPolicy
{
    public IReadOnlyList<int> Thresholds {get;}public IReadOnlyList<int> PointBudgets {get;}
    public int PerOriginLimit {get;}public int StatPercentPerRank {get;}
    public CompanionAscensionPolicy(IEnumerable<int> thresholds,IEnumerable<int> pointBudgets,int perOriginLimit,int statPercentPerRank)
    {Thresholds=Array.AsReadOnly(thresholds.ToArray());PointBudgets=Array.AsReadOnly(pointBudgets.ToArray());PerOriginLimit=perOriginLimit;StatPercentPerRank=statPercentPerRank;}
}
public sealed class CompanionAscensionState
{
    public string Individual {get;}public string Species {get;}public string Rule {get;}public Revision IndividualRevision {get;}public Revision CollectionRevision {get;}
    public int Value {get;}public int Rank {get;}public int PointBudget {get;}public int MaximumPerOrigin {get;}
    public bool Locked {get;}public bool InParty {get;}public CompanionOrigins Allocation {get;}
    internal CompanionAscensionState(string id,string species,string rule,long revision,long collection,int value,int rank,int points,int limit,bool locked,bool inParty,CompanionOrigins allocation)
    {Individual=id;Species=species;Rule=rule;IndividualRevision=new Revision(revision);CollectionRevision=new Revision(collection);Value=value;Rank=rank;PointBudget=points;MaximumPerOrigin=limit;Locked=locked;InParty=inParty;Allocation=allocation;}
}
public sealed class CompanionAscensionQuote
{
    public string Collection {get;}public CompanionAscensionState Target {get;}public IReadOnlyList<CompanionAscensionState> Donors {get;}
    public int Offered {get;}public int Applied {get;}public int Overflow=>Offered-Applied;public int After {get;}public int NewRank {get;}public int NewPointBudget {get;internal set;}
    public string Signature {get;}
    internal CompanionAscensionQuote(string c,CompanionAscensionState target,IEnumerable<CompanionAscensionState> donors,int offered,int applied,int after,int rank,string signature)
    {Collection=c;Target=target;Donors=Array.AsReadOnly(donors.ToArray());Offered=offered;Applied=applied;After=after;NewRank=rank;Signature=signature;}
}
/// <summary>Optional on ICompanionAscensionApi. Recalculate one local loadout on a copy, with the proposed points or donor selection.</summary>
public interface ICompanionGrowthPreviewApi
{
    Result<CompanionLoadout> PreviewGrowth(string collection,string rule,string individual,Revision expected,CompanionOrigins allocation,IReadOnlyList<string> donors);
}
/// <summary>Reads only the original local collection. A repeated successful intent returns its original receipt even after its materials were removed.</summary>
public interface ICompanionAscensionApi
{
    Result<CompanionAscensionResult> GetAscensionResult(string collection,string intent);
    Result<IReadOnlyList<string>> ListAscensionRules(string collection);
    Result<CompanionAscensionState> GetAscension(string collection,string rule,string individual);
    Result<IReadOnlyList<CompanionAscensionState>> ListAscensionMaterials(string collection,string rule,string target);
    Result<CompanionAscensionQuote> PreviewAscension(string collection,string rule,string target,IReadOnlyList<string> donorIndividuals);
    Result<CompanionDevelopmentReceipt> AcceptAscension(CompanionAscensionQuote quote,string intent);
    Result<CompanionDevelopmentReceipt> SetIndividualLocked(string collection,string individual,Revision expected,bool locked,string intent);
    Result<CompanionDevelopmentReceipt> AllocateRankOrigins(string collection,string rule,string individual,Revision expected,CompanionOrigins allocation,string intent);
}
public sealed class CompanionAscensionResult
{
    public string Target {get;}public IReadOnlyList<string> Donors {get;}public IReadOnlyList<string> ReturnedEquipment {get;}
    public int Before {get;}public int After {get;}public int Offered {get;}
    internal CompanionAscensionResult(string target,IEnumerable<string> donors,IEnumerable<string> equipment,int before,int after,int offered)
    {Target=target;Donors=Array.AsReadOnly(donors.ToArray());ReturnedEquipment=Array.AsReadOnly(equipment.ToArray());Before=before;After=after;Offered=offered;}
}
