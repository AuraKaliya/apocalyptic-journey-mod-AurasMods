using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
namespace Aura.Core.Replay.LegacyV17.Native;
internal sealed class ReplayNativeFrameNameComparerV17 : IComparer<string>
{
    private static readonly Regex NumberPattern = new("(\\d+)", RegexOptions.CultureInvariant);

    internal static readonly ReplayNativeFrameNameComparerV17 Instance = new();

    public int Compare(string? left, string? right)
    {
        if (left == null || right == null) return 0;
        var leftParts = NumberPattern.Split(left.Replace(" ", ""));
        var rightParts = NumberPattern.Split(right.Replace(" ", ""));
        var index = 0;
        while (true)
        {
            if (index == leftParts.Length && index == rightParts.Length) return 0;
            if (index == leftParts.Length) return -1;
            if (index == rightParts.Length) return 1;
            if (!string.Equals(leftParts[index], rightParts[index], StringComparison.Ordinal)) break;
            index++;
        }
        return int.TryParse(leftParts[index], out var leftNumber)
               && int.TryParse(rightParts[index], out var rightNumber)
            ? leftNumber.CompareTo(rightNumber)
            : string.Compare(leftParts[index], rightParts[index], StringComparison.OrdinalIgnoreCase);
    }
}
