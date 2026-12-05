using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    /// <summary>Owned by the provider of the equipment rule. UpgradeCosts[i] is the cost from level i+1 to i+2.</summary>
    public sealed class EquipmentEconomy
    {
        public string EquipmentRule { get; }
        public string Material { get; }
        public int DefaultGrade { get; }
        public IReadOnlyDictionary<int,int> BaseReturn { get; }
        public IReadOnlyList<int> UpgradeCosts { get; }
        public int RefundPercent { get; }
        public EquipmentEconomy(string equipmentRule,string material,int defaultGrade,IDictionary<int,int> baseReturn,IEnumerable<int> upgradeCosts,int refundPercent)
        {
            EquipmentRule=equipmentRule;Material=material;DefaultGrade=defaultGrade;
            BaseReturn=new ReadOnlyDictionary<int,int>(new Dictionary<int,int>(baseReturn));
            UpgradeCosts=Array.AsReadOnly(upgradeCosts.ToArray());RefundPercent=refundPercent;
        }
    }
    public sealed class EquipmentPolicyRegistration
    {
        public EquipmentEconomy Policy { get; }
        public Revision Revision { get; }
        internal EquipmentPolicyRegistration(EquipmentEconomy policy,long revision){Policy=policy;Revision=new Revision(revision);}
    }
    public sealed class StoredEquipment
    {
        public CompanionEquipment Equipment { get; }
        public bool Locked { get; }
        public int Grade { get; }
        public long Invested { get; }
        public string? Material { get; }
        public int? NextUpgradeCost { get; }
        public string? UnavailableReason { get; }
        public IReadOnlyList<string> Presets { get; }
        public IReadOnlyList<EquipmentStatRoll> Stats { get; internal set; }=Array.Empty<EquipmentStatRoll>();
        internal StoredEquipment(CompanionEquipment equipment,bool locked,int grade,long invested,IEnumerable<string> presets,string? material,int? cost,string? unavailableReason)
        {Equipment=equipment;Locked=locked;Grade=grade;Invested=invested;Presets=Array.AsReadOnly(presets.ToArray());Material=material;NextUpgradeCost=cost;UnavailableReason=unavailableReason;}
    }
    public sealed class EquipmentInventory
    {
        public string Collection { get; }
        public OwnerRef Owner { get; }
        public Revision Revision { get; }
        public IReadOnlyList<StoredEquipment> Items { get; }
        public IReadOnlyDictionary<string,long> Materials { get; }
        public IReadOnlyDictionary<string,IReadOnlyList<string>> Presets { get; }
        internal EquipmentInventory(string collection,OwnerRef owner,long revision,IEnumerable<StoredEquipment> items,
            IDictionary<string,long> materials,IDictionary<string,IReadOnlyList<string>> presets)
        {Collection=collection;Owner=owner;Revision=new Revision(revision);Items=Array.AsReadOnly(items.ToArray());
         Materials=new ReadOnlyDictionary<string,long>(materials);Presets=new ReadOnlyDictionary<string,IReadOnlyList<string>>(presets);}
    }
    public sealed class EquipmentReturnLine
    {
        public string EquipmentId { get; }
        public string? Material { get; }
        public long Amount { get; }
        public string? BlockedReason { get; }
        internal EquipmentReturnLine(string id,string? material,long amount,string? reason){EquipmentId=id;Material=material;Amount=amount;BlockedReason=reason;}
    }
    public sealed class EquipmentBatch
    {
        public string Collection { get; }
        public Revision Revision { get; }
        public IReadOnlyList<EquipmentReturnLine> Lines { get; }
        public bool CanDismantle=>Lines.Count>0&&Lines.All(l=>l.BlockedReason==null);
        internal object Issuer { get; }
        internal string Signature { get; }
        internal EquipmentBatch(string collection,long revision,IEnumerable<EquipmentReturnLine> lines,string signature,object issuer)
        {Collection=collection;Revision=new Revision(revision);Lines=Array.AsReadOnly(lines.ToArray());Signature=signature;Issuer=issuer;}
    }
    public sealed class EquipmentBatchReceipt
    {
        public string Intent { get; }
        public Revision Revision { get; }
        public IReadOnlyList<EquipmentReturnLine> Removed { get; }
        public IReadOnlyDictionary<string,long> Before { get; }
        public IReadOnlyDictionary<string,long> After { get; }
        internal EquipmentBatchReceipt(string intent,long revision,IList<EquipmentReturnLine> items,IDictionary<string,long> before,IDictionary<string,long> after)
        {Intent=intent;Revision=new Revision(revision);Removed=new List<EquipmentReturnLine>(items).AsReadOnly();
         Before=new ReadOnlyDictionary<string,long>(before);After=new ReadOnlyDictionary<string,long>(after);}
    }
    public interface ICompanionEquipmentApi
    {
        Result<EquipmentPolicyRegistration> RegisterEconomy(EquipmentEconomy policy);
        Result<EquipmentPolicyRegistration> UpdateEconomy(EquipmentPolicyRegistration previous,EquipmentEconomy policy);
        Result<Unit> WithdrawEconomy(EquipmentPolicyRegistration registration);
        Result<EquipmentInventory> GetInventory(string collection);
        Result<CompanionDevelopmentReceipt> GrantEquipment(string collection,string rule,string origin,int grade);
        Result<CompanionDevelopmentReceipt> SetLocked(string collection,string equipment,Revision expected,bool locked,string intent);
        /// <summary>An empty list removes the named preset. A nonempty preset protects its original physical equipment until removed.</summary>
        Result<CompanionDevelopmentReceipt> SavePreset(string collection,string name,Revision expected,IReadOnlyList<string> equipment,string intent);
        Result<CompanionDevelopmentReceipt> ApplyPreset(string collection,string name,string individual,Revision expected,string intent);
        Result<EquipmentBatch> PreviewDismantle(string collection,IReadOnlyList<string> equipment);
        Result<EquipmentBatchReceipt> Dismantle(EquipmentBatch batch,string intent);
        Result<EquipmentBatchReceipt> GetDismantleReceipt(string collection,string intent);
    }
}
