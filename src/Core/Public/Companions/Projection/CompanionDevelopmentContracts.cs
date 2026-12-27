using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    /// <summary>Changes to the native partner's combat attributes at the beginning of one deployment.</summary>
    public sealed class CompanionAttributes
    {
        public int Health { get; }
        public int Attack { get; }
        public int Defense { get; }
        public int Actions { get; }
        public CompanionAttributes(int health=0,int attack=0,int defense=0,int actions=0)
        { Health=health;Attack=attack;Defense=defense;Actions=actions; }
    }

    public enum CompanionRuleKind { Training, Equipment, EquipmentSet, Deployment }

    /// <summary>Training adds attributes per saved level. Gear occupies its named slot; a set contributes once at the declared piece count.
    /// A deployment rule maps a captured species (or *) to an actual FightParent definition.</summary>
    public sealed class CompanionRule
    {
        public string LocalId { get; }
        public string Collection { get; }
        public string Name { get; }
        public CompanionRuleKind Kind { get; }
        public CompanionAttributes Attributes { get; }
        public int MaximumLevel { get; }
        public string? Slot { get; }
        public string? Set { get; }
        public int Pieces { get; }
        public string? Species { get; }
        public string? PartnerDefinition { get; }
        public bool UseCapturedForm { get; }
        /// <summary>One active native partner per owner, outside the ordinary formation.</summary>
        public bool AttachedToOwner { get; private set; }
        public CompanionRule WithOwnerAttachment()
        {
            var copy=(CompanionRule)MemberwiseClone();
            copy.AttachedToOwner=true;
            return copy;
        }
        public string? EquipmentMaterial { get; private set; }
        public CompanionGrowthPlan? Growth { get; private set; }
        /// <summary>Keep settled levels and equipment usable without issuing new levels or original items.</summary>
        public bool ExistingOnly { get; private set; }
        public CompanionRule ForExistingOnly()
        {
            var copy=(CompanionRule)MemberwiseClone();
            copy.ExistingOnly=true;
            return copy;
        }
        public CompanionRule(string localId,string collection,string name,CompanionRuleKind kind,CompanionAttributes attributes,
            int maximumLevel=1,string? slot=null,string? set=null,int pieces=0,string? species=null,string? partnerDefinition=null,bool useCapturedForm=false)
        {LocalId=localId;Collection=collection;Name=name;Kind=kind;Attributes=attributes;MaximumLevel=maximumLevel;Slot=slot;Set=set;Pieces=pieces;Species=species;PartnerDefinition=partnerDefinition;UseCapturedForm=useCapturedForm;}
        public CompanionRule WithEquipmentMaterial(string material)=>new CompanionRule(LocalId,Collection,Name,Kind,Attributes,MaximumLevel,Slot,Set,Pieces,Species,PartnerDefinition,UseCapturedForm)
            {EquipmentMaterial=material,Growth=Growth,ExistingOnly=ExistingOnly,AttachedToOwner=AttachedToOwner};
        public CompanionRule WithGrowth(CompanionGrowthPlan growth)=>new CompanionRule(LocalId,Collection,Name,Kind,Attributes,MaximumLevel,Slot,Set,Pieces,Species,PartnerDefinition,UseCapturedForm)
            {EquipmentMaterial=EquipmentMaterial,Growth=growth??throw new ArgumentNullException(nameof(growth)),ExistingOnly=ExistingOnly,AttachedToOwner=AttachedToOwner};
    }

    public sealed class CompanionRuleRegistration
    {
        public string Id { get; }
        public CompanionRule Rule { get; }
        public Revision Revision { get; }
        internal CompanionRuleRegistration(string id,CompanionRule rule,long revision){Id=id;Rule=rule;Revision=new Revision(revision);}
    }

    public sealed class CompanionEquipment
    {
        public string Id { get; }
        public string Rule { get; }
        public int Level { get; }
        public Revision Revision { get; }
        public string? EquippedBy { get; }
        public string Origin { get; }
        public string? DrawCatalog { get; internal set; }
        public string? TableDigest { get; internal set; }
        public int Grade { get; internal set; }
        public IReadOnlyList<EquipmentStatRoll> Stats { get; internal set; }=Array.Empty<EquipmentStatRoll>();
        internal CompanionEquipment(string id,string rule,int level,long revision,string? equippedBy,string origin)
        {Id=id;Rule=rule;Level=level;Revision=new Revision(revision);EquippedBy=equippedBy;Origin=origin;}
    }

    public sealed class CompanionDevelopmentReceipt
    {
        public string Intent { get; }
        public string Provider { get; }
        public string SourceModule { get; }
        public string Action { get; }
        public string Item { get; }
        public long Before { get; }
        public long After { get; }
        public Revision FileRevision { get; }
        internal CompanionDevelopmentReceipt(string intent,string provider,string module,string action,string item,long before,long after,long revision)
        {Intent=intent;Provider=provider;SourceModule=module;Action=action;Item=item;Before=before;After=after;FileRevision=new Revision(revision);}
    }

    public sealed class CompanionLoadout
    {
        public string Collection { get; }
        public OwnerRef Owner { get; }
        public string Individual { get; }
        public string Species { get; }
        public string DeploymentRule { get; }
        public string PartnerDefinition { get; }
        public Revision IndividualRevision { get; }
        public string Fingerprint { get; }
        public CompanionAttributes Attributes { get; }
        public IReadOnlyDictionary<string,int> Training { get; }
        public IReadOnlyDictionary<string,string> Equipment { get; }
        public IReadOnlyList<string> ActiveSets { get; }
        public CompanionGrowthSnapshot? Growth { get; internal set; }
        public EquippedBattleStats? EquipmentStats {get;internal set;}
        public IReadOnlyList<CompanionEquipment> WornInstances {get;internal set;}=Array.Empty<CompanionEquipment>();
        public CompanionTrainingView? Abilities { get; internal set; }
        internal string TrainingCapture {get;set;}="";
        internal string[] TrainingSources {get;set;}=Array.Empty<string>();
        internal CompanionLoadout(string collection,OwnerRef owner,string individual,string species,string rule,string partner,long revision,string fingerprint,
            CompanionAttributes attributes,IDictionary<string,int> training,IDictionary<string,string> equipment,IEnumerable<string> sets)
        {
            Collection=collection;Owner=owner;Individual=individual;Species=species;DeploymentRule=rule;PartnerDefinition=partner;
            IndividualRevision=new Revision(revision);Fingerprint=fingerprint;Attributes=attributes;
            Training=new ReadOnlyDictionary<string,int>(new Dictionary<string,int>(training,StringComparer.Ordinal));
            Equipment=new ReadOnlyDictionary<string,string>(new Dictionary<string,string>(equipment,StringComparer.Ordinal));ActiveSets=Array.AsReadOnly(sets.ToArray());
        }
    }

    public interface ICompanionDevelopmentApi
    {
        Result<CompanionRuleRegistration> RegisterRule(CompanionRule rule);
        Result<CompanionRuleRegistration> UpdateRule(CompanionRuleRegistration previous,CompanionRule rule);
        Result<Unit> WithdrawRule(CompanionRuleRegistration previous);
        Result<IReadOnlyList<CompanionRuleRegistration>> GetRules(string? collection=null);
        Result<IReadOnlyList<CompanionEquipment>> GetEquipment(string collection);
        Result<CompanionDevelopmentReceipt> Train(string collection,string individual,Revision expected,string rule,string intent);
        /// <summary>Only the equipment rule's provider can grant a new physical item. Replaying an origin returns that same item.</summary>
        Result<CompanionDevelopmentReceipt> GrantEquipment(string collection,string rule,string origin);
        Result<CompanionDevelopmentReceipt> Enhance(string collection,string equipment,Revision expected,string intent);
        Result<CompanionDevelopmentReceipt> Equip(string collection,string individual,Revision expected,string equipment,string intent);
        Result<CompanionDevelopmentReceipt> Unequip(string collection,string individual,Revision expected,string slot,string intent);
        Result<CompanionDevelopmentReceipt> SelectDeployment(ScopeRef adventure,string collection,string? individual,string intent);
        Result<string?> GetSelected(ScopeRef adventure,string collection);
        Result<CompanionLoadout> PreviewLoadout(string collection,string individual,string deploymentRule);
        Result<CompanionDevelopmentReceipt> GetReceipt(string collection,string intent);
    }
}
