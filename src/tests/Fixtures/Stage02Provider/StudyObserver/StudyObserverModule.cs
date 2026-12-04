using System;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.State;
using static Stage02Reference.StudyEvidence;

namespace Stage02Reference
{
    public sealed class StudyObserverModule : ICoreModule
    {
        private const string Provider = "StudyObserver";
        private IScopeLifecycle scopes = null!;
        private IStateApi tables = null!;
        private IDisposable? lifecycle;
        private Subscription? watching;
        private ScopeRef? adventure;
        private Cursor? observed;
        private int battleNumber;

        public Result<Unit> Activate(ICoreSession session)
        {
            try
            {
                scopes = Need(session.GetService<IScopeLifecycle>());
                tables = Need(session.GetService<IStateApi>());
                var regs = Need(session.GetService<IRegistrationApi>());
                ScopeRef runtime = Need(session.GetScope(ScopeKind.Runtime, null, OwnerRef.System));
                var contribution = new ContributionSpec("Observer", runtime, "observer-rule", "1.0.0");
                Need(regs.RegisterList(contribution, Names, "observer"));
                Need(regs.RegisterNumeric(contribution, Increment, n => Result<decimal>.Success(n + 3)));
                Need(regs.RegisterExclusive(contribution, Marker, 2, "observer"));
                Need(regs.RegisterHandler(new HandlerSpec<string>("Inspect", runtime, "1.0.0"), Inspect));
                var tag = new HookDeclaration("Tag", runtime, "observer-tag", "1.0.0");
                Need(regs.RegisterHook(tag, CoreLifecyclePoints.BeforeBattleOpen,
                    c => Result<BattleAnnotation>.Success(new BattleAnnotation("stage02.observer"))));
                var open = new HookDeclaration("Opening", runtime, "observer-opening", "1.0.0");
                Need(regs.RegisterHook(open, CoreLifecyclePoints.AfterOpen, c =>
                    c.Fact.Scope.Kind == ScopeKind.Battle ? ReadAfter("Stamp", string.Join(",", c.Fact.Tags)) : Result<StepPlan>.Success(StepPlan.Empty)));
                var close = new HookDeclaration("Closing", runtime, "observer-closing", "1.0.0");
                Need(regs.RegisterHook(close, CoreLifecyclePoints.AfterClose, c =>
                    c.Fact.Scope.Kind == ScopeKind.Battle || c.Fact.Scope.Kind == ScopeKind.Adventure
                        ? ReadAfter("Advance", "closed") : Result<StepPlan>.Success(StepPlan.Empty)));
                lifecycle = Need(scopes.Observe(Track));
                Write(Provider, "module.ready", "runtime=" + runtime.InstanceId + " generation=" + runtime.Generation);
                return Result<Unit>.Success(Unit.Value);
            }
            catch (Exception ex) { return Result<Unit>.Failure(CoreErrorCode.InvalidInput, ex.Message); }
        }

        private static Result<StepPlan> ReadAfter(string dependency, string input) => Result<StepPlan>.Success(new StepPlan(
            PlannedStep.Create("Read", new HandlerRef("Inspect", "1.0.0"), input, new StepRef(Ledger, dependency))));

        private void Track(ScopeChange change)
        {
            if (change.Scope.Kind == ScopeKind.Adventure)
            {
                watching?.Dispose();
                watching = null;
                observed = null;
                battleNumber = 0;
                adventure = change.Kind == ScopeChangeKind.Opened ? change.Scope : (ScopeRef?)null;
                if (adventure.HasValue) Subscribe(adventure.Value, null);
                return;
            }
            if (change.Kind != ScopeChangeKind.Opened || change.Scope.Kind != ScopeKind.Battle || !adventure.HasValue ||
                !change.Parent.HasValue || !change.Parent.Value.Equals(adventure.Value)) return;
            battleNumber++;
            if (battleNumber == 1)
            {
                watching?.Dispose();
                watching = null;
                Write(Provider, "subscription.detached", "adventure=" + adventure.Value.InstanceId + " saved=" + observed?.Revision);
            }
            else if (battleNumber == 2)
                Subscribe(adventure.Value, observed);
        }

        private void Subscribe(ScopeRef scope, Cursor? after)
        {
            watching = Need(tables.Observe(Query("AdventureProgress", scope), after, update =>
            {
                observed = update.After;
                string name = after.HasValue && update.Kind != StateUpdateKind.Committed ? "subscription.resumed" : "subscription.observed";
                Write(Provider, name, "adventure=" + scope.InstanceId + " kind=" + update.Kind + " saved=" +
                    (after.HasValue ? Invariant(after.Value.Revision) : "none") + " revision=" + update.After.Revision +
                    " value=" + Invariant(Count(update.Snapshot)));
            }));
        }

        private Result<Unit> Inspect(StepContext<string> context)
        {
            var scope = context.Staging.Scope;
            if (scope.Kind == ScopeKind.Battle)
            {
                if (!adventure.HasValue) return Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "The observer has no current adventure.");
                var battle = Need(tables.ReadTable(Query("BattleVisits", scope)));
                var run = Need(tables.ReadTable(Query("AdventureProgress", adventure.Value)));
                long battleValue = Count(battle), completed = Count(run);
                var tags = context.Args.Split(',');
                if (battle.Rows.Count != 1 || battle.Revision.Value != 1 || battleValue != 5 ||
                    !tags.Contains("stage02.ledger-observer.5.observer") || !tags.Contains("stage02.observer"))
                    return Result<Unit>.Failure(CoreErrorCode.Conflict, "Unexpected battle descriptor, state revision or cross-provider result.");
                Write(Provider, "battle.read", Context(context) + " adventure=" + adventure.Value.InstanceId +
                    " battleValue=" + Invariant(battleValue) + " completedBattles=" + Invariant(completed) +
                    " runRevision=" + run.Revision + " battleRevision=" + battle.Revision + " tags=" + context.Args);
            }
            else
            {
                string table = scope.Kind == ScopeKind.Adventure ? "AdventureProgress" : "RunReturns";
                var snapshot = Need(tables.ReadTable(Query(table, scope)));
                Write(Provider, scope.Kind == ScopeKind.Adventure ? "adventure.read" : "runtime.read", Context(context) +
                    " value=" + Invariant(Count(snapshot)) + " revision=" + snapshot.Revision);
            }
            return Result<Unit>.Success(Unit.Value);
        }

        public void Deactivate(ModuleStopReason reason)
        {
            watching?.Dispose();
            lifecycle?.Dispose();
            Write(Provider, "module.stopped", "reason=" + reason);
        }
    }
}
