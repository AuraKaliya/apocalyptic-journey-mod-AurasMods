using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.Combat.Careers;

/// <summary>One native extraordinary blessing earned by a player when an adventure attribute reaches its minimum.</summary>
public sealed class OriginMilestone
{
    public string Attribute { get; }
    public int Minimum { get; }
    public string Blessing { get; }

    public OriginMilestone(string attribute, int minimum, string blessing)
    {
        Attribute = attribute;
        Minimum = minimum;
        Blessing = blessing;
    }
}

public sealed partial class CareerRule
{
    public IReadOnlyList<OriginMilestone> Milestones { get; private set; } = Array.Empty<OriginMilestone>();

    /// <summary>These rules apply to each native role independently of its chosen career. The blessings must belong to this equipment declaration.</summary>
    public CareerRule WithOriginMilestones(params OriginMilestone[] milestones)
    {
        var result = (CareerRule)MemberwiseClone();
        result.Milestones = Array.AsReadOnly(milestones.ToArray());
        return result;
    }
}

/// <summary>The original player's equipment, completed die roll and temporary physical cards in the current native callback.</summary>
public interface IOriginBlessingTurn : ICareerWorldTurn
{
    bool HasActiveMilestone(string blessing);
    /// <summary>Freeze the original opening's eligible physical blessing. If its host receipt arrives later, execute the named step once in the same battle.</summary>
    void AtMilestoneOpening(string blessing, string step, Action<IOriginBlessingTurn> apply);
    int RolledValue { get; }
    int RolledBonus { get; }
    void SetRoll(int value, int bonus);
    void GiveEnchantedCard(string card, string enchantment, params string[] tags);
    void RestoreVictoryHealth();
}
