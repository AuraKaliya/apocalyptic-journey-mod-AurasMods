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
            WorkCompilation compiled, WorkTrigger trigger, string? target, IReadOnlyList<string> knownRandomTargets)
        {
            if (!access.HasLocalPlayer || input != null && (!input.Player.Equals(access.LocalPlayer) ||
                input.Boundary is not BattleRules bound || !ReferenceEquals(bound.Issuer, this)))
                return Result<SimulationStep>.Failure(CoreErrorCode.NotAuthorized, "试算需要本机视角的快照。");
            var source = input ?? Example(access, draft.Content.Cost);
            var rules = (BattleRules)source.Boundary;
            if (!Enum.IsDefined(typeof(WorkTrigger), trigger))
                return Result<SimulationStep>.Failure(CoreErrorCode.InvalidInput, "触发时点无效。");
            if(trigger==WorkTrigger.Use&&rules.WorkUseCount.HasValue&&rules.Work?.BaseWorkPrices!=true)
                return Result<SimulationStep>.Success(new SimulationStep(0,source,Array.Empty<SimulationDelta>(),Array.Empty<string>(),
                    new SimulationGap("WorkPrice","快照未证明该草稿在当前职业、难度与改费声明下的资格门槛和实际扣费。")));
            if (compiled.Blueprint != null)
                return BlueprintPreview.Run(draft, compiled, source, trigger, target, knownRandomTargets);
            var requiredTarget = compiled.TargetFor(trigger);
            var rule = CardRule.Read(compiled.Script(trigger), requiredTarget, false, 1, null);
            if (trigger != WorkTrigger.Use)
            {
                if (target != null) return Result<SimulationStep>.Failure(CoreErrorCode.InvalidInput, "此触发时点没有使用时选中的角色。");
                if (!compiled.Has(trigger)) return Result<SimulationStep>.Failure(CoreErrorCode.SourceUnavailable, "作品没有该触发入口。");
                var eventBattle = new IsolatedBattle(source);
                try { return eventBattle.Trigger(draft.Resource.ToString(), rule, knownRandomTargets); }
                catch (OverflowException ex) { return eventBattle.NumericGap(ex.Message); }
            }
            if (!rules.WorkUseCount.HasValue)
                return Result<SimulationStep>.Success(new SimulationStep(0, source, Array.Empty<SimulationDelta>(), Array.Empty<string>(),
                    new SimulationGap("UseToDiscard", "快照未证明本牌使用次数及普通弃牌去向。")));
            if (compiled.Has(WorkTrigger.Discard)&&!draft.Content.Burnout)
            {
                // Native UseCallback adds InternalThrow just once, after all uses. Input selectors preserve this order.
                var scripts = Enumerable.Repeat(compiled.Script(WorkTrigger.Use), rules.WorkUseCount.Value).Concat(new[] { compiled.Script(WorkTrigger.Discard) });
                rule = CardRule.Read(string.Join(";", scripts), requiredTarget, false, 1, null);
            }
            else
                rule = CardRule.Read(compiled.Script(WorkTrigger.Use), requiredTarget, false, rules.WorkUseCount.Value, null);
            if(draft.Content.Burnout)rule=new CardRule(rule.Script,false,rule.Repeats,rule.Effects,rule.Gap,true);
            rule=rule.Subsequent(1);
            const string card = "work-preview";
            if (source.Hand.Any(h => h.InstanceId == card))
                return Result<SimulationStep>.Failure(CoreErrorCode.Conflict, "该快照已经包含工坊试算牌。");
            var cards = rules.Cards.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            cards[card] = rule;
            var eligible = source.Units.Where(u => u.InstanceId != source.ActorUnitId && u.SelectableByCard == true).Select(u => u.InstanceId).ToArray();
            if (requiredTarget == SimulationTarget.Selected && source.Units.Any(u => u.InstanceId != source.ActorUnitId && !u.SelectableByCard.HasValue))
                return Result<SimulationStep>.Success(new SimulationStep(0, source, Array.Empty<SimulationDelta>(), Array.Empty<string>(),
                    new SimulationGap("Target", "快照缺少原生可选目标证据。")));
            if(!rules.Units.TryGetValue(source.ActorUnitId,out var actor))return Result<SimulationStep>.Failure(CoreErrorCode.SourceUnavailable,"使用者身体缺失。");
            var price=BlueprintBattleFacts.BasePrice(draft.Content.Cost,actor);
            var draftCard = new VisibleHandCard(card, draft.Resource.ToString(), draft.Content.Name, price.Threshold,
                price.Debit, true, requiredTarget, legalTargets: requiredTarget == SimulationTarget.Selected ? eligible : null);
            var isolated = new IsolatedBattle(new BattleSnapshot(source.Battle, source.Player, source.Revision, source.ActorUnitId,
                source.CanPlay, source.Power, source.DrawCount, source.DiscardCount, source.Hand.Concat(new[] { draftCard }), source.Units,
                new BattleRules(this, rules.Strength, rules.Perceive, rules.FriendlyShieldFactor, cards, rules.Units, rules.WorkUseCount, rules.Work)));
            var actions = isolated.Candidates().Where(a => a.CardInstance == card).ToArray();
            var action = actions.FirstOrDefault(a => requiredTarget != SimulationTarget.Selected || target == null || a.TargetInstance == target);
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
                units.ToDictionary(u => u.InstanceId, u => new UnitRule(u.Side == VisibleSide.LocalPlayer, empty, empty, null)), 1,
                new BlueprintBattleFacts(3,true,1,1,new[]{"target"},new[]{"author","ally"},true));
            return new BattleSnapshot(battle, access.LocalPlayer, new Revision(0), "author", true, Math.Max(3, cost), 0, 0,
                Array.Empty<VisibleHandCard>(), units, rules);
        }
    }
}
