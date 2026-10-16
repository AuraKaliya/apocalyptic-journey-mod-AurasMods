using System;
using System.Collections.Generic;
using System.Linq;
using Terrias.Dll.Contracts;
using Terrias.Dll.Mechanics;

internal static partial class Program
{
    private static MasqueradeBuff MaskBuff(string id, int level, bool positive = true, int cap = 99, int decay = 0) =>
        new(id, id, positive, level, cap, decay);

    private static void TestMasquerade()
    {
        var state = new MasqueradeState();
        var live = new MasqueradeSnapshot(60, 3, 12, new[] { MaskBuff("edge", 4) });
        True(!state.Record.Has(MasqueradeFields.Health), "unsampled health is absent, not zero");
        True(!state.Exchange(live, MasqueradeFields.Health, _ => throw new Exception("must not apply")), "an unrecorded exchange never reaches the host");
        True(state.Capture(live, MasqueradeFields.All), "full record initializes both archives");
        Equal(60, state.Minimum.Health, "first sample initializes the minimum");
        Equal(60, state.Maximum.Health, "first sample initializes the maximum");

        live = new MasqueradeSnapshot(18, 0, 0, new[] { MaskBuff("poison", 7, false) });
        Equal(60, state.Minimum.Health, "ordinary damage does not sample the minimum");
        True(state.Exchange(live, MasqueradeFields.All, next => { live = next; return true; }), "full exchange succeeds");
        Equal(60, live.Health, "live health receives the record");
        Equal(18, state.Record.Health, "old live health becomes the ordinary record");
        Equal(3, live.Power, "mana exchanges with its own field");
        Equal(0, state.Record.Power, "spent mana is preserved in the other self");
        Equal(4, live.BuffLevel("edge"), "recorded buff is restored");
        Equal(0, live.BuffLevel("poison"), "live-only supported debuff is removed");
        Equal(7, state.Record.BuffLevel("poison"), "removed debuff remains in the ordinary record");
        Equal(18, state.Minimum.Health, "exchange synchronizes the outgoing record minimum");
        Equal(7, state.Maximum.BuffLevel("poison"), "exchange discovers a new recorded buff maximum");

        True(state.Exchange(live, MasqueradeFields.All, next => { live = next; return true; }), "second exchange succeeds");
        Equal(18, live.Health, "two exchanges restore the original live state");
        Equal(7, live.BuffLevel("poison"), "two exchanges restore the original live debuff");
        True(state.Capture(live, MasqueradeFields.Health), "explicit health recording samples the low point");
        Equal(18, state.Minimum.Health, "low health enters extrema only when explicitly recorded");
        Equal(60, state.Maximum.Health, "overwriting ordinary health retains the historic high");
        Equal(18, state.Record.Health, "recording low health sacrifices the old health record");
        Equal(3, state.Record.Power, "partial health recording keeps the old mana field");
        Equal(4, state.Record.BuffLevel("edge"), "partial health recording preserves the buff record");

        TestMasqueradeBuffExtrema();
        TestMasqueradeEditingAndPeak();
        TestMasqueradeFailureAndLifetime();
        TestMasqueradePartialAndLimits();
        TestMasqueradeAdventureArchive();
        TestMasqueradeLegacyKeywords();
        TestMasqueradeRecordCultivation();
        TestMasqueradeRetainedArchiveUpgrade();
    }

