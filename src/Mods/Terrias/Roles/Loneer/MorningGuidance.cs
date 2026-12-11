using System;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Presentation;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    private const string GuidanceChannel = "Guidance";

    private static bool CanGuide(CombatCardView card) =>
        (card.Zone == CardZone.DrawPile || card.Zone == CardZone.Discard) &&
        !string.IsNullOrWhiteSpace(card.NativeId) && !IsOverture(card.NativeId) &&
        card.NativeId != WitchScore && card.NativeId != Prayer &&
        !card.Tags.Contains(Guide) && !card.Tags.Contains(Derived);

    private static void UsePrayer(ICareerBoardTurn turn)
    {
        if (turn.Cooldown(Prayer) > 0) { turn.Notice("晨星祈愿尚未冷却。"); return; }
        if (((ICardSelectionTurn)turn).IsChoosing(GuidanceChannel)) { turn.Notice("指引牌尚在选择中。"); return; }
        // Once accepted, this cast grants its card once, even if the native panel is replayed.
        turn.SetCooldown(Prayer, 2);
        NaturalMorning(turn, ReducePrayerPouch);
    }

    private static void NaturalMorning(ICareerBoardTurn turn, Action<ICareerBoardTurn>? completed = null)
    {
        string guide = turn.ReadText("指引牌");
        if (guide.Length == 0 || guide == WitchScore) turn.GivePrepared(WitchScore, new[] { Guide, Derived });
        else turn.GivePrepared(guide, new[] { Guide, Derived, "Burnout", "Nihility" }, 1);
        turn.Notice("自然晨星");
        ChooseGuidance(turn, "选择下一张指引牌", completed);
    }

    private static void ChooseGuidance(ICareerBoardTurn turn, string title, Action<ICareerBoardTurn>? completed = null)
    {
        var choices = (ICardSelectionTurn)turn;
        // A second paid play still owns its own selection if the opening choice is pending.
        string channel = choices.IsChoosing(GuidanceChannel) ? "" : GuidanceChannel;
        var request = new CardSelectionRequest(title, 1, 1, "关闭并选择首张", channel: channel, refreshPool: true)
            .WithFirstShownOnCancel();
        choices.ChooseCards(request, CanGuide, (next, result) =>
        {
            var chosen = result.Selected.SingleOrDefault();
            if (chosen == null && result.Candidates.Count != 0)
                throw new InvalidOperationException("指引选择缺少已经确认的实牌。");
            string definition = chosen?.NativeId ?? "";
            string? name = chosen == null ? null : next.CardInfo(definition)?.Name;
            string label = string.IsNullOrWhiteSpace(name) ? definition : name!;
            next.WriteText("指引牌", definition);
            next.WriteText("指引原件", chosen?.InstanceId ?? "");
            next.WriteText("指引牌名", label);
            if (chosen == null) next.Notice("响应星空的指引");
            else result.ReportOutcome(definition, chosen.InstanceId, label);
            completed?.Invoke(next);
        });
    }
}
