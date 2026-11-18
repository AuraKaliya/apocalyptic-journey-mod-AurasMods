using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using Newtonsoft.Json.Linq;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private IEnumerator FifthRepairCase(RuleArchiveCandidate rules)
    {
        var native = ScriptExecutor.PlayerInfo.Getsave(); const string key = "AuraAcceptance_R35_Gain";
        var had = native.Gain.TryGetValue(key, out var original);
        var count = 0;
        try
        {
            native.Gain[key] = 7;
            var snapshot = BattleCaptureRuntime.Capture().Snapshot.Fork();
            var access = NativeRuntimeData.Bindings.ToDictionary(p => p.Key, p => p.Value);
            var maps = NativeIntegerMaps.Bindings.ToDictionary(p => p.Key, p => p.Value);
            var runtime = access["native.runtime.instance"](snapshot, Array.Empty<StateValue>())!;
            var gain = access["native.runtime.gain"](snapshot, new[] { runtime })!;
            Check(ReferenceEquals(native, Singleton<GameRuntimeData>.Instance) && maps["native.int-map.get"](snapshot, new[] { gain, StateValue.Text(key) })!.AsInt32() == native.Gain[key], "captured Getsave and Gain match the actual native singleton and map"); count++;
            maps["native.int-map.set"](snapshot, new[] { gain, StateValue.Text(key), StateValue.Int32(-999) }); native.Gain[key] = -999;
            Check(snapshot.Entities.Values.Single(e => e.Kind == EntityKind.Adventure).Fields["account/gain/" + key].AsInt32() == native.Gain[key], "Gain alias mutation matches the account backing state without a replacement dictionary"); count++;
            var restored = SnapshotCodec.Decode(SnapshotCodec.Encode(snapshot.Build())).Fork();
            Check(access["native.runtime.gain"](restored, new[] { runtime })!.AsReference() == gain.AsReference(), "native runtime map identity survives snapshot transport"); count++;
        }
        finally { if (had) native.Gain[key] = original; else native.Gain.Remove(key); }

        var ui = UIManager.Instance.GetUI<FightUI>("FightUI");
        ui.Burning("1", "2");
        yield return Until(() => FightUI.InIEn && (string?)typeof(FightUI).GetField("SelectType", BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(ui) == "Burn", "native optional burn selection");
        yield return null;
        var selected = Capture("native-burn-choice");
        Check(selected.Snapshot.Frames.Count == 1 && NativeHandSelectionImport.Mode(selected.Snapshot.Frames[0]) == "Burn", "native burn iterator is captured as its own selection mode"); count++;
        var fingerprint = SnapshotCodec.SemanticFingerprint(selected.Snapshot);
        var imported = NativeBattleWorldImport.Import(selected.Snapshot, rules, JObject.FromObject(selected.Document.AsyncInventory!), selected.Document.Blobs);
        var choice = NativeCoroutineState.Choices(imported.Fork()).Single();
        Check(choice.Prompt.Minimum == 0 && choice.Prompt.Maximum == 1 && imported.Boundary == DecisionBoundary.Selection &&
            imported.Entities.Any(e => e.Definition == NativeHandSelectionPrograms.Definition && e.Fields["burning"].AsBoolean()), "native optional burn selection transfers to the same saved coroutine with its bounds"); count++;
        Check(fingerprint == SnapshotCodec.SemanticFingerprint(selected.Snapshot), "burn selection admission preserves its native input snapshot"); count++;
        ui.Yes();
        yield return Until(() => !FightUI.InIEn && CardItem.canUse, "native optional burn selection drains");
        yield return Stable();
        details["fifthRepairNativeChecks"] = count;
        details["burnSelectionImported"] = true;
    }
}
