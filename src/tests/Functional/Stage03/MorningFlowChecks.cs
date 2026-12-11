using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Stage03.Tests;

internal static class MorningFlowChecks
{
    private const string Pouch = "Terrias_terrias_star_stone_pouch", Clock = "Terrias_terrias_miracle_clock";
    private const string Light = "Terrias_terrias_starlight", Bless = "Terrias_terrias_star_blessing";
    private const string Prayer = "Terrias_loneer_loneer_morning_star_prayer", Score = "Terrias_terrias_witch_star_score";
    private const string OldGuide = "old-guide", NewGuide = "next-guide";

    internal static void Run(Type role)
    {
        // The package is loaded in either product order. These scenarios do not use module services.
        var callback = role.GetMethod("Callback", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var respond = (Action<ICareerTurn>)callback.CreateDelegate(typeof(Action<ICareerTurn>),
            FormatterServices.GetUninitializedObject(role));
        WhiteStone(respond);
        PrayerReduction(respond, OldGuide, 8, 7);
        PrayerReduction(respond, "", 4, 4);
        EmptyGuidance(respond);
        BlackStoneAndClock(respond);
        IndependentHolder(respond);
    }

    private static void WhiteStone(Action<ICareerTurn> respond)
    {
        var t = new Turn(respond);
        t.Seed(Pouch, 4, 7);
        t.Seed(Light, 2, 30);
        t.Seed(Clock, 5, 12);
        t.Seed(Bless, 1, 99);
        t.AppliedPrices = new[] { new CostModifierSpec("Morning.Pay.Bless", CostLifetime.Battle, CostTarget.Debit) };
        t.WriteText("指引牌", OldGuide);
        t.Send(CareerMoment.ActionStarted);
        Require(t.Buff(Bless) == 1 && t.Rolls.Count == 0, "starting the action consumed its discount or a stone");
        t.Send(CareerMoment.PaymentConfirmed);
        Require(t.Buff(Bless) == 0 && t.Rolls.Count == 0, "the accepted payment must consume the discount before the draw");
        t.Send(CareerMoment.BeforeCardEffects);
        Require(t.Rolls.Count == 1 && t.Rolls[0].Select(c => (c.Id, c.Weight)).SequenceEqual(new[] { ("black", 4u), ("white", 1u) }),
            "white draw did not use 4 black and 1 white");
        t.InOrder(Light + "=6", Pouch + "=7", "give/" + OldGuide, "choose");
        Require(t.Pending && t.ReadText("指引牌") == OldGuide && t.Grants.SequenceEqual(new[] { OldGuide }) &&
            t.Buff(Clock) == 5, "white must grant the old card, leave the clock alone and await the choice");
        t.FinishChoice("copy-b");
        Require(!t.Pending && t.ReadText("指引牌") == NewGuide && t.ReadText("指引原件") == "copy-b" &&
            t.ReadText("指引牌名") == NewGuide, "the selected same-name physical card was lost");
    }

    private static void PrayerReduction(Action<ICareerTurn> respond, string oldGuide, int black, int after)
    {
        var t = new Turn(respond);
        t.Seed(Pouch, black, 9);
        t.Seed(Clock, 3, 12);
        t.WriteText("指引牌", oldGuide);
        string expectedGrant = oldGuide.Length == 0 ? Score : oldGuide;
        t.Send(CareerMoment.Skill, Prayer);
        t.Send(CareerMoment.Skill, Prayer);
        Require(t.Pending && t.Grants.SequenceEqual(new[] { expectedGrant }) && t.Rolls.Count == 0 &&
            t.BuffCap(Pouch) == 9 && t.Buff(Pouch) == black, "prayer refilled or reduced the pouch before the pending choice");
        t.FinishChoice("copy-a");
        t.InOrder("give/" + expectedGrant, "choose", "guide/" + NewGuide, "cap/" + Pouch + "=7");
        Require(t.BuffCap(Pouch) == 7 && t.Buff(Pouch) == after && t.Buff(Clock) == 3 &&
            t.Buff(Light) == 0 && t.Cooldown(Prayer) == 2 && t.CooldownWrites == 1, "incorrect prayer clipping or duplicate cooldown");
    }

    private static void EmptyGuidance(Action<ICareerTurn> respond)
    {
        var t = new Turn(respond);
        t.Seed(Pouch, 4, 9);
        t.WriteText("指引牌", OldGuide);
        t.WriteText("指引原件", "previous-copy");
        t.WriteText("指引牌名", "previous-name");
        t.Piles.Clear();
        t.Send(CareerMoment.Skill, Prayer);
        Require(!t.Pending && t.Grants.SequenceEqual(new[] { OldGuide }) && t.ReadText("指引牌") == "" &&
            t.ReadText("指引原件") == "" && t.ReadText("指引牌名") == "" && t.Notices.Contains("响应星空的指引"),
            "a confirmed empty pool must write an empty guide after granting the old one");
        t.Piles.Add(t.Card("new-copy", NewGuide));
        t.Send(CareerMoment.BeforeCardEffects);
        Require(t.Grants.SequenceEqual(new[] { OldGuide, Score }) && t.ReadText("指引牌") == "" && t.Pending,
            "an empty *old* guide must grant the score and wait for a fresh choice");
        t.FinishChoice("new-copy");
        Require(t.ReadText("指引牌") == NewGuide && t.ReadText("指引原件") == "new-copy", "fresh guidance was not committed");
    }

    private static void BlackStoneAndClock(Action<ICareerTurn> respond)
    {
        var t = new Turn(respond) { Stone = "black" };
        t.Seed(Pouch, 1, 9);
        t.Seed(Clock, 1, 12);
        t.Send(CareerMoment.BuffApplied, Clock);
        t.Send(CareerMoment.BeforeCardEffects);
        t.Send(CareerMoment.BuffChanged, Clock);
        t.Send(CareerMoment.ActionResolved);
        t.InOrder(Pouch + "=0", Light + "=1", Clock + "=0", "cap/" + Clock + "=11", Clock + "=11", Light + "=12");
        Require(t.HasBuff(Pouch) && t.Buff(Pouch) == 0 && t.Buff(Clock) == 11 && t.BuffCap(Clock) == 11 &&
            t.Buff(Light) == 12 && t.Rolls.Count == 1 && t.Grants.Count == 0 && !t.Pending,
            "black and a synchronous clock reset must grant 1 + 11 exactly once");
    }

    private static void IndependentHolder(Action<ICareerTurn> respond)
    {
        var t = new Turn(respond) { HasCareer = false, Stone = "black" };
        t.Seed(Pouch, 1, 9);
        t.Seed(Clock, 1, 12);
        t.Send(CareerMoment.BuffApplied, Clock);
        t.Send(CareerMoment.BeforeCardEffects);
        Require(t.Buff(Pouch) == 0 && t.HasBuff(Pouch) && t.Buff(Clock) == 1 && t.Buff(Light) == 1, "standalone black stone ticked the clock");
        t.Stone = "white";
        t.Send(CareerMoment.BeforeCardEffects);
        Require(t.Rolls.Last().Select(c => (c.Id, c.Weight)).SequenceEqual(new[] { ("white", 1u) }) &&
            t.Buff(Pouch) == 9 && t.Buff(Light) == 1 && t.Grants.Count == 0 && !t.Pending, "last white stone or independent holder ran Natural Morning");
        t.Send(CareerMoment.RoundStarted);
        Require(t.Buff(Clock) == 11 && t.Buff(Light) == 12 && t.Grants.Count == 0, "owner round failed to reset the standalone clock exactly once");
        t.SetBuffLevel(Clock, 0, true);
        t.Send(CareerMoment.BuffChanged, Clock);
        Require(t.Buff(Clock) == 10 && t.BuffCap(Clock) == 10 && t.Buff(Light) == 22, "external zero settled the wrong level or repeated");
    }

    private static void Require(bool test, string message)
    {
        if (!test) throw new InvalidOperationException("Morning flow: " + message);
    }

    private sealed class Turn : ICareerBoardTurn, ICardSelectionTurn, ICareerBuffLimits
    {
        private readonly Action<ICareerTurn> respond;
        private readonly Dictionary<string, (int Level, int Cap)> buffs = new();
        private readonly Dictionary<string, string> text = new();
        private readonly Dictionary<string, int> values = new();
        private readonly List<string> history = new();
        private Action<ICareerBoardTurn, CardSelectionResult>? finish;
        private CombatCardView[] shown = Array.Empty<CombatCardView>();
        private int cooldown;
        internal readonly List<CombatCardView> Piles = new();
        internal readonly List<IReadOnlyList<RandomCandidate>> Rolls = new();
        internal readonly List<string> Grants = new(), Notices = new();
        internal int CooldownWrites;
        internal string Stone = "white";
        internal bool Pending => finish != null;
        internal Turn(Action<ICareerTurn> respond)
        {
            this.respond = respond;
            Piles.Add(Card("copy-a", NewGuide));
            Piles.Add(Card("copy-b", NewGuide));
        }
        internal CombatCardView Card(string instance, string id) => new(instance, id, Player, CardZone.Discard, Piles.Count);
        internal void Seed(string id, int value, int cap) => buffs[id] = (value, cap);
        internal void Send(CareerMoment moment, string definition = "original-card")
        {
            var original = (Moment, Definition);
            (Moment, Definition) = (moment, definition);
            try { respond(this); }
            finally { (Moment, Definition) = original; }
        }
        internal void InOrder(params string[] expected)
        {
            int at = 0;
            foreach (string item in expected)
            {
                int found = history.IndexOf(item, at);
                Require(found >= 0, $"expected {item} after event {at}, observed {string.Join(", ", history)}");
                at = found + 1;
            }
        }
        public CareerMoment Moment { get; private set; }
        public string Definition { get; private set; } = "";
        public bool HasCareer { get; set; } = true;
        public OwnerRef Player { get; } = new(OwnerKind.Player, "holder");
        public ScopeRef Battle => new(ScopeKind.Battle, "morning-flow", 1, Player);
        public string? PlayId => "play-1";
        public IReadOnlyCollection<string> CardTags => Array.Empty<string>();
        public int Debit => 0;
        public IReadOnlyList<CostModifierSpec> AppliedPrices { get; set; } = Array.Empty<CostModifierSpec>();
        public int Buff(string definition, CareerTargets targets = CareerTargets.Self) => buffs.TryGetValue(definition, out var b) ? b.Level : 0;
        public bool HasBuff(string definition) => buffs.ContainsKey(definition);
        public int BuffCap(string definition) => buffs.TryGetValue(definition, out var b) ? b.Cap : 0;
        public void AddBuff(string definition, int amount, CareerTargets targets = CareerTargets.Self) =>
            SetBuffLevel(definition, Buff(definition) + amount);
        public void RemoveBuff(string definition, CareerTargets targets = CareerTargets.Self) => buffs.Remove(definition);
        public void SetBuffLevel(string definition, int level, bool keepZero = false)
        {
            int before = Buff(definition);
            int cap = HasBuff(definition) ? BuffCap(definition) : 99;
            int actual = Math.Clamp(level, 0, cap);
            if (actual == 0 && !keepZero) buffs.Remove(definition);
            else buffs[definition] = (actual, cap);
            if (actual == before) return;
            history.Add(definition + "=" + actual);
            if (definition == Clock) Send(CareerMoment.BuffChanged, Clock);
        }
        public void SetBuffCap(string definition, int maximum) { if (HasBuff(definition)) buffs[definition] = (Buff(definition), maximum); }
        public int ReduceBuffCap(string definition, int amount, int minimum = 1)
        {
            if (!HasBuff(definition)) return 0;
            int cap = Math.Min(BuffCap(definition), Math.Max(minimum, BuffCap(definition) - amount));
            SetBuffCap(definition, cap);
            history.Add("cap/" + definition + "=" + cap);
            if (Buff(definition) > cap) SetBuffLevel(definition, cap, true);
            return cap;
        }
        public string DrawRandom(string pool, IReadOnlyList<RandomCandidate> candidates)
        {
            Require(pool == "CareerStone" && candidates.Any(c => c.Id == Stone && c.Weight > 0), "unexpected draw or impossible result");
            Rolls.Add(candidates.ToArray());
            return Stone;
        }
        public int ReadBattleValue(string key) => values.TryGetValue(key, out int value) ? value : 0;
        public void SetBattleValue(string key, int value) => values[key] = value;
        public string ReadText(string key) => text.TryGetValue(key, out var value) ? value : "";
        public void WriteText(string key, string value)
        {
            text[key] = value;
            if (key == "指引牌") history.Add("guide/" + value);
        }
        public void GivePrepared(string definition, IReadOnlyList<string> tags, int? fixedBattleCost = null)
        {
            Grants.Add(definition);
            history.Add("give/" + definition);
        }
        public CareerCardDefinition? CardInfo(string definition) => null;
        public void Notice(string message) => Notices.Add(message);
        public int Cooldown(string skill) => cooldown;
        public void SetCooldown(string skill, int turns) { cooldown = turns; CooldownWrites++; }
        public bool IsChoosing(string channel) => finish != null;
        public void ChooseCards(CardSelectionRequest request, Func<CombatCardView, bool> eligible, Action<ICareerBoardTurn, CardSelectionResult> complete,
            bool requireOriginalTarget = false, Func<IReadOnlyList<CombatCardView>, IEnumerable<string>>? automatic = null)
        {
            Require(!Pending && request.SelectFirstShownOnCancel, "guidance must request the displayed first card on close");
            history.Add("choose");
            shown = Piles.Where(eligible).ToArray();
            finish = complete;
            if (shown.Length == 0) FinishChoice(null);
        }
        internal void FinishChoice(string? instance)
        {
            var complete = finish ?? throw new InvalidOperationException("No pending choice");
            var selected = instance == null ? Array.Empty<CombatCardView>() : new[] { shown.Single(c => c.InstanceId == instance) };
            var result = (CardSelectionResult)Activator.CreateInstance(typeof(CardSelectionResult), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { false, selected, shown, shown }, null)!;
            finish = null;
            complete(this, result);
        }
        public bool OwnsRelic(string id) => false;
        public bool OwnsBlessing(string id) => false;

        // Calls outside the simulated operations fail so an unexpected gameplay side effect cannot be hidden.
        public int Health => throw new NotSupportedException();
        public int MaxHealth => throw new NotSupportedException();
        public bool SettledOnEnemy => throw new NotSupportedException();
        public int SettledBuffDelta => throw new NotSupportedException();
        public CareerBuffPolarity SettledPolarity => throw new NotSupportedException();
        public void TriggerBuff(string definition, string nativeEvent, CareerTargets targets) => throw new NotSupportedException();
        public void Heal(int amount) => throw new NotSupportedException();
        public void ChangeHealth(int amount) => throw new NotSupportedException();
        public void ChangeMaxHealth(int amount) => throw new NotSupportedException();
        public void ChangeDamagePercent(int delta) => throw new NotSupportedException();
        public void Damage(int amount, CareerTargets targets, string type) => throw new NotSupportedException();
        public void GainShield(int amount) => throw new NotSupportedException();
        public void Draw(int count) => throw new NotSupportedException();
        public void ChangeEnergy(int amount) => throw new NotSupportedException();
        public void GrantCard(string definition, bool applyPartyTags) => throw new NotSupportedException();
        public Result<Unit> MarkPartyHands(Action<ICareerTurn> committed) => throw new NotSupportedException();
        public int ReadAdventureValue(string key) => throw new NotSupportedException();
        public void SetAdventureValue(string key, int value) => throw new NotSupportedException();
        public IReadOnlyList<string> NegativeBuffs() => throw new NotSupportedException();
        public IReadOnlyList<CombatCardView> Cards() => throw new NotSupportedException();
        public IReadOnlyList<CareerCardDefinition> Definitions(string? tag) => throw new NotSupportedException();
        public void Give(string definition, CardZone zone, string? tag) => throw new NotSupportedException();
        public bool Burn(string instance) => throw new NotSupportedException();
        public void MarkCard(string instance, string tag) => throw new NotSupportedException();
        public void DrawMarked(int count, string tag, Action<ICareerBoardTurn> settled) => throw new NotSupportedException();
        public CardCostQuote GetPrice(string instance) => throw new NotSupportedException();
        public void ModifyCost(CostModifierSpec spec) => throw new NotSupportedException();
        public void ForgetCost(string localId) => throw new NotSupportedException();
        public void SetPricing(Func<CareerPriceQuery, IReadOnlyList<CostModifierSpec>> evaluate) => throw new NotSupportedException();
        public void Choose(string title, IReadOnlyList<ChoiceOption> options, bool canCancel, Action<ICareerBoardTurn, string?> finish, bool requireOriginalTarget) => throw new NotSupportedException();
        public int BuffKinds(CareerTargets targets, CareerBuffPolarity polarity) => throw new NotSupportedException();
        public void AdjustBuffs(CareerTargets targets, CareerBuffPolarity polarity, int add, bool doubleCurrent) => throw new NotSupportedException();
        public void DoubleShields(CareerTargets targets) => throw new NotSupportedException();
        public bool GiveBlessing(string id) => throw new NotSupportedException();
        public void SetUsable(bool usable) => throw new NotSupportedException();
        public void SetDamageDisplay(int amount) => throw new NotSupportedException();
        public void GrantRandomPositiveBuff(int count) => throw new NotSupportedException();
        public void SetBuffBonus(string counter, int cost, int add, IReadOnlyList<string> excluded) => throw new NotSupportedException();
    }
}
