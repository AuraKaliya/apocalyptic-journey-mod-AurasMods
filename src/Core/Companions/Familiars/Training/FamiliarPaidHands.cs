using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class PaidHandDeclaration
    {
        internal FamiliarPaidHandRule Spec = null!;
        internal string Signature = "";
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders = new();
    }
    private sealed class PaidHandWork
    {
        internal ScopeRef Scope;
        internal RoleTable Role = null!;
        internal IStatusManager Body = null!;
        internal FightManager Fight = null!;
        internal SessionAccess Source = null!;
        internal PaidHandDeclaration Rule = null!;
        internal string Play = "", Physical = "", Room = "", Id = "", Definition = "", Version = "";
        internal long Members, Round;
        internal bool Committed, Drawn;
    }
    private readonly Dictionary<(string Plan, string Kind), PaidHandDeclaration> paidHandRules = new();
    private readonly List<PaidHandWork> paidHandWork = new();
    private readonly HashSet<(ScopeRef, string, long, string, string)> paidHandClaims = new();
    private long paidHandRevision;
    private bool settlingPaidHands;

    private Result<Revision> RegisterPaidHand(SessionAccess owner, FamiliarPaidHandRule spec, Revision? expected)
    {
        var permitted = owner.CheckControl();
        if (!permitted.IsSuccess) return Result<Revision>.Failure(permitted.Error);
        if (spec == null || !PlanId(spec.Plan) || !spec.Plan.StartsWith(owner.Provider.Value + "/", StringComparison.Ordinal) ||
            !Key(spec.Version) || !Key(spec.EffectKind) || !Key(spec.Marker) || !Key(spec.MatchTag) || !Key(spec.GrantedTag) ||
            !Key(spec.ExcludedTag) || spec.MinimumRarity < 0 || spec.MaximumRarity < spec.MinimumRarity || spec.GrantedCost < 0)
            return TrainingFail<Revision>(CoreErrorCode.InvalidInput, "补牌声明的来源、标记、费用或稀有度范围无效。");
        var key = (spec.Plan, spec.EffectKind);
        paidHandRules.TryGetValue(key, out var prior);
        if (expected.HasValue && prior?.Revision != expected.Value.Value)
            return TrainingFail<Revision>(CoreErrorCode.StaleRevision, "原补牌声明已改变。");
        if (expected.HasValue && !prior!.Holders.Contains(owner))
            return TrainingFail<Revision>(CoreErrorCode.NotAuthorized, "当前模块未持有该补牌声明。");
        string signature = FamiliarTrainingStore.Key(spec);
        if (prior != null && !expected.HasValue && prior.Signature != signature)
            return TrainingFail<Revision>(CoreErrorCode.Conflict, "同名补牌规则已有其他声明。");
        var declaration = prior?.Signature == signature ? prior : new PaidHandDeclaration { Spec = spec, Signature = signature, Revision = ++paidHandRevision };
        if (prior != null && prior != declaration) declaration.Holders.UnionWith(prior.Holders);
        paidHandRules[key] = declaration;
        if (declaration.Holders.Add(owner)) owner.OnClose(() => RemovePaidHand(key, owner));
        return Result<Revision>.Success(new Revision(declaration.Revision));
    }

    private void RemovePaidHand((string, string) key, SessionAccess owner)
    {
        if (paidHandRules.TryGetValue(key, out var rule) && rule.Holders.Remove(owner) && rule.Holders.Count == 0) paidHandRules.Remove(key);
    }

    private sealed partial class TrainingApi : IFamiliarPaidHandApi
    {
        public Result<Revision> RegisterPaidHand(FamiliarPaidHandRule rule, Revision? expected = null) => service.RegisterPaidHand(owner, rule, expected);
        public Result<Unit> WithdrawPaidHand(string plan, string effectKind, Revision expected)
        {
            var permitted = owner.CheckControl();
            if (!permitted.IsSuccess) return permitted;
            if (!service.paidHandRules.TryGetValue((plan, effectKind), out var rule) || rule.Revision != expected.Value)
                return TrainingFail<Unit>(CoreErrorCode.StaleRevision, "原补牌声明已改变。");
            if (!rule.Holders.Contains(owner)) return TrainingFail<Unit>(CoreErrorCode.NotAuthorized, "当前模块未持有该声明。");
            service.RemovePaidHand((plan, effectKind), owner); return Trained();
        }
    }

    private void AttachPaidHands()
    {
        battleCards.NativeActionPaid += FreezePaidHand;
        battleCards.NativeActionCommitted += AdmitPaidHand;
        scopes.Released += ClosePaidHands;
        network.Ticked += SettlePaidHands;
    }
    private void DetachPaidHands()
    {
        battleCards.NativeActionPaid -= FreezePaidHand;
        battleCards.NativeActionCommitted -= AdmitPaidHand;
        scopes.Released -= ClosePaidHands; network.Ticked -= SettlePaidHands;
        paidHandRules.Clear(); paidHandClaims.Clear(); paidHandWork.Clear();
    }
    private void ClosePaidHands(ScopeRef scope)
    {
        paidHandWork.RemoveAll(w => w.Scope.Equals(scope)); paidHandClaims.RemoveWhere(k => k.Item1.Equals(scope));
    }
    private static bool HasToken(string? text, string token) =>
        text != null && text.Split(new[] { '|', ',', '，', ';', '；', ' ' }, StringSplitOptions.RemoveEmptyEntries).Contains(token, StringComparer.Ordinal);

    private void FreezePaidHand(ScopeRef scope, OwnerRef player, string play, string physical, string definition, int debit, IReadOnlyCollection<string> tags)
    {
        if (paidHandRules.Count == 0 || !host.LocalPlayer.Equals(player) || FightManager.Instance is not FightManager fight ||
            fight.IsFake || FightUI.IsReset || RoleTable.Instance is not RoleTable role || role.Id != player.Id ||
            FightPlayer.Instance?.Status is not IStatusManager body || battleCards.Source is not NativeCombatCards cards ||
            cards.OriginalPhysicalCard(physical) is not DataConfig data || data.data.GetValueOrDefault("Id", "") != definition) return;
        long round = benefits.ObservedPlayerRound(scope, player.Id, false);
        if (round <= 0) return;
        var room = network.CurrentMembership;
        foreach (var rule in paidHandRules.Values)
        {
            var spec = rule.Spec;
            var issuer = rule.Holders.FirstOrDefault(h => h.IsActive);
            if (issuer == null || paidHandClaims.Contains((scope, player.Id, round, spec.Plan, spec.EffectKind))) continue;
            bool marked = HasToken(data.Vars.GetValueOrDefault(issuer.Provider.Value + "RuntimeMarkers", ""), spec.Marker);
            bool temporary = int.TryParse(data.Vars.GetValueOrDefault("TotalExCost", ""), out int offset) && offset <= spec.MaximumCostOffset &&
                (HasToken(data.Vars.GetValueOrDefault("Tag", ""), spec.MatchTag) || HasToken(data.data.GetValueOrDefault("Tag", ""), spec.MatchTag));
            if (!marked && !temporary) continue;
            paidHandWork.Add(new PaidHandWork { Scope = scope, Role = role, Body = body, Fight = fight, Source = issuer,
                Rule = rule, Play = play, Physical = physical, Room = room.RoomId, Members = room.Generation, Round = round,
                Id = FamiliarTrainingStore.Key("familiar-hand", scope.InstanceId, player.Id, play, physical, rule.Signature) });
        }
    }
    private void AdmitPaidHand(ScopeRef scope, OwnerRef player, string play, string physical, string definition, int debit, IReadOnlyCollection<string> tags)
    {
        foreach (var work in paidHandWork.Where(w => w.Scope.Equals(scope) && w.Play == play && w.Physical == physical && w.Role.Id == player.Id)) work.Committed = true;
        SettlePaidHands();
    }

    private void SettlePaidHands()
    {
        if (settlingPaidHands || paidHandWork.Count == 0) return;
        settlingPaidHands = true;
        try
        {
            var waiting = new HashSet<(ScopeRef, string, long, string, string)>();
            foreach (var work in paidHandWork.ToArray())
            {
                var spec = work.Rule.Spec;
                var key = (work.Scope, work.Role.Id, work.Round, spec.Plan, spec.EffectKind);
                var room = network.CurrentMembership;
                if (!work.Source.IsActive)
                {
                    var remaining = work.Rule.Holders.FirstOrDefault(h => h.IsActive);
                    if (remaining != null) work.Source = remaining;
                }
                bool live = work.Source.IsActive && scopes.IsLive(work.Scope) && battleCards.Current.Equals(work.Scope) &&
                    host.HasLocalPlayer && host.LocalPlayer.Id == work.Role.Id && room.RoomId == work.Room && room.Generation == work.Members &&
                    ReferenceEquals(work.Role, RoleTable.Instance) && ReferenceEquals(work.Fight, FightManager.Instance) &&
                    ReferenceEquals(work.Body, FightPlayer.Instance?.Status) && !work.Fight.IsFake && !FightUI.IsReset &&
                    work.Fight.fightType is not (FightType.Win or FightType.Escape or FightType.Loss) &&
                    benefits.ObservedPlayerRound(work.Scope, work.Role.Id, false) == work.Round;
                if (!live && !work.Drawn) { End(work, "OriginalTurnEnded"); continue; }
                if (!work.Committed || !waiting.Add(key)) continue;
                try
                {
                    if (!work.Drawn)
                    {
                        if (paidHandClaims.Contains(key)) { End(work, "RoundClaimed"); continue; }
                        var selected = new TrainingApi(this, work.Source).GetRunEffects(work.Scope, spec.Plan);
                        if (!selected.IsSuccess) continue;
                        if (!selected.Value.Any(e => e.Kind == spec.EffectKind && e.Amount > 0)) { End(work, "NotSelected"); continue; }
                        paidHandClaims.Add(key); work.Drawn = true;
                        var game = Singleton<GameConfigManager>.Instance;
                        var pool = game.CardPackCheck(game.GetTable(DataType.Card).Getlines()).Where(row =>
                            int.TryParse(row.GetValueOrDefault("Rarity"), out int rarity) && rarity >= spec.MinimumRarity &&
                            rarity <= spec.MaximumRarity && !HasToken(row.GetValueOrDefault("Tag"), spec.ExcludedTag))
                            .Select(row => row.GetValueOrDefault("Id")).Where(id => !string.IsNullOrWhiteSpace(id) && id[0] != '*').ToArray();
                        if (pool.Length == 0) { End(work, "EmptyPool"); continue; }
                        work.Definition = pool[UnityEngine.Random.Range(0, pool.Length)];
                        work.Version = benefits.OpeningCardVersion(work.Definition);
                    }
                    var outcome = benefits.SettlePaidGeneratedCard(work.Scope, work.Id, work.Definition, work.Version, work.Source.Provider.Value,
                        spec, live);
                    if (outcome != null) End(work, outcome);
                }
                catch (Exception ex) { End(work, ex.GetBaseException().Message); }
            }
        }
        finally { settlingPaidHands = false; }
    }

    private void End(PaidHandWork work, string result)
    {
        paidHandWork.Remove(work);
        Diag.For(log, "familiar.paid-hand")?.Write(
            ("player", work.Role.Id), ("play", work.Play), ("physical", work.Physical),
            ("original", work.Id), ("round", work.Round), ("generated", work.Definition),
            ("result", result));
    }
}
