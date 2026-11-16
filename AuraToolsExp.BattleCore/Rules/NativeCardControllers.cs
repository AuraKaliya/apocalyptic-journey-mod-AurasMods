using System;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Creation reads initialized Vars; an existing component keeps its own CLR type.</summary>
public static class NativeCardControllers
{
    public static string Configured(StateEntity config, bool transform = false)
    {
        if (config.Fields.TryGetValue("vars/BaseScript", out var value)) return Supported(value.AsText());
        if (transform) return "CommonCardItem"; // CardItem.ResolveConfiguredCardType's native default.
        throw new NotSupportedException("Card creation requires the initialized BaseScript variable.");
    }

    public static string Existing(SnapshotBuilder state, long card)
    {
        var config = state.Entities[card];
        long view;
        if (config.Fields.TryGetValue("hand/viewIdentity", out var hand)) view = hand.AsInt64();
        else if (config.Fields.TryGetValue("inPlay/viewIdentity", out var active)) view = active.AsInt64();
        else throw new NotSupportedException("The native card component identity was not captured.");
        if (!state.Entities.TryGetValue(view, out var component) || component.Definition != "native:CardView" ||
            component.Fields["config"].AsReference() != card || component.Fields["destroyed"].AsBoolean())
            throw new NotSupportedException("The native card component is absent, stale or destroyed.");
        return Supported(component.Fields["controller"].AsText());
    }

    private static string Supported(string name) => name == "CommonCardItem" || name == "AttackCardItem"
        ? name : throw new NotSupportedException("Unknown native card controller: " + name);
}
