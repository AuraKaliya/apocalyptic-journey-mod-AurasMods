using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;

namespace Aura.Stage02.Tests
{
    using Fields = IReadOnlyDictionary<string, object?>;

    internal static class StateContractChecks
    {
        internal static T Ok<T>(Result<T> result) => result.IsSuccess ? result.Value :
            throw new InvalidOperationException(result.Error.Code + " " + result.Error.Message);
        internal static void Require(bool value, string message)
        {
            if (!value) throw new InvalidOperationException(message);
        }
        private static void Rejected<T>(Result<T> result, CoreErrorCode code)
        {
            Require(!result.IsSuccess && result.Error.Code == code, "Expected " + code);
        }
        private static IWriteTransaction Begin(ICoreSession module, ScopeRef scope, string intent) =>
            Ok(Ok(module.GetService<IOperationApi>()).BeginOperation(new OperationRequest(scope, intent,
                Ok(module.GetService<IScopeLifecycle>()).LocalPlayer, "Study.Action"))).Transaction!;
        private static Receipt Commit(ICoreSession module, IWriteTransaction transaction) =>
            Ok(Ok(module.GetService<IOperationApi>()).Commit(transaction));
        private static RowMutation Change(string row, RowChange change, string field, object value) =>
            new RowMutation(row, change, new Dictionary<string,object?> { [field] = value });

        internal static void Run(string path)
        {
            RuntimeExperienceChecks.Run(path);
            var world = new RoundServices("suite", 1, path, Console.WriteLine);
            var source = world.Bind("Ledger", "Owner");
            var viewer = world.Bind("Study", "View");
            var lifetime = Ok(source.GetService<IScopeLifecycle>());
            var root = Ok(source.GetScope(ScopeKind.Runtime, null, OwnerRef.System));
            var local = lifetime.LocalPlayer;
            var frames = new List<ScopeChange>();
            using var observations = Ok(lifetime.Observe(frames.Add));
            var adventure = world.Scopes.Open(ScopeKind.Adventure,root,OwnerRef.System,"save");
            var battle = world.Scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,"first");
            var a = Ok(lifetime.OpenInteraction(battle, local, "target-a"));
            var b = Ok(lifetime.OpenInteraction(battle, local, "target-b"));
            var ambiguous = source.GetScope(ScopeKind.Interaction, battle, local);
            Rejected(ambiguous, CoreErrorCode.Conflict);
            Require(ambiguous.Error.RelatedIds.ToHashSet().SetEquals(new[] { a.InstanceId, b.InstanceId }), "Missing concrete choices");
            Rejected(Ok(viewer.GetService<IScopeLifecycle>()).CloseInteraction(a), CoreErrorCode.NotAuthorized);
            Rejected(Task.Run(() => lifetime.Find(ScopeKind.Interaction,battle,local)).GetAwaiter().GetResult(), CoreErrorCode.NotAuthorized);

