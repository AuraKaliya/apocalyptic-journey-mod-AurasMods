using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using AuraShared.Core;
using HarmonyLib;
using Witch.Core;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private string? RetrievalSkillHookBlocker(object achievements)
    {
        const string use = "SkillItem.TrueUse";
        const string script = "SkillItem.RunScript";
        var service = typeof(AchievementRuntimeService);
        var shared = typeof(AuraSkillActionTransactionRouter);
        const BindingFlags methods = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        if (Document.NativeAssemblies["Witch"] != "17f9f212b1dfea9d075e43393b2e83a0da1f1c15f2a54cdb36a432c8a305566b" ||
            battle["action/routerAssembly"].AsText() != "6c765ccb7a125ae205942e40db5624f87cbeab8ff17493667643c470cb0e966b")
            return "Native or shared skill hook assembly differs.";
        if (!(ReadField(achievements, "skillCooldownBefore") is IDictionary cooldowns) || cooldowns.Count != 0 ||
            !(ReadField(achievements, "skillTargetBefore") is IDictionary targets) || targets.Count != 0)
            return "Native achievement skill state is already in flight.";
        if (!(ReadField(typeof(AuraSharedHooks), "RoutedHooks") is IDictionary routes) ||
            !(ReadField(shared, "Handlers") is IDictionary subscribers))
            return "Shared skill hook registry is unavailable.";

        bool NeedsUnpatchedBody(MethodInfo method) =>
            method.Name.EndsWith("TrueUse", StringComparison.Ordinal) || method.Name.EndsWith("TryUse", StringComparison.Ordinal) ||
            method.Name.EndsWith("RunScript", StringComparison.Ordinal) || method.Name.EndsWith("OnSkillUseBefore", StringComparison.Ordinal) ||
            method.Name.EndsWith("OnSkillUseAfter", StringComparison.Ordinal) || method.Name.EndsWith("UpdateProgress", StringComparison.Ordinal) ||
            method.Name.EndsWith("CompleteAchievement", StringComparison.Ordinal);
        if (typeof(SkillItem).GetMethods(methods).Concat(service.GetMethods(methods))
            .Where(NeedsUnpatchedBody).Any(method => Harmony.GetPatchInfo(method)?.Owners.Count > 0))
            return "A native skill or achievement method is patched.";

        string? Route(string key, bool before, string action, string nativeMethod)
        {
            var label = (before ? "Before " : "After ") + key;
            var callbacks = before ? ModHookRegistry.GetBefore(key) : ModHookRegistry.GetAfter(key);
            var route = routes[(before ? "before:" : "after:") + key];
            if (callbacks == null || callbacks.Count != (nativeMethod.Length == 0 ? 1 : 2))
                return label + " has unexpected native registrations: " + string.Join(", ", callbacks?.Select(callback => callback.Method.Name) ?? Array.Empty<string>());
            if (route == null || !(ReadField(route, "dispatcher") is Delegate dispatch) || !(ReadField(route, "snapshot") is Array snapshot) ||
                snapshot.Length > 1 ||
                (snapshot.Length == 1 && (!(ReadField(snapshot.GetValue(0)!, "Handler") is Delegate routed) ||
                 routed.Method.DeclaringType != shared || routed.Method.Name != action)))
                return label + " has unexpected shared handlers.";
            var wrapper = callbacks[0];
            if (wrapper.Method.Module.Assembly != service.Assembly || wrapper.Method.MetadataToken != 0x0600221C ||
                wrapper.Target == null || !Equals(ReadField(wrapper.Target, "action"), dispatch))
                return label + " does not point at the reviewed shared dispatcher.";
            if (nativeMethod.Length != 0 &&
                (callbacks[1].GetInvocationList().Length != 1 || !ReferenceEquals(callbacks[1].Target, achievements) ||
                 callbacks[1].Method.DeclaringType != service || callbacks[1].Method.Name != nativeMethod))
                return label + " does not point at the reviewed native achievement callback.";
            return null;
        }
        var mismatch = Route(use, true, "BeginAttempt", "OnSkillUseBefore") ?? Route(use, false, "EndAttempt", "OnSkillUseAfter") ??
            Route(script, true, "ObserveNativeUseScript", "");
        if (mismatch != null) return mismatch;
        if ((ModHookRegistry.GetAfter(script)?.Count ?? 0) != 0 || (ModHookRegistry.GetBefore("SkillItem.TryUse")?.Count ?? 0) != 0 ||
            (ModHookRegistry.GetAfter("SkillItem.TryUse")?.Count ?? 0) != 0)
            return "Skill script or eligibility has extra native registrations.";

        var cg = AuraToolsExp.Dll.Config.AuraToolsConfigService.SkillCg;
        var product = typeof(BattleCaptureRuntime).Assembly;
        var recorder = product.GetType("AuraToolsExp.Dll.Features.MatchRecords.Recording.MatchReplayRecorder");
        foreach (DictionaryEntry subscriber in subscribers)
        {
            if (subscriber.Value == null || !(ReadField(subscriber.Value, "action") is Delegate callback) ||
                callback.GetInvocationList().Length != 1) return "Unknown skill router subscriber: " + subscriber.Key;
            var type = callback.Method.DeclaringType?.FullName ?? "";
            var assembly = callback.Method.Module.Assembly;
            var passiveAudio = assembly == shared.Assembly && (string)subscriber.Key == "AuraToolsExp:AuraToolsExp.Audio.SkillVoice" &&
                type == "AudioArbiter.Shared.AudioArbiterRuntime+AudioArbiterComponent" && callback.Method.Name == "OnSkillActionCommitted" &&
                callback.Target != null && ReadField(callback.Target, "soundProviders") is ICollection providers &&
                NativeFieldReader.IsFrameworkCollection(providers) && providers.Count == 0;
            if (passiveAudio) continue;
            if (assembly != product) return "Unknown skill router subscriber: " + subscriber.Key;
            var inactiveCg = (string)subscriber.Key == "AuraToolsExp:AuraToolsExp.SkillCG.SkillAction" &&
                type == "AuraToolsExp.Dll.Features.SkillCg.AuraToolsSkillCgRuntime" && callback.Method.Name == "OnSkillActionCommitted" &&
                !cg.Enabled && !cg.CardUseCg.Enabled;
            var inactiveReplay = (string)subscriber.Key == "AuraToolsExp:MatchRecords.Replay.Skills" &&
                type.StartsWith("AuraToolsExp.Dll.Features.MatchRecords.Recording.MatchReplayHookAdapter", StringComparison.Ordinal) &&
                !AuraToolsExp.Dll.Features.MatchRecords.AuraToolsMatchRecordsRuntime.ReplayEnabled &&
                recorder != null && ReadField(recorder, "builder") == null && ReadField(recorder, "activeRecord") == null;
            if (!inactiveCg && !inactiveReplay) return "Active skill router subscriber: " + subscriber.Key;
        }
        return null;
    }
}
