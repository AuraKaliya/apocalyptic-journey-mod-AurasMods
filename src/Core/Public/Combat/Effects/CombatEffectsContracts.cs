using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Combat.Effects
{
    public enum CombatEffectKind { Damage, Heal, AddBuff, RemoveBuff, StateChanged, Resurrected, UnitRetired }
    public enum CombatOutcome { Applied, Immune, Resisted, ReviveHeal, Unapplied, Uncertain }
    public enum CombatTeam { Unknown, Players, Enemies }
    public enum CombatField { Health, MaximumHealth, Shield }
    [Flags] public enum CombatEvidence { None=0, NativeUnit=1, SourceDefinition=2, Executor=4, Owner=8, ReceivedInput=16,
        Filtered=32, Application=64, HealthWrite=128, ShieldWrite=256, NativeBuffLevel=512, FinalRemoval=1024 }
    public sealed class CombatUnitRef
    {
        public ScopeRef Battle { get; }
        public string InstanceId { get; }
        public long Generation { get; }
        internal CombatUnitRef(ScopeRef battle,string instance,long generation){Battle=battle;InstanceId=instance;Generation=generation;}
    }
    public sealed class CombatSource
    {
        public string DefinitionId { get; }
        public CombatUnitRef? Executor { get; }
        public OwnerRef? Owner { get; }
        public string OriginalTrigger { get; }
        internal CombatSource(string definition,CombatUnitRef? executor,OwnerRef? owner,string trigger)
        { DefinitionId=definition;Executor=executor;Owner=owner;OriginalTrigger=trigger; }
    }
    public sealed class BuffShare
    {
        public CombatSource? Source { get; }
        public OperationId? Operation { get; }
        public int Stacks { get; }
        internal BuffShare(CombatSource? source,OperationId? operation,int stacks){Source=source;Operation=operation;Stacks=stacks;}
    }
    public sealed class BuffSnapshot
    {
        public string Id { get; }
        public int Level { get; }
        public IReadOnlyList<BuffShare> Contributions { get; }
        public int Unassigned { get; }
        internal BuffSnapshot(string id,int level,IEnumerable<BuffShare> parts)
        { Id=id;Level=level;Contributions=Array.AsReadOnly(parts.ToArray());Unassigned=Contributions.Where(x=>x.Source==null||x.Source.Owner==null).Sum(x=>x.Stacks); }
    }
    public sealed class CombatUnitSnapshot
    {
        public CombatUnitRef Unit { get; }
        public string InstanceId=>Unit.InstanceId;
        public string Name { get; }
        public OwnerRef? Owner { get; }
        public CombatTeam Team { get; }
        public int CurHp { get; }
        public int MaxHp { get; }
        public int Defend { get; }
        public bool Dead { get; }
        public IReadOnlyList<BuffSnapshot> Buffs { get; }
        internal CombatUnitSnapshot(CombatUnitRef unit,string name,OwnerRef? owner,CombatTeam team,int hp,int max,int shield,bool dead,IEnumerable<BuffSnapshot> buffs)
        {Unit=unit;Name=name;Owner=owner;Team=team;CurHp=hp;MaxHp=max;Defend=shield;Dead=dead;Buffs=Array.AsReadOnly(buffs.ToArray());}
    }
    public sealed class CombatSnapshot
    {
        public ScopeRef Battle { get; }
        public Revision Revision { get; }
        public IReadOnlyList<CombatUnitSnapshot> Units { get; }
        internal CombatSnapshot(ScopeRef battle,long revision,IEnumerable<CombatUnitSnapshot> units)
        {Battle=battle;Revision=new Revision(revision);Units=Array.AsReadOnly(units.ToArray());}
    }
    public sealed class CombatDamageType
    {
        public string Id { get; }
        public bool IgnoresShield { get; }
        public bool CanUseTough { get; }
        public string Resource { get; }
        internal CombatDamageType(string id,bool ignoresShield,bool canUseTough,string resource)
        {Id=id;IgnoresShield=ignoresShield;CanUseTough=canUseTough;Resource=resource;}
    }
    /// <summary>Damage starts before the source multiplier. RemoveBuff accepts a positive count, or all=true.</summary>
    public sealed class CombatEffectRequest
    {
        public CombatEffectKind Kind { get; }
        public CombatUnitRef Executor { get; }
        public CombatUnitRef Target { get; }
        public string Source { get; }
        public string Type { get; }
        public int Amount { get; }
        public bool All { get; }
        public string OriginalTrigger { get; }
        public int MaximumRuleReentries { get; }
        public CombatEffectRequest(CombatEffectKind kind,CombatUnitRef executor,CombatUnitRef target,string source,int amount,string type,
            string originalTrigger="",bool all=false,int maximumRuleReentries=0)
        {Kind=kind;Executor=executor;Target=target;Source=source;Amount=amount;Type=type;OriginalTrigger=originalTrigger;All=all;MaximumRuleReentries=maximumRuleReentries;}
    }
    public sealed class DamageWindow
    {
        public CombatSource Source { get; }
        public CombatUnitRef Target { get; }
        public int Amount { get; }
        public string Type { get; }
        internal DamageWindow(CombatSource source,CombatUnitRef target,int amount,string type){Source=source;Target=target;Amount=amount;Type=type;}
    }
    public sealed class DamageEdit
    {
        public int? Amount { get; }
        public string? Type { get; }
        public DamageEdit(int? amount=null,string? type=null){Amount=amount;Type=type;}
    }
    public sealed class CombatSettlement
    {
        public OperationId Operation { get; internal set; }
        public StepId Step { get; internal set; }
        public StepId? ParentStep { get; internal set; }
        public CombatEffectKind Kind { get; internal set; }
        public CombatOutcome Outcome { get; internal set; }
        public CombatSource Source { get; internal set; }=null!;
        public CombatUnitRef Target { get; internal set; }=null!;
        public string RequestedType { get; internal set; }="";
        public string ActualType { get; internal set; }="";
        public int? Requested { get; internal set; }
        public int? ReceivedInput { get; internal set; }
        public int? HitInput { get; internal set; }
        public int? Filtered { get; internal set; }
        public int? Applied { get; internal set; }
        public int HealthBefore { get; internal set; }
        public int HealthAfter { get; internal set; }
        public int MaxHealthBefore { get; internal set; }
        public int MaxHealthAfter { get; internal set; }
        public int ShieldBefore { get; internal set; }
        public int ShieldAfter { get; internal set; }
        public int ShieldAbsorbed { get; internal set; }
        public int HealthLost { get; internal set; }
        public int Overkill { get; internal set; }
        public int Limited { get; internal set; }
        public int EffectiveHeal { get; internal set; }
        public int Overheal { get; internal set; }
        public int ShieldGained { get; internal set; }
        public int BuffBefore { get; internal set; }
        public int BuffAfter { get; internal set; }
        public int BuffDelta { get; internal set; }
        public bool HitConfirmed { get; internal set; }
        public bool? FinalDefeat { get; internal set; }
        public CombatEvidence Confirmed { get; internal set; }
        public string Evidence { get; internal set; }="";
        internal CombatSettlement(){}
        internal CombatSettlement ConfirmOwnerStack(int before,int after,int amount)
        {
            var confirmed=(CombatSettlement)MemberwiseClone();
            confirmed.BuffBefore=before;confirmed.BuffAfter=after;confirmed.BuffDelta=after-before;confirmed.Applied=amount;
            confirmed.Outcome=CombatOutcome.Applied;confirmed.Evidence="Authenticated late owner receipt for the original step";
            return confirmed;
        }
    }
    public sealed class CombatActionReceipt
    {
        public OperationId Operation { get; }
        public IReadOnlyList<CombatSettlement> Segments { get; }
        public bool Complete { get; }
        internal CombatActionReceipt(OperationId op,IEnumerable<CombatSettlement> records,bool complete)
        {Operation=op;Segments=Array.AsReadOnly(records.ToArray());Complete=complete;}
    }
    public static class CombatEffectPoints
    {
        public static readonly TransformPoint<DamageWindow,DamageEdit> DamageInput=new TransformPoint<DamageWindow,DamageEdit>("Combat.DamageInput");
        public static readonly TransformPoint<DamageWindow,DamageEdit> DamageApplication=new TransformPoint<DamageWindow,DamageEdit>("Combat.DamageApplication");
        public static readonly AppendPoint<CombatSettlement> DamageSettled=new AppendPoint<CombatSettlement>("Combat.DamageSettled");
        public static readonly AppendPoint<CombatSettlement> HealSettled=new AppendPoint<CombatSettlement>("Combat.HealSettled");
        public static readonly AppendPoint<CombatSettlement> BuffSettled=new AppendPoint<CombatSettlement>("Combat.BuffSettled");
        public static readonly AppendPoint<CombatActionReceipt> ActionSettled=new AppendPoint<CombatActionReceipt>("Combat.ActionSettled");
        public static readonly AppendPoint<CombatSettlement> UnitRetired=new AppendPoint<CombatSettlement>("Combat.UnitRetired");
    }
    public interface ICombatEffectsApi
    {
        Result<CombatSnapshot> GetCombatSnapshot(ScopeRef battle);
        Result<IReadOnlyList<CombatDamageType>> GetDamageTypes(ScopeRef battle);
        Result<CombatDamageType> RegisterDamageType(string nativeResourceId);
        Result<Unit> UnregisterDamageType(string nativeResourceId);
        Result<CombatActionReceipt> Submit(ScopeRef battle,string intentId,IReadOnlyList<CombatEffectRequest> segments);
        Result<StepId> DealDamage(IStagingContext write,CombatEffectRequest request);
        Result<StepId> Heal(IStagingContext write,CombatEffectRequest request);
        Result<StepId> AddBuff(IStagingContext write,CombatEffectRequest request);
        Result<StepId> RemoveBuff(IStagingContext write,CombatEffectRequest request);
        Result<CombatSettlement> GetSettlement(ScopeRef battle,OperationId operation,StepId step);
        Result<CombatActionReceipt> GetActionReceipt(ScopeRef battle,OperationId operation);
        Result<IReadOnlyList<CombatSettlement>> GetSettlements(ScopeRef battle);
        Result<IDisposable> SubscribeEvents(ScopeRef battle,Action<CombatSettlement> listener);
        Result<DrawReceipt> DrawCounted(RandomDrawRequest request,string intentId);
    }
}
