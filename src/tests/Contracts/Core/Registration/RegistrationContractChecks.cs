using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;
using Aura.Core.State.Transactions;

namespace Aura.Stage02.Tests
{
    public static class RegistrationContractChecks
    {
        public static void Run(string fixtureRoot)
        {
            foreach (bool reverse in new[] { false, true })
            {
                using var f = new Fixture(Path.Combine(fixtureRoot, reverse ? "reverse" : "forward"));
                Registrations(f, reverse);
                Contributions(f, reverse);
            }
            using (var f = new Fixture(Path.Combine(fixtureRoot, "guard"))) RestrictedTransform(f);
            using (var f = new Fixture(Path.Combine(fixtureRoot, "published"))) PublishedPoints(f);
            using (var f = new Fixture(Path.Combine(fixtureRoot, "last-choice"))) DeferredExclusive(f);
            using (var f = new Fixture(Path.Combine(fixtureRoot, "co-owners"))) SiblingModules(f);
            using (var f = new Fixture(Path.Combine(fixtureRoot, "cycles"))) Cycles(f);
            using (var f = new Fixture(Path.Combine(fixtureRoot, "children"))) Children(f);
            using (var f = new Fixture(Path.Combine(fixtureRoot, "failed"))) FailedChildren(f);
            using (var f = new Fixture(Path.Combine(fixtureRoot, "scopes"))) ScopeRelease(f);
        }

        private static void Registrations(Fixture f, bool reverse)
        {
            var alpha = new HookDeclaration("change", f.Root, "baseline", "1.0.0", new[] { "shop", "event", "event" });
            var beta = new HookDeclaration("change", f.Root, "baseline", "1.0.0", new[] { "event" },
                after: new[] { new RegistrationRef(f.Alpha.Provider, "change") });
            Func<TransformContext<int>, Result<int>> add = a => Result<int>.Success(a.Snapshot + 1);
            RegistrationHandle a;
            RegistrationHandle b;
            if (reverse)
            {
                b = Ok(f.B.RegisterHook(beta, f.Before, v => Result<int>.Success(v.Snapshot * 2)));
                Error(f.Frame().Transform(f.Before, () => 3), CoreErrorCode.SourceUnavailable);
                a = Ok(f.A.RegisterHook(alpha, f.Before, add));
            }
            else
            {
                a = Ok(f.A.RegisterHook(alpha, f.Before, add));
                b = Ok(f.B.RegisterHook(beta, f.Before, v => Result<int>.Success(v.Snapshot * 2)));
            }
            var normalized = new HookDeclaration("change", f.Root, "baseline", "1.0.0", new[] { "event", "shop" });
            var again = Ok(f.A.RegisterHook(normalized, f.Before, v => Result<int>.Success(77)));
            Check(ReferenceEquals(a, again), "Equivalent re-registration must reuse the handle and original callback.");
            Error(f.A.RegisterHook(new HookDeclaration("change", f.Root, "baseline", "2.0.0"), f.Before, add), CoreErrorCode.Conflict);
            var stale = f.Frame();
            Check(Ok(stale.Transform(f.Before, () => 3)).SequenceEqual(new[] { 4, 6 }), "Ordering or immutable transform baseline changed.");
            Check(Ok(f.Frame(source: "shop").Transform(f.Before, () => 3)).SequenceEqual(new[] { 4 }), "Mechanism source filter was ignored.");
            var replacement = RegistrationDefinition.Transform(new HookDeclaration("change", f.Root, "baseline", "2.0.0"),
                f.Before, v => Result<int>.Success(v.Snapshot + 10));
            Error(f.B.UpdateRegistration(a, a.Revision, replacement), CoreErrorCode.NotAuthorized);
            var updated = Ok(f.A.UpdateRegistration(a, a.Revision, replacement));
            Check(updated.Revision.Value == a.Revision.Value + 1, "Update must return a new revision.");
            Error(f.A.UpdateRegistration(a, a.Revision, replacement), CoreErrorCode.StaleRevision);
            Error(f.B.Unregister(updated, updated.Revision), CoreErrorCode.NotAuthorized);
            Ok(f.B.Unregister(b, b.Revision));
            Check(Ok(stale.Transform(f.Before, () => 3)).SequenceEqual(new[] { 4, 6 }), "Updating and unregistering changed an in-flight operation.");
            Check(Ok(f.Frame().Transform(f.Before, () => 3)).SequenceEqual(new[] { 13 }), "A new operation did not see the new registration set.");
            Ok(f.A.Unregister(updated, updated.Revision));
            var readded = Ok(f.A.RegisterHook(alpha, f.Before, add));
            Error(f.A.Unregister(a, readded.Revision), CoreErrorCode.SourceUnavailable);
            Error(f.B.RegisterHook(beta, new TransformPoint<int, int>("UnpublishedPoint"), add), CoreErrorCode.SourceUnavailable);
            Error(f.B.RegisterHook(beta, new TransformPoint<int, string>(f.Before.Id), c => Result<string>.Success("bad")), CoreErrorCode.InvalidInput);
        }