    private static void TestMasqueradeBuffExtrema()
    {
        var state = new MasqueradeState();
        state.Capture(new MasqueradeSnapshot(20, 2, 0), MasqueradeFields.Health);
        True(!state.Minimum.BuffsRecorded, "scalar recording never fabricates a zero buff sample");
        var first = new[] { MaskBuff("poison", 4, false, decay: 1) };
        state.Capture(new MasqueradeSnapshot(buffs: first), MasqueradeFields.Buffs);
        first[0] = MaskBuff("poison", 99, false);
        Equal(4, state.Record.BuffLevel("poison"), "archive does not alias the caller's input collection");
        Equal(4, state.Minimum.BuffLevel("poison"), "first nonzero buff sample has a nonzero minimum");
        True(state.Cleanse("poison"), "negative record can be cleansed");
        Equal(0, state.Minimum.BuffLevel("poison"), "cleansing a record synchronizes its zero minimum");
        state.Capture(new MasqueradeSnapshot(buffs: new[] { MaskBuff("edge", 5, decay: 2) }), MasqueradeFields.Buffs);
        Equal(0, state.Minimum.BuffLevel("poison"), "absence in an explicit buff sample counts as zero");
        Equal(0, state.Minimum.BuffLevel("edge"), "a newly discovered buff remembers absence in prior buff samples");
        Equal(5, state.Maximum.BuffLevel("edge"), "new buff high is recorded");
        state.Capture(new MasqueradeSnapshot(buffs: new[] { MaskBuff("edge", 7, decay: 3) }), MasqueradeFields.Buffs);
        Equal(3, state.Maximum.Buffs["edge"].ReducePerTurn, "extreme retains its own decay metadata");
        Equal(0, state.Minimum.BuffLevel("edge"), "later high cannot erase an observed absence");
        state.Capture(new MasqueradeSnapshot(buffs: Array.Empty<MasqueradeBuff>()), MasqueradeFields.Buffs);
        True(state.Record.BuffsRecorded, "an empty buff record is valid, distinct from unsampled");
        Equal(0, state.Record.BuffTotal(true), "buff sum ignores historical entries");
        Equal(0, state.Record.PositiveCount, "empty ordinary record contains no positive types");
    }

    private static void TestMasqueradeEditingAndPeak()
    {
        var state = new MasqueradeState();
        state.Capture(new MasqueradeSnapshot(60, 1, 6, new[] { MaskBuff("edge", 2), MaskBuff("poison", 4, false) }), MasqueradeFields.All);
        state.Capture(new MasqueradeSnapshot(25, 4, 30, Array.Empty<MasqueradeBuff>()), MasqueradeFields.All);
        True(state.EnhanceVitals(10), "record health and shield can be grown together");
        Equal(33, state.Record.Shield, "record shield grows by ten percent");
        Equal(27, state.Record.Health, "percentage growth rounds down");
        Equal(33, state.Maximum.Shield, "record editing raises the high-water mark");
        MasqueradeSnapshot? ideal = null;
        var session = new MasqueradeBattleSession();
        True(session.ApplyPeak("owner", () => state.RestorePeak(next => { ideal = next; return true; })), "peak can combine disjoint samples");
        Equal(60, ideal!.Health, "peak selects health maximum");
        Equal(4, ideal.Power, "peak selects mana maximum");
        Equal(33, ideal.Shield, "peak includes grown record values");
        Equal(2, ideal.BuffLevel("edge"), "peak restores a positive buff missing from the latest record");
        Equal(0, ideal.BuffLevel("poison"), "peak uses the sampled debuff minimum");
        Equal(33, state.Record.Shield, "peak leaves the ordinary record intact");
        True(!session.ApplyPeak("owner", () => throw new Exception("must not apply")), "peak allowance is shared across card copies");
        state.Capture(ideal, MasqueradeFields.All);
        True(session.PeakUsed("owner"), "recording does not reset the battle allowance");
        True(!session.ApplyPeak("owner", () => new MasqueradeState().RestorePeak(_ => true)), "removing and recreating the carrier cannot reset the battle allowance");

        var buffState = new MasqueradeState();
        buffState.Capture(new MasqueradeSnapshot(buffs: new[] { MaskBuff("edge", 2, cap: 3) }), MasqueradeFields.Buffs);
        True(buffState.EnhancePositiveBuffs(int.MaxValue), "buff editing accepts a capped increase");
        Equal(3, buffState.Record.BuffLevel("edge"), "editing obeys the recorded buff cap without overflow");
        Equal(3, buffState.Maximum.BuffLevel("edge"), "buff editing raises the maximum");
        True(!new MasqueradeState().EnhancePositiveBuffs(1), "editing cannot create unrecorded buffs");
        True(!buffState.Cleanse("edge"), "cleanse cannot remove a positive buff");
    }

