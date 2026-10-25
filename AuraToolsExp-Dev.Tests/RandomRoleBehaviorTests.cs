using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.RandomRole;
using Newtonsoft.Json;

internal static partial class AuraToolsTestSuite
{
    internal static void TestRandomRoleSelection()
    {
        Assert(new AuraToolsRandomRoleSettings().Enabled, "random role is enabled by default");
        var saved = JsonConvert.SerializeObject(new AuraToolsRandomRoleSettings { Enabled = false });
        Assert(!JsonConvert.DeserializeObject<AuraToolsRandomRoleSettings>(saved)!.Enabled,
            "random role honors a persisted disabled setting");
        var eligible = RandomRoleSelection.BuildPool(
            new[] { "native", "mod", "MOD", "disabled", "locked", "unregistered", "" },
            new[] { "native", "mod", "locked", "not-selectable" }, id => id != "locked");
        Assert(eligible.SequenceEqual(new[] { "native", "mod" }),
            "pool includes enabled native and mod roles once and excludes disabled locked unregistered and unselectable roles");
        var outcomes = new List<string>();
        for (var index = 0; index < eligible.Count; index++)
        {
            var candidate = new RandomRoleSelection(); candidate.SelectRandom();
            candidate.Resolve(eligible, _ => index); outcomes.Add(candidate.RoleId);
        }
        Assert(outcomes.Distinct().Count() == eligible.Count && eligible.All(outcomes.Contains),
            "each equiprobable index maps to exactly one eligible career");
        var independent = new RandomRoleSelection();
        independent.SelectRandom(); independent.Resolve(eligible, _ => 0);
        var firstIndependentRole = independent.RoleId;
        independent.SelectRandom(); independent.Resolve(eligible, _ => 0);
        Assert(independent.DrawCount == 2 && independent.RoleId == firstIndependentRole,
            "independent draws permit the same career on consecutive deliberate selections");
        var companion = new RandomRoleSelection();
        companion.SelectRandom(); companion.Resolve(new[] { "partner_a", "partner_b" }, _ => 0);
        var roleToken = independent.Token;
        companion.SelectRandom(); companion.Resolve(new[] { "partner_a", "partner_b" }, _ => 1);
        Assert(independent.Token == roleToken && independent.DrawCount == 2 && companion.RoleId == "partner_b",
            "reselecting a companion preserves the independent committed role");
        independent.SelectRandom();
        Assert(companion.RoleId == "partner_b" && companion.DrawCount == 2,
            "reselecting a role preserves the independent committed companion");
        var selection = new RandomRoleSelection();
        selection.SelectRandom();
        var token = selection.Token;
        var rolls = 0;
        var pool = new[] { "career_b", "career_a", "career_b" };
        Assert(selection.Pending && selection.DrawCount == 0 && selection.RoleId.Length == 0,
            "selecting a question mark does not choose a career");
        Assert(selection.Resolve(pool, count => { rolls++; Assert(count == 2, "role aliases do not gain extra probability"); return 1; })
            && selection.RoleId == "career_b" && !selection.Pending,
            "a host-authorized reveal commits one real career");
        for (var i = 0; i < 100; i++)
            Assert(selection.Resolve(pool, _ => throw new Exception("unexpected reroll")), "duplicate submission reuses the committed career");
        Assert(rolls == 1 && selection.DrawCount == 1 && token == selection.Token,
            "repeated sync and start retries preserve the draw and selection identity");
        Assert(!selection.Resolve(new[] { "career_a" }, _ => throw new Exception("unexpected fallback"))
            && selection.RoleId == "career_b", "an unavailable committed career fails without substituting another role");
        selection.SelectRandom();
        Assert(selection.Pending && token != selection.Token, "explicitly reselecting the question mark arms a new draw");
        Assert(!selection.Resolve(Array.Empty<string>(), _ => throw new Exception("empty draw")), "an empty pool cannot be committed");
        Assert(selection.Resolve(new[] { "career_c" }, _ => 0) && selection.DrawCount == 2,
            "a later valid start draws once for the new selection");
        selection.SelectConcrete();
        Assert(!selection.Selected && selection.RoleId.Length == 0, "manual choice clears random selection");

        var expected = new Dictionary<string, string> { ["host"] = "choice1", ["guest"] = "choice2" };
        var barrier = new RandomRoleStartBarrier(expected);
        Assert(!barrier.Accept("old", "host", "choice1", true), "a stale startup reply is ignored");
        Assert(!barrier.Accept(barrier.Token, "outsider", "choice1", true), "an unrelated player cannot acknowledge another selection");
        Assert(!barrier.Accept(barrier.Token, "guest", "old-choice", true), "a replaced selection cannot satisfy the start barrier");
        Assert(barrier.Accept(barrier.Token, "host", "choice1", true) && !barrier.Complete,
            "the host waits for the guest's actual result");
        barrier.Accept(barrier.Token, "host", "choice1", true);
        Assert(!barrier.Complete, "duplicate host acknowledgements do not count as another player");
        Assert(barrier.Accept(barrier.Token, "guest", "choice2", true) && barrier.Complete,
            "native start is released only after all participating players confirm");
        var retry = new RandomRoleStartBarrier(expected);
        Assert(!retry.Accept(barrier.Token, "guest", "choice2", true), "a retry has a distinct acknowledgement token");
        retry.Accept(retry.Token, "guest", "choice2", false);
        retry.Accept(retry.Token, "guest", "choice2", true);
        retry.Accept(retry.Token, "host", "choice1", true);
        Assert(retry.Failed && !retry.Complete, "a rejected start cannot be revived by a late duplicate success");
    }
}