        private static void Contributions(Fixture f, bool reverse)
        {
            var plain = new ContributionSpec("same", f.Root, "values", "1.0.0");
            var afterBeta = new ContributionSpec("same", f.Root, "values", "1.0.0", after: new[] { new RegistrationRef(f.Beta.Provider, "same") });
            var mutable = new Dictionary<string, int> { ["z"] = 2, ["a"] = 1 };
            RegistrationHandle? list = null;
            void Alpha()
            {
                list = Ok(f.A.RegisterList(plain, f.List, mutable));
                Ok(f.A.RegisterNumeric(afterBeta, f.Number, value => Result<decimal>.Success(value + 2)));
            }
            void Beta()
            {
                Ok(f.B.RegisterList(plain, f.List, new Dictionary<string, int> { ["z"] = 2, ["a"] = 1 }));
                Ok(f.B.RegisterNumeric(plain, f.Number, value => Result<decimal>.Success(value * 3)));
            }
            if (reverse) { Beta(); Alpha(); } else { Alpha(); Beta(); }
            mutable["a"] = 99;
            Check(ReferenceEquals(list, Ok(f.A.RegisterList(plain, f.List, new Dictionary<string, int> { ["a"] = 1, ["z"] = 2 }))),
                "Dictionary key order changed content equivalence.");
            Error(f.A.RegisterList(plain, f.List, mutable), CoreErrorCode.Conflict);
            var read = Ok(f.Frame().ResolveList(f.List));
            Check(read.Count == 2 && read.All(v => v["a"] == 1), "Equivalent values from distinct providers must coexist.");
            read[0]["a"] = 200;
            Check(Ok(f.Frame().ResolveList(f.List)).All(v => v["a"] == 1), "A list consumer mutated the declaration.");
            Check(Ok(f.Frame().ResolveNumeric(f.Number, 5m)) == 17m, "Each numeric provider must receive the previous override.");

            Ok(f.A.RegisterExclusive(plain, f.Slot, 5, "alpha"));
            var old = f.Frame();
            Check(Ok(old.ResolveExclusive(f.Slot, "native")).Value == "alpha", "The unique exclusive contribution should win.");
            var b = Ok(f.B.RegisterExclusive(plain, f.Slot, 5, "beta"));
            var tie = Ok(f.Frame().ResolveExclusive(f.Slot, "native"));
            Check(tie.Value == "alpha" && tie.Conflict?.RelatedIds.Count == 2, "An exclusive tie must report both owners and retain the prior value.");
            var cold = Ok(f.Frame(source: "separate-source").ResolveExclusive(f.Slot, "other-native"));
            Check(cold.Value == "other-native" && cold.Conflict != null, "A separate source must retain its own native baseline.");
            b = Ok(f.B.UpdateRegistration(b, b.Revision, RegistrationDefinition.Exclusive(plain, f.Slot, 9, "beta")));
            Check(Ok(f.Frame().ResolveExclusive(f.Slot, "native")).Value == "beta", "A higher exclusive priority should take effect.");
            Check(Ok(old.ResolveExclusive(f.Slot, "native")).Value == "alpha", "An old operation lost its exclusive decision.");
            Ok(f.B.UpdateRegistration(b, b.Revision, RegistrationDefinition.Exclusive(plain, f.Slot, 5, "beta")));
            Check(Ok(f.Frame().ResolveExclusive(f.Slot, "native")).Value == "beta", "An older frame overwrote the last valid decision.");
        }

