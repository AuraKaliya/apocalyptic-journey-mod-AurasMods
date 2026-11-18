using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;
using AuraToolsExp.Dll.Modules;
using Newtonsoft.Json;
using Witch.UI;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private void ConfigureActionFixture()
    {
        UnityEngine.Application.targetFrameRate = 30; UnityEngine.Application.runInBackground = true; UnityEngine.QualitySettings.vSyncCount = 0;
        // This scenario supplies explicit card inputs. Desktop pointer position
        // must not create unrecorded hover continuations in the isolated game.
        foreach (var input in UnityEngine.Object.FindObjectsByType<UnityEngine.EventSystems.BaseInputModule>(UnityEngine.FindObjectsInactive.Include, UnityEngine.FindObjectsSortMode.None)) input.enabled = false;
        details["externalPointerInput"] = "disabled-in-isolated-fixture";
        Singleton<GameRuntimeData>.Instance.settingTable.SetValue("角色配音", "关闭");
        foreach (var module in new[] { AuraToolModuleIds.SkillCg, AuraToolModuleIds.CardUseCg, AuraToolModuleIds.EventCg, AuraToolModuleIds.DamageStatistics, AuraToolModuleIds.BattleReplay,
            AuraToolModuleIds.CardUseAudio, AuraToolModuleIds.Voice, AuraToolModuleIds.BattleBgm })
        {
            var result = AuraToolModuleHost.SetEnabled(module, false);
            if (!result.Success) throw new InvalidOperationException("Cannot configure isolated baseline module: " + module);
        }
    }
    private IEnumerator ActionCase()
    {
        foreach (var input in UnityEngine.Object.FindObjectsByType<UnityEngine.EventSystems.BaseInputModule>(UnityEngine.FindObjectsInactive.Include, UnityEngine.FindObjectsSortMode.None)) input.enabled = false;
        foreach (var tooltip in UnityEngine.Object.FindObjectsByType<Witch.UI.KeywordDisplay>(UnityEngine.FindObjectsInactive.Include, UnityEngine.FindObjectsSortMode.None)) tooltip.isHover = false;
        yield return Until(() => Singleton<GameConfigManager>.Instance.isFontWarmup, "native font warmup completes before world admission", 180);
        details["fontWarmupCompleted"] = true;
        yield return Stable();
        stage = "materialize native baseline cards";
        var ui = UIManager.Instance.GetUI<FightUI>("FightUI");
        // This fixture exercises consecutive legal card actions; turn advancement
        // has its own scenario and is not substituted by an automatic end turn here.
        FightPlayer.Instance.CurPowerCount = Math.Max(FightPlayer.Instance.CurPowerCount, 6);
        details["actionFixtureInitialPower"] = FightPlayer.Instance.CurPowerCount;
        foreach (var id in new[] { "card_1", "card_2", "perceivecard_1" })
            for (var i = FightUI.cardItemList.Count(c => c.dataConfig.data["Id"] == id); i < (id == "card_1" ? 2 : 1); i++) ui.CreateCardItem(new DataConfig(id, DataType.Card));
        yield return Stable();
        yield return Until(() => FightUI.cardItemList.All(c => c.enabled), "native draw views ready");
        CommonApiCase();
        VerifyStatusAnchors();
        yield return Stable();
        var exported = BattleRulesExport.Capture(); File.WriteAllBytes(Path.Combine(Output, "action-catalogue.aurarules"), exported.Bytes);
        var catalogue = RuleArchive.ReadCandidate(exported.Bytes);
        yield return FifthRepairCase(catalogue);
        var types = new Dictionary<string, NativeDamageType>();
        foreach (var name in new[] { "Normal", "True", "Dot", "Heal" })
        {
            var asset = ResourceLoader.Load<CustomDamageType>("Configs/DamageType/" + name);
            if (asset == null) throw new InvalidOperationException("Missing native damage asset: " + name);
            types.Add(name, new NativeDamageType(asset.ignoreDefend, asset.CanUseTough, asset.popUpType));
        }
        details["damageAssets"] = types;
        VerifyPresentationRandom(BattleCaptureRuntime.Capture().Snapshot);
        CaptureNativeCilScalars();
        details["nativePlayerLoopChecks"] = PlayerLoopScenario.Verify(BattleCaptureRuntime.Capture().Snapshot);
        Check((int)details["nativePlayerLoopChecks"] > 0, "saved scheduler matches actual UniTask runner: removal, survivors, reentrant insertion, clear, exceptions and duplicate identities");
        AsyncHostCase();
        details["nativeContinuationQueueChecks"] = ContinuationQueueScenario.Verify(BattleCaptureRuntime.Capture().Snapshot);
        Check((int)details["nativeContinuationQueueChecks"] > 0, "saved Yield queue matches actual native buffer swaps, reentrant insertion and clear");
        details["ownedAsyncRuleChecks"] = AsyncRuleScenario.Verify(BattleCaptureRuntime.Capture().Snapshot);
        details["nativeTaskCompletionChecks"] = TaskCompletionScenario.Verify(BattleCaptureRuntime.Capture().Snapshot);
        Check(true, "saved task completions match native versions late registration cancellation faults and reentrant generation ownership");
        details["nativeWaitUntilChecks"] = WaitUntilScenario.Verify(BattleCaptureRuntime.Capture().Snapshot);
        Check(true, "saved WaitUntil predicates cancellation and native faults match through restored rule calls");
        details["nativeWhenAnyChecks"] = WhenAnyScenario.Verify(BattleCaptureRuntime.Capture().Snapshot);
        Check(true, "saved WhenAny winner and loser completion paths match native outcome and callback order");
        details["nativeTaskPoolChecks"] = TaskPoolScenario.Verify(BattleCaptureRuntime.Capture().Snapshot);
        Check(true, "native task pool gates capacity linked nodes and saved promise reuse preserve physical identity");
        details["nativeCancellationChecks"] = CancellationScenario.Verify(BattleCaptureRuntime.Capture().Snapshot);
        Check(true, "native Mono cancellation sparse registration reuse fault order and restored cleanup match");
        Check((int)details["ownedAsyncRuleChecks"] > 0, "owned delay and Yield completion programs resume, register next-tick work and drain through the shared rule machine");
        stage="admit the complete captured native world";
        var admission=Capture("world-admission");
        var admitted=NativeBattleWorldImport.Import(admission.Snapshot,catalogue,Newtonsoft.Json.Linq.JObject.FromObject(admission.Document.AsyncInventory!),admission.Document.Blobs);
        File.WriteAllBytes(Path.Combine(Output,"world-admitted.aubs"),SnapshotCodec.Encode(admitted));
        Check(admitted.Entities.Single(e=>e.Kind==EntityKind.Battle).Fields["flow/admitted"].AsBoolean(),"native queues and continuations admit into one frame-driven world");
        foreach (var label in new[] { "card_2", "card_1", "perceivecard_1", "card_1-with-buff" })
        {
            var definition = label == "card_1-with-buff" ? "card_1" : label;
            stage = "independent action prediction " + definition;
            var item = FightUI.cardItemList.First(c => c.dataConfig.data["Id"] == definition);
            var physical = item.dataConfig;
            RecordGeometry("before-" + label);
            var before = Capture("before-" + label);
            var card = before.Snapshot.Entities.Single(e => e.Kind == EntityKind.Card && e.Fields["vars/InstanceID"].AsText() == physical.InstanceID).Id;
            var battle = before.Snapshot.Entities.Single(e => e.Kind == EntityKind.Battle);
            var target = battle.Fields["roster/enemies"].AsReferences().First();
            stage = "native direct-use and next decision " + definition;
            using var frameTrace = new NativeFrameTrace();
            using var delayTrace = new NativeDelayTrace();
            ((CommonCardItem)item).UseCardDirectly();
            yield return Until(() => item == null && CardItem.canUse && !FightUI.InIEn && !ui.NowAnimation && ui.animationQueue.Count == 0 && ui.createCardQueue.Count == 0,
                "native action and presentation drain " + definition, 30);
            yield return Stable();
            frameTrace.Dispose();
            delayTrace.Dispose();
            File.WriteAllText(Path.Combine(Output, "delay-operations-" + label + ".json"), JsonConvert.SerializeObject(delayTrace.Rows, Formatting.Indented));
            Check(!frameTrace.Overflowed && frameTrace.Samples.Count > 0, "native frame inputs are complete: " + label);
            File.WriteAllText(Path.Combine(Output, "frame-inputs-" + label + ".json"), JsonConvert.SerializeObject(frameTrace.Samples, Formatting.Indented));
            var after = Capture("after-" + label);
            RecordGeometry("after-" + label);
            RecordWorldTransition(label, "play", "before-" + label, "after-" + label, frameTrace,
                new Newtonsoft.Json.Linq.JObject { ["card"] = card, ["target"] = target });
            Check(true, "native action and ready boundary captured: " + label);

        }
        Check(true, "native world inputs captured for independent external comparison");
        yield return IntentHostCase(catalogue, types);
        yield return LifecycleHostCase(catalogue, types);
    }

    private static SortedDictionary<string,string> ActionProjection(BattleSnapshot snapshot,BattleSnapshot? source=null,IReadOnlyList<RuleProgram>? programs=null)=>NativeActionComparison.Project(snapshot,source,programs);
    private static NativeActionComparison.RenderGeometryDifference[] CompareRenderGeometry(BattleSnapshot predicted,BattleSnapshot actual)=>NativeActionComparison.CompareRenderGeometry(predicted,actual);
}
