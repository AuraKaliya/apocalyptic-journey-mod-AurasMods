using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    public EventRuleMachine StartBuff(string operation, long owner, params StateValue[] arguments) =>
        EventRuleMachine.StartProgram(state.Build(), CapturedEventRegistry.ReadAll(state), programSet, NativeBuffPrograms.Prefix + operation, owner, arguments, AllBindings);
    public EventRuleMachine StartBuff(BattleSnapshot source, string operation, long owner, params StateValue[] arguments) =>
        EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(source.Fork()), programSet, NativeBuffPrograms.Prefix + operation, owner, arguments, AllBindings);
    public EventRuleMachine RestoreProgram(BattleSnapshot snapshot) => EventRuleMachine.Restore(snapshot, programSet, AllBindings);
    public EventRuleMachine StartVital(BattleSnapshot source, string operation, long owner, params StateValue[] arguments) =>
        EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(source.Fork()), programSet, NativeVitalPrograms.Prefix + operation, owner, arguments, AllBindings);
    public string ResolveScript(SnapshotBuilder branch, long config, string phase) => new NativeBattleEnvironment(branch, this).ActionStep("script", new[] { StateValue.Reference(config), StateValue.Text(phase) })!.AsText();
    public void PrepareCreate(SnapshotBuilder branch, long owner, NativeBuffDefinition definition) => NativeBuffPresentation.Prepare(presentationAssets);
    public void Present(SnapshotBuilder branch, string phase, long buff)
    {
        if (phase == "construct") { NativeBuffPresentation.Initialize(branch, buff, presentationAssets); return; }
        var host = new NativeBattleEnvironment(branch, this);
        if (phase == "status-narration") { host.PlayRoleVocal(branch.Entities[buff].OwnerId, "Default", "Buff"); return; }
        NativeBuffPresentation.Apply(branch, phase, buff, buffCatalogue, host.Enqueue);
    }
    public void Enqueue(SnapshotBuilder branch, string command, long owner, IReadOnlyDictionary<string, StateValue> fields) => new NativeBattleEnvironment(branch, this).Enqueue(command, owner, fields);
    public void ClearWatchers(SnapshotBuilder branch, long executor) => NativeRoleWatchers.Clear(branch, executor);
    public void ScheduleDestroy(SnapshotBuilder branch, long buff)
    {
        // NativeBuffRuntime owns the durable queue. Destruction remains pending
        // until the outer frame reaches its destruction fence.
        var battle = branch.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        if (!battle.Fields["rule/buff/destroy"].AsReferences().Contains(buff)) throw new InvalidOperationException("Destroy notification has no owned continuation.");
    }
}