        private static void RestrictedTransform(Fixture f)
        {
            var held = Ok(f.AOps.BeginOperation(f.Request("held"))).Transaction!;
            var spec = new HookDeclaration("guard", f.Root, "guard", "1.0.0");
            EditToken? token = null;
            int before = f.Messages.Count(m => m.Contains("event=operation.accepted"));
            Ok(f.A.RegisterHook(spec, f.Before, context =>
            {
                token = context.Edit;
                Ok(RegistrationFrame.CheckEdit(token, f.Alpha, f.Root, context.Operation, f.Before.Id));
                Error(RegistrationFrame.CheckEdit(token, f.Beta, f.Root, context.Operation, f.Before.Id), CoreErrorCode.NotAuthorized);
                Error(f.AOps.BeginOperation(f.Request("nested")), CoreErrorCode.NotAuthorized);
                Error(f.AOps.Commit(held), CoreErrorCode.NotAuthorized);
                Error(f.BOps.SubmitAction(new ActionRequest<int>(f.Root, "intent", f.Beta.LocalPlayer, "other", 1)), CoreErrorCode.NotAuthorized);
                Error(f.B.RegisterNumeric(new ContributionSpec("cached", f.Root, "bad", "1"), f.Number,
                    value => Result<decimal>.Success(value)), CoreErrorCode.NotAuthorized);
                return Result<int>.Success(context.Snapshot + 1);
            }));
            var frame = f.Frame();
            Check(Ok(frame.Transform(f.Before, () => 9)).Single() == 10, "An allowed transform did not return its change.");
            Check(token != null && !token.IsActive, "Edit token remained writable after the callback.");
            Error(RegistrationFrame.CheckEdit(token, f.Alpha, f.Root, frame.Operation, f.Before.Id), CoreErrorCode.NotAuthorized);
            Check(f.Messages.Count(m => m.Contains("event=operation.accepted")) == before, "A restricted callback accepted a second operation.");
            Ok(f.AOps.Cancel(held, CancelReason.Requested));
        }

