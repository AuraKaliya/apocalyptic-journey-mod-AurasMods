using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> PresentationFinishBindings => new[] { "view", "draw-after-wait", "draw-finish", "card-destroy", "shuffle-finish", "grave-enter-finish", "grave-revive-finish" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.presentation-finish." + key, (s, a) => new NativeBattleEnvironment(s, this).PresentationFinish(key, a[0].AsReference())));
    private StateValue? PresentationFinish(string kind, long owner)
    {
        var context = owner;
        if (state.Entities[owner].Definition == NativeCardViewLifetime.Definition)
        {
            owner = Ref(context, "card");
            if (!state.Entities[owner].Fields.TryGetValue("hand/viewIdentity", out var currentView) || currentView.AsInt64() != Field(context, "view").AsInt64()) return kind == "view" ? Field(context, "view") : null;
        }
        switch (kind)
        {
            case "draw-after-wait":
                if (!Cards(CardZoneKind.Hand).Contains(owner) || Bool(owner, "hand/hasDone")) return null;
                if (NativeCardControllers.Existing(state, owner) == "AttackCardItem") { Write(owner, "hand/enabled", StateValue.Boolean(true)); Write(CardView(owner),"enabled",StateValue.Boolean(true)); }
                else NativePresentationTimeline.Request(state, context, "draw-card", .3f, NativeTurnCardPrograms.Prefix + "draw-finish"); return null;
            case "view": return state.Entities[owner].Fields.TryGetValue("hand/viewIdentity", out var view) ? view : StateValue.Int64(0);
            case "draw-finish": if (Cards(CardZoneKind.Hand).Contains(owner) && !Bool(owner, "hand/hasDone")){Write(owner, "hand/enabled", StateValue.Boolean(true));if(state.Entities[owner].Fields.TryGetValue("hand/view",out var liveView))Write(liveView.AsReference(),"enabled",StateValue.Boolean(true));}return null;
            case "card-destroy":
                NativeCardViewLifetime.KillPresentation(state, owner);
                if (state.Entities[owner].Fields.TryGetValue("hand/viewIdentity", out var identity) && state.Entities.TryGetValue(identity.AsInt64(), out var row) && row.Definition == "native:CardView") state.Entities[row.Id] = row.WithField("destroyed", StateValue.Boolean(true));
                RemoveFields(owner, key => key.StartsWith("hand/", StringComparison.Ordinal) || key.StartsWith("inPlay/", StringComparison.Ordinal)); return null;
            case "shuffle-finish": return null; // Declared recipe has only display-object cleanup after the deck mutation.
            case "grave-enter-finish": Write(owner, "grave/entering", StateValue.Boolean(false)); Write(owner, "grave/active", StateValue.Boolean(true)); Write(owner, "grave/reviving", StateValue.Boolean(false)); return null;
            case "grave-revive-finish": GraveVisual("exit-grave", owner); return null;
            default: throw new NotSupportedException(kind);
        }
    }
    private void GraveVisual(string operation, long owner)
    {
        if (!(Bool(owner, "unit/isFightPlayer") || Bool(owner, "unit/isOtherPlayer"))) return;
        if (operation == "exit-grave")
        {
            NativePresentationTimeline.KillOwner(state, owner, "grave-");
            foreach (var key in new[] { "active", "entering", "reviving", "animatorEnabled", "renderersEnabled" }) Write(owner, "grave/" + key, StateValue.Boolean(false));
            Write(owner, "grave/bodyEnabled", StateValue.Boolean(true)); return;
        }
        if (!TombEnabled || !Bool(battle, "grave/prefabAvailable") || !Bool(owner, "grave/bodyAvailable")) return;
        if (operation == "enter-grave")
        {
            if (Bool(owner, "grave/active") || Bool(owner, "grave/entering") || Bool(owner, "grave/reviving")) return;
            NativePresentationTimeline.KillOwner(state, owner, "grave-"); Write(owner, "grave/entering", StateValue.Boolean(true));
            var work = NativePresentationTimeline.Request(state, owner, "grave-enter", Field(battle, "grave/enterDuration").AsFloat32(), NativeTurnCardPrograms.Prefix + "grave-enter-finish");
            Write(work, "timeout", StateValue.Float32(5));
        }
        else if (operation == "revive-grave")
        {
            if (Bool(owner, "grave/reviving") || !Bool(owner, "grave/active") && !Bool(owner, "grave/entering")) return;
            NativePresentationTimeline.KillOwner(state, owner, "grave-"); Write(owner, "grave/entering", StateValue.Boolean(false)); Write(owner, "grave/reviving", StateValue.Boolean(true));
            var work = NativePresentationTimeline.Request(state, owner, "grave-revive", Field(battle, "grave/reviveDuration").AsFloat32(), NativeTurnCardPrograms.Prefix + "grave-revive-finish"); Write(work, "timeout", StateValue.Float32(5));
        }
        else throw new NotSupportedException(operation);
        Write(owner, "grave/bodyEnabled", StateValue.Boolean(false)); Write(owner, "grave/renderersEnabled", StateValue.Boolean(true)); Write(owner, "grave/animatorEnabled", StateValue.Boolean(true));
    }
}
