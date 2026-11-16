using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class ConversionCard
{
    public ConversionCard(long id, string definitionId, string instanceKey, int printedCost, int rarity, bool eternal)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        Id = id; DefinitionId = Require.Text(definitionId, nameof(definitionId)); InstanceKey = Require.Text(instanceKey, nameof(instanceKey));
        PrintedCost = printedCost; Rarity = rarity; Eternal = eternal;
    }
    public long Id { get; }
    public string DefinitionId { get; }
    public string InstanceKey { get; }
    public int PrintedCost { get; }
    public int Rarity { get; }
    public bool Eternal { get; }
}

/// <summary>Native careercard_9's selection and removal contract. Blessing programs execute separately.</summary>
public static class CardConversionRules
{
    public static int? BeginCooldown(bool hasDrawCards, int? cooldown) => hasDrawCards ? unchecked((cooldown ?? 0) + 2) : cooldown;
    public static int CancelCooldown(int current) => unchecked(current - 2);
    public static string Blessing(int printedCost, int rarity) => rarity <= 2
        ? printedCost <= 1 ? "blessing_43" : printedCost == 2 ? "blessing_44" : "blessing_45"
        : printedCost <= 1 ? "blessing_46" : printedCost == 2 ? "blessing_47" : "blessing_48";
    public static ConversionResult Resolve(SelectionPrompt prompt, long selected, IEnumerable<ConversionCard> cards,
        IEnumerable<long> permanent, IEnumerable<long> reserve, IEnumerable<long> draw, IEnumerable<long> discard,
        IEnumerable<long> hand, IEnumerable<long> waiting)
    {
        prompt.Resolve(prompt.Id, SelectionEndReason.Confirmed, new[] { selected });
        var lookup = cards.ToDictionary(x => x.Id);
        var source = lookup[selected];
        var deck = permanent.ToList(); var spare = reserve.ToList();
        bool Match(long id) => lookup[id].InstanceKey == source.InstanceKey || lookup[id].DefinitionId == source.InstanceKey;
        var removable = deck.Concat(spare).FirstOrDefault(Match);
        if (removable != 0 && !lookup[removable].Eternal) { deck.Remove(removable); spare.Remove(removable); }
        long[] Burn(IEnumerable<long> values, bool firstOnly)
        {
            var list = values.ToList();
            var affected = list.Where(id => lookup[id].InstanceKey == source.InstanceKey).ToArray();
            foreach (var id in firstOnly ? affected.Take(1) : affected) list.Remove(id);
            return list.ToArray();
        }
        return new ConversionResult(Blessing(source.PrintedCost, source.Rarity), deck, spare, Burn(draw, false),
            Burn(discard, false), Burn(hand, true), Burn(waiting, true));
    }
}

public sealed class ConversionResult
{
    internal ConversionResult(string blessing, IEnumerable<long> permanent, IEnumerable<long> reserve, IEnumerable<long> draw,
        IEnumerable<long> discard, IEnumerable<long> hand, IEnumerable<long> waiting)
    {
        Blessing = blessing; Permanent = Require.Freeze(permanent); Reserve = Require.Freeze(reserve);
        Draw = Require.Freeze(draw); Discard = Require.Freeze(discard); Hand = Require.Freeze(hand); Waiting = Require.Freeze(waiting);
    }
    public string Blessing { get; }
    public IReadOnlyList<long> Permanent { get; }
    public IReadOnlyList<long> Reserve { get; }
    public IReadOnlyList<long> Draw { get; }
    public IReadOnlyList<long> Discard { get; }
    public IReadOnlyList<long> Hand { get; }
    public IReadOnlyList<long> Waiting { get; }
    public IReadOnlyList<string> ProgramOrder => new[] { Blessing + "/OwnScript", Blessing + "/FightScript" };
}

/// <summary>careercard_3 / Calamity's captured increment, combat identity and cooldown projection.</summary>
public sealed class CalamityProjection
{
    public CalamityProjection(string originalCareer, string combatCareer, int doomPower, int strength, int perceive, int? capturedIncrement, int cooldown)
    { OriginalCareer = originalCareer; CombatCareer = combatCareer; DoomPower = doomPower; Strength = strength; Perceive = perceive; CapturedIncrement = capturedIncrement; Cooldown = cooldown; }
    public string OriginalCareer { get; }
    public string CombatCareer { get; }
    public int DoomPower { get; }
    public int Strength { get; }
    public int Perceive { get; }
    public int? CapturedIncrement { get; }
    public int Cooldown { get; }
    public CalamityProjection Enter() => new(OriginalCareer, "career_4", DoomPower,
        unchecked(Strength + (CapturedIncrement.HasValue ? 0 : DoomPower)), unchecked(Perceive + (CapturedIncrement.HasValue ? 0 : DoomPower)),
        CapturedIncrement ?? DoomPower, unchecked(Cooldown + 2));
    public CalamityProjection WithDoomPower(int value) => new(OriginalCareer, CombatCareer, value, Strength, Perceive, CapturedIncrement, Cooldown);
    public CalamityProjection Clear() => CapturedIncrement.HasValue
        ? new(OriginalCareer, "career_2", DoomPower, unchecked(Strength - CapturedIncrement.Value), unchecked(Perceive - CapturedIncrement.Value), null, Cooldown)
        : this;
}

/// <summary>Idol popularity is adventure state; the spend counter belongs to this skill instance.</summary>
public sealed class PopularityProjection
{
    public PopularityProjection(int popularity, int uses, bool firstRoundPending)
    { Popularity = popularity; Uses = uses; FirstRoundPending = firstRoundPending; }
    public int Popularity { get; }
    public int Uses { get; }
    public bool FirstRoundPending { get; }
    public int NextCost => unchecked(4 + Uses);
    public bool TrySpend(out PopularityProjection next)
    {
        if (Popularity < NextCost) { next = this; return false; }
        next = new PopularityProjection(unchecked(Popularity - NextCost), unchecked(Uses + 1), FirstRoundPending); return true;
    }
    public PopularityProjection CancelSelection() => this;
    public PopularityProjection BeginBattle() => new(unchecked(Popularity + 8), 0, true);
    public PopularityProjection StartRound() => new(FirstRoundPending ? Popularity : unchecked(Popularity + 2), Uses, false);
}