        private static void PublishedPoints(Fixture f)
        {
            var owned = new NumericPoint(f.Alpha.Provider, "meter");
            var list = new ListPoint<string>(f.Alpha.Provider, "names");
            var slot = new ExclusivePoint<string>(f.Alpha.Provider, "slot");
            Error(f.B.RegisterContributionPoint(owned, "1"), CoreErrorCode.NotAuthorized);
            Error(f.A.RegisterContributionPoint(f.Number, "1"), CoreErrorCode.NotAuthorized);
            var point = Ok(f.A.RegisterContributionPoint(owned, "1"));
            Check(ReferenceEquals(point, Ok(f.A.RegisterContributionPoint(new NumericPoint(f.Alpha.Provider, "meter"), "1"))),
                "Equivalent point registration lost identity.");
            Error(f.A.RegisterContributionPoint(new ListPoint<int>(f.Alpha.Provider, "meter"), "1"), CoreErrorCode.Conflict);
            Error(f.B.UpdateContributionPoint(point, point.Revision, "2"), CoreErrorCode.NotAuthorized);
            var revised = Ok(f.A.UpdateContributionPoint(point, point.Revision, "2"));
            Error(f.A.UpdateContributionPoint(point, point.Revision, "3"), CoreErrorCode.StaleRevision);
            Ok(f.A.RegisterContributionPoint(list, "1"));
            Ok(f.A.RegisterContributionPoint(slot, "1"));
            var spec = new ContributionSpec("sample", f.Root, "meter", "1");
            Ok(f.B.RegisterList(spec, list, "observed"));
            Ok(f.B.RegisterExclusive(spec, slot, 0, "chosen"));
            Check(Ok(f.A.ResolveList(list, f.Root, "event")).Single() == "observed" &&
                Ok(f.A.ResolveExclusive(slot, f.Root, "event", "default")).Value == "chosen", "Published rule was unreachable through SDK.");
            Error(f.B.ResolveList(list, f.Root, "event"), CoreErrorCode.NotAuthorized);
            var contribution = Ok(f.B.RegisterNumeric(spec, owned, value =>
            {
                Error(f.A.ResolveList(list, f.Root, "event"), CoreErrorCode.NotAuthorized);
                return Result<decimal>.Success(value + 8);
            }));
            var hook = new HookDeclaration("inside", f.Root, "meter", "1");
            Ok(f.A.RegisterHook(hook, f.Before, c =>
            {
                var value = f.A.ResolveNumeric(owned, c.Scope, c.Source, c.Snapshot);
                return value.IsSuccess ? Result<int>.Success((int)value.Value) : Result<int>.Failure(value.Error);
            }));
            var old = f.Frame();
            Check(Ok(f.A.ResolveNumeric(owned, f.Root, "event", 1)) == 9, "Publishing owner could not resolve numeric contributions.");
            Ok(f.A.Unregister(revised, revised.Revision));
            Error(f.B.Unregister(contribution, contribution.Revision), CoreErrorCode.SourceUnavailable);
            Error(f.A.ResolveNumeric(owned, f.Root, "event", 1), CoreErrorCode.SourceUnavailable);
            Check(Ok(old.Transform(f.Before, () => 1)).Single() == 9, "An in-flight callback observed a point withdrawal or newer contribution set.");
            Ok(f.A.RegisterContributionPoint(owned, "2"));
            Check(Ok(f.A.ResolveNumeric(owned, f.Root, "event", 1)) == 1, "Re-publishing resurrected contributions from a prior point lease.");
        }

        private static void DeferredExclusive(Fixture f)
        {
            var spec = new ContributionSpec("slot", f.Root, "value", "1.0.0");
            Ok(f.A.RegisterExclusive(spec, f.Slot, 10, "alpha"));
            var first = f.Frame();
            var second = Ok(f.B.RegisterExclusive(spec, f.Slot, 10, "beta"));
            var tied = f.Frame();
            Ok(f.B.RegisterNumeric(new ContributionSpec("unrelated", f.Root, "calc", "1"), f.Number,
                value => Result<decimal>.Success(value + 1)));
            Check(Ok(first.ResolveExclusive(f.Slot, "native")).Value == "alpha", "The first operation never saw Beta.");
            var tie = Ok(tied.ResolveExclusive(f.Slot, "native"));
            Check(tie.Conflict != null && tie.Value == "alpha", "An intervening registration erased the first actually selected winner.");
            Ok(f.B.UpdateRegistration(second, second.Revision, RegistrationDefinition.Exclusive(spec, f.Slot, 11, "beta")));
            Check(Ok(f.Frame().ResolveExclusive(f.Slot, "native")).Value == "beta", "Latest resolution did not win.");
            Check(Ok(tied.ResolveExclusive(f.Slot, "native")).Value == "alpha", "A newer operation mutated an already returned exclusive fallback.");
        }

