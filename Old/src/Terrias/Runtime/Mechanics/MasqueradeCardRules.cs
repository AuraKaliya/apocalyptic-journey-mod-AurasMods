using System;
using Terrias.Dll.Contracts;

namespace Terrias.Dll.Mechanics;

public static class MasqueradeCardRules
{
    public const int SmilePeakIncrease = 10;
    public const int BuffIncrease = 1;
    public const int GildPercent = 10;
    public const int ExchangeDraw = 2;
    public static int StaffDamage(int level, MasqueradeSnapshot? record) => Math.Max(0, Math.Min(99, level)) * (record?.BuffCount ?? 0);
}
