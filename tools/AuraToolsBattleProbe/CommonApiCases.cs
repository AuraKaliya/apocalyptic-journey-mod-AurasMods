using System;
using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private void CommonApiCase()
    {
        var player = FightPlayer.Instance;
        var current = typeof(FightPlayer).GetField("curPowerCount", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
        var oldPower = player.CurPowerCount; var oldMaximum = player.MaxPowerCount; var oldCost = FightPlayer.TotalCost;
        var checks = 0;
        try
        {
            foreach (var delta in new[] { -10, 0, 4, int.MaxValue })
            {
                player.MaxPowerCount = 3; current.SetValue(player, 2);
                var captured = BattleCaptureRuntime.Capture().Snapshot.Fork();
                var battle = System.Linq.Enumerable.Single(captured.Entities.Values, e => e.Kind == EntityKind.Battle);
                var id = battle.Fields["localPlayer"].AsReference();
                NativeCommonApi.ChangeMaximumPower(captured, id, delta);
                player.MaxPowerCount = unchecked(player.MaxPowerCount + delta);
                Check(captured.Entities[id].Fields["player/maxPowerCount"].AsInt32() == player.MaxPowerCount &&
                    captured.Entities[id].Fields["player/curPowerCount"].AsInt32() == player.CurPowerCount && FightPlayer.TotalCost == oldCost,
                    "common API maximum power agrees with native clamp order, overflow and TotalCost isolation"); checks++;
            }
        }
        finally { player.MaxPowerCount = oldMaximum; current.SetValue(player, oldPower); }
        details["commonApiNativeChecks"] = checks;
        details["commonApiNativeScope"] = "FightPlayer.MaxPowerCount: negative, zero, positive, overflow; direct backing current power and unchanged TotalCost";
    }
}