        private static void SiblingModules(Fixture f)
        {
            var sibling = new SessionAccess(f.Scopes, "Alpha", "Extension", f.Messages.Add);
            var failed = new SessionAccess(f.Scopes, "Alpha", "A-Failed", f.Messages.Add);
            var extra = f.Registry.Bind(sibling);
            var failApi = f.Registry.Bind(failed);
            var decl = new HookDeclaration("co-owned", f.Root, "change", "1.0");
            int firstCalls = 0, siblingCalls = 0;
            var first = Ok(f.A.RegisterHook(decl, f.Before, c => { firstCalls++; return Result<int>.Success(c.Snapshot + 1); }));
            Error(extra.RegisterHook(new HookDeclaration("co-owned", f.Root, "other", "1.0"), f.Before,
                c => Result<int>.Success(9)), CoreErrorCode.Conflict);
            Error(extra.Unregister(first, first.Revision), CoreErrorCode.NotAuthorized);
            var shared = Ok(extra.RegisterHook(decl, f.Before, c => { siblingCalls++; return Result<int>.Success(c.Snapshot + 1); }));
            var temporary = Ok(failApi.RegisterHook(decl, f.Before, c => throw new InvalidOperationException("The failed activation was called.")));
            Check(ReferenceEquals(first, shared) && ReferenceEquals(first, temporary), "Sibling registration created another identity or revision.");
            var foreign = Ok(f.B.RegisterHook(decl, f.Before, c => Result<int>.Success(8)));
            Check(!ReferenceEquals(foreign, first), "Distinct providers share only their local name.");
            Error(f.B.Unregister(first, first.Revision), CoreErrorCode.NotAuthorized);
            var old = f.Frame();
            failed.Close();
            Check(Ok(old.Transform(f.Before, () => 2)).SequenceEqual(new[] { 3, 8 }) && firstCalls == 1 && siblingCalls == 0,
                "Failed module activation removed an equivalent declaration or called it twice.");

            var point = new NumericPoint(f.Alpha.Provider, "co-owned-point");
            var pointHandle = Ok(f.A.RegisterContributionPoint(point, "1"));
            Check(ReferenceEquals(pointHandle, Ok(extra.RegisterContributionPoint(point, "1"))), "Point definition was not owned by its provider.");
            Ok(f.B.RegisterNumeric(new ContributionSpec("foreign", f.Root, "plus", "1"), point, v => Result<decimal>.Success(v + 1)));
            f.Alpha.Close();
            Check(Ok(old.Transform(f.Before, () => 2)).SequenceEqual(new[] { 3, 8 }) && firstCalls == 1 && siblingCalls == 1,
                "An in-flight declaration did not switch to an equivalent live holder.");
            Check(Ok(extra.ResolveNumeric(point, f.Root, "event", 4)) == 5m, "Closing one publisher withdrew a co-owned point.");
            var next = RegistrationDefinition.Transform(new HookDeclaration("co-owned", f.Root, "change", "2.0"), f.Before,
                c => Result<int>.Success(c.Snapshot + 50));
            var revision = Ok(extra.UpdateRegistration(shared, shared.Revision, next));
            Check(Ok(old.Transform(f.Before, () => 2)).SequenceEqual(new[] { 3, 8 }), "An old operation picked an incompatible new executable.");
            Check(Ok(f.Frame().Transform(f.Before, () => 2)).SequenceEqual(new[] { 52, 8 }) && revision.Revision.Value == 2,
                "The surviving co-owner could not update the provider declaration.");
            Ok(extra.Unregister(revision, revision.Revision));
            sibling.Close();
            Check(Ok(f.Frame().Transform(f.Before, () => 2)).SequenceEqual(new[] { 8 }), "Closing all holders retained a dead declaration.");
        }

        private static void Cycles(Fixture f)
        {
            HookDeclaration After(string local, SessionAccess other) => new HookDeclaration(local, f.Root, "hook", "1.0.0",
                after: new[] { new RegistrationRef(other.Provider, local) });
            Ok(f.A.RegisterHook(After("loop", f.Beta), f.Before, c => Result<int>.Success(c.Snapshot)));
            var cycle = f.B.RegisterHook(After("loop", f.Alpha), f.Before, c => Result<int>.Success(c.Snapshot));
            Error(cycle, CoreErrorCode.Conflict);
            ClosedChain(cycle.Error);
            Ok(f.B.RegisterHook(new HookDeclaration("loop", f.Root, "hook", "1.0.0"), f.Before, c => Result<int>.Success(c.Snapshot)));
            Check(Ok(f.Frame().Transform(f.Before, () => 1)).Count == 2, "Rejected graph mutation corrupted prior registrations.");

            int executed = 0;
            var spec = new HandlerSpec<int>("do", f.Root, "1");
            Ok(f.A.RegisterHandler(spec, _ => { executed++; return Pass(); }));
            Ok(f.B.RegisterHandler(spec, _ => { executed++; return Pass(); }));
            var hook = new HookDeclaration("plan", f.Root, "plan", "1");
            StepPlan Loop(SessionAccess other) => new StepPlan(PlannedStep.Create("work", new HandlerRef("do", "1"), 3,
                new StepRef(other.Provider, "work")));
            Ok(f.A.RegisterHook(hook, f.After, _ => Result<StepPlan>.Success(Loop(f.Beta))));
            Ok(f.B.RegisterHook(hook, f.After, _ => Result<StepPlan>.Success(Loop(f.Alpha))));
            var parent = f.Parent("loop");
            var childCycle = f.Frame(parent: parent).Append(f.After, () => "", parent, f.Operations.RunChild);
            Error(childCycle, CoreErrorCode.Conflict);
            ClosedChain(childCycle.Error);
            Check(executed == 0, "A child ran before its complete cross-provider graph was validated.");
        }

