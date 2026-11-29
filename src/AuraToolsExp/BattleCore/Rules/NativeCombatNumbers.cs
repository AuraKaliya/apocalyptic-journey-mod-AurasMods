using System;
using System.Globalization;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Build-25641160 numerical rules. Description previews and actual Hit inputs are distinct operations.</summary>
public static class NativeCombatNumbers
{
    // Mono/x64 conv.i4 returns Int32.MinValue for unordered/out-of-range floating
    // conversions. Spell it out so the external runtime cannot choose another result.
    public static int UncheckedInt(double value) => double.IsNaN(value) || value < int.MinValue || value >= 2147483648d ? int.MinValue : (int)value;
    private static int CheckedInt(double value)
    {
        if (double.IsNaN(value) || value < int.MinValue || value >= 2147483648d) throw new OverflowException();
        return (int)value;
    }
    public static int TextToInt(string? text, CultureInfo culture)
    {
        try { return int.Parse(text!, NumberStyles.Integer, culture); }
        catch (OverflowException) { return int.MaxValue; }
        catch (ArgumentNullException) { return 0; }
        catch (FormatException)
        {
            return float.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, culture, out var value)
                ? UncheckedInt(Math.Round(value, MidpointRounding.ToEven)) : 0;
        }
    }
    public static int FloatObjectToInt(float value, CultureInfo culture)
    {
        var text = value.ToString("G7", culture);
        if (int.TryParse(text, NumberStyles.Integer, culture, out var integer)) return integer;
        return float.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, culture, out var parsed)
            ? UncheckedInt(Math.Round(parsed, MidpointRounding.ToEven)) : 0;
    }
    public static int Damage(int basis, bool isTrue, bool isPlayer, int strength, float percent = 1, float addition = 0, float truePercent = 1, bool battleExists = true)
    {
        if (!battleExists) return basis;
        try
        {
            // This Unity Mono build retains arithmetic F-stack intermediates at
            // double precision. conv.r4, Single locals and boxing still narrow;
            // modern .NET's float operators also round intermediate arithmetic.
            var input = (double)(float)basis;
            var value = (float)(isTrue ? input * truePercent : isPlayer ? (input * percent + addition) * ((double)(float)strength * .03f + 1d) : input * percent + addition);
            value = Math.Ceiling(value) - (double)value <= .01 ? CheckedInt(Math.Ceiling(value)) : CheckedInt(Math.Floor(value));
            return CheckedInt(value);
        }
        catch (OverflowException) { return int.MaxValue; }
    }
    public static int Defence(int basis, bool isPlayer, int perceive, float percent, float debugGain, CultureInfo culture, bool battleExists = true, bool attributesExist = true)
    {
        if (!battleExists) return basis;
        try
        {
            var factor = attributesExist ? (float)((double)(float)perceive * .04f + 1d) : 1f;
            var value = (float)((double)(float)basis * percent * factor);
            if (isPlayer) value = (float)((double)value * debugGain);
            value = Math.Ceiling(value) - (double)value <= .01 ? CheckedInt(Math.Ceiling(value)) : CheckedInt(Math.Floor(value));
            return FloatObjectToInt((float)value, culture);
        }
        catch (OverflowException) { return int.MaxValue; }
    }
    public static int Received(int basis, float addition, float percent)
    {
        try { return CheckedInt(((double)(float)basis + addition) * percent); }
        catch (OverflowException) { return int.MaxValue; }
    }
    public static int Filter(int value, float reduction) => UncheckedInt((double)(float)value * (100d - reduction) / 100d);
}
