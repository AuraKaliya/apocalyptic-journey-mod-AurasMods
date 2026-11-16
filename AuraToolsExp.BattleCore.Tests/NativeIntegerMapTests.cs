using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class NativeIntegerMapTests
{
    internal static int Run(BattleSnapshot source)
    {
        var s = source.Fork(); var checks = 0;
        void Check(bool result, string why) { if (!result) throw new InvalidOperationException(why); checks++; }
        s.Entities[1] = s.Entities[1].WithField("integerMaps/skillTime", StateValue.Reference(50000)).WithField("skillTime/test", StateValue.Int32(2));
        s.Entities[50000] = new StateEntity(50000, EntityKind.StateBlock, NativeIntegerMaps.Definition, 1, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["valueOwner"] = StateValue.Reference(1), ["prefix"] = StateValue.Text("skillTime/"), ["comparer"] = StateValue.Text("ordinal") });
        s.Entities[50001] = new StateEntity(50001, EntityKind.StateBlock, NativeIntegerMaps.Definition, 0, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["valueOwner"] = StateValue.Reference(50001), ["prefix"] = StateValue.Text("value/"), ["comparer"] = StateValue.Text("ordinal"), ["value/test"] = StateValue.Int32(9) });
        var p = NativeIntegerMaps.Bindings.ToDictionary(v => v.Key, v => v.Value);
        var alias = p["native.int-map.skill-time"](s, Array.Empty<StateValue>())!;
        p["native.int-map.set"](s, new[] { alias, StateValue.Text("test"), StateValue.Int32(3) });
        Check(s.Entities[1].Fields["skillTime/test"].AsInt32() == 3 && p["native.int-map.get"](s, new[] { StateValue.Reference(50001), StateValue.Text("test") })!.AsInt32() == 9,
            "SkillTime aliases update one authoritative store while detached maps retain distinct identity and values");
        s.Entities[1] = s.Entities[1].WithField("skillTime/test", StateValue.Int32(8));
        s = SnapshotCodec.Decode(SnapshotCodec.Encode(s.Build())).Fork();
        Check(p["native.int-map.get"](s, new[] { alias, StateValue.Text("test") })!.AsInt32() == 8 && !p["native.int-map.has"](s, new[] { alias, StateValue.Text("TEST") })!.AsBoolean(),
            "Direct native-role mutations remain visible through the restored ordinal map alias");
        var rejected = false; try { p["native.int-map.get"](s, new[] { alias, StateValue.Reference(0) }); } catch (ArgumentNullException) { rejected = true; }
        Check(rejected, "Null map keys preserve native argument failure");
        s.Entities[50000] = s.Entities[50000].WithField("comparer", StateValue.Text("unsupported")); rejected = false;
        try { p["native.int-map.has"](s, new[] { alias, StateValue.Text("test") }); } catch (NotSupportedException) { rejected = true; }
        Check(rejected, "An unknown native comparer cannot silently become ordinal"); return checks;
    }
}