        private static void ClosedChain(CoreError error)
        {
            var path = error.RelatedIds;
            Check(path.Count == 3 && path[0] == path[2] && path.Any(x => x.Contains("Alpha/")) &&
                path.Any(x => x.Contains("Beta/")), "Missing concrete closed dependency chain.");
        }

        private static void Children(Fixture f)
        {
            int assets = 0, plans = 0;
            IStagingContext? escaped = null;
            var spec = new HandlerSpec<int>("gain", f.Root, "1");
            var ah = Ok(f.A.RegisterHandler(spec, context =>
            {
                escaped = context.Staging;
                Check(!(context.Staging is IWriteTransaction), "A child obtained a submit handle.");
                Ok(f.Operations.ValidateStaging(f.Alpha, context.Staging));
                Error(f.Operations.ValidateStaging(f.Beta, context.Staging), CoreErrorCode.NotAuthorized);
                Error(f.AOps.BeginOperation(f.Request("nested-child")), CoreErrorCode.NotAuthorized);
                var stage = f.Operations.StageMemory(f.Alpha, context.Staging, "test/alpha", Pass, () => assets += context.Args);
                return stage.IsSuccess ? Pass() : Result<Unit>.Failure(stage.Error);
            }));
            Ok(f.B.RegisterHandler(spec, context =>
            {
                Check(assets == 2, "A declared predecessor had not committed when Beta ran.");
                var stage = f.Operations.StageMemory(f.Beta, context.Staging, "test/beta", Pass, () => assets *= context.Args);
                return stage.IsSuccess ? Pass() : Result<Unit>.Failure(stage.Error);
            }));
            var hook = new HookDeclaration("post", f.Root, "plan", "1");
            var ap = Ok(f.A.RegisterHook(hook, f.After, context =>
            {
                plans++;
                Error(f.AOps.BeginOperation(f.Request("nested-plan")), CoreErrorCode.NotAuthorized);
                var step = PlannedStep.Create("gain", new HandlerRef("gain", "1"), 2);
                return Result<StepPlan>.Success(new StepPlan(step, step));
            }));
            Ok(f.B.RegisterHook(hook, f.After, _ => Result<StepPlan>.Success(new StepPlan(
                PlannedStep.Create("gain", new HandlerRef("gain", "1"), 3, new StepRef(f.Alpha.Provider, "gain"))))));
            var parent = f.Parent("child");
            var frame = f.Frame(parent: parent);
            var wrong = new Receipt(parent.Operation, null, OperationStatus.Accepted, "", Array.Empty<StepReceipt>());
            Error(frame.Append(f.After, () => "fact", wrong, f.Operations.RunChild), CoreErrorCode.InvalidInput);
            Check(plans == 0, "A pending fact reached an append callback.");
            // Both registration changes occur after capture and before the first append callback.
            Ok(f.A.UpdateRegistration(ah, ah.Revision, RegistrationDefinition.Handler(new HandlerSpec<int>("gain", f.Root, "2"),
                _ => Result<Unit>.Failure(CoreErrorCode.InvalidInput, "new handler"))));
            Ok(f.A.Unregister(ap, ap.Revision));
            var receipts = Ok(frame.Append(f.After, () => "fact", parent, f.Operations.RunChild));
            Check(receipts.Count == 2 && receipts.All(r => r.Status == OperationStatus.Committed && r.Parent!.Value.Equals(parent.Operation)) &&
                receipts[0].Operation.Value != receipts[1].Operation.Value && assets == 6, "Incorrect child receipts or duplicated writes.");
            Check(Ok(frame.Append(f.After, () => "fact", parent, f.Operations.RunChild))[0].Operation.Equals(receipts[0].Operation) &&
                plans == 1 && assets == 6, "Repeated fact delivery reran a plan or its child.");
            Check(escaped != null && !f.Operations.ValidateStaging(f.Alpha, escaped).IsSuccess, "Child staging survived callback completion.");
            var later = f.Parent("child-later");
            var missing = f.Frame(parent: later).Append(f.After, () => "fact", later, f.Operations.RunChild);
            Error(missing, CoreErrorCode.SourceUnavailable);
            Check(assets == 6, "An incomplete plan partially executed.");
        }

