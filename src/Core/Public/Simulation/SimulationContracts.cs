using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Simulation
{
    public enum VisibleSide { LocalPlayer, Ally, Enemy }
    public enum SimulationTarget { Self, Selected, RandomEnemy }
    public sealed class VisibleBuff
    {
        public string Id { get; }
        public int Stacks { get; }
        internal VisibleBuff(string id, int stacks) { Id = id; Stacks = stacks; }
    }
    public sealed class VisibleUnit
    {
        public string InstanceId { get; }
        public string Name { get; }
        public VisibleSide Side { get; }
        public int Health { get; }
        public int MaxHealth { get; }
        public int Shield { get; }
        public bool Active { get; }
        /// <summary>The native attack-card selector accepted this unit when the snapshot was taken.</summary>
        public bool? SelectableByCard { get; }
        public IReadOnlyList<VisibleBuff> Buffs { get; }
        internal VisibleUnit(string id, string name, VisibleSide side, int hp, int max, int shield, bool active, IEnumerable<VisibleBuff>? buffs = null, bool? selectableByCard = null)
        { InstanceId = id; Name = name; Side = side; Health = hp; MaxHealth = max; Shield = shield; Active = active;
          SelectableByCard = selectableByCard; Buffs = Array.AsReadOnly(buffs?.OrderBy(b => b.Id, StringComparer.Ordinal).ToArray() ?? Array.Empty<VisibleBuff>()); }
        internal VisibleUnit With(int hp, int shield) => new VisibleUnit(InstanceId, Name, Side, hp, MaxHealth, shield, Active && hp > 0, Buffs, SelectableByCard);
    }
    public sealed class VisibleHandCard
    {
        public string InstanceId { get; }
        public string DefinitionId { get; }
        public string Name { get; }
        public int RequiredPower { get; }
        public int ChargedPower { get; }
        public bool Usable { get; }
        internal bool RecheckEnergy { get; set; }
        internal VisibleHandCard WithPower(int power)
        {
            bool allowed=power>=RequiredPower&&power>=ChargedPower;
            if(!RecheckEnergy||allowed==Usable)return this;
            return new VisibleHandCard(InstanceId,DefinitionId,Name,RequiredPower,ChargedPower,allowed,Target,
                UnavailableReason,LegalTargets){RecheckEnergy=true};
        }
        public string? UnavailableReason { get; }
        public IReadOnlyList<string>? LegalTargets { get; }
        public SimulationTarget Target { get; }
        internal VisibleHandCard(string id, string definition, string name, int required, int charged, bool usable, SimulationTarget target,
            string? unavailableReason = null, IEnumerable<string>? legalTargets = null)
        { InstanceId = id; DefinitionId = definition; Name = name; RequiredPower = required; ChargedPower = charged; Usable = usable; Target = target;
          UnavailableReason = unavailableReason; LegalTargets = legalTargets == null ? null : Array.AsReadOnly(legalTargets.ToArray()); }
    }
    /// <summary>A local player's visible projection. Hidden draw order and other players' hand contents are never included.</summary>
    public sealed class BattleSnapshot
    {
        public ScopeRef Battle { get; }
        public OwnerRef Player { get; }
        public Revision Revision { get; }
        public string ActorUnitId { get; }
        public bool CanPlay { get; }
        public int Power { get; }
        public int DrawCount { get; }
        public int DiscardCount { get; }
        public IReadOnlyList<VisibleHandCard> Hand { get; }
        public IReadOnlyList<VisibleUnit> Units { get; }
        internal object Boundary { get; }
        internal BattleSnapshot(ScopeRef battle, OwnerRef player, Revision revision, string actor, bool canPlay, int power,
            int drawCount, int discardCount, IEnumerable<VisibleHandCard> hand, IEnumerable<VisibleUnit> units, object boundary)
        {
            Battle = battle; Player = player; Revision = revision; ActorUnitId = actor; CanPlay = canPlay;
            Power = power; DrawCount = drawCount; DiscardCount = discardCount; Boundary = boundary;
            Hand = Array.AsReadOnly(hand.ToArray()); Units = Array.AsReadOnly(units.ToArray());
        }
    }
    public sealed class SimulationAction
    {
        public string CardInstance { get; }
        public string? TargetInstance { get; }
        public int Step { get; }
        internal object Session { get; }
        internal SimulationAction(string card, string? target, int step, object session)
        { CardInstance = card; TargetInstance = target; Step = step; Session = session; }
    }
    public sealed class SimulationHandle
    {
        public string Id { get; }
        internal SimulationHandle(string id) => Id = id;
    }
    public sealed class SimulationGap
    {
        public string Operation { get; }
        public string Reason { get; }
        internal SimulationGap(string operation, string reason) { Operation = operation; Reason = reason; }
    }
    public sealed class SimulationDelta
    {
        public string ObjectId { get; }
        public string Field { get; }
        public int Before { get; }
        public int After { get; }
        public bool IsText { get; }
        public string? BeforeText { get; }
        public string? AfterText { get; }
        internal SimulationDelta(string id, string field, int before, int after)
        { ObjectId = id; Field = field; Before = before; After = after; }
        internal SimulationDelta(string id, string field, string? before, string? after)
        { ObjectId = id; Field = field; IsText = true; BeforeText = before; AfterText = after; }
    }
    public sealed class SimulationStep
    {
        public int Index { get; }
        public BattleSnapshot Snapshot { get; }
        public IReadOnlyList<SimulationDelta> Changes { get; }
        public IReadOnlyList<string> UsedRandomInputs { get; }
        public SimulationGap? FirstGap { get; }
        public SimulationEstimate? Estimate { get; }
        internal SimulationStep(int index, BattleSnapshot snapshot, IEnumerable<SimulationDelta> changes,
            IEnumerable<string> inputs, SimulationGap? gap,SimulationEstimate? estimate=null)
        {
            Index = index; Snapshot = snapshot; Changes = Array.AsReadOnly(changes.ToArray());
            UsedRandomInputs = Array.AsReadOnly(inputs.ToArray()); FirstGap = gap; Estimate=estimate;
        }
    }

    /// <summary>One isolated step, linked to its completed prefix. No command or live battle handle.</summary>
    public sealed class SimulationBranch
    {
        public SimulationBranch? Parent { get; }
        public string CardInstance { get; }
        public string? TargetInstance { get; }
        public int Depth { get; }
        public SimulationStep Result { get; }
        internal SimulationBranch(SimulationBranch? parent, SimulationAction action, SimulationStep result)
        {
            Parent=parent; CardInstance=action.CardInstance; TargetInstance=action.TargetInstance;
            Depth=(parent?.Depth??0)+1; Result=result;
        }
    }

    /// <summary>One hypothetical sequence of random choices. Never consumed by the live game or caller's session.</summary>
    public sealed class SimulationOutcome
    {
        public IReadOnlyList<string> Targets {get;}
        public SimulationStep Step {get;}
        internal SimulationOutcome(string[] targets,SimulationStep step)
        {Targets=Array.AsReadOnly(targets);Step=step;}
    }
    public sealed class SimulationOutcomes
    {
        public IReadOnlyList<SimulationOutcome> Items {get;}
        public bool Truncated {get;}
        internal SimulationOutcomes(List<SimulationOutcome> items,bool truncated)
        {Items=items.AsReadOnly();Truncated=truncated;}
    }
    public interface ISimulationApi
    {
        Result<BattleSnapshot> CaptureBattle(ScopeRef battle, OwnerRef perspective);
        /// <summary>Explore up to 3 steps and 96 branches. Unknown continuations are terminal.</summary>
        Result<IReadOnlyList<SimulationBranch>> ExploreBattle(BattleSnapshot snapshot, int depth, int budget);
        Result<SimulationHandle> CreateSimulation(BattleSnapshot snapshot);
        Result<IReadOnlyList<SimulationAction>> ListCandidates(SimulationHandle session);
        Result<SimulationOutcomes> ExploreOutcomes(SimulationHandle session,SimulationAction action,int budget);
        /// <summary>Each random input is the concrete observed target ID. A missing rule/input returns the first gap and retains the last complete state.</summary>
        Result<SimulationStep> StepSimulation(SimulationHandle session, SimulationAction action, IReadOnlyList<string> randomInputs);
        Result<IReadOnlyList<SimulationDelta>> CompareStep(BattleSnapshot expected, BattleSnapshot actual);
        Result<Unit> CloseSimulation(SimulationHandle session);
    }
}
