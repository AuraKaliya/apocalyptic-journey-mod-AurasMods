using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Witch.UI.Window;

namespace AuraToolsBattleProbe;

/// <summary>Captures the encounter RNG immediately after its owning FightUI constructor.</summary>
internal sealed class NativeFightRandomTrace : IDisposable
{
    private sealed class InitialState
    {
        internal InitialState(Random random, int[] values) { Random = random; Values = values; }
        internal Random Random { get; }
        internal int[] Values { get; }
    }

    private const BindingFlags Fields = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static readonly FieldInfo UiRandom = typeof(FightUI).GetField("random", Fields)!;
    private static readonly FieldInfo Index = typeof(Random).GetField("_inext", Fields)!;
    private static readonly FieldInfo Partner = typeof(Random).GetField("_inextp", Fields)!;
    private static readonly FieldInfo Array = typeof(Random).GetField("_seedArray", Fields)!;
    private static NativeFightRandomTrace? active;
    private readonly Harmony harmony = new Harmony("AuraToolsBattleProbe.EncounterInputs");
    private readonly ConstructorInfo constructor = typeof(FightUI).GetConstructor(Fields, null, Type.EmptyTypes, null)!;
    private readonly ConditionalWeakTable<FightUI, InitialState> states = new ConditionalWeakTable<FightUI, InitialState>();

    internal NativeFightRandomTrace()
    {
        if (active != null) throw new InvalidOperationException("An encounter random trace is already active.");
        harmony.Patch(constructor, postfix: new HarmonyMethod(typeof(NativeFightRandomTrace), nameof(Constructed)));
        active = this;
    }

    private static void Constructed(FightUI __instance)
    {
        if (active == null || UiRandom.GetValue(__instance) is not Random random ||
            (int)Index.GetValue(random) != 0 || (int)Partner.GetValue(random) != 21 ||
            Array.GetValue(random) is not int[] values || values.Length != 56) return;
        active.states.Add(__instance, new InitialState(random, (int[])values.Clone()));
    }

    internal int[] RequireState(FightUI ui) => states.TryGetValue(ui, out var state) && ReferenceEquals(state.Random, UiRandom.GetValue(ui))
        ? state.Values : throw new InvalidOperationException("The next FightUI random initialization was not observed.");

    public void Dispose()
    {
        if (active != this) return;
        active = null;
        harmony.Unpatch(constructor, HarmonyPatchType.Postfix, harmony.Id);
    }
}