    private static void TestMasqueradeFailureAndLifetime()
    {
        var session = new MasqueradeBattleSession();
        var state = new MasqueradeState();
        var live = new MasqueradeSnapshot(60, 3, 12, Array.Empty<MasqueradeBuff>());
        state.Capture(live, MasqueradeFields.All);
        var revision = state.Revision;
        True(!state.Exchange(new MasqueradeSnapshot(20), MasqueradeFields.Health, _ => false), "failed native application rejects commit");
        Equal(60, state.Record.Health, "failed exchange keeps original record");
        Equal(revision, state.Revision, "failure does not advance revision");
        True(!session.ApplyPeak("alice", () => state.RestorePeak(_ => false)) && !session.PeakUsed("alice"), "failed native peak does not consume the allowance");
        try { state.Exchange(new MasqueradeSnapshot(20), MasqueradeFields.Health, _ => throw new InvalidOperationException("fixture")); }
        catch (InvalidOperationException) { }
        True(!state.Busy && state.Record.Health == 60, "exception releases reentrancy guard without committing");
        True(state.Exchange(new MasqueradeSnapshot(20), MasqueradeFields.Health, _ =>
        {
            True(!state.Capture(live, MasqueradeFields.All), "native callbacks cannot record into an in-flight transaction");
            True(!state.EnhanceVitals(10), "native callbacks cannot edit an in-flight transaction");
            return true;
        }), "outer exchange survives rejected nested writes");
        True(session.ClaimKeywords("action-1") && !session.ClaimKeywords("action-1"), "duplicate routed events do not grant keywords twice");
        var epoch = session.Epoch;
        session.Clear();
        True(!session.IsCurrent(epoch), "battle cleanup invalidates delayed selections");
        True(!session.PeakUsed("alice") && state.Record.Has(MasqueradeFields.All), "battle cleanup resets allowance but preserves adventure records");
    }

    private static void TestMasqueradePartialAndLimits()
    {
        var state = new MasqueradeState();
        state.Capture(new MasqueradeSnapshot(buffs: new[] { MaskBuff("edge", 8), MaskBuff("poison", 5, false) }), MasqueradeFields.Buffs);
        var live = new MasqueradeSnapshot(30, 2, 4, new[] { MaskBuff("edge", 2), MaskBuff("poison", 9, false) });
        True(state.Exchange(live, MasqueradeFields.Buffs, next => { live = next; return true; }, "edge"), "single-buff exchange works");
        Equal(8, live.BuffLevel("edge"), "selected buff is restored");
        Equal(2, state.Record.BuffLevel("edge"), "selected live buff is stored");
        Equal(9, live.BuffLevel("poison"), "single-buff exchange preserves unselected live buffs");
        Equal(5, state.Record.BuffLevel("poison"), "single-buff exchange preserves unselected record buffs");
        Equal(30, live.Health, "buff exchange preserves scalar state");
        True(!state.RestorePeak(_ => true), "partial archive cannot fund a full peak");
        True(!state.Capture(new MasqueradeSnapshot(0), MasqueradeFields.Health), "dead state cannot be recorded for resurrection");
        True(!state.Capture(new MasqueradeSnapshot(power: -1), MasqueradeFields.Power), "negative mana samples are rejected");
        True(!state.Capture(live, MasqueradeFields.None), "empty capture cannot manufacture an event");
        state.Capture(new MasqueradeSnapshot(shield: int.MaxValue - 1), MasqueradeFields.Shield);
        state.EnhanceVitals(10);
        Equal(int.MaxValue, state.Record.Shield, "shield editing saturates without overflow");
        True(MasqueradeBuffCatalog.CanRecord("buff_extraordinary", "正面")
            && MasqueradeBuffCatalog.CanRecord("buff_impregnable", "正面")
            && MasqueradeBuffCatalog.CanRecord("another_mod_poison", "负面"),
            "ordinary buffs are admitted by definition, including the reported missing native states");
        True(!MasqueradeBuffCatalog.CanRecord(Terrias.Dll.Infrastructure.MasqueradeIds.RecordBuff, "正面")
            && !MasqueradeBuffCatalog.CanRecord("career_trait", "能力"), "carrier and system abilities are outside recorded combat buffs");
    }

