using Aura.Core.Api.Combat.Careers;
using System;

namespace Terrias.Masquerade;

public static class MasqueradeCardRules
{
    public const int SmilePeakIncrease = 10;
    public const int BuffIncrease = 1;
    public const int GildPercent = 10;
    public const int ExchangeDraw = 2;
    public static int StaffDamage(int level, CareerStatusImage? record) => 1 + Math.Clamp(level, 0, 99) * (record?.BuffCount ?? 0);
}
