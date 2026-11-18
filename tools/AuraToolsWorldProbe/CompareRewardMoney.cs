using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;

internal static class CompareRewardMoney
{
    internal static BattleSnapshot Predict(BattleSnapshot world, RuleArchiveCandidate rules,
        IReadOnlyDictionary<string, NativeDamageType> damage, JArray frames, JObject report)
    {
        var driver = new NativeAdventureDriver(world, rules, damage);
        var choice = driver.Choices.Single(option => option.Operation == "reward-money");
        driver.BeginChoice(choice, ExternalChoiceAuthority.ObservedPlayer);
        var first = driver.Advance(1);
        if (first.Kind != RuleAdvanceKind.BudgetIncomplete) throw new InvalidOperationException("No suspended gold-claim receipt to restore.");
        driver = NativeAdventureDriver.Restore(driver.Checkpoint(), rules, damage);
        var instructions = first.Instructions;
        void Drain()
        {
            var work = 0;
            while (driver.HasActiveOperation)
            {
                var step = driver.Advance(4096);
                work += step.Instructions;
                if (step.Kind != RuleAdvanceKind.Completed && step.Kind != RuleAdvanceKind.BudgetIncomplete || work > 200000)
                    throw new InvalidOperationException(step.Kind + ": " + step.Detail);
            }
            instructions += work;
        }

        Drain();
        var settled = driver.Snapshot;
        try { driver.BeginChoice(choice, ExternalChoiceAuthority.ObservedPlayer); }
        catch (InvalidOperationException) when (!driver.HasActiveOperation && ReferenceEquals(driver.Snapshot, settled))
        { report["duplicateRejected"] = true; }
        if ((bool?)report["duplicateRejected"] != true) throw new InvalidOperationException("A duplicate or stale gold-claim receipt was accepted.");
        foreach (var frame in frames)
        {
            float Float(string name) => StateValue.Float32Bits((int)frame[name]!).AsFloat32();
            driver.BeginFramePhase((string)frame["phase"]!, new NativeFrameClock((int)frame["frame"]!, Float("deltaBits"),
                Float("unscaledBits"), Float("scaledTimeBits"), Float("unscaledTimeBits")));
            Drain();
        }
        if (driver.Snapshot.Boundary != DecisionBoundary.AdventureChoice)
            throw new InvalidOperationException("The remaining rewards were not offered after claiming gold.");
        report["restores"] = 1;
        report["instructions"] = instructions;
        report["phases"] = frames.Count;
        return driver.Snapshot;
    }

    internal static JArray Differences(BattleSnapshot predicted, BattleSnapshot actual)
    {
        var expected = Project(predicted);
        var observed = Project(actual);
        return JArray.FromObject(expected.Keys.Union(observed.Keys).OrderBy(key => key, StringComparer.Ordinal)
            .Where(key => !expected.TryGetValue(key, out var left) || !observed.TryGetValue(key, out var right) || left != right)
            .Select(key => new { key, predicted = expected.GetValueOrDefault(key), native = observed.GetValueOrDefault(key) }));
    }

    private static Dictionary<string, string> Project(BattleSnapshot snapshot)
    {
        var role = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
        var fields = role.Fields.Where(pair => pair.Key.StartsWith("account/gain/", StringComparison.Ordinal))
            .ToDictionary(pair => pair.Key, pair => pair.Value.AsInt32().ToString());
        fields.Add("balance", role.Fields["role/money"].AsInt32().ToString());
        fields.Add("stage", role.Fields[NativeAdventureContract.Stage].AsText());
        var entities = snapshot.Entities.ToDictionary(entity => entity.Id);
        var rewards = role.Fields["reward/items"].AsReferences().Select(id => entities[id])
            .Where(item => !item.Fields["consumed"].AsBoolean())
            .Select(item => item.Fields["kind"].AsText() + ":" + item.Fields["amount"].AsInt32() + ":" +
                (entities.TryGetValue(item.Fields["config"].AsReference(), out var config) ? config.Definition : ""));
        fields.Add("remaining-rewards", string.Join("|", rewards));
        foreach (var alias in snapshot.RandomAliases.Where(alias => alias.Key.StartsWith("map", StringComparison.Ordinal)))
            fields.Add("rng/" + alias.Key, Convert.ToHexString(snapshot.RandomStreams.Single(stream => stream.Id == alias.Value).State.ToArray()));
        return fields;
    }
}
