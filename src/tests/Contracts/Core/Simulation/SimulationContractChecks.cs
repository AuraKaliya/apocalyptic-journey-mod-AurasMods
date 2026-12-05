using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Simulation;

namespace Aura.Stage06.Tests
{
    internal static class SimulationContractChecks
    {
        private sealed class Source : ISimulationSource
        {
            internal int Reads;
            internal string Script = "SetStatus(\"AllRandomTarget\");Damage(\"5\");Damage(\"2\");";
            internal int Energy = 3;
            internal SimulationTarget Target = SimulationTarget.RandomEnemy;
            public Result<SimulationCapture> Read(ScopeRef battle, OwnerRef owner, object issuer)
            {
                Reads++;
                var hand = new[] { new VisibleHandCard("c", "card", "试算", 2, 1, true, Target) };
                var units = new[] { new VisibleUnit("actor", "甲", VisibleSide.LocalPlayer, 20, 30, 0, true),
                    new VisibleUnit("enemy", "乙", VisibleSide.Enemy, 18, 18, 4, true) };
                var rule = CardRule.Read(Script, Target, false, 1, null);
                var empty = new Dictionary<string, float>();
                var rules = new BattleRules(issuer, 0, 0, 1, new Dictionary<string, CardRule> { ["c"] = rule },
                    units.ToDictionary(u => u.InstanceId, u => new UnitRule(u.Side == VisibleSide.LocalPlayer, empty, empty, null)));
                return Result<SimulationCapture>.Success(new SimulationCapture("actor", true, Energy, 5, 2, hand, units, rules));
            }
        }

        internal static void Run(string _)
        {
            var scopes = new ScopeCatalog("simulation", 1, Console.WriteLine);
            var battle = scopes.Open(ScopeKind.Battle, scopes.Root, OwnerRef.System, "battle");
            var owner = scopes.LocalPlayer;
            var module = new SessionAccess(scopes, "Artist", "Preview", Console.WriteLine);
            var other = new SessionAccess(scopes, "Another", "Analysis", Console.WriteLine);
            var source = new Source();
            var world = new SimulationService(scopes, source);
            var api = world.Bind(module);
            var outsider = world.Bind(other);
            Require(!api.CaptureBattle(battle, new OwnerRef(OwnerKind.Player, "other")).IsSuccess && source.Reads == 0, "private perspective");
            var initial = api.CaptureBattle(battle, owner).Value;
            Require(api.CaptureBattle(battle, owner).Value.Revision.Equals(initial.Revision), "stable fingerprint");
            var a = api.CreateSimulation(initial).Value;
            var b = api.CreateSimulation(initial).Value;
            var first = api.ListCandidates(a).Value.Single();
            var second = api.ListCandidates(b).Value.Single();
            Require(!outsider.ListCandidates(a).IsSuccess && !api.StepSimulation(b, first, Array.Empty<string>()).IsSuccess, "session ownership");
            var gap = api.StepSimulation(a, first, Array.Empty<string>()).Value;
            Require(gap.FirstGap?.Operation == "RandomTarget" && ReferenceEquals(gap.Snapshot, initial), "missing random input retains original state");
            var bad = api.StepSimulation(a, first, new[] { "actor" }).Value;
            Require(bad.FirstGap != null && bad.Changes.Count == 0, "out-of-group input");
            var step = api.StepSimulation(a, first, new[] { "enemy" }).Value;
            var twin = api.StepSimulation(b, second, new[] { "enemy" }).Value;
            var enemy = step.Snapshot.Units.Single(u => u.InstanceId == "enemy");
            Require(step.FirstGap == null && enemy.Health == 15 && enemy.Shield == 0 && step.Snapshot.Hand.Count == 0 &&
                step.Snapshot.DiscardCount == 3 && step.Snapshot.Power == 2 && step.UsedRandomInputs.SequenceEqual(new[] { "enemy" }), "shield, HP, payment and one selector used twice");
            Require(api.CompareStep(step.Snapshot, twin.Snapshot).Value.Count == 0 && initial.Units.Single(u => u.InstanceId == "enemy").Shield == 4 && source.Reads == 2, "repeatability with no host reads/writes");
            Require(!api.StepSimulation(a, first, new[] { "enemy" }).IsSuccess && api.ListCandidates(a).Value.Count == 0, "stale action");
            source.Script = "SetStatus(\"Target\");Damage(\"5\");Spawn(\"3\");";
            source.Target = SimulationTarget.Selected;
            var different = api.CaptureBattle(battle, owner).Value;
            Require(different.Revision.Value == initial.Revision.Value + 1, "changed native rule invalidates revision");
            var uncertain = api.CreateSimulation(different).Value;
            var incomplete = api.StepSimulation(uncertain, api.ListCandidates(uncertain).Value.Single(), Array.Empty<string>()).Value;
            Require(incomplete.FirstGap != null && incomplete.FirstGap.Reason.Contains("Spawn") && ReferenceEquals(different, incomplete.Snapshot), "unsupported continuation is atomic");
            source.Energy = 1;
            var poor = api.CreateSimulation(api.CaptureBattle(battle, owner).Value).Value;
            Require(api.ListCandidates(poor).Value.Count == 0, "threshold and charged power are separate");
            scopes.Close(battle);
            Require(!api.CaptureBattle(battle, owner).IsSuccess && api.ListCandidates(b).IsSuccess, "closed battle leaves immutable isolated history");
            Require(api.CloseSimulation(a).IsSuccess && !api.ListCandidates(a).IsSuccess, "explicit release");
            module.Close(); Require(!api.ListCandidates(b).IsSuccess, "module lifespan");
            other.Close(); world.Close();
        }

        private static void Require(bool value, string check)
        { if (!value) throw new InvalidOperationException("Simulation check failed: " + check); }
    }
}
