using AuraToolsExp.BattleCore.Rules;

internal static class RulePrimitiveTests
{
    internal static int Run()
    {
        var count = 0;
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); count++; }
        var pool = new float[] { 0, .5f, 1, .99999f };
        var random = new PooledRandom(pool, new Dictionary<int, int> { [1] = 3, [2] = 0 }, new Dictionary<string, int> { ["a"] = 1, ["b"] = 1, ["other"] = 2 });
        Check(random.RollDefault("a", 0, 9).Value == 9 && random.Position("b") == 0, "Shared physical cursor wraps after the last pool entry.");
        Check(random.RollCheck("b", 7).Value == 8 && random.Position("a") == 1 && random.Position("other") == 0, "Check bonus applies after the same underlying sample; independent streams stay independent.");
        pool[1] = 0;
        var fork = random.Fork();
        Check(fork.RollDefault("a", 0, 99).Value == 50 && random.Position("a") == 1 && fork.Position("a") == 2, "Pool data is copied once and branch cursor writes do not affect siblings.");
        Check(fork.RollDefault("a", 0, 9).Value == 9, "A float-rounded sample of one is clamped by native Default.Roll.");
        random = new PooledRandom(new[] { .75f, 0f, .5f }, new Dictionary<int, int> { [1] = 0 }, new Dictionary<string, int> { ["deck"] = 1 });
        var piles = new DeckPiles(new long[] { 4, 5 }, new long[] { 1, 2, 3 });
        var refill = DeckRefillRules.RefillAfterEvent(piles, new long[] { 1, 5 }, random, "deck");
        Check(refill.Draw.SequenceEqual(new long[] { 3, 2, 4, 1, 5 }) && refill.Discard.Count == 0, "Refill samples discard by removal, keeps existing draw order and stably partitions Inherent cards to the top.");
        Check(random.Position("deck") == 0 && piles.Discard.Count == 3, "The final one-card random pick consumes a sample and inputs stay immutable.");
        var drawn = refill.DrawTop();
        Check(drawn.Card == 5 && drawn.State.Draw.SequenceEqual(new long[] { 3, 2, 4, 1 }), "Top is the final list entry.");
        var position = random.Position("deck");
        var retained = DeckRefillRules.RefillAfterEvent(piles, Array.Empty<long>(), random, "deck", false);
        Check(retained.Discard.SequenceEqual(piles.Discard) && retained.Draw.SequenceEqual(piles.Draw) && random.Position("deck") == position && DeckRefillRules.NeedsShuffleEvent(piles), "NeedUsed=false still needs the upstream Shuffle event, but does not move discard or consume random samples.");
        Check(DeckRefillRules.ParseUncachedTags(" Inherent | Retain ", "Burn，Inherent").Contains("Inherent"), "Uncached tag parsing follows the native delimiters.");
        var hash = new string('a', 64); var evidence = new string('b', 64);
        RuleDependencyNode Verified(string id, params string[] dependencies) => new(id, RuleSupport.NativeVerified, hash, hash, dependencies, evidence);
        var inventory = new[] { Verified("skill", "creation"), Verified("creation", "buff"), new RuleDependencyNode("buff", RuleSupport.Implemented, hash, null, Array.Empty<string>()) };
        var closure = RuleDependencyClosure.Evaluate(inventory, new[] { "skill" });
        Check(!closure.Complete && closure.AcceptedRoots.Count == 0 && closure.Exclusions.Single().Chain.SequenceEqual(new[] { "skill", "creation", "buff" }), "An unverified downstream effect excludes the dependent entry with a reverse-impact path.");
        Check(!RuleDependencyClosure.Evaluate(new[] { Verified("skill", "missing") }, new[] { "skill" }).Complete, "Missing dependencies are not empty behavior.");
        Check(RuleDependencyClosure.Evaluate(new[] { Verified("a", "b"), Verified("b", "a") }, new[] { "a" }).Complete, "Dependency cycles terminate in closure analysis; runtime execution has its own budget.");
        var changed = new RuleDependencyNode("override", RuleSupport.NativeVerified, evidence, hash, Array.Empty<string>(), evidence);
        Check(RuleDependencyClosure.Evaluate(new[] { changed }, new[] { "override" }).Exclusions.Single().Reason == "effective-definition-changed", "A same-ID changed definition invalidates its native certificate.");
        Check(!RuleDependencyClosure.Evaluate(Array.Empty<RuleDependencyNode>(), Array.Empty<string>()).Complete, "Empty inventories cannot certify a playable scenario.");
        return count;
    }
}
