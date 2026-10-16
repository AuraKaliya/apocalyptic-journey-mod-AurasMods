using TextCatalog = Terrias.Dll.Infrastructure.TerriasTextCatalog;
using System;
using System.Linq;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;

namespace Terrias.Dll.Mechanics;

public static class SolarBlessingService
{
    public static void ApplyOwnScript(ScriptExecutor? self, string id)
    {
        if (self == null || Normalize(id) != TerriasIds.WhiteRadianceSaintBlessing)
        {
            return;
        }

        if (OriginCapService.TryIncreasePrimaryAndSecondaryCurrent(
                OriginCapService.FateStarIncrease,
                "Blessing.WhiteRadianceSaint",
                out var state))
        {
            OriginCapService.ShowPrimaryIncreaseCaption(state);
        }
    }

    public static void ApplyFightScript(ScriptExecutor? self, string id)
    {
        if (self == null)
        {
            return;
        }

        switch (Normalize(id))
        {
            case TerriasIds.SolarWitchBlessing:
                RegisterSolarWitch(self);
                break;
            case TerriasIds.SunPriestBlessing:
                RegisterSunPriest(self);
                break;
        }
    }

    private static void RegisterSolarWitch(ScriptExecutor self)
    {
        using var scope = ScriptEventApi.BeginFightScope(self, "Blessing.SolarWitch");
        if (scope == null)
        {
            return;
        }

        scope.AddRequired(
            "StartRound",
            new Action(() => ResolveSolarWitch(self)),
            TerriasIds.SolarWitchBlessing);
        scope.Commit();
    }

    private static void RegisterSunPriest(ScriptExecutor self)
    {
        using var scope = ScriptEventApi.BeginFightScope(self, "Blessing.SunPriest");
        if (scope == null)
        {
            return;
        }

        scope.AddRequired(
            "FightStart",
            new Action(() =>
            {
                self.SetStatus("Self");
                self.AddBuff(TerriasIds.SolarRadiance, "3");
            }),
            TerriasIds.SunPriestBlessing);
        scope.Commit();
    }

    private static void ResolveSolarWitch(ScriptExecutor self)
    {
        var candidates = ExecutorApi.EnemyTargets(self)
            .Where(StatusApi.IsAlive)
            .Where(BuffApi.HasRemovablePositiveBuff)
            .ToList();
        if (candidates.Count == 0)
        {
            return;
        }

        var target = candidates[UnityEngine.Random.Range(0, candidates.Count)];
        var removedLevel = BuffApi.RemoveRandomPositiveBuffAndGetLevel(self, target);
        if (removedLevel <= 0)
        {
            return;
        }

        var owner = FightPlayer.Instance?.Status ?? self.Self;
        if (owner == null)
        {
            return;
        }

        var nextMaxHp = (int)Math.Min(int.MaxValue, (long)Math.Max(1, owner.MaxHp) + removedLevel);
        if (PlayerMaxHpApi.TrySetNativeMaxHp(owner, nextMaxHp, true, "Blessing.SolarWitch"))
        {
            PlayerApi.ShowCaption(TextCatalog.Text("曜日魔女：生命上限 +{0}", removedLevel));
        }
    }

    private static string Normalize(string id)
    {
        return TerriasContentIdCompatibility.LocalId(id).TrimStart('*');
    }
}
