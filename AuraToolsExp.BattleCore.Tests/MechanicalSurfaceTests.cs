using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsBattleProbe;

internal static class MechanicalSurfaceTests
{
    internal static int Run()
    {
        var count = 0; void Check(bool yes, string why) { if (!yes) throw new InvalidOperationException(why); count++; }
        Check(NativePresentationRecipes.IsDisplayYield("UniTask", NativePresentationRecipes.PopupRunner + ".Run", NativePresentationRecipes.PopupRunner, 1), "The pinned pure display loop has an explicit recipe.");
        Check(!NativePresentationRecipes.IsDisplayYield("UniTask", NativePresentationRecipes.PopupRunner + ".Run", NativePresentationRecipes.PopupRunner, 2) &&
            !NativePresentationRecipes.IsDisplayYield("Witch", NativePresentationRecipes.PopupRunner + ".Run", NativePresentationRecipes.PopupRunner, 1) &&
            !NativePresentationRecipes.IsDisplayYield("UniTask", NativePresentationRecipes.PopupRunner + ".Run", "another-state-machine", 1), "Foreign targets or additional callbacks cannot inherit the display exclusion.");
        var state = VitalRuleTests.CreateSnapshot().Fork();
        StateEntity Row(long id, string definition, params (string Name, StateValue Value)[] fields) => new(id, EntityKind.StateBlock, definition, 0, StateLifetime.Instance, fields.ToDictionary(p => p.Name, p => p.Value));
        state.Entities[800] = Row(800, NativeCollections.List, ("items", StateValue.References(Array.Empty<long>())), ("version", StateValue.Int32(5)));
        state.Entities[801] = Row(801, "native:Closure", ("type", StateValue.Text("Witch.UI.KeywordDisplay+<>c__DisplayClass21_0")),
            ("keywords", StateValue.Reference(800)), ("localiedTitle", StateValue.Reference(802)), ("localizedContent", StateValue.Reference(803)));
        foreach (var id in new long[] { 802, 803 }) state.Entities[id] = Row(id, "native:Delegate", ("assembly", StateValue.Text("Witch")),
            ("method", StateValue.Text("OtherObj+<>c__DisplayClass56_0.<UpdataActionShow>b__" + (id - 802))));
        state.Entities[2] = state.Entities[2].WithField("test-tooltip", StateValue.Reference(801));
        var projected = NativeMechanicalSurface.Project(state.Build());
        Check(projected.Entities.Single(e => e.Id == 800).Fields["version"].AsInt32() == 0, "Only proven tooltip enumeration metadata is normalized.");
        Check(state.Entities[800].Fields["version"].AsInt32() == 5, "Projection preserves the raw capture.");
        state.Entities[5] = state.Entities[5].WithField("mechanical-alias", StateValue.Reference(800));
        Check(NativeMechanicalSurface.Project(state.Build()).Entities.Single(e => e.Id == 800).Fields["version"].AsInt32() == 5, "A mechanical alias cancels presentation exclusion.");
        state.Entities[2] = state.Entities[2].WithField("simulation/basic-action/dirty", StateValue.References(new long[] { 5 }));
        try { NativeMechanicalSurface.Project(state.Build()); throw new Exception("Undrained work was hidden."); } catch (InvalidOperationException) { count++; }
        return count;
    }
}