            var service = Ok(source.GetService<IStateApi>());
            var other = Ok(viewer.GetService<IStateApi>());
            var hiddenKey = Ok(service.DefineTable(new TableSchema<Fields>("private",1,ScopeKind.Interaction,
                OwnerKind.Player,TableAuthority.LocalOwner,new[]{new TableField("asset",FieldKind.Text,publicRead:false)},f=>f)));
            var hiddenQuery = new TableQuery<Fields>(new TableTarget<Fields>(hiddenKey,a,local));
            Rejected(other.ReadTable(hiddenQuery),CoreErrorCode.NotAuthorized);
            Rejected(other.Observe(hiddenQuery,null,_=>throw new Exception("Private row leaked")),CoreErrorCode.NotAuthorized);
            var schema = new TableSchema<Fields>("choices",1,ScopeKind.Interaction,OwnerKind.Player,TableAuthority.LocalOwner,
                new[] {new TableField("name",FieldKind.Text,publicWrite:true), new TableField("counter",FieldKind.Integer,defaultValue:0L,publicRead:false)}, f => f);
            var identity = Ok(service.DefineTable(schema));
            Ok(service.DefineTable(schema));
            var target = new TableTarget<Fields>(identity, a, local);
            var query = new TableQuery<Fields>(target);
            var second = new TableQuery<Fields>(new TableTarget<Fields>(identity,b,local));
            var history = new List<StateUpdate<TableSnapshot<Fields>>>();
            var subscription = Ok(other.Observe(query,null,update =>
            {
                history.Add(update);
                Rejected(Ok(viewer.GetService<IOperationApi>()).BeginOperation(new OperationRequest(a,"nested",local,"illegal")),CoreErrorCode.NotAuthorized);
            }));
            Require(history.Single().Kind == StateUpdateKind.Baseline, "No initial table");
            var initial = history[0].After;
            var tx = Begin(source,a,"insert");
            var step = Ok(service.WriteTable(tx,target,new Revision(0),new TablePatch<Fields>(Change("r",RowChange.Insert,"name","initial"))));
            Require(step.Equals(Ok(service.WriteTable(tx,target,new Revision(0),new TablePatch<Fields>(Change("r",RowChange.Update,"counter",3))))), "Multiple writes split one target");
            Require(Ok(service.ReadTable(query)).Rows.Count == 0 && history.Count == 1, "Draft escaped early");
            Require((long)Ok(service.ReadTable(new TableQuery<Fields>(target,staged:tx))).Rows["r"]["counter"]! == 3L, "Missing own changes");
            Rejected(other.ReadTable(new TableQuery<Fields>(target,staged:tx)),CoreErrorCode.NotAuthorized);
            Require(Commit(source,tx).Status == OperationStatus.Committed, "Insert failed");
            Require(history.Count == 2 && history.Last().ChangedRows.SequenceEqual(new[]{"r"}) && !history.Last().Snapshot.Rows["r"].ContainsKey("counter"),"Incorrect filtered notification");
            Require(Ok(service.ReadTable(second)).Rows.Count == 0, "Sibling choice was written");
            Rejected(other.ReadTable(new TableQuery<Fields>(target,new[]{"counter"})),CoreErrorCode.NotAuthorized);
            var competing = Begin(source,a,"stale");
            Ok(service.WriteTable(competing,target,new Revision(1),new TablePatch<Fields>(Change("r",RowChange.Update,"name","lost"))));
            var winning = Begin(source,a,"private");
            Ok(service.WriteTable(winning,target,new Revision(1),new TablePatch<Fields>(Change("r",RowChange.Update,"counter",4))));
            Require(Commit(source,winning).Status == OperationStatus.Committed, "Second commit failed");
            Require(history.Last().ChangedRows.Count == 0, "Private-only changes exposed row IDs");
            var operations = Ok(source.GetService<IOperationApi>());
            Rejected(operations.Commit(competing), CoreErrorCode.StaleRevision);
            Require(Ok(operations.GetOperationResult(competing.Operation)).Status == OperationStatus.Rejected,"Stale receipt missing");
            Require((string)Ok(service.ReadTable(query)).Rows["r"]["name"]! == "initial", "Stale write modified the row");
            var bad = Begin(viewer,a,"denied");
            Rejected(other.WriteTable(bad,target,new Revision(2),new TablePatch<Fields>(Change("r",RowChange.Update,"counter",9))),CoreErrorCode.NotAuthorized);
            Ok(Ok(viewer.GetService<IOperationApi>()).Cancel(bad,CancelReason.Requested));
            subscription.Dispose();
            StateUpdateKind? rebased = null;
            using var resumed = Ok(other.Observe(query,initial,update => rebased = update.Kind));
            Require(rebased == StateUpdateKind.Rebased,"Missed revisions did not trigger a baseline");
            Ok(lifetime.CloseInteraction(a));
            Require(Ok(source.GetScope(ScopeKind.Interaction,battle,local)).Equals(b),"Wrong remaining selection");
            Rejected(service.ReadTable(query),CoreErrorCode.ScopeClosed);
            world.Scopes.Close(battle);
            Require(frames.FindIndex(e=>e.Scope.Equals(b) && e.Kind==ScopeChangeKind.Closed) <
                frames.FindIndex(e=>e.Scope.Equals(battle) && e.Kind==ScopeChangeKind.Closed),"Parents closed before children");
            var next = world.Scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,"second");
            Require(next.Generation > battle.Generation && world.Scopes.IsLive(adventure),"Wrong second battle lifetime");
            var endings = new BattleEndTracker();
            var oldAnimation = new object();
            var newAnimation = new object();
            endings.Remember(oldAnimation,battle);
            endings.Remember(newAnimation,next);
            Require(!endings.Completes(oldAnimation,next) && endings.Completes(newAnimation,next) &&
                !endings.Completes(newAnimation,next),"Delayed or repeated native completion closed a different battle");
            viewer.Close(); source.Close(); world.Close();
            Rejected(service.ReadTable(second),CoreErrorCode.ScopeClosed);
            Console.WriteLine("PASS scope identity, sibling writes, authority, staged reads, subscription cursors and teardown");
        }

        internal static void Random(string path)
        {
            var world = new RoundServices("random", 1, path, Console.WriteLine);
            var owner = world.Bind("Rewards","Provider");
            var other = world.Bind("Study","Viewer");
            var api = Ok(owner.GetService<IRandomApi>());
            var root = world.Scopes.Root;
            var stream = Ok(api.OpenStream(root,OwnerRef.System,"draw",42,3));
            var pool = Ok(api.SetPool(stream,new Revision(0),new[]{new RandomCandidate("a",1),new RandomCandidate("b",3),new RandomCandidate("zero",0)}));
            var request = new RandomDrawRequest(stream,pool,2,false);
            var preview = Ok(api.Preview(request));
            Require(preview.Candidates.Distinct().Count()==2 && !preview.Candidates.Contains("zero") &&
                Ok(api.Preview(request)).Candidates.SequenceEqual(preview.Candidates) && Ok(api.Read(stream)).Cursor==0,"Preview changed the stream");
            var tx = Begin(owner,root,"commit-draw");
            var actual = Ok(api.Draw(tx,request));
            Rejected(api.SetPool(stream,pool,new[]{new RandomCandidate("later")}),CoreErrorCode.Conflict);
            var concurrent = Begin(owner,root,"overlap");
            Rejected(api.Draw(concurrent,request),CoreErrorCode.Conflict);
            Ok(Ok(owner.GetService<IOperationApi>()).Cancel(concurrent,CancelReason.Requested));
            Require(actual.Candidates.SequenceEqual(preview.Candidates) && ReferenceEquals(actual,Ok(api.Draw(tx,request))),"Draw/preview or replay diverged");
            Require(Commit(owner,tx).Status == OperationStatus.Committed && ReferenceEquals(actual,Ok(api.GetReceipt(stream,tx.Operation))),"Missing committed draw");
            var cursor = Ok(api.Read(stream)).Cursor;
            var bad = Begin(owner,root,"failed-draw");
            var invalid = Ok(api.Draw(bad,new RandomDrawRequest(stream,new Revision(0),1,false)));
            Require(invalid.Failure?.Code == CoreErrorCode.StaleRevision && invalid.ChargedUses==1,"Invalid draw did not report charge");
            Require(Commit(owner,bad).Status==OperationStatus.Committed && Ok(api.Read(stream)).Cursor==cursor && Ok(api.Read(stream)).Remaining==1,"Incorrect failed draw effects");
            var cancel = Begin(owner,root,"cancelled-draw");
            Ok(api.Draw(cancel,new RandomDrawRequest(stream,pool,4,true)));
            Ok(Ok(owner.GetService<IOperationApi>()).Cancel(cancel,CancelReason.Requested));
            Require(Ok(api.Read(stream)).Remaining==1 && Ok(api.Read(stream)).Cursor==cursor,"Cancelled draw spent uses");
            var foreign=Begin(other,root,"foreign");
            Rejected(Ok(other.GetService<IRandomApi>()).Draw(foreign,request),CoreErrorCode.NotAuthorized);
            var lost=Begin(owner,root,"authority");
            world.Scopes.Authority=()=>false;
            Rejected(api.Draw(lost,request),CoreErrorCode.NotAuthorized);
            world.Scopes.Authority=()=>true;
            other.Close(); owner.Close(); world.Close();
            Console.WriteLine("PASS weighted sampling, preview, cancellation, failure charge, idempotence and authority");
        }
    }
}