    private static void TestMasqueradeAdventureArchive()
    {
        var state = new MasqueradeState();
        var variables = new Dictionary<string, string> { ["ThisCount"] = "2" };
        state.Capture(new MasqueradeSnapshot(70, 4, 12, new[]
        {
            new MasqueradeBuff("buff_contagion", "Combo", true, 3, 99, variables: variables),
            MaskBuff("buff_toxin", 4, false)
        }), MasqueradeFields.All);
        variables["ThisCount"] = "100";
        state.Cleanse("buff_toxin");
        var json = MasqueradeArchiveCodec.Encode(state, "adventure-a", "alice", 12);
        True(MasqueradeArchiveCodec.TryDecode(json, "adventure-a", "alice", out var restored, out var level), "native role payload can round-trip the entire archive");
        Equal(12, level, "adventure restore preserves accumulated aspects");
        Equal(70, restored.Record.Health, "next battle retains the ordinary record");
        Equal(0, restored.Minimum.BuffLevel("buff_toxin"), "record cleanse preserves its zero minimum after load");
        Equal("2", restored.Record.Buffs["buff_contagion"].Variables["ThisCount"], "buff internal counters survive immutable capture and persistence");
        Equal(12, MasqueradeCardRules.StaffDamage(level, restored.Record), "staff counts positive stacks as one type and excludes zero-stack records");
        True(!MasqueradeArchiveCodec.TryDecode(json, "adventure-b", "alice", out _, out _), "new adventure cannot read the previous archive");
        True(!MasqueradeArchiveCodec.TryDecode(json, "adventure-a", "bob", out _, out _), "another owner cannot read the player's record");
        True(!MasqueradeArchiveCodec.TryDecode("{bad", "adventure-a", "alice", out _, out _), "malformed saved records fail closed");
        var clear = MasqueradeArchiveCodec.Encode(new MasqueradeState(), "adventure-a", "alice", 0);
        True(MasqueradeArchiveCodec.TryDecode(clear, "adventure-a", "alice", out var cleared, out var zero)
            && zero == 0 && !cleared.Record.BuffsRecorded, "active dispel stores an empty tombstone for the next battle");
        Equal(0, MasqueradeCardRules.StaffDamage(99, null), "missing carrier data cannot read stale buff types");
    }

    private static void TestMasqueradeLegacyKeywords()
    {
        var vars = new Dictionary<string, string> { ["Tag"] = "Burnout,Customized" };
        var grants = new List<string>();
        MasqueradeKeywordMigration.Apply(vars, "Burnout,千面,诸我", tags => grants.AddRange(tags));
        True(grants.SequenceEqual(new[] { "千面", "诸我" }), "legacy cards receive only the newly introduced series keywords");
        Equal("Burnout,Customized", vars["Tag"], "migration delegates native tag mutation without overwriting user tags");
        MasqueradeKeywordMigration.Apply(vars, "千面,诸我", _ => throw new Exception("must not repeat"));
        Equal("1", vars[MasqueradeKeywordMigration.Marker], "completed migration permits subsequent intentional tag removal");
        var staff = new Dictionary<string, string>();
        MasqueradeKeywordMigration.Apply(staff, "", _ => throw new Exception("derived card must not gain a keyword"));
        var failed = new Dictionary<string, string>();
        try { MasqueradeKeywordMigration.Apply(failed, "千面", _ => throw new InvalidOperationException("fixture")); }
        catch (InvalidOperationException) { }
        True(!failed.ContainsKey(MasqueradeKeywordMigration.Marker), "failed native migration remains eligible for retry");
    }

