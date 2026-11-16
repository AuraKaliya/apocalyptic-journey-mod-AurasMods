using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Reviewed EffectManager target order and shared RNG effects. Cosmetic pixel positions use no game RNG.</summary>
public static class NativeEffectRules
{
    public static int Draws(SnapshotBuilder state, long self, IEnumerable<long> objects, string request)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        if (!battle.Fields["presentation/effectRegistryCaptured"].AsBoolean()) throw new NotSupportedException("Effect registry is not captured.");
        var targets = objects.ToList(); var draws = 0;
        bool Valid(long id) => id != 0 && !state.Entities[id].Fields["status/isNull"].AsBoolean();
        foreach (var name in request.Replace(" ", "").Split(','))
        {
            if (!battle.Fields.TryGetValue("presentation/effect/" + name, out var reference)) break;
            var asset = state.Entities[reference.AsReference()]; var type = asset.Fields["assetType"].AsText();
            if (!asset.Fields["prefabPresent"].AsBoolean()) throw new NotSupportedException("Effect prefab is absent: " + name);
            if (type != "EnemyEffectInfo" && type != "CardEffectInfo" && type != "EffectInfo") throw new NotSupportedException("Unbound effect implementation: " + type);
            var perPlay = type == "EnemyEffectInfo" ? 1 : 0;
            for (var i = 0; i < asset.Fields["behaviourCount"].AsInt32(); i++)
            {
                var prefix = "behaviour/" + i + "/"; if (!asset.Fields[prefix + "active"].AsBoolean()) continue;
                var component = asset.Fields[prefix + "type"].AsText(); if (component == "EffectSound") continue;
                if (component != "UI.ScreenEffect.ShakeScreenEffect") throw new NotSupportedException("Unbound effect component: " + component);
                if (battle.Fields["presentation/dotweenHash"].AsText() != "8e90fc43ab564a5a51424af56531ab074a5a2e9cab271b2d653d287954237b83") throw new NotSupportedException("Unrecognized native shake generator.");
                var count = asset.Fields[prefix + "count"].AsInt32(); var duration = asset.Fields[prefix + "duration"].AsFloat32(); var intensity = asset.Fields[prefix + "intensity"].AsFloat32();
                if (count > 0 && duration > 0 && intensity > 0 && battle.Fields["presentation/mainCameraPresent"].AsBoolean())
                    perPlay = checked(perPlay + 2 * Math.Max(2, NativeCombatNumbers.UncheckedInt((double)(float)count * duration)) - 2);
            }
            var flags = asset.Fields["target"].AsInt64();
            if ((flags & 1) != 0 && Valid(self)) { draws = checked(draws + perPlay); targets.Remove(self); }
            if ((flags & 2) == 0 || targets.Count == 0 || type == "EffectInfo") continue;
            var area = asset.Fields["type"].AsInt64() == 1;
            if (area && !Valid(targets[targets.Count / 2])) throw new NotSupportedException("Area-effect target lifetime needs its asset binding.");
            draws = checked(draws + perPlay * (area ? 1 : targets.Count(Valid)));
        }
        return draws;
    }
    public static void Play(SnapshotBuilder state, long self, IEnumerable<long> objects, string request)
    { var draws = Draws(state, self, objects, request); for (var i = 0; i < draws; i++) _ = NativeCapturedRandom.UnityWord(state); }
}
