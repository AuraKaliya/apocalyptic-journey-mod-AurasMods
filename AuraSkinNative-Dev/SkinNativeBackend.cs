using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AuraSkin.Shared.Mechanics;
using AuraSkin.Shared.Services;
using HarmonyLib;
using UnityEngine;
using Witch;
using Witch.UI.Window;

namespace AuraSkin.Native;

/// <summary>Native presentation only. No gameplay data or original resource address is modified.</summary>
public static class SkinNativeBackend
{
    private const string HarmonyId = "AuraSkin.Native.InstancePresentation.v1";
    private static bool installed;
    private static Action<string> log = _ => { };
    private static readonly ConditionalWeakTable<AnimatorRole, ViewCall> Calls = new();
    private static readonly List<WeakReference<AnimatorRole>> Views = new();
    private static readonly MethodInfo ShallowClone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;
    private static readonly FieldInfo RoleConfig = AccessTools.Field(typeof(AnimatorRole), "roleConfig");
    private static readonly FieldInfo FrameIndex = AccessTools.Field(typeof(AnimatorRole), "animaIndex");

    public static void Install(Action<string> logger)
    {
        if (installed) return;
        log = logger;
        if (RoleConfig == null || FrameIndex == null) throw new MissingFieldException("Native AnimatorRole presentation fields changed.");
        var harmony = new Harmony(HarmonyId);
        try
        {
            foreach (var type in new[] { typeof(AnimatorRole), typeof(MapRole), typeof(SceneRole) })
            {
                var init = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                    .Single(method => method.Name == "Init" && method.GetParameters().Any(parameter => parameter.ParameterType == typeof(DataConfig)));
                harmony.Patch(init, prefix: new HarmonyMethod(typeof(SkinNativeBackend), nameof(BeforeViewInit)),
                    finalizer: new HarmonyMethod(typeof(SkinNativeBackend), nameof(FinishViewInit)));
                PatchFrameLoader(harmony, type, "Rougamo_Init");
            }
            foreach (var type in new[] { typeof(FightPlayer), typeof(OtherPlayer) })
                harmony.Patch(AccessTools.PropertyGetter(type, "AnimationLocation"),
                    postfix: new HarmonyMethod(typeof(SkinNativeBackend), nameof(AnimationLocation)));
            PatchFrameLoader(harmony, typeof(StatusManager), "Rougamo_InitAnimator");
            SkinRuntime.PresentationChanged += RefreshViews;
            installed = true;
            log("Skin native instance presentation installed.");
        }
        catch
        {
            harmony.UnpatchAll(HarmonyId);
            throw;
        }
    }

    private static void PatchFrameLoader(Harmony harmony, Type type, string suffix)
    {
        var method = type.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
            .Single(candidate => candidate.Name.EndsWith(suffix, StringComparison.Ordinal));
        harmony.Patch(method, transpiler: new HarmonyMethod(typeof(SkinNativeBackend), nameof(CacheSkinFrames)));
    }

    private static IEnumerable<CodeInstruction> CacheSkinFrames(IEnumerable<CodeInstruction> instructions)
    {
        var count = 0;
        foreach (var instruction in instructions)
        {
            if (instruction.operand is MethodInfo method && method.DeclaringType == typeof(ResourceLoader)
                && method.Name == "LoadAll" && method.IsGenericMethod && method.GetGenericArguments().Single() == typeof(Sprite))
            {
                instruction.operand = typeof(SkinAppearanceResources).GetMethod(nameof(SkinAppearanceResources.LoadAnimationFrames));
                count++;
            }
            yield return instruction;
        }
        if (count != 1) throw new InvalidOperationException("Unverified native animation loader: expected one sprite-array load, found " + count);
    }

    private static void AnimationLocation(FightObject __instance, ref string __result)
    {
        var root = SkinRuntime.ResolveAnimationRoot(__instance.Id, __instance.InstanceId ?? "");
        if (root.Length > 0) __result = root;
    }

    private static void BeforeViewInit(AnimatorRole __instance, object[] __args, MethodBase __originalMethod, out DataConfig? __state)
    {
        __state = null;
        var dataIndex = Array.FindIndex(__args, argument => argument is DataConfig);
        if (dataIndex < 0) return;
        var source = (DataConfig)__args[dataIndex];
        __state = source;
        __args[dataIndex] = source;
        var call = new ViewCall { Method = (MethodInfo)__originalMethod, Arguments = (object[])__args.Clone(), Initializing = true };
        if (!Calls.TryGetValue(__instance, out _)) Views.Add(new WeakReference<AnimatorRole>(__instance));
        Calls.Remove(__instance);
        Calls.Add(__instance, call);
        if (__instance.GetComponent<SkinViewActivation>() == null) __instance.gameObject.AddComponent<SkinViewActivation>();
        var instance = dataIndex + 1 < __args.Length ? __args[dataIndex + 1] as string ?? "" : "";
        var root = SkinRuntime.ResolveAnimationRoot(SkinRuntime.CareerId(source), instance);
        // Native GetConfig retains its previous config when the next appearance has none.
        RoleConfig.SetValue(__instance, null);
        FrameIndex.SetValue(__instance, 0);
        __instance.animationPerFrame = 0.12f;
        __instance.animationTimeCounter = 0f;
        if (root.Length == 0) return;
        var copy = (DataConfig)ShallowClone.Invoke(source, null);
        copy.data = new Dictionary<string, string>(source.data) { ["Animation"] = root };
        __args[dataIndex] = copy;
    }

    private static void FinishViewInit(AnimatorRole __instance, DataConfig? __state)
    {
        // Native frames/config are retained by the view; gameplay-facing data stays original, including on failure.
        if (__state != null && __instance != null) __instance.dataConfig = __state;
        if (__instance != null && Calls.TryGetValue(__instance, out var call)) call.Initializing = false;
    }

    private static void RefreshViews()
    {
        foreach (var weak in Views.ToArray())
        {
            if (!weak.TryGetTarget(out var view) || view == null) { Views.Remove(weak); continue; }
            RefreshView(view);
        }
        foreach (var status in Resources.FindObjectsOfTypeAll<StatusManager>())
        {
            if (status == null || !status.gameObject.activeInHierarchy
                || !(status.fatherObject is FightPlayer || status.fatherObject is OtherPlayer)
                || status.fatherObject.Status == null || status.transform.Find("body") == null) continue;
            try { status.ResetAnimator(); }
            catch (Exception error) { log("Skin battle refresh failed: " + error.GetBaseException().Message); }
        }
    }

    internal static void RefreshView(AnimatorRole view)
    {
        if (view == null || !view.gameObject.activeInHierarchy || !Calls.TryGetValue(view, out var call) || call.Initializing) return;
        try
        {
            var entry = view.GetComponentInParent<GameEntryUI>();
            var detail = entry != null && entry.careerChoiceParent != null && view.transform.IsChildOf(entry.careerChoiceParent);
            call.Method.Invoke(view, (object[])call.Arguments.Clone());
            if (detail) { var scale = view.transform.localScale; scale.x = -scale.x; view.transform.localScale = scale; }
        }
        catch (Exception error) { log("Skin view refresh failed: " + error.GetBaseException().Message); }
    }

    private sealed class ViewCall
    {
        internal MethodInfo Method = null!;
        internal object[] Arguments = Array.Empty<object>();
        internal bool Initializing;
    }
}

internal sealed class SkinViewActivation : MonoBehaviour
{
    private void OnEnable() => SkinNativeBackend.RefreshView(GetComponent<AnimatorRole>());
}