    private static void TestMasqueradeRecordCultivation()
    {
        var state = new MasqueradeState();
        state.Capture(new MasqueradeSnapshot(120, 9, 30), MasqueradeFields.Health | MasqueradeFields.Shield | MasqueradeFields.Power);
        var actual = new MasqueradeSnapshot(80, 1, 0);
        True(state.CaptureVitals(actual, 10), "smile records both vitality fields");
        Equal(80, state.Record.Health, "smile does not add its peak bonus to ordinary health");
        Equal(0, state.Record.Shield, "smile does not add ordinary shield");
        Equal(130, state.Maximum.Health, "smile adds ten after retaining the older higher maximum");
        Equal(40, state.Maximum.Shield, "smile cultivates the shield maximum from a zero current shield");
        Equal(80, state.Minimum.Health, "smile updates the health minimum");
        Equal(0, state.Minimum.Shield, "smile updates the shield minimum");
        Equal(9, state.Record.Power, "smile preserves unselected mana");
        True(state.EnhanceVitals(10), "gild can grow health when recorded shield is zero");
        Equal(88, state.Record.Health, "gild compounds ordinary health");
        Equal(0, state.Record.Shield, "percentage growth does not manufacture shield from zero");
        Equal(130, state.Maximum.Health, "a lesser edit never reduces a cultivated maximum");
        state.Capture(actual, MasqueradeFields.Power);
        Equal(1, state.Record.Power, "sorrow records remaining mana");
        Equal(9, state.Maximum.Power, "sorrow uses the retained mana maximum for drawing");
        Equal(1, state.Minimum.Power, "remaining mana also synchronizes the minimum");

        var currentBuffs = new MasqueradeSnapshot(buffs: new[]
        {
            MaskBuff("edge", 2), MaskBuff("poison", 3, false, 4), MaskBuff("capped", 3, cap: 3), MaskBuff("zero", 0)
        });
        True(state.CaptureBuffs(currentBuffs, 1), "faces records and grows the current buff set");
        Equal(3, state.Record.BuffLevel("edge"), "faces grows a positive buff");
        Equal(4, state.Record.BuffLevel("poison"), "faces also grows a negative buff");
        Equal(3, state.Record.BuffLevel("capped"), "faces obeys each buff's own cap");
        Equal(0, state.Record.BuffLevel("zero"), "faces never revives a zero-stack entry");
        Equal(3, state.Minimum.BuffLevel("poison"), "recording observes the original layer before growth");
        Equal(4, state.Maximum.BuffLevel("poison"), "growth enters the maximum");
        state.CaptureBuffs(currentBuffs, 1);
        Equal(3, state.Record.BuffLevel("edge"), "re-recording the same live buff overwrites earlier record growth");
        True(state.EnhancePositiveBuffs(1), "gild grows all eligible positives");
        Equal(4, state.Record.BuffLevel("edge"), "positive growth is applied");
        Equal(4, state.Record.BuffLevel("poison"), "positive growth leaves negative buffs alone");
        True(state.Cleanse("poison"), "wash clears a recorded debuff");
        Equal(0, state.Minimum.BuffLevel("poison"), "wash also clears the peak's negative choice");
        MasqueradeSnapshot? ideal = null;
        state.RestorePeak(next => { ideal = next; return true; });
        Equal(0, ideal!.BuffLevel("poison"), "unity retains wash's result");
        Equal(130, ideal.Health, "unity can request health above the live maximum");
        Equal(88, state.Record.Health, "unity does not exchange the ordinary record");

        var partial = new MasqueradeState();
        partial.Capture(new MasqueradeSnapshot(80, shield: 20), MasqueradeFields.Health | MasqueradeFields.Shield);
        var live = new MasqueradeSnapshot(40, 8, 3, new[] { MaskBuff("live", 7) });
        True(partial.Exchange(live, MasqueradeFields.Health | MasqueradeFields.Shield, next => { live = next; return true; }),
            "change requires only the two selected recorded fields");
        Equal(80, live.Health, "change exchanges health");
        Equal(20, live.Shield, "change exchanges shield");
        Equal(8, live.Power, "change preserves live mana");
        Equal(7, live.BuffLevel("live"), "change preserves live buffs");
        True(!partial.Record.Power.HasValue && !partial.Record.BuffsRecorded, "change does not invent unrecorded fields");
        Equal(40, partial.Minimum.Health, "outgoing lower health updates the minimum");
        var high = new MasqueradeSnapshot(180, shield: 70);
        True(partial.Exchange(high, MasqueradeFields.Health | MasqueradeFields.Shield, _ => true), "a higher outgoing state can be exchanged");
        Equal(180, partial.Maximum.Health, "outgoing higher health updates the maximum");
        Equal(70, partial.Maximum.Shield, "outgoing higher shield updates the maximum");
        var revision = partial.Revision;
        True(!partial.Exchange(new MasqueradeSnapshot(1, shield: 0), MasqueradeFields.Health | MasqueradeFields.Shield, _ => false),
            "failed multi-field exchange rejects the entire record change");
        Equal(40, partial.Minimum.Health, "failed exchange cannot lower the minimum");
        Equal(revision, partial.Revision, "failed multi-field exchange retains the revision");
        var empty = new MasqueradeState();
        True(empty.CaptureBuffs(new MasqueradeSnapshot(buffs: Array.Empty<MasqueradeBuff>()), 1), "faces records an empty buff set successfully");
        True(!empty.CanEnhancePositiveBuffs && !empty.CanEnhanceVitals(10), "empty records offer no invented enhancement choices");
    }

