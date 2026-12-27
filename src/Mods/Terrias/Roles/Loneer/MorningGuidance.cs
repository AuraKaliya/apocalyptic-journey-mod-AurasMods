using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    // One ordered guidance effect per player and battle. The opening choice, star-stone natural morning calls and
    // prayer calls all share this name, so each reads the snapshot written by the previous one only after it ends.
    private const string GuidanceEffect = "Loneer.MorningGuidance";
    private const string GuidanceDecidedKey = "GuidanceDecided";
    private const string GuidanceInstanceKey = "指引原件";
    internal const string GuidanceLabelKey = "指引牌名";
    private static readonly string[] GuidanceRequiredTags = { "Burnout", "Nihility" };

    // All real cards currently in this player's draw pile and discard pile are legal. Overtures, the witch star
    // score, the prayer skill and derived or guidance-marked cards are not excluded: guidance copies may be chosen
    // again, and a skill card that physically sits in one of these piles can be chosen.
    private static bool CanGuide(CombatCardView card) =>
        (card.Zone == CardZone.DrawPile || card.Zone == CardZone.Discard) &&
        !string.IsNullOrWhiteSpace(card.InstanceId) && !string.IsNullOrWhiteSpace(card.NativeId);

    // The opening choice occupies the same ordered slot as later natural morning calls.
    private static void QueueOpeningGuidance(ICareerBoardTurn turn) =>
        Enqueue(turn, "opening", (next, done) =>
        {
            try { ChooseGuidance(next, false, (last, state, _) => done(state)); }
            catch (Exception)
            {
                // The ordered slot must always return so later natural morning calls are not blocked.
                done(CareerEffectState.Failed);
            }
        });

    // A white stone only requests the natural morning call. The rest of the original card continues; the ordered
    // effect starts after that callback returned.
    private static void QueueNaturalMorning(ICareerBoardTurn turn) =>
        Enqueue(turn, "star-stone",
            (next, done) => NaturalMorning(next, done, null));

    private static void UsePrayer(ICareerBoardTurn turn)
    {
        if (turn.Cooldown(Prayer) > 0) { turn.Notice("晨星祈愿尚未冷却。"); return; }
        int prior = turn.Cooldown(Prayer);
        turn.SetCooldown(Prayer, 2);
        // The capacity reduction waits for the natural morning to finish normally. A definitive grant failure
        // skips the reduction and restores the pre-cast cooldown only when this cast produced no other benefit.
        try
        {
            if (!((ICareerSkillEffectTurn)turn).EnqueueSkillEffect(GuidanceEffect, "prayer", (next, done) =>
                NaturalMorning(next, done, (last, state, obtained) =>
                {
                    if (state == CareerEffectState.Completed) ReducePrayerPouch(last);
                    else if (!obtained) last.SetCooldown(Prayer, prior);
                })))
            {
                turn.SetCooldown(Prayer, prior);
                turn.Notice("晨星祈愿未能排入自然晨星。");
            }
        }
        catch (Exception)
        {
            // The prayer never started, so it must not keep its cooldown while producing nothing.
            turn.SetCooldown(Prayer, prior);
            turn.Notice("晨星祈愿未能开始自然晨星。");
        }
    }

    private static bool Enqueue(ICareerBoardTurn turn, string context,
        Action<ICareerBoardTurn, Action<CareerEffectState>> start)
    {
        try { return ((ICareerEffectQueueTurn)turn).EnqueueEffect(GuidanceEffect, context, start); }
        catch (Exception)
        {
            // A guidance request must never fail the native callback which produced it. The caller keeps its
            // original state; a later request can use the queue again.
            return false;
        }
    }

    private static void NaturalMorning(ICareerBoardTurn turn, Action<CareerEffectState> done,
        Action<ICareerBoardTurn, CareerEffectState, bool>? settled)
    {
        bool finished = false;
        void Complete(ICareerBoardTurn last, CareerEffectState state, bool obtained)
        {
            if (finished) return;
            finished = true;
            // Partial settlement keeps any acquired benefit and its cooldown, but cannot confirm this cast.
            var result = CareerEffectState.Failed;
            try
            {
                settled?.Invoke(last, state, obtained);
                result = state;
            }
            catch (Exception) { last.Notice("自然晨星的后续效果未能完成。"); }
            finally { done(result); }
        }
        try { RunNaturalMorning(turn, Complete); }
        catch (Exception)
        {
            // Any unexpected failure is reported as a definitive failure of this call, so the ordered queue and
            // the prayer cooldown/capacity follow the same rules as a normal failed acquisition.
            Complete(turn, CareerEffectState.Failed, false);
        }
    }

    private static void RunNaturalMorning(ICareerBoardTurn turn,
        Action<ICareerBoardTurn, CareerEffectState, bool> complete)
    {
        if (turn is not ICareerGuidanceTurn guidance)
        {
            complete(turn, CareerEffectState.Failed, false);
            return;
        }
        turn.Notice("自然晨星");
        var current = guidance.CurrentGuidance;
        if (current == null)
        {
            if (turn.ReadBattleValue(GuidanceDecidedKey) == 0)
            {
                // Only a confirmed empty guidance may fall back to the original witch star score. Without any
                // completed choice (for example the opening request expired) this call reports failure instead.
                turn.Notice("指引尚未确定。");
                complete(turn, CareerEffectState.Failed, false);
                return;
            }
            // A confirmed empty guidance still obtains the original witch star score, without copying, recosting
            // or adding tags, and then chooses the next guidance.
            guidance.GrantDefinition(WitchScore, (next, grant) => AfterGrant(next, grant, false, null, complete));
            return;
        }
        if (!guidance.TryCreateCopy(current, out string copy))
        {
            turn.Notice("自然晨星未能制作指引副本。");
            complete(turn, CareerEffectState.Failed, false);
            return;
        }
        // Copy first, then fix the battle cost, then add each missing tag independently on the created copy.
        guidance.SetCopyCost(copy, 1);
        var tags = guidance.CopyTags(copy);
        foreach (var tag in GuidanceRequiredTags)
        {
            if (tags.Contains(tag, StringComparer.Ordinal)) continue;
            guidance.AddCopyTag(copy, tag);
            tags = guidance.CopyTags(copy);
        }
        guidance.GrantCopy(copy, (next, grant) => AfterGrant(next, grant, true, copy, complete));
    }

    private static void AfterGrant(ICareerBoardTurn next, CareerCardGrant grant, bool copied, string? copy,
        Action<ICareerBoardTurn, CareerEffectState, bool> complete)
    {
        try { ApplyGrant(next, grant, copied, copy, complete); }
        catch (Exception) { complete(next, CareerEffectState.Failed, copied); }
    }

    private static void ApplyGrant(ICareerBoardTurn next, CareerCardGrant grant, bool copied, string? copy,
        Action<ICareerBoardTurn, CareerEffectState, bool> complete)
    {
        switch (grant.State)
        {
            case CareerCardGrantState.Entered:
            case CareerCardGrantState.ReturnedToPile:
                // A successful acquisition waits for its direct settlement; only then the next guidance is chosen.
                try { ChooseGuidance(next, true, (last, state, _) => complete(last, state, true)); }
                catch (Exception) { complete(next, CareerEffectState.Failed, true); }
                break;
            case CareerCardGrantState.Failed:
                if (copied && copy != null && next is ICareerGuidanceTurn guidance) guidance.DropCopy(copy);
                next.Notice(copied ? "自然晨星未能取得指引副本，保留原指引。" : "自然晨星未能取得魔女的星谱，保留原指引。");
                complete(next, CareerEffectState.Failed, false);
                break;
            case CareerCardGrantState.Unknown:
                // Keep this call pending: never replay the grant, and later natural morning calls keep queueing.
                break;
        }
    }

    private static void ChooseGuidance(ICareerBoardTurn turn, bool acquired,
        Action<ICareerBoardTurn, CareerEffectState, bool> finish)
    {
        var choices = (ICardSelectionTurn)turn;
        // Empty pools complete immediately. Normal close takes the first shown card; when that original card is no
        // longer valid the router presents the current candidates again instead of completing this request.
        var title = acquired
            ? new GuiText("选择下一张指引牌", "選擇下一張指引牌", "Choose the next Guidance Card", "次の導き札を選ぶ")
            : new GuiText("选择本场指引牌", "選擇本場指引牌", "Choose a Guidance Card", "この戦闘の導き札を選ぶ");
        var close = new GuiText("关闭并选择首张", "關閉並選擇首張", "Close & pick first", "先頭の札を選んで閉じる");
        var hint = new GuiText("悬停查看，点击即选。自然晨星生成的副本费用固定为 1，附带【焚毁】和【虚无】。",
            "懸停查看，點擊即選。自然晨星產生的副本費用固定為 1，附帶【焚毀】和【虛無】。",
            "Hover to inspect, click to choose. The Natural Morning Star copy costs 1 and gains Burnout and Nihility.",
            "カーソルで詳細を表示し、クリックで決定。【自然晨星】の複製はコスト1固定で、【廃棄】と【虚無】が付きます。");
        var request = new CardSelectionRequest(title.Chinese, 1, 1, close.Chinese, refreshPool: true)
            .WithPresentation(title, hint, close)
            .WithPoolWait()
            .WithFirstShownOnCancel();
        try
        {
            choices.ChooseCards(request, CanGuide, (next, result) =>
            {
                try
                {
                    if (next is not ICareerGuidanceTurn guidance)
                    {
                        finish(next, CareerEffectState.Failed, acquired);
                        return;
                    }
                    if (result.Selected.Count == 1)
                    {
                        // Sample the confirmed original physical card now; the stored snapshot keeps its complete
                        // state even after that original leaves the battle.
                        var chosen = result.Selected[0];
                        if (!guidance.TryCaptureCard(chosen.InstanceId, out var snapshot) || snapshot == null)
                        {
                            next.Notice("指引原件已无法取样，保留原指引。");
                            finish(next, CareerEffectState.Failed, acquired);
                            return;
                        }
                        string label = StoreSelection(guidance, snapshot);
                        result.ReportOutcome(snapshot.Definition, snapshot.SourceInstance, label);
                        finish(next, CareerEffectState.Completed, true);
                        return;
                    }
                    if (result.Candidates.Count != 0)
                    {
                        next.Notice("指引选择未提交，保留原指引。");
                        finish(next, CareerEffectState.Failed, acquired);
                        return;
                    }
                    // The engine completes with no selected card only when the live pool has no candidate.
                    StoreSelection(guidance, null);
                    next.Notice("响应星空的指引");
                    finish(next, CareerEffectState.Completed, true);
                }
                catch (Exception)
                {
                    finish(next, CareerEffectState.Failed, acquired);
                }
            });
        }
        catch (Exception)
        {
            finish(turn, CareerEffectState.Failed, acquired);
        }
    }

    private static string StoreSelection(ICareerGuidanceTurn turn, CareerCardSnapshot? snapshot)
    {
        // Resolve the label before replacing the previous choice. Only the
        // captured physical card supplies identity, including for copied cards.
        string label = "";
        if (snapshot != null)
        {
            string? name = turn.CardInfo(snapshot.Definition)?.Name;
            label = string.IsNullOrWhiteSpace(name) || name == snapshot.Definition ? "已选择" : name!;
        }
        turn.StoreGuidance(snapshot);
        turn.SetBattleValue(GuidanceDecidedKey, 1);
        turn.WriteText(Guide, snapshot?.Definition ?? "");
        turn.WriteText(GuidanceInstanceKey, snapshot?.SourceInstance ?? "");
        turn.WriteText(GuidanceLabelKey, label);
        return label;
    }
}
