using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class ComplexSkillTests
{
    internal static int Run()
    {
        var assertions = 0;
        void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); assertions++; }
        var expected = new[] { "blessing_43", "blessing_44", "blessing_45", "blessing_46", "blessing_47", "blessing_48" };
        var actual = new[] { 1, 3 }.SelectMany(rarity => new[] { 1, 2, 3 }.Select(cost => CardConversionRules.Blessing(cost, rarity)));
        Check(actual.SequenceEqual(expected), "Printed rarity and cost define all six blessing branches.");
        Check(CardConversionRules.BeginCooldown(false, null) == null && CardConversionRules.BeginCooldown(true, null) == 2, "An empty deck does not create a cooldown key.");
        Check(CardConversionRules.CancelCooldown(7) == 5, "Conversion cancellation subtracts its payment instead of resetting an unrelated prior cooldown.");
        var cards = new[] { new ConversionCard(10, "card", "same-guid", 3, 1, true), new ConversionCard(11, "card", "same-guid", 1, 3, false), new ConversionCard(12, "other", "other-guid", 1, 1, false) };
        var result = CardConversionRules.Resolve(new SelectionPrompt(1, new long[] { 10, 11 }, 1, 1, false, true), 10, cards,
            new long[] { 10, 12 }, Array.Empty<long>(), new long[] { 10, 11, 12 }, new long[] { 11 }, new long[] { 10, 11 }, new long[] { 11 });
        Check(result.Permanent.SequenceEqual(new long[] { 10, 12 }) && result.Draw.SequenceEqual(new long[] { 12 }), "Eternal suppresses permanent removal, while battle burning still matches native instance keys.");
        Check(result.Hand.SequenceEqual(new long[] { 11 }) && result.Discard.Count == 0 && result.Waiting.Count == 0, "Native burn removes every matching pile card but only the first matching hand/waiting item.");
        Check(result.Blessing == "blessing_45" && result.ProgramOrder.SequenceEqual(new[] { "blessing_45/OwnScript", "blessing_45/FightScript" }), "Acquisition precedes the explicit combat program.");
        var form = new CalamityProjection("career_2", "career_2", 7, 10, 3, null, 0).Enter();
        Check(form.CapturedIncrement == 7 && form.Strength == 17 && form.Perceive == 10 && form.Cooldown == 2 && form.OriginalCareer == "career_2" && form.CombatCareer == "career_4", "Calamity records the increment separately from permanent identity.");
        var changed = form.WithDoomPower(19).Clear();
        Check(changed.Strength == 10 && changed.Perceive == 3 && changed.DoomPower == 19 && changed.Cooldown == 2, "Clearing returns the captured increment without refunding the skill.");
        Check(ReferenceEquals(changed, changed.Clear()), "The native HasClear guard prevents a double subtraction.");
        Check(form.Enter().Strength == 17 && form.Enter().CapturedIncrement == 7, "Adding an existing buff does not rerun its initial ApplyScript.");
        var idol = new PopularityProjection(2, 9, false).BeginBattle().StartRound();
        Check(idol.Popularity == 10 && idol.Uses == 0 && !idol.FirstRoundPending, "Battle start adds eight; the first round skips the extra two and a new skill resets its counter.");
        Check(idol.TrySpend(out var paid) && paid.Popularity == 6 && paid.Uses == 1 && paid.NextCost == 5, "First popularity payment and future cost are separate persistent/instance fields.");
        Check(ReferenceEquals(paid, paid.CancelSelection()), "Canceling generated-card selection does not refund popularity.");
        Check(paid.TrySpend(out var twice) && twice.Popularity == 1 && twice.Uses == 2 && !twice.TrySpend(out _), "Escalating costs reject an unaffordable third use without another payment.");
        Check(twice.StartRound().Popularity == 3 && twice.StartRound().Uses == 2, "Subsequent rounds grow popularity without resetting the current skill instance.");
        return assertions;
    }
}
