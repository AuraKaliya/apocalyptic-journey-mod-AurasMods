using System;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.State;
using static RuntimeReference.StudyEvidence;

namespace RuntimeReference
{
    public sealed class StudyLedgerModule : ICoreModule
    {
        private const string Provider = "StudyLedger";
        private const string SessionKey = "Aura.Runtime.AssetSession";
        private ICoreSession session = null!;
        private IRegistrationApi registrations = null!;
        private IOperationApi operations = null!;
        private IStateApi tables = null!;
        private IScopeLifecycle scopes = null!;
        private ScopeRef runtime;

        public Result<Unit> Activate(ICoreSession active)
        {
            session = active;
            try
            {
                registrations = Need(session.GetService<IRegistrationApi>());
                operations = Need(session.GetService<IOperationApi>());
                tables = Need(session.GetService<IStateApi>());
                scopes = Need(session.GetService<IScopeLifecycle>());
                runtime = Need(session.GetScope(ScopeKind.Runtime, null, OwnerRef.System));
                Need(tables.DefineTable(Schema("AdventureProgress", ScopeKind.Adventure)));
                Need(tables.DefineTable(Schema("BattleVisits", ScopeKind.Battle)));
                Need(tables.DefineTable(Schema("RunReturns", ScopeKind.Runtime)));

                Need(registrations.RegisterContributionPoint(Names, "1.0.0"));
                Need(registrations.RegisterContributionPoint(Increment, "1.0.0"));
                Need(registrations.RegisterContributionPoint(Marker, "1.0.0"));
                var contribution = new ContributionSpec("Ledger", runtime, "ledger-rule", "1.0.0");
                Need(registrations.RegisterList(contribution, Names, "ledger"));
                Need(registrations.RegisterNumeric(contribution, Increment, n => Result<decimal>.Success(n + 1)));
                Need(registrations.RegisterExclusive(contribution, Marker, 1, "ledger"));
                Need(registrations.RegisterHandler(new HandlerSpec<long>("Store", runtime, "1.0.0"), Store));
                var before = new HookDeclaration("Tag", runtime, "ledger-tag", "1.0.0");
                Need(registrations.RegisterHook(before, CoreLifecyclePoints.BeforeBattleOpen, Annotate));
                var open = new HookDeclaration("Opening", runtime, "ledger-opening", "1.0.0");
                Need(registrations.RegisterHook(open, CoreLifecyclePoints.AfterOpen, Opened));
                var close = new HookDeclaration("Closing", runtime, "ledger-closing", "1.0.0");
                Need(registrations.RegisterHook(close, CoreLifecyclePoints.AfterClose, Closed));

                // The isolated crash/reopen driver requests SDK services through this exact test module session.
                AppDomain.CurrentDomain.SetData(SessionKey, session);
                Write(Provider, "module.ready", "runtime=" + runtime.InstanceId + " generation=" + runtime.Generation);
                return Result<Unit>.Success(Unit.Value);
            }
            catch (Exception ex) { return Result<Unit>.Failure(CoreErrorCode.InvalidInput, ex.Message); }
        }

        private Result<BattleAnnotation> Annotate(TransformContext<BattleOpening> context)
        {
            var nested = operations.BeginOperation(new OperationRequest(context.Scope, "forbidden-" + context.Operation,
                scopes.LocalPlayer, "Reference.TransformNested"));
            if (nested.IsSuccess || nested.Error.Code != CoreErrorCode.NotAuthorized)
                return Result<BattleAnnotation>.Failure(CoreErrorCode.Conflict, "Cached operation service accepted a separate write during Transform.");
            var names = Need(registrations.ResolveList(Names, context.Scope, context.Source));
            decimal value = Need(registrations.ResolveNumeric(Increment, context.Scope, context.Source, 1m));
            var marker = Need(registrations.ResolveExclusive(Marker, context.Scope, context.Source, "native"));
            if (marker.Conflict != null) return Result<BattleAnnotation>.Failure(marker.Conflict);
            string tag = "runtime." + string.Join("-", names) + "." + Invariant((long)value) + "." + marker.Value;
            Write(Provider, "tag.applied", "level=" + context.Snapshot.LevelId + " tag=" + tag +
                " operation=" + context.Operation + " nested=" + nested.Error.Code);
            return Result<BattleAnnotation>.Success(new BattleAnnotation(tag));
        }

        private Result<StepPlan> Opened(FactContext<ScopeChange> context)
        {
            if (context.Fact.Scope.Kind == ScopeKind.Adventure) return Plan("Initialize", 0);
            if (context.Fact.Scope.Kind != ScopeKind.Battle) return Result<StepPlan>.Success(StepPlan.Empty);
            if (!context.Fact.Tags.Any(tag => tag.StartsWith("runtime.", StringComparison.Ordinal)))
                return Result<StepPlan>.Failure(CoreErrorCode.InvalidInput, "Battle fact lost the pre-open descriptor.");
            var value = Need(registrations.ResolveNumeric(Increment, context.Scope, context.Source, 1m));
            return Plan("Stamp", (long)value);
        }

        private static Result<StepPlan> Closed(FactContext<ScopeChange> context)
        {
            if (context.Fact.Scope.Kind == ScopeKind.Battle || context.Fact.Scope.Kind == ScopeKind.Adventure)
                return Plan("Advance", 1);
            return Result<StepPlan>.Success(StepPlan.Empty);
        }

        private static Result<StepPlan> Plan(string localId, long value) => Result<StepPlan>.Success(
            new StepPlan(PlannedStep.Create(localId, new HandlerRef("Store", "1.0.0"), value)));

        private Result<Unit> Store(StepContext<long> context)
        {
            var scope = context.Staging.Scope;
            string table = scope.Kind == ScopeKind.Battle ? "BattleVisits" :
                scope.Kind == ScopeKind.Adventure ? "AdventureProgress" : "RunReturns";
            var snapshot = Need(tables.ReadTable(Query(table, scope)));
            long value = checked(Count(snapshot) + context.Args);
            var staged = tables.WriteTable(context.Staging, Target(table, scope), snapshot.Revision, Change(snapshot, value));
            if (!staged.IsSuccess) return Result<Unit>.Failure(staged.Error);
            string name = scope.Kind == ScopeKind.Battle ? "battle.staged" :
                scope.Kind == ScopeKind.Adventure ? "adventure.staged" : "runtime.staged";
            Write(Provider, name, Context(context) + " value=" + Invariant(value) + " expected=" + snapshot.Revision);
            return Result<Unit>.Success(Unit.Value);
        }

        public void Deactivate(ModuleStopReason reason)
        {
            if (ReferenceEquals(AppDomain.CurrentDomain.GetData(SessionKey), session)) AppDomain.CurrentDomain.SetData(SessionKey, null);
            Write(Provider, "module.stopped", "reason=" + reason);
        }
    }
}
