using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class NativeActionResult
{
    internal NativeActionResult(BattleSnapshot snapshot, string[] trace) { Snapshot = snapshot; Trace = Array.AsReadOnly(trace); }
    public BattleSnapshot Snapshot { get; }
    public IReadOnlyList<string> Trace { get; }
}

/// <summary>
/// Saved card/intent execution with content, callbacks, BUFFs and command fences.
/// Unbound capabilities reject the branch; they are never silently skipped.
/// </summary>
public sealed partial class NativeBattleEnvironment : INativeScriptCombatEffects, INativeLifecycleHost, INativeBuffRuntimeHost, INativeHitFeedback
{
    private SnapshotBuilder state;
    private readonly Dictionary<string, RuleProgram> programs;
    private readonly RuleProgramSet programSet;
    private readonly Dictionary<string, JObject> definitions;
    private readonly HashSet<string> compiled;
    private readonly Dictionary<string, JObject> bindings;
    private readonly IReadOnlyDictionary<string, NativeDamageType> damageTypes;
    private readonly NativeBuffCatalogue buffCatalogue;
    private readonly NativeBuffTransport buffTransport;
    private readonly IReadOnlyDictionary<string, StateValue> presentationAssets;
    private readonly long battle, adventure, interaction;
    private long player;
    private readonly JObject? adventureManifest;
    private readonly CultureInfo culture;
    private const string Prefix = "simulation/basic-action/";
    private static readonly IReadOnlyDictionary<string, StateValue> Empty = new Dictionary<string, StateValue>();
    /// <summary>Compile-time symbol enumeration. No world, native method or rule body is executed.</summary>
    public static IReadOnlyCollection<string> CompilePrimitiveSymbols(RuleArchiveCandidate catalogue,IEnumerable<RuleProgram> bundle)
        =>new NativeBattleEnvironment(catalogue,bundle).AllBindings.Select(p=>p.Key).Distinct(StringComparer.Ordinal).ToArray();
    private NativeBattleEnvironment(RuleArchiveCandidate catalogue,IEnumerable<RuleProgram> bundle)
    {
        state=null!;programs=bundle.ToDictionary(p=>p.Id,StringComparer.Ordinal);programSet=new RuleProgramSet(programs.Values);definitions=new Dictionary<string,JObject>();compiled=new HashSet<string>();bindings=new Dictionary<string,JObject>();
        damageTypes=new Dictionary<string,NativeDamageType>();buffCatalogue=NativeBuffCatalogue.Read(catalogue);buffTransport=NativeBuffTransport.Read(catalogue);presentationAssets=Empty;culture=CultureInfo.InvariantCulture;
        battle=adventure=interaction=player=0;adventureManifest=null;
    }

