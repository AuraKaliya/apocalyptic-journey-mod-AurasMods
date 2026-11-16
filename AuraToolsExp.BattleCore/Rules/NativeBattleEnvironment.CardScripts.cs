using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> CardScriptBindings => new[] { "scope", "restore", "bind-enchantment" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.card-script." + key, (s, a) => new NativeBattleEnvironment(s, this).CardScriptStep(key, a)));
    private StateValue? CardScriptStep(string operation, IReadOnlyList<StateValue> args)
    {
        var id = args[0].AsReference();
        if (operation == "scope")
        {
            var executor = Ref(id, "executor"); var row = state.Entities[id]; var phase = args[1].AsText();
            var enchantment = row.Fields.TryGetValue("hand/enchantmentExecutor", out var live) ? live.AsReference() : row.Fields.TryGetValue("inPlay/enchantmentExecutor", out var pending) ? pending.AsReference() : 0;
            var restore = phase == "DrawScript" || phase == "DropScript"; var scope = CilHeap.Next(state);
            var fields = new Dictionary<string, StateValue> { ["executor"] = StateValue.Reference(executor), ["enchantment"] = StateValue.Reference(enchantment), ["restore"] = StateValue.Boolean(restore) };
            if (restore)
            {
                fields["baseTarget"] = Field(executor, "Target"); fields["baseObjects"] = StateValue.References(NativeStatusLists.Read(state, NativeStatusLists.ObjectList(state, executor)));
                if (enchantment != 0) { fields["enchTarget"] = Field(enchantment, "Target"); fields["enchObjects"] = StateValue.References(NativeStatusLists.Read(state, NativeStatusLists.ObjectList(state, enchantment))); }
                if (Ref(executor, "Self") != 0) { var list = NativeStatusLists.ObjectList(state, executor); NativeStatusLists.Clear(state, list); AddStatus(list, Ref(executor, "Self")); }
            }
            state.Entities[scope] = new StateEntity(scope, EntityKind.StateBlock, "aura:card-script-scope/v1", id, StateLifetime.Continuation, fields); return StateValue.Reference(scope);
        }
        var context = state.Entities[id]; var source = Ref(id, "executor"); var ench = Ref(id, "enchantment");
        if (operation == "bind-enchantment")
        {
            if (ench == 0) return StateValue.Reference(0);
            var list = CilHeap.Next(state); state.Entities[list] = new StateEntity(list, EntityKind.StateBlock, NativeStatusLists.Definition, 0, StateLifetime.Instance,
                new Dictionary<string, StateValue> { ["items"] = StateValue.References(NativeStatusLists.Read(state, NativeStatusLists.ObjectList(state, source))), ["version"] = StateValue.Int32(0) });
            Write(ench, "ObjectList", StateValue.Reference(list)); Write(ench, "Target", Field(source, "Target")); return Field(ench, "config");
        }
        if (operation != "restore") throw new NotSupportedException(operation);
        if (context.Fields["restore"].AsBoolean())
        {
            NativeStatusLists.ReplaceContents(state, NativeStatusLists.ObjectList(state, source), Field(id, "baseObjects").AsReferences()); Write(source, "Target", Field(id, "baseTarget"));
            if (ench != 0) { NativeStatusLists.ReplaceContents(state, NativeStatusLists.ObjectList(state, ench), Field(id, "enchObjects").AsReferences()); Write(ench, "Target", Field(id, "enchTarget")); }
        }
        return null;
    }
    private void AddStatus(long list, long status) => WriteStatusList(list, NativeStatusLists.Read(state, list).Concat(new[] { status }));
    private void WriteStatusList(long list, IEnumerable<long> values)
    { Write(list, "items", StateValue.References(values)); Write(list, "version", StateValue.Int32(unchecked(Int(list, "version") + 1))); }
}
