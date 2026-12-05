using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Hosting.Modules;
using Aura.Core.Workshop;

namespace Aura.Core.Simulation
{
    internal sealed partial class SimulationService
    {
        internal Result<SimulationStep> PreviewWork(SessionAccess access, BattleSnapshot? input, WorkDraft draft,
            WorkCompilation compiled, string? target, IReadOnlyList<string> knownRandomTargets)
        {
            if (!access.HasLocalPlayer || input != null && (!input.Player.Equals(access.LocalPlayer) ||
                input.Boundary is not BattleRules bound || !ReferenceEquals(bound.Issuer, this)))
                return Result<SimulationStep>.Failure(CoreErrorCode.NotAuthorized, "试算需要本机视角的快照。");
            var source = input ?? Example(access, draft.Content.Cost);
            var rules = (BattleRules)source.Boundary;
            const string card = "work-preview";
            if (source.Hand.Any(h => h.InstanceId == card))
                return Result<SimulationStep>.Failure(CoreErrorCode.Conflict, "该快照已经包含工坊试算牌。");
            var cards = rules.Cards.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            cards[card] = CardRule.Read(compiled.Script(), compiled.Target, false, 1, null);
            var eligible = source.Units.Where(u => u.InstanceId != source.ActorUnitId && u.SelectableByCard == true).Select(u => u.InstanceId).ToArray();
            if (compiled.Target == SimulationTarget.Selected && source.Units.Any(u => u.InstanceId != source.ActorUnitId && !u.SelectableByCard.HasValue))
                return Result<SimulationStep>.Success(new SimulationStep(0, source, Array.Empty<SimulationDelta>(), Array.Empty<string>(),
                    new SimulationGap("Target", "快照缺少原生可选目标证据。")));
            var draftCard = new VisibleHandCard(card, draft.Resource.ToString(), draft.Content.Name, draft.Content.Cost,
                draft.Content.Cost, true, compiled.Target, legalTargets: compiled.Target == SimulationTarget.Selected ? eligible : null);
            var isolated = new IsolatedBattle(new BattleSnapshot(source.Battle, source.Player, source.Revision, source.ActorUnitId,
                source.CanPlay, source.Power, source.DrawCount, source.DiscardCount, source.Hand.Concat(new[] { draftCard }), source.Units,
                new BattleRules(this, rules.Strength, rules.Perceive, rules.FriendlyShieldFactor, cards, rules.Units)));
            var actions = isolated.Candidates().Where(a => a.CardInstance == card).ToArray();
            var action = actions.FirstOrDefault(a => compiled.Target != SimulationTarget.Selected || target == null || a.TargetInstance == target);
            if (action == null) return Result<SimulationStep>.Failure(CoreErrorCode.InvalidInput, "当前费用、行动窗口或所选目标不允许打出该草稿。");
            try { return isolated.Step(action, knownRandomTargets); }
            catch (OverflowException ex) { return isolated.NumericGap(ex.Message); }
        }

        private BattleSnapshot Example(SessionAccess access, int cost)
        {
            var battle = new ScopeRef(ScopeKind.Battle, "Workshop.Sample", 0, access.LocalPlayer);
            var units = new[] { new VisibleUnit("author", "作者", VisibleSide.LocalPlayer, 8, 10, 0, true, selectableByCard: true),
                new VisibleUnit("target", "练习敌人", VisibleSide.Enemy, 12, 15, 2, true, selectableByCard: true),
                new VisibleUnit("ally", "练习伙伴", VisibleSide.Ally, 6, 10, 0, true, selectableByCard: true) };
            var empty = new Dictionary<string, float>();
            var rules = new BattleRules(this, 0, 0, 1, new Dictionary<string, CardRule>(),
                units.ToDictionary(u => u.InstanceId, u => new UnitRule(u.Side == VisibleSide.LocalPlayer, empty, empty, null)));
            return new BattleSnapshot(battle, access.LocalPlayer, new Revision(0), "author", true, Math.Max(3, cost), 0, 0,
                Array.Empty<VisibleHandCard>(), units, rules);
        }
    }
}
