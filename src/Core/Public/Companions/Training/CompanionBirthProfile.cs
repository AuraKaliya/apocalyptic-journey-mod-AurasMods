using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

public sealed class CompanionTrainingCatalog
{
    public string LocalId {get;}
    public string Collection {get;}
    public PublishedResourceRef Training {get;}
    public PublishedResourceRef Elements {get;}
    public PublishedResourceRef? Reactions {get;private set;}
    public CompanionTrainingCatalog(string localId,string collection,PublishedResourceRef training,PublishedResourceRef elements)
    {LocalId=localId;Collection=collection;Training=training;Elements=elements;}
    /// <summary>Attach an immutable reaction table from the same provider. Admission pins this implementation for the physical action.</summary>
    public CompanionTrainingCatalog WithElementReactions(PublishedResourceRef reactions)=>
        new CompanionTrainingCatalog(LocalId,Collection,Training,Elements){Reactions=reactions};
}
public sealed class CompanionTrainingRegistration
{
    public string Id {get;}
    public Revision Revision {get;}
    public CompanionTrainingCatalog Definition {get;}
    internal CompanionTrainingRegistration(string id,long rev,CompanionTrainingCatalog definition){Id=id;Revision=new Revision(rev);Definition=definition;}
}
/// <summary>The exact original species, verified actions and initial equipment-independent birth abilities.</summary>
public sealed class CompanionBirthProfile
{
    public string SpeciesId {get;}
    public string NativeEnemyId {get;}
    public string Variant {get;}
    public IReadOnlyList<string> InitialIntents {get;}
    public string InitialPassive {get;}
    public string Element {get;}
    public PublishedResourceRef IntentSource {get;}
    public PublishedResourceRef TrainingSource {get;}
    public PublishedResourceRef ElementSource {get;}
    internal CompanionBirthProfile(string species,string enemy,string variant,IEnumerable<string> actions,string passive,string element,
        PublishedResourceRef actionSource,CompanionTrainingCatalog catalog)
    {
        SpeciesId=species;NativeEnemyId=enemy;Variant=variant;InitialIntents=Array.AsReadOnly(actions.ToArray());
        InitialPassive=passive;Element=element;IntentSource=actionSource;TrainingSource=catalog.Training;ElementSource=catalog.Elements;
    }
}
public interface ICompanionTrainingApi
{
    Result<CompanionTrainingRegistration> RegisterTraining(CompanionTrainingCatalog catalog);
    Result<CompanionTrainingRegistration> UpdateTraining(CompanionTrainingRegistration original,CompanionTrainingCatalog catalog);
    Result<Unit> WithdrawTraining(CompanionTrainingRegistration original);
    /// <summary>Lists registered training collections visible to this session, ordered by their provider-qualified identity.</summary>
    Result<IReadOnlyList<string>> ListCollections();
    /// <summary>Requires a species-specific published profile, original action implementations, an available starting passive and element.</summary>
    Result<CompanionBirthProfile> GetBirthProfile(string collection,string species,string variant);
    Result<CompanionTrainingView> GetTraining(string collection,string individual);
    Result<CompanionDevelopmentReceipt> EquipIntent(string collection,string individual,Revision expected,int slot,string ability,string intent);
    Result<CompanionDevelopmentReceipt> EquipPassive(string collection,string individual,Revision expected,string ability,string intent);
    Result<CompanionDevelopmentReceipt> SetElement(string collection,string individual,Revision expected,string element,string intent);
}
