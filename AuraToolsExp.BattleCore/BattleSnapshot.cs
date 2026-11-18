using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace AuraToolsExp.BattleCore;

public enum EntityKind : byte { Adventure, Battle, Interaction, ControlBudget, Unit, Card, Skill, Buff, Intent, Relic, Blessing, Difficulty, Listener, PendingEffect, StateBlock }
public enum StateLifetime : byte { Adventure, Battle, Turn, Instance, Continuation }
public enum CardZoneKind : byte { PermanentDeck, Reserve, Draw, Hand, Discard, Exhausted, InPlay, PendingCreation }
public enum DecisionBoundary : byte { Action, Selection, PostAction, BattleSettlement, AdventureTerminal, AdventureChoice, AdventureTransition, ExternalRandom }

public sealed class RuleIdentity
{
    public RuleIdentity(string universeHash, string encodingHash, string scenarioHash)
    { UniverseHash = Require.Hash(universeHash, nameof(universeHash)); EncodingHash = Require.Hash(encodingHash, nameof(encodingHash)); ScenarioHash = Require.Hash(scenarioHash, nameof(scenarioHash)); }
    public string UniverseHash { get; }
    public string EncodingHash { get; }
    public string ScenarioHash { get; }
}

public sealed class ExecutionStamp
{
    public ExecutionStamp(string runId, string battleId, string controlSessionId, long revision)
    {
        RunId = Require.Text(runId, nameof(runId)); BattleId = Require.Text(battleId, nameof(battleId));
        ControlSessionId = Require.Text(controlSessionId, nameof(controlSessionId));
        if (revision < 0) throw new ArgumentOutOfRangeException(nameof(revision));
        Revision = revision;
    }
    public string RunId { get; }
    public string BattleId { get; }
    public string ControlSessionId { get; }
    public long Revision { get; }
    public bool Matches(ExecutionStamp other) => other != null && RunId == other.RunId && BattleId == other.BattleId && ControlSessionId == other.ControlSessionId && Revision == other.Revision;
}

public sealed class StateEntity
{
    public StateEntity(long id, EntityKind kind, string definition, long ownerId, StateLifetime lifetime, IEnumerable<KeyValuePair<string, StateValue>> fields)
    {
        if (id <= 0 || ownerId < 0) throw new ArgumentOutOfRangeException(nameof(id));
        Id = id; Kind = Require.Defined(kind); Definition = Require.Text(definition, nameof(definition)); OwnerId = ownerId;
        Lifetime = Require.Defined(lifetime); Fields = Require.Fields(fields);
        References = Fields.Values.SelectMany(v => v.Kind == StateValueKind.EntityReference ? new[] { v.AsReference() } :
            v.Kind == StateValueKind.ReferenceList ? v.AsReferences() : Array.Empty<long>()).Concat(new[] { ownerId }).Where(id => id != 0).ToArray();
    }
    public long Id { get; }
    public EntityKind Kind { get; }
    public string Definition { get; }
    public long OwnerId { get; }
    public StateLifetime Lifetime { get; }
    public IReadOnlyDictionary<string, StateValue> Fields { get; }
    internal long[] References { get; }
    public StateEntity WithField(string key, StateValue value)
    {
        var fields = Fields.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        fields[key] = value;
        return new StateEntity(Id, Kind, Definition, OwnerId, Lifetime, fields);
    }
}

public sealed class CardZone
{
    public CardZone(long ownerId, CardZoneKind kind, IEnumerable<long> cards)
    {
        if (ownerId <= 0) throw new ArgumentOutOfRangeException(nameof(ownerId));
        OwnerId = ownerId; Kind = Require.Defined(kind); Cards = Require.Freeze(cards);
        // Native piles are ordered occurrences. Overflow can append the same
        // DataConfig more than once; identity does not imply one occurrence.
        if (Cards.Any(x => x <= 0)) throw new ArgumentException("Invalid card-zone identities.");
    }
    public long OwnerId { get; }
    public CardZoneKind Kind { get; }
    public IReadOnlyList<long> Cards { get; }
}

public sealed class RandomStreamState
{
    public RandomStreamState(int id, string algorithm, IEnumerable<byte> state)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        Id = id; Algorithm = Require.Text(algorithm, nameof(algorithm)); State = Require.Freeze(state);
        if (State.Count == 0) throw new ArgumentException("Random state is missing.");
    }
    public int Id { get; }
    public string Algorithm { get; }
    public IReadOnlyList<byte> State { get; }
}

