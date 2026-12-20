using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>A provider's immutable published table declares grades, pools, slots, stat ranges and prices.</summary>
public sealed class EquipmentDrawDefinition
{
    public string LocalId {get;}
    public string Collection {get;}
    public string Material {get;}
    public PublishedResourceRef Table {get;}
    public EquipmentBattlePlan? Battle {get;private set;}
    public EquipmentDrawDefinition(string localId,string collection,string material,PublishedResourceRef table)
    {LocalId=localId;Collection=collection;Material=material;Table=table;}
    public EquipmentDrawDefinition WithBattle(EquipmentBattlePlan plan)=>new EquipmentDrawDefinition(LocalId,Collection,Material,Table){Battle=plan??throw new System.ArgumentNullException(nameof(plan))};
}

public sealed class EquipmentDrawPiece
{
    public string LocalId {get;}
    public string Set {get;}
    public string Slot {get;}
    public string Name {get;}
    public string IconPath {get;}
    internal EquipmentDrawPiece(string id,string set,string slot,string name,string icon)
    {LocalId=id;Set=set;Slot=slot;Name=name;IconPath=icon;}
}

public sealed class EquipmentDrawPool
{
    public string Id {get;}
    public string Name {get;}
    public IReadOnlyDictionary<string,string> Sets {get;}
    internal EquipmentDrawPool(string id,string name,Dictionary<string,string> sets)
    {Id=id;Name=name;Sets=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(sets);}
}

public sealed class EquipmentThreshold
{
    public string Set {get;}
    public int Required {get;}
    public string Description {get;}
    internal EquipmentThreshold(string set,int required,string description){Set=set;Required=required;Description=description;}
}
public sealed class EquipmentDrawRegistration
{
    public IReadOnlyList<EquipmentThreshold> Thresholds {get;internal set;}=System.Array.Empty<EquipmentThreshold>();
    public string Id {get;}
    public Revision Revision {get;}
    public EquipmentDrawDefinition Definition {get;}
    public IReadOnlyList<EquipmentDrawPiece> Pieces {get;}
    public IReadOnlyList<EquipmentDrawPool> Pools {get;}
    public IReadOnlyList<int> UpgradeCosts {get;}
    public IReadOnlyDictionary<int,int> BaseReturn {get;}
    public int RefundPercent {get;}
    internal EquipmentDrawRegistration(string id,long version,EquipmentDrawDefinition definition,IEnumerable<EquipmentDrawPiece> pieces,
        IEnumerable<EquipmentDrawPool> pools,IEnumerable<int> costs,Dictionary<int,int> yields,int refund)
    {Id=id;Revision=new Revision(version);Definition=definition;Pieces=System.Array.AsReadOnly(pieces.ToArray());
     Pools=System.Array.AsReadOnly(pools.ToArray());UpgradeCosts=System.Array.AsReadOnly(costs.ToArray());
     BaseReturn=new System.Collections.ObjectModel.ReadOnlyDictionary<int,int>(yields);RefundPercent=refund;}
}

public sealed class EquipmentDrawState
{
    public string Pool {get;}
    public string Target {get;}
    public int RarityPity {get;}
    public bool TargetGuaranteed {get;}
    public int Count {get;}
    public int Cost {get;}
    public int Capacity {get;}
    public int Stored {get;}
    public int ThreeStarHardPity {get;internal set;}
    public int MinimumTwoStar {get;internal set;}
    public int TargetPercent {get;internal set;}
    public int? Truth {get;internal set;}
    public string? Pending {get;}
    public string? LastCompleted {get;internal set;}
    public Revision Revision {get;}
    internal EquipmentDrawState(string pool,string target,int pity,bool guarantee,int count,int cost,int cap,int stored,string? pending,long revision)
    {Pool=pool;Target=target;RarityPity=pity;TargetGuaranteed=guarantee;Count=count;Cost=cost;Capacity=cap;Stored=stored;Pending=pending;Revision=new Revision(revision);}
}

public sealed class EquipmentStatRoll
{
    public string Stat {get;}
    public int Amount {get;}
    public EquipmentStatRoll(string stat,int amount){Stat=stat;Amount=amount;}
}

public sealed class EquipmentDrawReceipt
{
    public string Intent {get;}
    public string Profile {get;}
    public string Pool {get;}
    public string Target {get;}
    public string State {get;}
    public int Cost {get;}
    public int? TruthBefore {get;}
    public int? TruthAfter {get;}
    public IReadOnlyList<string> ItemIds {get;}
    public string Message {get;}
    internal EquipmentDrawReceipt(string intent,string profile,string pool,string target,string state,int cost,int? before,int? after,IEnumerable<string> ids,string message)
    {Intent=intent;Profile=profile;Pool=pool;Target=target;State=state;Cost=cost;TruthBefore=before;TruthAfter=after;ItemIds=System.Array.AsReadOnly(ids.ToArray());Message=message;}
}

/// <summary>All draws spend the original local profile's truth. A pending intent owns its frozen item identities and reserves storage space.</summary>
public interface ICompanionEquipmentDrawApi
{
    Result<EquipmentDrawRegistration> Register(EquipmentDrawDefinition table);
    Result<EquipmentDrawRegistration> Update(EquipmentDrawRegistration original,EquipmentDrawDefinition table);
    Result<Unit> Withdraw(EquipmentDrawRegistration original);
    Result<EquipmentDrawState> GetState(string catalog);
    Result<CompanionDevelopmentReceipt> SelectTarget(string catalog,string pool,string set,Revision expected,string intent);
    Result<EquipmentDrawReceipt> Draw(string catalog,Revision expected,string intent);
    Result<EquipmentDrawReceipt> Recover(string collection,string intent);
    Result<EquipmentDrawReceipt> GetReceipt(string collection,string intent);
    Result<IReadOnlyList<EquipmentStatRoll>> GetStats(string collection,string item);
}
