namespace AuraToolsExp.BattleCore.Rules;

public static class NativeCardRequest
{
    public static long DataUpdateConfig(SnapshotBuilder state, long view)
    {
        if (NativeActorPrimitives.IsNull(state, view)) return 0;
        var row = state.Entities[view]; var controller = row.Fields["controller"].AsText();
        if (controller != "CardItem" && controller != "CommonCardItem" && controller != "AttackCardItem")
            throw new System.NotSupportedException("Unreviewed card DataUpdate override.");
        return row.Fields["config"].AsReference();
    }
    public static bool SameInstance(SnapshotBuilder state, long left, long right)
    {
        if (left == 0 || right == 0) throw new System.NullReferenceException();
        return state.Entities[left].Fields["vars/InstanceID"].AsText() == state.Entities[right].Fields["vars/InstanceID"].AsText();
    }
    public static string? NormalizeId(string? id) => id?.Replace("*", "").Trim();
    // AddCardById ignores the result of Replace(" ", "") in the native method.
    // Preserve empty tokens and every native delimiter instead of normalizing tags.
    public static string[] IdRequestTags(string tags) => tags.Split('|', ',', '，', ' ', ';', '；');
}
