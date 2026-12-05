using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal static class OriginBlessings
{
    private const string Prefix = "Terrias_terrias_origin_";
    private static readonly OriginMilestone[] Milestones =
    {
        new OriginMilestone("Strength", 50, Prefix + "strength_50"),
        new OriginMilestone("Wisdom", 50, Prefix + "spirit_50"),
        new OriginMilestone("Lucky", 50, Prefix + "fortune_50"),
        new OriginMilestone("Perceive", 50, Prefix + "perceive_50")
    };

    internal static Result<Unit> Register(ICoreSession session, ScopeRef runtime)
    {
        var catalog = session.GetService<IContentApi>();
        var careers = session.GetService<ICareerRuleApi>();
        if (!catalog.IsSuccess) return Result<Unit>.Failure(catalog.Error);
        if (!careers.IsSuccess) return Result<Unit>.Failure(careers.Error);
        foreach (var rule in Milestones)
        {
            string local = rule.Blessing.Substring("Terrias_terrias_".Length);
            var result = catalog.Value.RegisterContent(new ContentDefinition("Origin." + rule.Attribute,
                ContentKind.Blessing, packageRow: new NativeTableRow("terrias", local)));
            if (result.IsSuccess) continue;
            var cards = catalog.Value.GetCardTable(new ContentQuery(runtime, ContentKind.Card));
            if (result.Error.Code == CoreErrorCode.SourceUnavailable && cards.IsSuccess && cards.Value.Rows.Count == 0) break;
            return Result<Unit>.Failure(result.Error);
        }
        var empty = Array.Empty<string>();
        var declaration = new CareerRule("Terrias_OriginAscension", "1", empty, empty, empty,
            Milestones.Select(x => x.Blessing)).WithOriginMilestones(Milestones);
        var registered = careers.Value.Register(declaration, Apply);
        return registered.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(registered.Error);
    }

    private static void Apply(ICareerTurn context)
    {
        if (context is not IOriginBlessingTurn turn) return;
        switch (turn.Moment)
        {
            case CareerMoment.BattleOpened:
                for (int i = 1; i <= 2; i++)
                    turn.AtMilestoneOpening(Prefix + "strength_50", "thought." + i,
                        opening => opening.GiveEnchantedCard("luckycard_7", "enchtag_2", "Burnout", "Fragmented"));
                turn.AtMilestoneOpening(Prefix + "spirit_50", "power", opening => opening.AdjustBattleEnergyMaximum(3));
                break;
            case CareerMoment.CheckDiceRolled:
            case CareerMoment.ValueDiceRolled:
                if (turn.HasActiveMilestone(Prefix + "fortune_50"))
                {
                    int value = (int)Math.Min(int.MaxValue, (long)turn.RolledValue + 50);
                    int bonus = (int)Math.Min(int.MaxValue, (long)turn.RolledBonus + 50 + (value >= 150 ? 2 : 0));
                    turn.SetRoll(value, bonus);
                }
                break;
            case CareerMoment.Victory:
                if (turn.HasActiveMilestone(Prefix + "perceive_50")) turn.RestoreVictoryHealth();
                break;
        }
    }
}