    public NativeBattleEnvironment(BattleSnapshot input, RuleArchiveCandidate catalogue, IReadOnlyDictionary<string, NativeDamageType> damageTypes)
    {
        adventureManifest=JObject.Parse(Encoding.UTF8.GetString(catalogue.Files["campaign.json"].ToArray()));
        state = input.Fork(); this.damageTypes = new System.Collections.ObjectModel.ReadOnlyDictionary<string, NativeDamageType>(damageTypes.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
        buffCatalogue = NativeBuffCatalogue.Read(catalogue); buffTransport = NativeBuffTransport.Read(catalogue); presentationAssets = NativeBuffPresentation.ReadAssets(catalogue);
        programs = catalogue.Programs.Concat(NativeActionPrograms.All).Concat(NativeAsyncPrograms.All).Concat(NativeIntentPrograms.All).Concat(NativeLifecyclePrograms.All).Concat(NativeEnemyDeathPrograms.All).Concat(NativeBuffPrograms.All).Concat(NativeVitalPrograms.All).Concat(NativeRoleWatchers.Programs).Concat(NativeP2Programs.All).Concat(NativeAdventurePrograms.All).Concat(NativeAdventureScriptPrograms.All).Concat(NativeAdventureUiPrograms.All).Concat(NativeBattleEntryPrograms.All).Concat(NativeAdventureStoragePrograms.All).Concat(NativeAdventureRecoveryPrograms.All).Concat(NativeSkillPrograms.Framework).Concat(NativeSkillEffectsPrograms.Framework).GroupBy(p => p.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => {
            if (g.Select(p => p.Fingerprint).Distinct().Count() != 1) throw new NotSupportedException("Framework program changed; re-export the candidate rule package."); return g.First(); }, StringComparer.Ordinal);
        programSet = new RuleProgramSet(programs.Values);
        definitions = Encoding.UTF8.GetString(catalogue.Files["definitions.jsonl"].ToArray()).Split('\n').Where(s => s.Length > 0).Select(JObject.Parse).ToDictionary(d => (string)d["hash"]!, StringComparer.Ordinal);
        var coverage = Encoding.UTF8.GetString(catalogue.Files["coverage.jsonl"].ToArray()).Split('\n').Where(s => s.Length > 0).Select(JObject.Parse).ToArray();
        compiled = new HashSet<string>(coverage.Select(d => (string)d["id"]!).Where(id => id.StartsWith("compiled:", StringComparison.Ordinal)), StringComparer.Ordinal);
        bindings = coverage.Where(d => ((string)d["id"]!).StartsWith("binding:", StringComparison.Ordinal)).ToDictionary(d => (string)d["id"]!, StringComparer.Ordinal);
        battle = Entity(EntityKind.Battle); adventure = Entity(EntityKind.Adventure); interaction = Entity(EntityKind.Interaction);
        player = Ref(battle, "localPlayer"); culture = CultureInfo.GetCultureInfo(Field(adventure, NativeDifficultyPrograms.CultureField).AsText());
    }
    private NativeBattleEnvironment(SnapshotBuilder branch, NativeBattleEnvironment owner)
    { state = branch; programs = owner.programs; programSet = owner.programSet; definitions = owner.definitions; compiled = owner.compiled; bindings = owner.bindings; damageTypes = owner.damageTypes; buffCatalogue = owner.buffCatalogue; buffTransport = owner.buffTransport; presentationAssets = owner.presentationAssets; battle = owner.battle; adventure = owner.adventure; interaction = owner.interaction; player = branch.Entities[battle].Fields["localPlayer"].AsReference(); culture = owner.culture;adventureManifest=owner.adventureManifest; }
    internal NativeBattleEnvironment WithSnapshot(BattleSnapshot snapshot)
    {
        if (snapshot.Rules.UniverseHash != state.Rules.UniverseHash || snapshot.Rules.EncodingHash != state.Rules.EncodingHash || snapshot.Rules.ScenarioHash != state.Rules.ScenarioHash)
            throw new ArgumentException("A different frozen rule context requires a new environment.");
        var branch = snapshot.Fork();
        if (!branch.Entities.TryGetValue(battle, out var battleRoot) || battleRoot.Kind != EntityKind.Battle ||
            !branch.Entities.TryGetValue(adventure, out var adventureRoot) || adventureRoot.Kind != EntityKind.Adventure ||
            !branch.Entities.TryGetValue(interaction, out var interactionRoot) || interactionRoot.Kind != EntityKind.Interaction ||
            adventureRoot.Fields[NativeDifficultyPrograms.CultureField].AsText() != culture.Name)
            throw new ArgumentException("The world's roots or numeric culture differ from its rule context.");
        // The parsed catalogue, programs and effect assets are read-only. Every
        // operation still receives a fresh branch, including the current actor.
        return new NativeBattleEnvironment(branch, this);
    }
    private long Entity(EntityKind kind) => state.Entities.Values.Single(e => e.Kind == kind).Id;
    private StateValue Field(long id, string key) => state.Entities[id].Fields[key];
    private long Ref(long id, string key) => Field(id, key).AsReference();
    private int Int(long id, string key) => Field(id, key).AsInt32();
    private bool Bool(long id, string key) => Field(id, key).AsBoolean();
    private void Write(long id, string key, StateValue value) => state.Entities[id] = state.Entities[id].WithField(key, value);
    private void RemoveFields(long id, Func<string, bool> predicate)
    { var e = state.Entities[id]; state.Entities[id] = new StateEntity(e.Id, e.Kind, e.Definition, e.OwnerId, e.Lifetime, e.Fields.Where(p => !predicate(p.Key))); }
    private string Id(long unit) => Field(unit, "unit/InstanceId").AsText();
    private float Dynamic(long id, string name, float fallback) => state.Entities[id].Fields.TryGetValue("status/dynamic/" + name, out var value) ? value.AsFloat32() : fallback;
    private int Variable(long config, string name) => NativeCilPrimitives.TryRead(state.Entities[config], name, out var value) ? int.Parse(NativeCilPrimitives.Text(value)!, culture) : 0;
    private JToken Definition(long config) => state.Entities[config].Definition=="native:empty-status-config"?new JObject():definitions.TryGetValue(state.Entities[config].Definition, out var row) ? row["fields"]! : throw new NotSupportedException("Effective definition is not in the frozen catalogue.");
    private void Zone(CardZoneKind kind, IEnumerable<long> cards) { var index = state.Zones.FindIndex(z => z.OwnerId == PersistentCardOwner && z.Kind == kind); if (index < 0) throw new InvalidOperationException("Missing zone.");var values=cards.ToArray();if(kind==CardZoneKind.Hand&&!state.Zones[index].Cards.SequenceEqual(values)&&state.Entities[battle].Fields.TryGetValue("hand/version",out var version))Write(battle,"hand/version",StateValue.Int32(unchecked(version.AsInt32()+1)));state.Zones[index] = new CardZone(PersistentCardOwner, kind, values); }
    private List<long> Cards(CardZoneKind kind) => state.Zones.Single(z => z.OwnerId == PersistentCardOwner && z.Kind == kind).Cards.ToList();
    private void Trace(string text)
    {
        var pages = state.Entities[battle].Fields.TryGetValue(Prefix + "tracePages", out var value) ? value.AsReferences().ToList() : new List<long>();
        var remaining = text + "\n";
        while (remaining.Length > 0)
        {
            var id = pages.Count == 0 ? 0 : pages[pages.Count - 1]; var old = id == 0 ? "" : state.Entities[id].Fields["text"].AsText();
            if (id == 0 || old.Length == 16000)
            {
                id = CilHeap.Next(state); pages.Add(id); old = "";
                state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "aura:action-trace/v1", battle, StateLifetime.Continuation, new Dictionary<string, StateValue>());
            }
            var count = Math.Min(16000 - old.Length, remaining.Length);
            state.Entities[id] = state.Entities[id].WithField("text", StateValue.Text(old + remaining.Substring(0, count))); remaining = remaining.Substring(count);
        }
        Write(battle, Prefix + "tracePages", StateValue.References(pages));
    }
    private void EnsureCached(long config, string phase)
    {
        var executor = Ref(config, "executor"); if (state.Entities[executor].Fields.ContainsKey("program/" + phase) || state.Entities[executor].Fields.ContainsKey("lua/function/" + phase)) return;
        var key = "binding:" + Field(config, "dataType").AsText() + "/" + Field(config, "definitionId").AsText() + "/" + phase;
        if (!bindings.TryGetValue(key, out var binding) || binding["method"] is not JObject method) return;
        if ((string?)method["assembly"] != "AllScripts" || method["targetType"]?.Type != JTokenType.Null || (int?)method["invocationCount"] != 1)
            throw new NotSupportedException("Lazy script cache requires a different delegate binding.");
        var name = (string)method["type"]! + "." + (string)method["method"]!;
        var id = NativeScriptDelegate.GetOrCreate(state, name);
        Write(executor, "program/" + phase, StateValue.Reference(id));
    }
    public void Emit(string name, string payloadType, IReadOnlyDictionary<string, StateValue> payload)
    {
        Trace("event:" + name + ":" + payloadType);
        if (!state.Entities[battle].Fields.TryGetValue("listeners/" + name, out var listeners)) return;
        foreach (var id in listeners.AsReferences())
        {
            var listener = state.Entities[id]; if (listener.Fields.TryGetValue("isDisposed", out var disposed) && disposed.AsBoolean()) continue;
            var method = listener.Fields["method"].AsText();
            if (Int(battle, "action/routerGameplaySubscribers") == 0 && Field(battle, "action/routerAssembly").AsText() == "6c765ccb7a125ae205942e40db5624f87cbeab8ff17493667643c470cb0e966b" &&
                listener.Fields["assembly"].AsText() == "Aura.Shared" && (method == "AuraShared.Core.AuraCardActionTransactionRouter.OnNativeStarted" || method == "AuraShared.Core.AuraCardActionTransactionRouter.OnCommitted")) continue;
            throw new NotSupportedException("Unbound gameplay event listener: " + name + "/" + method);
        }
    }
    public bool TrySendOnline(long executor, string method, IReadOnlyList<string> arguments)
    {
        var status = Ref(executor, "status"); if (status == 0 || Bool(status, "status/roleControlled") || NativeCilPrimitives.TryRead(state.Entities[Ref(executor, "config")], "Online", out _)) return false;
        throw new NotSupportedException("Remote target dispatch requires its transport binding: " + method);
    }
    public NativeDamageType DamageType(string name) => damageTypes.TryGetValue(name, out var type) ? type : throw new NotSupportedException("Missing damage asset: " + name);
    public int WrappedDefault() => throw new NotSupportedException("Wrapped dice must execute NativeDicePrograms on the saved event stack.");
    public int DirectRange(int minimum, int maximum)
    {
        if (Field(battle, "randomAlias/fight/default/type").AsText() != "Default") throw new NotSupportedException("Direct target dice requires the native default stream.");
        return NativeDiceState.Roll(state, "fight/default", minimum, maximum);
    }
    public void Enqueue(string command, long owner, IReadOnlyDictionary<string, StateValue> payload)
    {
        if (command is "DamageText" or "DamagePopup")
        {
            // FightUI samples jitter when enqueuing, including when display is disabled.
            // Display batching and cosmetic animation never feed back into gameplay or this RNG.
            var fields = payload.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            fields["jitterX"] = StateValue.Int32(NativeCapturedRandom.SystemNext(state, "fight/ui", -200, 100));
            fields["jitterY"] = StateValue.Int32(NativeCapturedRandom.SystemNext(state, "fight/ui", -100, 150));
            if (fields.TryGetValue("x", out var x)) fields["positionX"] = StateValue.Float32((float)((double)x.AsFloat32() + fields["jitterX"].AsInt32()));
            if (fields.TryGetValue("y", out var y)) fields["positionY"] = StateValue.Float32((float)((double)y.AsFloat32() + fields["jitterY"].AsInt32()));
            payload = fields;
        }
        NativeCommandQueue.Enqueue(state, command, owner, payload); Trace("command:" + command + ":" + Id(owner));
    }
    public void ScheduleAfterHit(long owner)
    {
        var pending = state.Entities[battle].Fields.TryGetValue(Prefix + "afterHit", out var value) ? value.AsReferences() : Array.Empty<long>();
        Write(battle, Prefix + "afterHit", StateValue.References(pending.Concat(new[] { owner })));
    }
    public void CheckAllBuff(long owner, string reduction) { if (Field(owner, "buffs").AsReferences().Count != 0) throw new NotSupportedException("BUFF reduction/lifecycle requires its program closure: " + reduction); }
    public void RolePropertyChanged(string property) => throw new NotSupportedException("Role property event binding is required: " + property);
    public void UpdateStatus(long owner)
    {
        if (!Bool(owner, "status/hasStatusBar")) return;
        if (Bool(owner, "unit/isFightPlayer") && Field(battle, "roster/players").AsReferences().Count > 1) throw new NotSupportedException("Remote role status presentation requires its transport world.");
        // The local native branch updates health-bar text/fills and tooltip text;
        // there is no rule callback, game RNG draw, or authoritative numeric write.
    }
    public void Resurrect(long owner, int percent) => throw new NotSupportedException("Resurrection needs its lifecycle binding.");
    public void PublishStatus(long owner, NativeStatusRecord record) => ReplaceRecord(owner, record);
    public RuleProgram ScheduledProgram(string id) => programs.TryGetValue(id, out var program) ? program : throw new NotSupportedException("Scheduled callback is absent from the frozen rule set: " + id);
    public string FinalDeathProgram(long owner) => Bool(owner, "unit/isEnemy") || Bool(owner, "unit/isPartner") ? NativeEnemyDeathPrograms.Prefix + "finalize" : NativeTerminalPrograms.Prefix + "player-death";
    public void PresentLifecycle(string phase, long owner)
    {
        if (phase == "death-vocal")
        {
            PlayDeathVocal(owner);
            return;
        }
        if (phase == "player-health") { UpdateStatus(owner); return; }
        GraveVisual(phase, owner);
    }
    public void RecordResurrection(long owner)
    {
        var count = unchecked(Int(battle, "achievement/resurrectedThisRun") + 1); Write(battle, "achievement/resurrectedThisRun", StateValue.Int32(count));
        var key = "account/gain/achievement_resurrect_3"; var old = state.Entities[adventure].Fields.TryGetValue(key, out var gain) ? gain.AsInt32() : 0;
        if (old == -999) return;
        Write(adventure, key, StateValue.Int32(System.Math.Max(old, System.Math.Min(3, System.Math.Max(0, count)))));
    }
    private void ApplyCommand(long queued)
    {
        var envelope = state.Entities[queued]; var command = envelope.Fields["command"].AsText(); var owner = envelope.Fields["owner"].AsReference();
        if (command == "CurHp" || command == "MaxHp" || command == "Defend")
        {
            owner = FindStatus(envelope.Fields["instanceId"].AsText());
            if (owner == 0) { NativeCommandQueue.Complete(state, queued); return; }
            var dirty = Field(battle, Prefix + "dirty").AsReferences().ToList(); if (!dirty.Contains(owner)) { dirty.Add(owner); Write(battle, Prefix + "dirty", StateValue.References(dirty)); }
            var record = NativeStatusRecord.Read(state.Entities[Ref(battle, "authoritativeStatus/" + Id(owner))]);
            foreach (var updated in NativeStatusRecords.Apply(record, command, envelope.Fields["payload/value"].AsInt32())) ReplaceRecord(owner, updated);
        }
        else if(command=="ActionChange")
        {
            var index=envelope.Fields["payload/index"].AsInt32();var cards=Field(owner,"intent/CardList").AsReferences().ToList();
            if(index<cards.Count){cards.RemoveAt(index);Write(owner,"intent/CardList",StateValue.References(cards));}
        }
        else if (envelope.Fields["channel"].AsText() == "origin-ignored-action")
        {
            if (envelope.Fields["sender"].AsText() != Field(battle, "transport/sender").AsText()) throw new NotSupportedException("Remote action receiver requires its own world.");
        }
        else if (command == "DamageText" || command == "DamagePopup")
        {
            if (!envelope.Fields.ContainsKey("payload/jitterX") || !envelope.Fields.ContainsKey("payload/jitterY")) throw new NotSupportedException("Local popup enqueue state is incomplete.");
        }
        else throw new NotSupportedException("Unbound queued command: " + command);
        NativeCommandQueue.Complete(state, queued);
    }
    private long FindStatus(string instance) => Field(battle, "statusOrder").AsReferences().FirstOrDefault(id => Id(id) == instance);
    private void ScheduleActionPresentation(long card, long executor)
    {
        if (!Bool(battle, "presentation/effectRegistryCaptured")) throw new NotSupportedException("Effect registry is not captured.");
        // FightManager.EnqueueEvent resets the local player's idle timer for
        // every ActionAnimation, including another actor's animation.
        if (player != 0) Write(player, "narration/boredLastAction", Field(battle, "clock/scaledTime"));
        var definition = Definition(card); var effects = (string?)definition["Effects"];
        var names = new List<string>();
        if (!string.IsNullOrEmpty(effects)) names.Add(effects!);
        else if ((string?)definition["Action"] == "Attack" || (string?)definition["Action"] == "Skill")
        {
            var actor = Ref(executor, "Self");
            var role = Bool(actor, "unit/isFightPlayer")
                ? definitions.Values.FirstOrDefault(d => (string?)d["id"] == Field(actor, "player/id").AsText())?["fields"] ?? throw new NotSupportedException("Missing current visual-role definition.")
                : Definition(Ref(actor, "config"));
            var action = (string)definition["Action"]!;
            var attackName = (string?)role[action + "Effect"]; var hitName = (string?)role["HitEffect"];
            names.Add(string.IsNullOrWhiteSpace(attackName) ? "slash" : attackName!.Trim()); names.Add(string.IsNullOrWhiteSpace(hitName) ? "Hit" : hitName!.Trim());
        }
        var draws = 0;
        foreach (var request in names)
        {
            draws = checked(draws + NativeEffectRules.Draws(state, Ref(executor, "Self"), NativeStatusLists.Read(state, NativeStatusLists.ObjectList(state, executor)), request));
            Trace("presentation:effect:" + request);
        }
        var previous = state.Entities[battle].Fields.TryGetValue(Prefix + "presentationUnityDraws", out var pending) ? pending.AsInt32() : 0;
        Write(battle, Prefix + "presentationUnityDraws", StateValue.Int32(checked(previous + draws))); Trace("presentation:action-animation");
    }
    private void ReplaceRecord(long owner, NativeStatusRecord record)
    {
        var key = "authoritativeStatus/" + Id(owner); var old = Ref(battle, key); var entity = state.Entities[old];
        var fields = entity.Fields.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        fields["StatusDataTransfer/maxHp"] = StateValue.Int32(record.Maximum); fields["StatusDataTransfer/curHp"] = StateValue.Int32(record.Current);
        fields["StatusDataTransfer/defend"] = StateValue.Int32(record.Defend); fields["StatusDataTransfer/state"] = StateValue.Int64(record.Status); fields["StatusDataTransfer/Version"] = StateValue.Int32(record.Version);
        var next = checked(state.Entities.Keys.Max() + 1); state.Entities.Add(next, new StateEntity(next, entity.Kind, entity.Definition, entity.OwnerId, entity.Lifetime, fields));
        Write(battle, key, StateValue.Reference(next));
        if (!state.Entities.Values.Any(e => e.Id != old && e.Fields.Values.Any(v => v.Kind == StateValueKind.EntityReference && v.AsReference() == old || v.Kind == StateValueKind.ReferenceList && v.AsReferences().Contains(old)))) state.Entities.Remove(old);
    }
}
