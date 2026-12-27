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

namespace Aura.Content.Tests;

internal static partial class MorningFlowChecks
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
        var partial = new Turn(respond) { RejectCap = true };
        partial.Seed(Pouch, 8, 9);
        partial.Guide(OldGuide);
        partial.Send(CareerMoment.Skill, Prayer);
        partial.FinishChoice("copy-a");
        Require(partial.SkillResult == CareerEffectState.Failed && partial.Grants.SequenceEqual(new[] { OldGuide }) &&
            partial.Cooldown(Prayer) == 2 && partial.BuffCap(Pouch) == 9, "partial pouch failure confirmed a skill or removed prior benefits");
        EmptyGuidance(respond);
        OrderedGuidance(respond);
        SeatCopyCosts();
        BlackStoneAndClock(respond);
        IndependentHolder(respond);
        ReplayChecks(role,respond);
        StarlightFromOtherSources(respond);
        RelicPouchFollowsOriginalCareer(respond);
        PaymentAndRefund(role,respond);
        CardGrantChecks(role,respond);
    }

    private static void WhiteStone(Action<ICareerTurn> respond)
    {
        var t = new Turn(respond){GuideInfo=new CareerCardDefinition(NewGuide,"引路星光",1,Array.Empty<string>(),Array.Empty<string>(),true)};
        t.Seed(Pouch, 4, 7);
        t.Seed(Light, 2, 30);
        t.Seed(Clock, 5, 12);
        t.Seed(Bless, 1, 99);
        t.AppliedPrices = new[] { new CostModifierSpec("Morning.Pay.Bless", CostLifetime.Battle, CostTarget.Debit) };
        t.Guide(OldGuide);
        t.Send(CareerMoment.ActionStarted);
        Require(t.Buff(Bless) == 1 && t.Rolls.Count == 0, "starting the action consumed its discount or a stone");
        t.Send(CareerMoment.PaymentConfirmed);
        Require(t.Buff(Bless) == 0 && t.Rolls.Count == 0, "the accepted payment must consume the discount before the draw");
        t.Send(CareerMoment.BeforeCardEffects);
        Require(t.Rolls.Count == 0, "the blocking prelude cannot trigger an independent draw");
        t.Send(CareerMoment.CardUseAccepted);
        Require(t.Rolls.Count == 1 && t.Rolls[0].Select(c => (c.Id, c.Weight)).SequenceEqual(new[] { ("black", 4u), ("white", 1u) }),
            "white draw did not use 4 black and 1 white");
        t.InOrder(Light + "=6", Pouch + "=7", "give/" + OldGuide, "choose");
        Require(t.Pending && t.ReadText("指引牌") == OldGuide && t.Grants.Count==2 && t.Grants[0].Contains("stellar_overture_") && t.Grants[1]==OldGuide &&
            t.Buff(Clock) == 5, "white must grant the old card, leave the clock alone and await the choice");
        t.FinishChoice("copy-b");
        Require(!t.Pending && t.ReadText("指引牌") == NewGuide && t.ReadText("指引原件") == "copy-b" &&
            t.ReadText("指引牌名") == "引路星光", "the selected same-name physical card or its translated label was lost");
    }

    private static void PrayerReduction(Action<ICareerTurn> respond, string oldGuide, int black, int after)
    {
        var t = new Turn(respond);
        t.Seed(Pouch, black, 9);
        t.Seed(Clock, 3, 12);
        t.Guide(oldGuide);
        string expectedGrant = oldGuide.Length == 0 ? Score : oldGuide;
        t.Send(CareerMoment.Skill, Prayer);
        t.Send(CareerMoment.Skill, Prayer);
        Require(t.SkillEffects==1&&t.SkillResult==null&&t.Pending && t.Grants.SequenceEqual(new[] { expectedGrant }) && t.Rolls.Count == 0 &&
            t.BuffCap(Pouch) == 9 && t.Buff(Pouch) == black, "prayer refilled or reduced the pouch before the pending choice");
        t.FinishChoice("copy-a");
        t.InOrder("give/" + expectedGrant, "choose", "guide/" + NewGuide, "cap/" + Pouch + "=7");
        Require(t.SkillResult==CareerEffectState.Completed&&t.BuffCap(Pouch) == 7 && t.Buff(Pouch) == after && t.Buff(Clock) == 3 &&
            t.Buff(Light) == 0 && t.Cooldown(Prayer) == 2 && t.CooldownWrites == 1, "incorrect prayer clipping or duplicate cooldown");
    }

    private static void EmptyGuidance(Action<ICareerTurn> respond)
    {
        var t = new Turn(respond);
        t.Seed(Pouch, 4, 9);
        t.Guide(OldGuide);
        t.WriteText("指引原件", "previous-copy");
        t.WriteText("指引牌名", "previous-name");
        t.Piles.Clear();
        t.Send(CareerMoment.Skill, Prayer);
        Require(t.SkillResult==CareerEffectState.Completed&&!t.Pending && t.Grants.SequenceEqual(new[] { OldGuide }) && t.ReadText("指引牌") == "" &&
            t.ReadText("指引原件") == "" && t.ReadText("指引牌名") == "" && t.Notices.Contains("响应星空的指引"),
            "a confirmed empty pool must write an empty guide after granting the old one");
        t.Piles.Add(t.Card("new-copy", NewGuide));
        t.Send(CareerMoment.CardUseAccepted);
        Require(t.Grants.SequenceEqual(new[] { OldGuide, Score }) && t.ReadText("指引牌") == "" && t.Pending,
            "an empty *old* guide must grant the score and wait for a fresh choice");
        t.FinishChoice("new-copy");
        Require(t.ReadText("指引牌") == NewGuide && t.ReadText("指引原件") == "new-copy", "fresh guidance was not committed");
        Require(t.ReadText("指引牌名").Length>0 && t.ReadText("指引牌名")!=NewGuide,
            "a missing guidance label exposed the stored definition");
    }

    private static void BlackStoneAndClock(Action<ICareerTurn> respond)
    {
        var t = new Turn(respond) { Stone = "black" };
        t.Seed(Pouch, 1, 9);
        t.Seed(Clock, 1, 12);
        t.Send(CareerMoment.BuffApplied, Clock);
        t.Send(CareerMoment.CardUseAccepted);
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
        t.Send(CareerMoment.CardUseAccepted);
        Require(t.Buff(Pouch) == 0 && t.HasBuff(Pouch) && t.Buff(Clock) == 1 && t.Buff(Light) == 1, "standalone black stone ticked the clock");
        t.Stone = "white";
        t.Send(CareerMoment.CardUseAccepted);
        Require(t.Rolls.Last().Select(c => (c.Id, c.Weight)).SequenceEqual(new[] { ("white", 1u) }) &&
            t.Buff(Pouch) == 9 && t.Buff(Light) == 1 && t.Grants.Count == 0 && !t.Pending, "last white stone or independent holder ran Natural Morning");
        t.Send(CareerMoment.RoundStarted);
        Require(t.Buff(Clock) == 11 && t.Buff(Light) == 12 && t.Grants.Count == 0, "owner round failed to reset the standalone clock exactly once");
        t.SetBuffLevel(Clock, 0, true);
        t.Send(CareerMoment.BuffChanged, Clock);
        Require(t.Buff(Clock) == 10 && t.BuffCap(Clock) == 10 && t.Buff(Light) == 22, "external zero settled the wrong level or repeated");
    }

    private static void RelicPouchFollowsOriginalCareer(Action<ICareerTurn> respond)
    {
        const string relic="Terrias_terrias_relic_star_stone_pouch";
        foreach(bool original in new[]{false,true})
        {
            var t=new Turn(respond){HasCareer=original};
            t.Seed(relic,1,9);t.Send(CareerMoment.BuffApplied,relic);
            t.SetBattleValue("RelicBlack",0);t.SetBuffLevel(relic,0,true);
            t.HasCareer=!original;
            t.Send(CareerMoment.ActionResolved);
            Require(t.HasBuff(relic)==original&&t.Buff(relic)==(original?9:0),"the last stone used the career after a form change");
        }
    }

    private static void PaymentAndRefund(Type role,Action<ICareerTurn> respond)
    {
        const string resonance="Terrias_terrias_resonance",overture="Terrias_terrias_stellar_overture_start";
        var price=(Func<CareerPriceQuery,IReadOnlyList<CostModifierSpec>>)role.GetMethod("Price",BindingFlags.Static|BindingFlags.NonPublic)!
            .CreateDelegate(typeof(Func<CareerPriceQuery,IReadOnlyList<CostModifierSpec>>));
        var quoteConstructor=typeof(CardCostQuote).GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic).Single();
        foreach(var (card,due,echo,stars,debit,spent) in new[]{
            ("card",0,2,0,0,0),("card",1,2,0,0,1),("card",4,2,0,2,2),("card",3,2,1,2,0),(overture,1,2,1,0,1),(overture,2,0,0,2,0)})
        {
            var t=new Turn(respond){CardTags=new[]{"启明星"},Debit=debit};
            t.Seed(resonance,echo,9);
            t.Seed(Bless,stars,9);
            var quote=(CardCostQuote)quoteConstructor.Invoke(new object?[]{t.Battle,t.Player,"original","play-1",new Revision(1),
                6,6,due,due,10,Array.Empty<CardCostContribution>(),Array.Empty<string>()});
            var prices=price(new CareerPriceQuery(card,t.CardTags,quote,new Dictionary<string,int>{{resonance,echo},{Bless,stars}}));
            Require((prices.SingleOrDefault(x=>x.Target==CostTarget.Debit)?.Fixed??due)==debit,"incorrect post-modification payment");
            t.AppliedPrices=prices;
            t.Send(CareerMoment.PaymentConfirmed,card);
            int afterPayment=t.Buff(Bless);
            Require(t.Buff(resonance)==echo-spent&&afterPayment==stars-(card!="card"||stars==0?0:1),"payment used the wrong resource");
            // The random overture from a consumed blessing is independent of the seal refund.
            t.Send(CareerMoment.CardUseAccepted,card);
            int bonus=stars>afterPayment?1:0;
            Require(t.Grants.Count==bonus&&t.Buff(Bless)==afterPayment+debit,"accepted-use rewards depended on the original target");
            t.Send(CareerMoment.ActionResolved,card);
            Require(t.Grants.Count==bonus,"action return duplicated the overture");
            Require(t.Buff(Bless)==afterPayment+debit,"seal did not refund the original actual debit");
        }
    }

    private static void StarlightFromOtherSources(Action<ICareerTurn> respond)
    {
        foreach (var (before, amount, remainder, blessings, cards) in new[] {
            (9, 1, 10, 1, 0), (29, 2, 1, 1, 1), (26, 38, 4, 4, 2), (0, 30, 0, 3, 1), (5, 30, 5, 3, 1) })
        {
            var holder = new Turn(respond) { HasCareer = false };
            if (before > 0) holder.Seed(Light, before, 30);
            holder.AddBuff(Light, amount);
            Require(holder.Buff(Light) == remainder && holder.Buff(Bless) == blessings &&
                holder.Grants.Count == cards && holder.Grants.All(id => id == "Terrias_terrias_stellar_overture_close"),
                $"non-career holder gained {amount} at {before}, expected {remainder}/{blessings}/{cards}");
        }
    }

    private static void Require(bool test, string message)
    {
        if (!test) throw new InvalidOperationException("Morning flow: " + message);
    }

    private partial class Turn : ICareerGuidanceTurn, ICareerSkillEffectTurn, ICardSelectionTurn, ICareerBuffLimits, ICareerStackGainTurn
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
        internal int WritesTo(string id) => history.Count(entry => entry.StartsWith(id+"=",StringComparison.Ordinal));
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
        public IReadOnlyCollection<string> CardTags { get; set; } = Array.Empty<string>();
        public int Debit { get; set; }
        public IReadOnlyList<CostModifierSpec> AppliedPrices { get; set; } = Array.Empty<CostModifierSpec>();
        public int Buff(string definition, CareerTargets targets = CareerTargets.Self) => buffs.TryGetValue(definition, out var b) ? b.Level : 0;
        public bool HasBuff(string definition) => buffs.ContainsKey(definition);
        public int BuffCap(string definition) => buffs.TryGetValue(definition, out var b) ? b.Cap : 0;
        public CareerStackGain? StackGain { get; private set; }
        public bool WasGrantedBy(ICareerTurn turn) => ReferenceEquals(this, turn);
        public void AddBuff(string definition, int amount, CareerTargets targets = CareerTargets.Self)
        {
            if (definition != Light || amount <= 0) { SetBuffLevel(definition, Buff(definition) + amount); return; }
            var previous = StackGain;
            StackGain = new CareerStackGain(Buff(definition), amount, 30);
            try { SetBuffLevel(definition, StackGain.Remainder); Send(CareerMoment.StackGained, definition); }
            finally { StackGain = previous; }
        }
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
        internal bool RejectCap;
        public int ReduceBuffCap(string definition, int amount, int minimum = 1)
        {
            if (RejectCap) throw new InvalidOperationException("cap rejected");
            if (!HasBuff(definition)) return 0;
            int cap = Math.Min(BuffCap(definition), Math.Max(minimum, BuffCap(definition) - amount));
            SetBuffCap(definition, cap);
            history.Add("cap/" + definition + "=" + cap);
            if (Buff(definition) > cap) SetBuffLevel(definition, cap, true);
            return cap;
        }
        public virtual string DrawRandom(string pool, IReadOnlyList<RandomCandidate> candidates)
        {
            if(pool=="Overture")return candidates.First(c=>c.Weight>0).Id;
            Require((pool == "CareerStone" || pool == "RelicStone") && candidates.Any(c => c.Id == Stone && c.Weight > 0), "unexpected draw or impossible result");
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
        internal CareerCardDefinition? GuideInfo;
        public virtual CareerCardDefinition? CardInfo(string definition) => GuideInfo?.Id==definition?GuideInfo:null;
        public void Notice(string message) => Notices.Add(message);
        public int Cooldown(string skill) => cooldown;
        public void SetCooldown(string skill, int turns) { cooldown = turns; CooldownWrites++; }
        public bool IsChoosing(string channel) => finish != null;
        public virtual void ChooseCards(CardSelectionRequest request, Func<CombatCardView, bool> eligible, Action<ICareerBoardTurn, CardSelectionResult> complete,
            bool requireOriginalTarget = false, Func<IReadOnlyList<CombatCardView>, IEnumerable<string>>? automatic = null)
        {
            Require(!Pending && request.SelectFirstShownOnCancel, "guidance must request the displayed first card on close");
            Require(request.CompleteAtLimit && request.Minimum==1 && request.Maximum==1 && request.RefreshPool && request.WaitForPool &&
                request.LocalizedTitle?.Chinese==request.Title && request.LocalizedCancel?.Chinese==request.CancelLabel &&
                request.Instruction?.Chinese.Contains("费用固定为 1")==true &&
                request.Instruction.English.Contains("Burnout") && request.Instruction.Japanese.Contains("虚無"),
                "Opening and replacement choices need the same copy rule and an explicit first-card fallback");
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
        public virtual int Health => throw new NotSupportedException();
        public virtual int MaxHealth => 100;
        public bool SettledOnEnemy => throw new NotSupportedException();
        public int SettledBuffDelta => throw new NotSupportedException();
        public CareerBuffPolarity SettledPolarity => throw new NotSupportedException();
        public void TriggerBuff(string definition, string nativeEvent, CareerTargets targets) => throw new NotSupportedException();
        public void Heal(int amount) => throw new NotSupportedException();
        public virtual void ChangeHealth(int amount) => throw new NotSupportedException();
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
        public virtual IReadOnlyList<CombatCardView> Cards() => throw new NotSupportedException();
        public virtual IReadOnlyList<CareerCardDefinition> Definitions(string? tag) => throw new NotSupportedException();
        public void Give(string definition, CardZone zone, string? tag) => Grants.Add(definition);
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
        public virtual void SetUsable(bool usable) => throw new NotSupportedException();
        public void SetDamageDisplay(int amount) => throw new NotSupportedException();
        public void GrantRandomPositiveBuff(int count) => throw new NotSupportedException();
        public void SetBuffBonus(string counter, int cost, int add, IReadOnlyList<string> excluded) => throw new NotSupportedException();
    }
}