        private static void FailedChildren(Fixture f)
        {
            int called = 0;
            var spec = new HandlerSpec<int>("do", f.Root, "1");
            Ok(f.A.RegisterHandler(spec, _ => Result<Unit>.Failure(CoreErrorCode.InvalidInput, "precondition failed")));
            Ok(f.B.RegisterHandler(spec, c => { called += c.Args; return Pass(); }));
            var hook = new HookDeclaration("plan", f.Root, "plan", "1");
            var a = Ok(f.A.RegisterHook(hook, f.After, _ => Result<StepPlan>.Success(new StepPlan(
                PlannedStep.Create("bad", new HandlerRef("do", "1"), 0)))));
            Ok(f.B.RegisterHook(hook, f.After, _ => Result<StepPlan>.Success(new StepPlan(
                PlannedStep.Create("dependent", new HandlerRef("do", "1"), 50, new StepRef(f.Alpha.Provider, "bad")),
                PlannedStep.Create("independent", new HandlerRef("do", "1"), 7)))));
            var parent = f.Parent("failed-child");
            var receipts = Ok(f.Frame(parent: parent).Append(f.After, () => "", parent, f.Operations.RunChild));
            Check(called == 7 && receipts.Count(r => r.Status == OperationStatus.Rejected) == 2 &&
                receipts.Any(r => r.Reason.Contains("Prerequisite did not commit")), "Failed child did not isolate dependent and independent siblings.");
            bool foreignCalled=false;
            Ok(f.B.RegisterHandler(new HandlerSpec<int>("only-beta", f.Root, "1"), c => {foreignCalled=true;return Pass();}));
            Ok(f.A.UpdateRegistration(a, a.Revision, RegistrationDefinition.Append(new HookDeclaration("plan", f.Root, "plan", "2"),
                f.After, c => Result<StepPlan>.Success(new StepPlan(PlannedStep.Create("bad", new HandlerRef("only-beta", "1"), 0))))));
            var next = f.Parent("foreign-handler");
            Error(f.Frame(parent: next).Append(f.After, () => "", next, f.Operations.RunChild), CoreErrorCode.SourceUnavailable);
            Check(!foreignCalled && called == 14, "A foreign handler ran, a dependent leaked, or the independent branch was lost.");
        }

