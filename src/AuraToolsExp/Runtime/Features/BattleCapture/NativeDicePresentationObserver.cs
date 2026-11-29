using System;
using System.Reflection;
using HarmonyLib;

namespace AuraToolsExp.Dll.Features.BattleCapture;

/// <summary>Observe completed string evaluations; never force StringPluginExtensions' RNG-consuming initializer during capture.</summary>
internal static class NativeDicePresentationObserver
{
    private static bool installed,known;
    private static FieldInfo? seed;
    internal static void Initialize()
    {
        if(installed)return;installed=true;var assembly=typeof(DG.Tweening.DOTween).Assembly;
        if(BattleCaptureRuntime.Hash(System.IO.File.ReadAllBytes(assembly.Location))!="8e90fc43ab564a5a51424af56531ab074a5a2e9cab271b2d653d287954237b83")return;
        var plugin=assembly.GetType("DG.Tweening.Plugins.StringPlugin")!;seed=assembly.GetType("DG.Tweening.Plugins.StringPluginExtensions")!.GetField("_lastRndSeed",BindingFlags.Static|BindingFlags.NonPublic);
        new Harmony("AuraToolsExp.BattleCapture.StringScramble").Patch(plugin.GetMethod("EvaluateAndApply")!,postfix:new HarmonyMethod(typeof(NativeDicePresentationObserver).GetMethod(nameof(After),BindingFlags.Static|BindingFlags.NonPublic)!));
    }
    private static void After(object __0)
    {
        if(NativeFieldReader.TryRead(__0,"scrambleMode",out var mode)&&mode is Enum value&&Convert.ToInt32(value)!=0)known=true;
    }
    internal static bool TryRead(out int value){value=0;if(!known||seed==null)return false;value=(int)seed.GetValue(null)!;return true;}
}
