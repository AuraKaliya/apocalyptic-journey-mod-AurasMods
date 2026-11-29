using System;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Valid only behind NativeBattleWorldImport's pinned Witch/UniTask identity gates.</summary>
public static class NativePresentationRecipes
{
    public const string PopupRunner = "Cysharp.Threading.Tasks.CompilerServices.AsyncUniTaskVoid`1[[Witch.UI.UIManager+<AnimatePopupDamageAsync>d__43, Witch, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null]]";
    // The reviewed loop reads CurrentDamage/status scale, writes popup digits and
    // font size, then requeues itself in the FIFO Yield queue. It neither samples
    // RNG nor mutates gameplay, rents promises, or completes gameplay callbacks.
    public static bool IsDisplayYield(string assembly, string method, string targetType, int invocationCount)
        => invocationCount == 1 && assembly == "UniTask" && targetType == PopupRunner && method == PopupRunner + ".Run";
}