        private static void ScopeRelease(Fixture f)
        {
            var run = f.Scopes.Open(ScopeKind.Adventure, f.Root, OwnerRef.System, "run");
            var battle = f.Scopes.Open(ScopeKind.Battle, run, OwnerRef.System, "battle");
            var decl = new HookDeclaration("battle-only", battle, "hook", "1");
            var handle = Ok(f.A.RegisterHook(decl, f.Before, c => Result<int>.Success(1)));
            Check(Ok(f.Frame(scope: run).Transform(f.Before, () => 0)).Count == 0, "A battle registration leaked into its parent.");
            var oldFrame = f.Frame(scope: battle);
            Check(Ok(oldFrame.Transform(f.Before, () => 0)).Count == 1, "Concrete battle did not see its registration.");
            f.Scopes.Close(battle);
            Error(f.A.Unregister(handle, handle.Revision), CoreErrorCode.ScopeClosed);
            Error(oldFrame.Transform(f.Before, () => 0), CoreErrorCode.ScopeClosed);
            var nextBattle = f.Scopes.Open(ScopeKind.Battle, run, OwnerRef.System, "battle");
            Check(Ok(f.Frame(scope: nextBattle).Transform(f.Before, () => 0)).Count == 0, "A reopened battle inherited a released registration.");
            var runtimeDecl = new HookDeclaration("root", f.Root, "hook", "1");
            Ok(f.A.RegisterHook(runtimeDecl, f.Before, c => Result<int>.Success(1)));
            var inFlight = f.Frame();
            f.Alpha.Close();
            Error(inFlight.Transform(f.Before, () => 0), CoreErrorCode.ScopeClosed);
            Error(f.A.RegisterHook(runtimeDecl, f.Before, c => Result<int>.Success(1)), CoreErrorCode.ScopeClosed);
            Check(Ok(f.Frame().Transform(f.Before, () => 0)).Count == 0, "Closed module kept dispatching.");
        }

        private sealed class Fixture : IDisposable
        {
            internal readonly TransformPoint<int, int> Before = new TransformPoint<int, int>("Battle.Before");
            internal readonly AppendPoint<string> After = new AppendPoint<string>("Battle.After");
            internal readonly ListPoint<Dictionary<string, int>> List = new ListPoint<Dictionary<string, int>>("Content.List");
            internal readonly NumericPoint Number = new NumericPoint("Content.Number");
            internal readonly ExclusivePoint<string> Slot = new ExclusivePoint<string>("Content.Single");
            internal readonly List<string> Messages = new List<string>();
            internal readonly ScopeCatalog Scopes;
            internal readonly RegistrationRegistry Registry;
            internal readonly SessionAccess Alpha, Beta;
            internal readonly IRegistrationApi A, B;
            internal readonly OperationCoordinator Operations;
            internal readonly IOperationApi AOps, BOps;
            private int next;
            internal ScopeRef Root => Scopes.Root;

            internal Fixture(string path)
            {
                Directory.CreateDirectory(path);
                Scopes = new ScopeCatalog("registration-" + Guid.NewGuid().ToString("N"), 1, Messages.Add);
                Registry = new RegistrationRegistry(Scopes.Contains, Messages.Add, Before, After, List, Number, Slot);
                Scopes.Released += Registry.CloseScope;
                Alpha = new SessionAccess(Scopes, "Alpha", "Content", Messages.Add);
                Beta = new SessionAccess(Scopes, "Beta", "Tools", Messages.Add);
                A = Registry.Bind(Alpha);
                B = Registry.Bind(Beta);
                Operations = new OperationCoordinator(path, Messages.Add);
                AOps = Operations.Bind(Alpha);
                BOps = Operations.Bind(Beta);
            }

            internal OperationRequest Request(string id) => new OperationRequest(Root, id, Alpha.LocalPlayer, "registration-test", "{}");
            internal Receipt Parent(string id) => Ok(AOps.Commit(Ok(AOps.BeginOperation(Request(id))).Transaction!));
            internal RegistrationFrame Frame(string source = "event", ScopeRef? scope = null, Receipt? parent = null) =>
                Registry.Capture(scope ?? Root, parent?.Operation ?? new OperationId("snapshot-" + ++next), new Revision(0), source);
            public void Dispose() { Alpha.Close(); Beta.Close(); Scopes.Close(Root); }
        }

        private static Result<Unit> Pass() => Result<Unit>.Success(Unit.Value);
        private static T Ok<T>(Result<T> result) => result.IsSuccess ? result.Value :
            throw new InvalidOperationException(result.Error.Code + " " + result.Error.Message);
        private static void Error<T>(Result<T> result, CoreErrorCode code) =>
            Check(!result.IsSuccess && result.Error.Code == code, "Expected " + code + ", got " + (result.IsSuccess ? "success" : result.Error.Message));
        private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    }
}