    private static void TestMasqueradeRetainedArchiveUpgrade()
    {
        var legacy = new MasqueradeArchive
        {
            AdventureId = "old-run", OwnerId = "owner", Level = 7,
            Record = new MasqueradeSavedSnapshot { Health = 120, Shield = 40, BuffsRecorded = true, Buffs = new() { MaskBuff("poison", 0, false) } },
            Minimum = new MasqueradeSavedSnapshot { Health = 80, Shield = 10, BuffsRecorded = true, Buffs = new() { MaskBuff("poison", 4, false) } },
            Maximum = new MasqueradeSavedSnapshot { Health = 100, Shield = 30, BuffsRecorded = true, Buffs = new() { MaskBuff("poison", 7, false) } }
        };
        True(MasqueradeArchiveCodec.TryDecode(Newtonsoft.Json.JsonConvert.SerializeObject(legacy), "old-run", "owner", out var state, out var level),
            "retained v2 adventures remain readable after the rule change");
        Equal(120, state.Maximum.Health, "upgrade includes retained higher health");
        Equal(40, state.Maximum.Shield, "upgrade includes retained enhanced shield");
        Equal(0, state.Minimum.BuffLevel("poison"), "upgrade includes retained cleansed buffs");
        Equal(7, state.Maximum.BuffLevel("poison"), "upgrade preserves historical buff maxima");
        Equal(80, state.Minimum.Health, "upgrade preserves historical health minima");
        True(!state.Record.Power.HasValue && !state.Maximum.Power.HasValue, "upgrade preserves unrecorded fields");
        var json = MasqueradeArchiveCodec.Encode(state, "old-run", "owner", level);
        True(MasqueradeArchiveCodec.TryDecode(json, "old-run", "owner", out var roundtrip, out _), "normalized archives round-trip");
        Equal(json, MasqueradeArchiveCodec.Encode(roundtrip, "old-run", "owner", level), "archive normalization is idempotent");
    }
}
