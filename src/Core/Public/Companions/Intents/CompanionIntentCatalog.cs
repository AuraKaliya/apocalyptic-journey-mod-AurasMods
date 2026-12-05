using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>A provider's published table of original companion actions and species or role profiles.</summary>
public sealed class CompanionIntentCatalog
{
    public string LocalId { get; }
    public string Collection { get; }
    public PublishedResourceRef Source { get; }
    public CompanionIntentCatalog(string localId,string collection,PublishedResourceRef source)
    {LocalId=localId;Collection=collection;Source=source;}
}
public sealed class CompanionIntentRegistration
{
    public string Id { get; }
    public Revision Revision { get; }
    public CompanionIntentCatalog Definition { get; }
    internal CompanionIntentRegistration(string id,long revision,CompanionIntentCatalog definition)
    {Id=id;Revision=new Revision(revision);Definition=definition;}
}
public sealed class CompanionIntentProfile
{
    public string Id { get; }
    public string EnemyId { get; }
    public string VariantId { get; }
    public string Catalog { get; }
    public PublishedResourceRef Source { get; }
    public int AttackWeight { get; }
    public int DefenseWeight { get; }
    public IReadOnlyList<string> PveAttack { get; }
    public IReadOnlyList<string> PveDefense { get; }
    public IReadOnlyList<string> PvpAttack { get; }
    public IReadOnlyList<string> PvpDefense { get; }
    public IReadOnlyList<string> FallbackAttack { get; }
    public IReadOnlyList<string> FallbackDefense { get; }
    internal CompanionIntentProfile(string catalog,PublishedResourceRef source,string id,string enemy,string variant,
        int attackWeight,int defenseWeight,IEnumerable<string>[] pools)
    {
        Catalog=catalog;Source=source;Id=id;EnemyId=enemy;VariantId=variant;
        AttackWeight=attackWeight;DefenseWeight=defenseWeight;
        var entries=pools.Select(rows=>Array.AsReadOnly(rows.ToArray())).ToArray();
        PveAttack=entries[0];PveDefense=entries[1];PvpAttack=entries[2];PvpDefense=entries[3];
        FallbackAttack=entries[4];FallbackDefense=entries[5];
    }
}
public interface ICompanionIntentApi
{
    Result<CompanionIntentRegistration> RegisterCatalog(CompanionIntentCatalog catalog);
    Result<CompanionIntentRegistration> UpdateCatalog(CompanionIntentRegistration original,CompanionIntentCatalog catalog);
    Result<Unit> WithdrawCatalog(CompanionIntentRegistration original);
    /// <summary>Resolves an exact species and variant, then the species wildcard, then a declared global species profile.</summary>
    Result<CompanionIntentProfile> GetProfile(string collection,string enemyId,string variantId);
}