public sealed class ContinuationFrame
{
    public ContinuationFrame(long id, string program, int instruction, long ownerId, string parentActionId,
        IEnumerable<KeyValuePair<string, StateValue>> locals, IEnumerable<KeyValuePair<string, StateValue>> committedEffects, SelectionPrompt? prompt = null)
    {
        if (id <= 0 || ownerId < 0 || instruction < 0) throw new ArgumentOutOfRangeException(nameof(id));
        Id = id; Program = Require.Text(program, nameof(program)); Instruction = instruction; OwnerId = ownerId;
        ParentActionId = Require.Text(parentActionId, nameof(parentActionId)); Locals = Require.Fields(locals);
        CommittedEffects = Require.Fields(committedEffects); Prompt = prompt;
    }
    public long Id { get; }
    public string Program { get; }
    public int Instruction { get; }
    public long OwnerId { get; }
    public string ParentActionId { get; }
    public IReadOnlyDictionary<string, StateValue> Locals { get; }
    public IReadOnlyDictionary<string, StateValue> CommittedEffects { get; }
    public SelectionPrompt? Prompt { get; }
}

/// <summary>Immutable captured/simulated state. Structural validity is not native-rule certification.</summary>
public sealed class BattleSnapshot
{
    public const int MaximumEntities = 65536;
    public BattleSnapshot(RuleIdentity rules, ExecutionStamp execution, DecisionBoundary boundary,
        IEnumerable<StateEntity> entities, IEnumerable<CardZone> zones, IEnumerable<RandomStreamState> randomStreams,
        IEnumerable<KeyValuePair<string, int>> randomAliases, IEnumerable<ContinuationFrame> frames)
    {
        Rules = rules ?? throw new ArgumentNullException(nameof(rules)); Execution = execution ?? throw new ArgumentNullException(nameof(execution));
        Boundary = Require.Defined(boundary);
        var entityArray = (entities ?? throw new ArgumentNullException(nameof(entities))).ToArray();
        if (entityArray.Length > MaximumEntities || entityArray.Any(x => x == null)) throw new ArgumentException("Entity inventory is invalid.");
        var lookup = entityArray.ToDictionary(x => x.Id);
        Entities = Require.Freeze(entityArray.OrderBy(x => x.Id));
        foreach (var kind in new[] { EntityKind.Adventure, EntityKind.Battle, EntityKind.Interaction, EntityKind.ControlBudget })
            if (Entities.Count(x => x.Kind == kind) != 1) throw new ArgumentException("A unique global entity is required: " + kind);
        void CheckRef(long id) { if (id != 0 && !lookup.ContainsKey(id)) throw new ArgumentException("Dangling entity reference: " + id); }
        void CheckFields(IReadOnlyDictionary<string, StateValue> fields)
        {
            foreach (var value in fields.Values)
            {
                if (value.Kind == StateValueKind.EntityReference) CheckRef(value.AsReference());
                if (value.Kind == StateValueKind.ReferenceList) foreach (var id in value.AsReferences()) CheckRef(id);
            }
        }
        foreach (var entity in Entities) foreach (var reference in entity.References) CheckRef(reference);
        Zones = Require.Freeze(zones.OrderBy(x => x.OwnerId).ThenBy(x => x.Kind));
        var zoneKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var zone in Zones)
        {
            CheckRef(zone.OwnerId);
            if (!zoneKeys.Add(zone.OwnerId + ":" + (byte)zone.Kind)) throw new ArgumentException("Duplicate card zone.");
            foreach (var id in zone.Cards)
            { CheckRef(id); if (lookup[id].Kind != EntityKind.Card) throw new ArgumentException("Card zone references a non-card entity."); }
        }
        RandomStreams = Require.Freeze(randomStreams.OrderBy(x => x.Id));
        var streamIds = new HashSet<int>();
        foreach (var stream in RandomStreams) if (!streamIds.Add(stream.Id)) throw new ArgumentException("Duplicate physical random stream.");
        var aliases = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var pair in randomAliases)
        {
            if (!streamIds.Contains(pair.Value)) throw new ArgumentException("Random alias references a missing physical stream.");
            aliases.Add(Require.Text(pair.Key, "alias"), pair.Value);
        }
        RandomAliases = new ReadOnlyDictionary<string, int>(aliases);
        Frames = Require.Freeze(frames);
        var frameIds = new HashSet<long>(); var promptIds = new HashSet<long>();
        foreach (var frame in Frames)
        {
            if (!frameIds.Add(frame.Id)) throw new ArgumentException("Duplicate continuation frame.");
            CheckRef(frame.OwnerId); CheckFields(frame.Locals); CheckFields(frame.CommittedEffects);
            if (frame.Prompt == null) continue;
            if (!promptIds.Add(frame.Prompt.Id)) throw new ArgumentException("Duplicate prompt identity.");
            foreach (var id in frame.Prompt.Candidates) CheckRef(id);
        }
        if (boundary == DecisionBoundary.Selection && Frames.All(x => x.Prompt == null) && !global::AuraToolsExp.BattleCore.Rules.NativeCoroutineState.HasOwnedSelection(lookup, rules, execution)) throw new ArgumentException("Selection boundary has no pending prompt.");
    }
    public RuleIdentity Rules { get; }
    public ExecutionStamp Execution { get; }
    public DecisionBoundary Boundary { get; }
    public IReadOnlyList<StateEntity> Entities { get; }
    public IReadOnlyList<CardZone> Zones { get; }
    public IReadOnlyList<RandomStreamState> RandomStreams { get; }
    public IReadOnlyDictionary<string, int> RandomAliases { get; }
    public IReadOnlyList<ContinuationFrame> Frames { get; }
    public SnapshotBuilder Fork() => new(this);
}

