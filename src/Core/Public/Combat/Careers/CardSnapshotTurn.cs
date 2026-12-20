#nullable enable
using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.Combat.Careers
{
    /// <summary>One original physical card's complete selection-time state. Core captures the definition row,
    /// variables, runtime modifications, enchantment and effective tags, and keeps an independent copy after the
    /// original has left the battle. The snapshot belongs to the original local player's battle; it is opaque to
    /// providers, cannot be created or edited by them, and is released with that battle.</summary>
    public sealed class CareerCardSnapshot
    {
        public string Definition { get; }
        /// <summary>The source physical instance the snapshot was sampled from. Kept for tracing only.</summary>
        public string SourceInstance { get; }
        /// <summary>Effective tags on the source physical card at sampling. Later changes to the original do not apply.</summary>
        public IReadOnlyList<string> Tags { get; }
        /// <summary>The native capture owned by Core. Providers must never read or replace it.</summary>
        internal object? State;
        internal CareerCardSnapshot(string definition, string sourceInstance, IEnumerable<string> tags)
        {
            if (string.IsNullOrWhiteSpace(definition) || string.IsNullOrWhiteSpace(sourceInstance))
                throw new ArgumentException("A snapshot needs the sampled definition and its source physical card.");
            Definition = definition;
            SourceInstance = sourceInstance;
            Tags = Array.AsReadOnly(new List<string>(tags ?? Array.Empty<string>()).ToArray());
        }
    }

    /// <summary>Actual destination of one guidance-card grant after its direct settlement.</summary>
    public enum CareerCardGrantState
    {
        /// <summary>The physical card entered this player's hand.</summary>
        Entered,
        /// <summary>The hand was full; the physical card returned to this player's draw pile or discard pile.
        /// The business still treats this as a successful acquisition.</summary>
        ReturnedToPile,
        /// <summary>Definitive failure: no card was obtained. The caller keeps its prior guidance.</summary>
        Failed,
        /// <summary>The original request is still waiting or its result cannot be confirmed. It must not be
        /// replayed as a fresh grant; the pending guidance step keeps waiting and later steps stay queued.</summary>
        Unknown
    }

    public sealed class CareerCardGrant
    {
        public string Definition { get; }
        /// <summary>The granted physical instance, when a physical card was materialized.</summary>
        public string? InstanceId { get; }
        public CareerCardGrantState State { get; }
        public CardZone Destination { get; }
        public string Reason { get; }
        internal CareerCardGrant(string definition, string? instance, CareerCardGrantState state, CardZone destination, string reason)
        {
            Definition = definition;
            InstanceId = instance;
            State = state;
            Destination = destination;
            Reason = reason ?? string.Empty;
        }
    }

    /// <summary>Optional capability of a live career turn for the original local player's guidance card.
    /// A snapshot is sampled from the original battle card when a choice is confirmed. Copies are independent:
    /// copying before an original leaves the battle still yields its sampled state. The caller owns when it copies,
    /// changes the copy cost, checks the copy's effective tags and grants it; Core only provides those operations.</summary>
    public interface ICareerGuidanceTurn : ICareerBoardTurn
    {
        /// <summary>Sample one live original physical card from this player's battle zones. False for a foreign,
        /// duplicated or already removed instance, or when the native card state is unavailable right now.</summary>
        bool TryCaptureCard(string instance, out CareerCardSnapshot? snapshot);

        /// <summary>The current stored guidance snapshot of this battle. Null means a confirmed empty pool.</summary>
        CareerCardSnapshot? CurrentGuidance { get; }

        /// <summary>Replace the stored guidance. A null snapshot records the confirmed empty pool.
        /// The stored snapshot is replaced by the next completed choice and released with the battle.</summary>
        void StoreGuidance(CareerCardSnapshot? snapshot);

        /// <summary>Materialize an independent physical copy from a snapshot of this battle. The copy keeps the
        /// sampled definition data, variables, template parameters, enchantment and effective tags; its identity is
        /// new and it no longer depends on the original. It is not yet in any zone.</summary>
        bool TryCreateCopy(CareerCardSnapshot snapshot, out string instance);

        /// <summary>Fix the battle cost of a created copy.</summary>
        void SetCopyCost(string instance, int cost);

        /// <summary>Effective tags on the created copy, including its sampled tags and any tags already added.</summary>
        IReadOnlyList<string> CopyTags(string instance);

        /// <summary>Add one physical tag to the created copy. A tag that is already effective is not staged twice.</summary>
        void AddCopyTag(string instance, string tag);

        /// <summary>Grant the created copy into this player's hand through native overflow rules and report the
        /// actual destination only after the direct settlement of that grant has returned. A definitive failure
        /// reports <see cref="CareerCardGrantState.Failed"/>; an unconfirmed result reports
        /// <see cref="CareerCardGrantState.Unknown"/> once and is never replayed. A request that can no longer start
        /// still reports a definitive failure or an unknown result once; a request which already entered the waiting
        /// continuation is released with its battle instead of calling back.</summary>
        void GrantCopy(string instance, Action<ICareerBoardTurn, CareerCardGrant> settled);

        /// <summary>Grant the given definition unchanged (the empty-guidance fallback) and report its actual
        /// destination with the same waiting semantics as <see cref="GrantCopy"/>.</summary>
        void GrantDefinition(string definition, Action<ICareerBoardTurn, CareerCardGrant> settled);

        /// <summary>Forget a created copy before its grant was accepted. It is not granted afterwards.</summary>
        void DropCopy(string instance);
    }

    public enum CareerEffectState
    {
        /// <summary>The effect finished normally and later effects with the same name may start.</summary>
        Completed,
        /// <summary>The effect failed definitively and later effects with the same name may start.</summary>
        Failed
    }

    /// <summary>Optional ordered named effects of one original local player and battle. Invocations are kept with
    /// the caller's original callback context and expire with that battle; a new battle never reuses them.</summary>
    public interface ICareerEffectQueueTurn : ICareerBoardTurn
    {
        /// <summary>Enqueue one named effect for this player. It starts only after every earlier invocation of the
        /// same name has reported completion. The start callback receives a live turn bound to the original player
        /// and battle, plus the completion reporter: call it exactly once with the definitive result. Effects that
        /// stay unknown simply never report and block later invocations of the same name until the battle ends.
        /// Requests are not merged: two invocations always remain two ordered entries. Returns false only when the
        /// bounded queue refused the request; the caller keeps its prior state and may report that outcome.</summary>
        bool EnqueueEffect(string effect, string context, Action<ICareerBoardTurn, Action<CareerEffectState>> start);
    }

    /// <summary>The original active skill may designate one queued effect as its completion.
    /// Queuing, cooldown, partial grants and unrelated effects are not proof of this skill's success.
    /// The normal queue rules apply, including synchronous completion and battle expiry.</summary>
    public interface ICareerSkillEffectTurn : ICareerEffectQueueTurn
    {
        bool EnqueueSkillEffect(string effect, string context, Action<ICareerBoardTurn, Action<CareerEffectState>> start);
    }
}
