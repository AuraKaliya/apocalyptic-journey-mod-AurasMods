using System;
using Aura.Core.Api.Combat.Cards;

namespace Aura.Core.Api.Combat.Careers;

/// <summary>Operations on the original local combatant's physical cards during a career effect.</summary>
public interface ICareerHandEntryTurn : ICareerBoardTurn
{
    /// <summary>Generate once, applying the optional physical tag before native hand or overflow processing.
    /// The callback receives the original line after queuing or deferred overflow has settled.
    /// A lost original combatant or battle expires the callback. NeedsReconciliation must never be retried as a fresh grant.</summary>
    void GenerateToHand(string definition,string? tag,Action<ICareerBoardTurn,HandEntryLine> settled);

    /// <summary>Burn the original unfrozen hand card if its current view still matches the definition and predicate.
    /// On success, rarity is the physical card's value immediately before the burn (runtime, then base, default 1).</summary>
    bool TryBurnHandCard(string instance,string definition,Func<CombatCardView,bool> eligible,out int rarity);
}