public sealed class SnapshotBuilder
{
    public SnapshotBuilder(BattleSnapshot snapshot)
    {
        using var timing = RulePerformance.Measure("snapshot.fork");
        if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
        Rules = snapshot.Rules; Execution = snapshot.Execution; Boundary = snapshot.Boundary;
        Entities = new StateEntityMap(snapshot.Entities); Zones = snapshot.Zones.ToList();
        RandomStreams = snapshot.RandomStreams.ToList(); RandomAliases = snapshot.RandomAliases.ToDictionary(x => x.Key, x => x.Value);
        Frames = snapshot.Frames.ToList();
    }
    public RuleIdentity Rules { get; set; }
    public ExecutionStamp Execution { get; set; }
    public DecisionBoundary Boundary { get; set; }
    private SnapshotBuilder(SnapshotBuilder source)
    {
        Rules = source.Rules; Execution = source.Execution; Boundary = source.Boundary; Entities = source.Entities.Fork();
        Zones = source.Zones.ToList(); RandomStreams = source.RandomStreams.ToList(); RandomAliases = new Dictionary<string, int>(source.RandomAliases); Frames = source.Frames.ToList();
    }
    public StateEntityMap Entities { get; }
    public List<CardZone> Zones { get; }
    public List<RandomStreamState> RandomStreams { get; }
    public Dictionary<string, int> RandomAliases { get; }
    public List<ContinuationFrame> Frames { get; }
    internal SnapshotBuilder ValidatedFork() { Validate(); return new SnapshotBuilder(this); }
    internal void Validate()
    {
        using var timing = RulePerformance.Measure("snapshot.incremental-validation");
        if (Rules == null || Execution == null) throw new ArgumentException("Snapshot identities are required."); Require.Defined(Boundary);
        Entities.Validate();
        void Reference(long id) { if (id != 0 && !Entities.ContainsKey(id)) throw new ArgumentException("Dangling entity reference: " + id); }
        void Fields(IReadOnlyDictionary<string, StateValue> values)
        { foreach (var value in values.Values) { if (value.Kind == StateValueKind.EntityReference) Reference(value.AsReference()); else if (value.Kind == StateValueKind.ReferenceList) foreach (var id in value.AsReferences()) Reference(id); } }
        var zones = new HashSet<string>(StringComparer.Ordinal);
        foreach (var zone in Zones)
        {
            Reference(zone.OwnerId); if (!zones.Add(zone.OwnerId + ":" + (byte)zone.Kind)) throw new ArgumentException("Duplicate card zone.");
            foreach (var id in zone.Cards) { Reference(id); if (Entities[id].Kind != EntityKind.Card) throw new ArgumentException("Card zone references a non-card entity."); }
        }
        var streams = new HashSet<int>(); foreach (var stream in RandomStreams) if (!streams.Add(stream.Id)) throw new ArgumentException("Duplicate physical random stream.");
        foreach (var pair in RandomAliases) { Require.Text(pair.Key, "alias"); if (!streams.Contains(pair.Value)) throw new ArgumentException("Random alias references a missing physical stream."); }
        var frames = new HashSet<long>(); var prompts = new HashSet<long>();
        foreach (var frame in Frames)
        {
            if (!frames.Add(frame.Id)) throw new ArgumentException("Duplicate continuation frame."); Reference(frame.OwnerId); Fields(frame.Locals); Fields(frame.CommittedEffects);
            if (frame.Prompt == null) continue; if (!prompts.Add(frame.Prompt.Id)) throw new ArgumentException("Duplicate prompt identity."); foreach (var id in frame.Prompt.Candidates) Reference(id);
        }
        if (Boundary == DecisionBoundary.Selection && Frames.All(f => f.Prompt == null) && !global::AuraToolsExp.BattleCore.Rules.NativeCoroutineState.HasOwnedSelection(Entities, Rules, Execution)) throw new ArgumentException("Selection boundary has no pending prompt.");
        Entities.Validated();
    }
    public BattleSnapshot Build()
    {
        using var timing = RulePerformance.Measure("snapshot.build");
        return new(Rules, Execution, Boundary, Entities.Values, Zones, RandomStreams, RandomAliases, Frames);
    }
}
