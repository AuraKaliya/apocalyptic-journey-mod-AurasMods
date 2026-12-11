using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Stage02.Tests
{
    public static partial class TransactionContractChecks
    {
        private sealed class Fixture : IDisposable
        {
            internal readonly string Root;
            internal readonly ScopeCatalog Scopes;
            internal readonly SessionAccess Access;
            internal readonly OperationCoordinator Coordinator;
            internal readonly SystemFileStore Store;
            internal readonly IOperationApi Operations;
            internal readonly ISystemFileApi Files;
            internal readonly List<string> Log = new List<string>();

            internal Fixture(string root, Action<OperationId,int>? interrupt = null, string player = "A", bool authority = true,
                bool profileReady = true, string provider = "Tests")
            {
                Root = root;
                Directory.CreateDirectory(Root);
                Scopes = new ScopeCatalog("transaction-contract", 7, Log.Add)
                { LocalPlayer = new OwnerRef(OwnerKind.Player,player), Authority = () => authority, ProfileReady = profileReady };
                Access = new SessionAccess(Scopes, provider, "Runtime", Log.Add);
                Coordinator = new OperationCoordinator(root, Log.Add, interrupt);
                Store = new SystemFileStore(root, Coordinator);
                Operations = Coordinator.Bind(Access);
                Files = Store.Bind(Access);
                Ok(Files.RegisterSystemFile(new SystemFileSchema("Ledger", 2, new[]
                {
                    new SystemFileField("value",FileValueKind.Integer),
                    new SystemFileField("enabled",FileValueKind.Boolean,false,"true"),
                    new SystemFileField("info",FileValueKind.Object,false),
                    new SystemFileField("/info/name",FileValueKind.String)
                }, legacyVersionField:"version",legacyMarkers:new[]{"value","oldValue"})));
                Ok(Files.RegisterDataMigration("Ledger",1,2,"OldValueToValue", json =>
                {
                    var body = JObject.Parse(json);
                    if (body["oldValue"] == null) return Result<string>.Failure(CoreErrorCode.InvalidInput,"Missing oldValue.");
                    body["value"] = body["oldValue"]!.DeepClone(); body.Remove("oldValue");
                    return Result<string>.Success(body.ToString(Formatting.None));
                }));
            }

            internal SystemFileId Id(string document, OwnerRef? owner = null) => new SystemFileId("Ledger",document,owner ?? Access.LocalPlayer);
            internal string PathFor(SystemFileId file) => Path.Combine(Root,SystemFileStore.Relative(Access.Provider.Value,file).Replace('/',Path.DirectorySeparatorChar));
            internal ISystemFileSession New(string document, int value, OwnerRef? owner = null) =>
                Ok(Files.CreateSystemFile(Id(document, owner),new JObject { ["value"]=value }.ToString()));
            internal OperationRequest Request(string intent, IReadOnlyDictionary<string,long>? expected = null, ScopeRef? scope = null) =>
                new OperationRequest(scope ?? Access.Runtime,intent,Access.LocalPlayer,"write",expectedRevisions:expected);
            internal IWriteTransaction Start(string intent, IReadOnlyDictionary<string,long>? expected = null, ScopeRef? scope = null) =>
                Ok(Operations.BeginOperation(Request(intent,expected,scope))).Transaction!;
            internal void Save(IStagingContext tx, ISystemFileSession file, long revision = 0) => Ok(Files.SaveSystemFile(tx,file,new Revision(revision)));
            public void Dispose() => Access.Close();
        }

        private static T Ok<T>(Result<T> value)
        {
            if (!value.IsSuccess) throw new InvalidOperationException(value.Error.Code + ": " + value.Error.Message);
            return value.Value;
        }
        private static void Error<T>(Result<T> value, CoreErrorCode expected)
        {
            if (value.IsSuccess || value.Error.Code != expected) throw new InvalidOperationException("Expected " + expected +
                ", got " + (value.IsSuccess ? "success" : value.Error.Code + ": " + value.Error.Message));
        }
        private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
        private sealed class Fake : IWriteTransaction
        {
            public OperationId Operation { get; }
            public ScopeRef Scope { get; }
            internal Fake(IStagingContext original) { Operation=original.Operation; Scope=original.Scope; }
        }

        public static void Run(string fixtureRoot)
        {
            CheckOperations(Path.Combine(fixtureRoot,"operations"));
            CheckActions(Path.Combine(fixtureRoot,"actions"));
            CheckFiles(Path.Combine(fixtureRoot,"files"));
            CheckPresetManagement(Path.Combine(fixtureRoot,"preset-management"));
            CheckActionFiles(Path.Combine(fixtureRoot,"action-files"));
            CheckSharedDeclarations(Path.Combine(fixtureRoot,"holders"));
            CheckTableRevisions(Path.Combine(fixtureRoot,"table-revision"));
            CheckRecovery(Path.Combine(fixtureRoot,"recovery"));
            CheckLegacy(Path.Combine(fixtureRoot,"legacy"));
            Console.WriteLine("PASS operations, explicit local actions, file leases, migration, owner-authorized recovery and bounded receipts");
        }

        private static void CheckOperations(string root)
        {
            using var f = new Fixture(root);
            var tx = Ok(f.Operations.BeginOperation(new OperationRequest(f.Access.Runtime,"canonical",f.Access.LocalPlayer,"sum","{\"y\":2,\"x\":1}"))).Transaction!;
            var equal = Ok(f.Operations.BeginOperation(new OperationRequest(f.Access.Runtime,"canonical",f.Access.LocalPlayer,"sum","{\"x\":1,\"y\":2}")));
            Check(!equal.IsNew && equal.Operation.Equals(tx.Operation),"Equivalent intent created a second transaction.");
            Error(f.Operations.BeginOperation(new OperationRequest(f.Access.Runtime,"canonical",f.Access.LocalPlayer,"sum","{\"x\":3}")),CoreErrorCode.Conflict);
            int applied=0, notified=0, cleaned=0;
            Ok(f.Coordinator.StageMemory(f.Access,tx,"field",() => Result<Unit>.Success(Unit.Value),() => applied++,() => notified++,() => cleaned++));
            using (ExecutionGuard.Restrict(f.Access))
            {
                Error(f.Operations.BeginOperation(f.Request("nested")),CoreErrorCode.NotAuthorized);
                Error(f.Operations.Commit(tx),CoreErrorCode.NotAuthorized);
                Error(f.Operations.SubmitAction(new ActionRequest<int>(f.Access.Runtime,"hidden",f.Access.LocalPlayer,"none",1)),CoreErrorCode.NotAuthorized);
                Error(f.Coordinator.ValidateStaging(f.Access,tx),CoreErrorCode.NotAuthorized);
            }
            Error(f.Operations.Commit(new Fake(tx)),CoreErrorCode.NotAuthorized);
            var restricted=Ok(f.Coordinator.CreateStaging(tx,f.Access));
            Check(!(restricted is IWriteTransaction),"Restricted step received commit authority.");
            using (ExecutionGuard.Restrict(f.Access,restricted))
            {
                Ok(f.Coordinator.ValidateStaging(f.Access,restricted));
                Error(f.Coordinator.ValidateStaging(f.Access,tx),CoreErrorCode.NotAuthorized);
            }
            f.Coordinator.CloseStaging(restricted);
            Error(f.Coordinator.ValidateStaging(f.Access,restricted),CoreErrorCode.ScopeClosed);
            Check(Ok(f.Operations.Commit(tx)).Status==OperationStatus.Committed,"Commit failed.");
            Ok(f.Operations.Commit(tx));
            Check(applied==1 && notified==1 && cleaned==1,"Double commit or callbacks ran twice.");
            var child=Ok(f.Coordinator.RunChild(f.Access,tx.Operation,f.Access.Runtime,"child","{}", _ => Result<Unit>.Failure(CoreErrorCode.Conflict,"intent rejected")));
            Check(child.Status==OperationStatus.Rejected && child.Parent!.Value.Equals(tx.Operation),"Child failure changed the parent outcome.");
            Check(Ok(f.Operations.GetOperationResult(tx.Operation)).Status==OperationStatus.Committed,"Parent receipt was replaced.");
            var duplicate=Ok(f.Coordinator.RunChild(f.Access,tx.Operation,f.Access.Runtime,"child","{}", _ => throw new InvalidOperationException("Repeating a child re-executed it.")));
            Check(duplicate.Operation.Equals(child.Operation),"Child replay returned another ID.");
            Error(f.Coordinator.RunChild(f.Access,tx.Operation,f.Access.Runtime,"child","{\"changed\":1}", _ => Result<Unit>.Success(Unit.Value)), CoreErrorCode.Conflict);

            var rejected=f.Start("preflight");
            Ok(f.Coordinator.StageMemory(f.Access,rejected,"first",() => Result<Unit>.Success(Unit.Value),() => applied++));
            Ok(f.Coordinator.StageMemory(f.Access,rejected,"second",() => Result<Unit>.Failure(CoreErrorCode.StaleRevision,"stale"),() => applied++));
            Error(f.Operations.Commit(rejected),CoreErrorCode.StaleRevision);
            Check(applied==1 && Ok(f.Operations.GetOperationResult(rejected.Operation)).Status==OperationStatus.Rejected,"A preflight rejection partially applied.");
            var unknown=f.Start("unknown revision",new Dictionary<string,long>{{"not-staged",1}});
            Error(f.Operations.Commit(unknown),CoreErrorCode.InvalidInput);

            var scope=Ok(f.Access.OpenInteraction(f.Access.Runtime,f.Access.LocalPlayer,"choice"));
            var ephemeral=f.Start("scope lifetime",scope:scope);
            Ok(f.Coordinator.StageMemory(f.Access,ephemeral,"hold",()=>Result<Unit>.Success(Unit.Value),()=>applied++,onFinish:()=>cleaned++));
            Ok(f.Access.CloseInteraction(scope));
            Error(f.Operations.GetOperationResult(ephemeral.Operation),CoreErrorCode.SourceUnavailable);
            Check(cleaned==2 && applied==1,"Closing a scope leaked a draft or applied it.");
            var temporary=f.Start("cancel");
            Check(Ok(f.Operations.Cancel(temporary,CancelReason.Requested)).Status==OperationStatus.Cancelled,"Cancel failed.");
            var usage=f.Coordinator.CacheUsage;
            Check(usage.Active==0 && usage.PayloadBytes==0,"Terminal operations retain active handles or payload buffers.");
            f.Access.Close();
            Check(f.Coordinator.CacheUsage.TransientReceipts==0,"Ended module retained volatile receipts.");
        }

        private static void CheckActions(string root)
        {
            using var f=new Fixture(root);
            var endpoint=new SessionAccess(f.Scopes,"ThirdParty","Logic",f.Log.Add);
            var api=f.Coordinator.Bind(endpoint);
            int score=0;
            var spec=new LocalActionSpec("Score",2,ScopeKind.Runtime,"score.v2","scoreboard");
            var handle=Ok(api.RegisterLocalAction<int>(spec,(stage,input) =>
            {
                Error(api.BeginOperation(f.Request("unauthorized-handler")),CoreErrorCode.NotAuthorized);
                var change=f.Coordinator.StageMemory(endpoint,stage,"scoreboard",()=>Result<Unit>.Success(Unit.Value),()=>score+=input.Payload,currentRevision:()=>score);
                return change.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(change.Error);
            }));
            var repeated=Ok(api.RegisterLocalAction<int>(spec,(_,__) => throw new InvalidOperationException("Equivalent registration replaced original.")));
            Check(handle==repeated,"Equivalent action was registered twice.");
            Error(api.RegisterLocalAction<int>(new LocalActionSpec("Score",3,ScopeKind.Runtime,"score.v3"),(_,__)=>Result<Unit>.Success(Unit.Value)),CoreErrorCode.Conflict);
            ActionRequest<int> Request(string id,string target,int version,long expected,int amount=3) => new ActionRequest<int>(
                f.Access.Runtime,id,f.Access.LocalPlayer,handle.Kind,amount,new Dictionary<string,long>{{"scoreboard",expected}},version,target);
            Error(f.Operations.SubmitAction(Request("wrong-target","wrong",2,0)),CoreErrorCode.InvalidInput);
            Error(f.Operations.SubmitAction(Request("wrong-version","scoreboard",1,0)),CoreErrorCode.UnsupportedVersion);
            var operation=Ok(f.Operations.SubmitAction(Request("once","scoreboard",2,0)));
            Check(score==3 && Ok(f.Operations.GetOperationResult(operation)).Status==OperationStatus.Committed,"Third-party action did not commit.");
            var stale=Ok(f.Operations.SubmitAction(Request("stale","scoreboard",2,0)));
            Check(Ok(f.Operations.GetOperationResult(stale)).Status==OperationStatus.Rejected && score==3,"Stale action changed the actual target.");
            Error(f.Operations.UnregisterLocalAction(handle),CoreErrorCode.NotAuthorized);
            Ok(api.UnregisterLocalAction(handle));
            Check(Ok(f.Operations.SubmitAction(Request("once","scoreboard",2,0))).Equals(operation) && score==3,"Replay after unregister repeated an action.");
            Error(f.Operations.SubmitAction(Request("once","scoreboard",2,0,9)),CoreErrorCode.Conflict);
            Error(f.Operations.SubmitAction(Request("new","scoreboard",2,3)),CoreErrorCode.CapabilityUnavailable);
            endpoint.Close();
        }
    }
}
