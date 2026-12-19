using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Simulation
{
    internal sealed class SimulationCapture
    {
        internal readonly string Actor;
        internal readonly bool Playable;
        internal readonly int Energy, DrawCount, DiscardCount;
        internal readonly VisibleHandCard[] Hand;
        internal readonly VisibleUnit[] Units;
        internal readonly BattleRules Rules;

        internal SimulationCapture(string actor, bool playable, int energy, int draw, int discard,
            IEnumerable<VisibleHandCard> hand, IEnumerable<VisibleUnit> units, BattleRules rules)
        {
            Actor = actor; Playable = playable; Energy = energy; DrawCount = draw; DiscardCount = discard;
            Hand = hand.ToArray(); Units = units.OrderBy(u => u.InstanceId, StringComparer.Ordinal).ToArray(); Rules = rules;
        }

        internal string Fingerprint()
        {
            // A change to a rule or cost is observable even when the hand and HP have the same values.
            var cards = Hand.Select(c => { var r = Rules.Cards[c.InstanceId]; return new { c, r.Script, r.Gap, r.Retain, r.Repeats }; });
            var units = Units.Select(u => { var r = Rules.Units[u.InstanceId]; return new { u, r.Player, r.Gap,
                Values = r.Values.OrderBy(p => p.Key, StringComparer.Ordinal), Filters = r.Filters.OrderBy(p => p.Key, StringComparer.Ordinal),
                Reactions = r.AfterAttack.Select(a => new { a.Source, a.Amount, a.IgnoreShield }) }; });
            return AtomicFileStore.Key(JsonConvert.SerializeObject(new { Actor, Playable, Energy, DrawCount, DiscardCount,
                Rules.Strength, Rules.Perceive, Rules.FriendlyShieldFactor, Rules.WorkUseCount,
                work=Rules.Work is BlueprintBattleFacts w ? new {w.MaxEnergy,w.TrueIgnoresShield,w.PlayerHealthGain,w.PlayerHeal,w.Enemies,w.Friends,w.BaseWorkPrices,w.LateThrow,w.HasTransforms} : null,
                cards, units }));
        }
    }

    internal interface ISimulationSource
    {
        Result<SimulationCapture> Read(ScopeRef battle, OwnerRef player, object issuer);
    }

    internal sealed partial class SimulationService
    {
        private readonly ScopeCatalog scopes;
        private ISimulationSource? source;
        private readonly Dictionary<ScopeRef, (string fingerprint, long revision)> revisions = new Dictionary<ScopeRef, (string, long)>();

        internal SimulationService(ScopeCatalog scopes, ISimulationSource? source = null)
        { this.scopes = scopes; this.source = source; scopes.Released += CloseScope; }
        internal void AttachNative(ISimulationSource native)
        {
            source = native;
            scopes.Changed -= ObserveSampleBattle;
            scopes.Changed += ObserveSampleBattle;
        }
        internal ISimulationApi Bind(SessionAccess access) => new Api(this, access);
        private void CloseScope(ScopeRef scope) => revisions.Remove(scope);
        internal void Close() { scopes.Changed -= ObserveSampleBattle; scopes.Released -= CloseScope; sampleScenes.Clear(); revisions.Clear(); source = null; }

        private sealed partial class Api : ISimulationApi
        {
            private readonly SimulationService service;
            private readonly SessionAccess access;
            private readonly Dictionary<SimulationHandle, IsolatedBattle> sessions = new Dictionary<SimulationHandle, IsolatedBattle>();
            internal Api(SimulationService service, SessionAccess access)
            { this.service = service; this.access = access; access.OnClose(sessions.Clear); }

            public Result<BattleSnapshot> CaptureBattle(ScopeRef battle, OwnerRef perspective)
            {
                var health = access.CheckRead(battle);
                if (!health.IsSuccess) return Result<BattleSnapshot>.Failure(health.Error);
                if (!access.HasLocalPlayer || !perspective.Equals(access.LocalPlayer))
                    return Result<BattleSnapshot>.Failure(CoreErrorCode.NotAuthorized, "Only the local player's visible perspective can be captured.");
                if (battle.Kind != ScopeKind.Battle) return Result<BattleSnapshot>.Failure(CoreErrorCode.InvalidInput, "A battle scope is required.");
                if (service.source == null) return Result<BattleSnapshot>.Failure(CoreErrorCode.CapabilityUnavailable, "The native battle is not attached.");
                var result = service.source.Read(battle, perspective, service);
                if (!result.IsSuccess) return Result<BattleSnapshot>.Failure(result.Error);
                var data = result.Value;
                string fingerprint = data.Fingerprint();
                if (!service.revisions.TryGetValue(battle, out var last) || last.fingerprint != fingerprint)
                    service.revisions[battle] = last = (fingerprint, checked(last.revision + 1));
                return Result<BattleSnapshot>.Success(new BattleSnapshot(battle, perspective, new Revision(last.revision), data.Actor,
                    data.Playable, data.Energy, data.DrawCount, data.DiscardCount, data.Hand, data.Units, data.Rules));
            }

            private bool Owns(BattleSnapshot? snapshot) => access.HasLocalPlayer && snapshot != null && snapshot.Player.Equals(access.LocalPlayer)
                && snapshot.Boundary is BattleRules boundary && ReferenceEquals(boundary.Issuer, service);

            public Result<SimulationHandle> CreateSimulation(BattleSnapshot snapshot)
            {
                var ready = access.CheckRead(access.Runtime);
                if (!ready.IsSuccess) return Result<SimulationHandle>.Failure(ready.Error);
                if (!Owns(snapshot)) return Result<SimulationHandle>.Failure(CoreErrorCode.NotAuthorized, "Snapshot belongs to another runtime or player.");
                var handle = new SimulationHandle(Guid.NewGuid().ToString("N"));
                sessions.Add(handle, new IsolatedBattle(snapshot));
                return Result<SimulationHandle>.Success(handle);
            }

            private Result<IsolatedBattle> Resolve(SimulationHandle handle)
            {
                var ready = access.CheckRead(access.Runtime);
                if (!ready.IsSuccess) return Result<IsolatedBattle>.Failure(ready.Error);
                if (handle == null || !sessions.TryGetValue(handle, out var session))
                    return Result<IsolatedBattle>.Failure(CoreErrorCode.ScopeClosed, "The simulation session is closed or belongs to another module.");
                return Owns(session.State) ? Result<IsolatedBattle>.Success(session) : Result<IsolatedBattle>.Failure(CoreErrorCode.NotAuthorized, "The local player changed.");
            }

            public Result<IReadOnlyList<SimulationAction>> ListCandidates(SimulationHandle handle)
            {
                var found = Resolve(handle);
                return found.IsSuccess ? Result<IReadOnlyList<SimulationAction>>.Success(found.Value.Candidates()) : Result<IReadOnlyList<SimulationAction>>.Failure(found.Error);
            }
            public Result<SimulationStep> StepSimulation(SimulationHandle handle, SimulationAction action, IReadOnlyList<string> randomInputs)
            {
                var found = Resolve(handle);
                if (!found.IsSuccess) return Result<SimulationStep>.Failure(found.Error);
                try { return found.Value.Step(action, randomInputs); }
                catch (OverflowException ex) { return found.Value.NumericGap(ex.Message); }
            }
            public Result<IReadOnlyList<SimulationDelta>> CompareStep(BattleSnapshot expected, BattleSnapshot actual)
            {
                var ready = access.CheckRead(access.Runtime);
                if (!ready.IsSuccess) return Result<IReadOnlyList<SimulationDelta>>.Failure(ready.Error);
                if (!Owns(expected) || !Owns(actual) || !expected.Battle.Equals(actual.Battle))
                    return Result<IReadOnlyList<SimulationDelta>>.Failure(CoreErrorCode.NotAuthorized, "Snapshots must describe the same battle and local perspective.");
                return Result<IReadOnlyList<SimulationDelta>>.Success(IsolatedBattle.Compare(expected, actual));
            }
            public Result<Unit> CloseSimulation(SimulationHandle handle)
            {
                var ready = access.CheckRead(access.Runtime);
                if (!ready.IsSuccess) return ready;
                return handle != null && sessions.Remove(handle) ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "Unknown simulation.");
            }
        }
    }
}
