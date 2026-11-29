using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Projects a drained world to its next external decision without stopping background native tasks.</summary>
public static class NativeBattleBoundary
{
    public static DecisionBoundary Read(SnapshotBuilder state)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        var interaction = state.Entities.Values.Single(e => e.Kind == EntityKind.Interaction);
        if (state.Frames.Count != 0) return DecisionBoundary.PostAction;
        if (NativeCoroutineState.Choices(state).Count != 0) return DecisionBoundary.Selection;
        var pending = NativeCoroutineState.HasBlockingWork(state) || NativeCommandQueue.Read(state).Count != 0 ||
            battle.Fields.TryGetValue("flow/terminalRequests", out var requests) && requests.AsReferences().Count != 0 ||
            state.Entities.Values.Any(e => e.Fields.TryGetValue("flow/blocking", out var blocks) && blocks.AsBoolean() &&
                NativeTaskCompletion.Status(state, e.Id, NativeTaskCompletion.Version(state, e.Id)) == NativeTaskStatus.Pending);
        if (pending) return DecisionBoundary.PostAction;
        if (battle.Fields.ContainsKey("flow/terminal")) return DecisionBoundary.BattleSettlement;
        var player = state.Entities[battle.Fields["localPlayer"].AsReference()];
        if (battle.Fields["fight/fightType"].AsInt64() != 3 || !battle.Fields["ui/present"].AsBoolean() || battle.Fields["ui/isWin"].AsBoolean() ||
            !interaction.Fields["card/canUse"].AsBoolean() || interaction.Fields["ui/InIEn"].AsBoolean() || player.Fields["player/isEnd"].AsBoolean() ||
            player.Fields["status/_state"].AsInt64() != 0 || state.Zones.Any(z => z.OwnerId == player.Id && z.Kind == CardZoneKind.PendingCreation && z.Cards.Count != 0))
            return DecisionBoundary.PostAction;
        return DecisionBoundary.Action;
    }
}
