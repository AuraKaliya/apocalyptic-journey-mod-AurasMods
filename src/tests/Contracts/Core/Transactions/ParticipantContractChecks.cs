using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Tables;
using Newtonsoft.Json.Linq;

namespace Aura.Stage02.Tests
{
    public static partial class TransactionContractChecks
    {
        private static void CheckActionFiles(string root)
        {
            using var f=new Fixture(root);
            var a=f.New("a",1); var b=f.New("b",2);
            var seed=f.Start("initial"); f.Save(seed,a); f.Save(seed,b); Ok(f.Operations.Commit(seed));
            Ok(f.Files.ReplaceDraft(a,"{\"value\":19}"));
            var cancellation=f.Start("cancel isolated replacement");
            Ok(f.Files.SaveSystemFile(cancellation,a,new Revision(1),"{\"value\":90}"));
            Ok(f.Operations.Cancel(cancellation,CancelReason.Requested));
            int Read(ISystemFileSession file) => (int)JObject.Parse(Ok(f.Files.ReadSystemFile(file)).Json)["value"]!;
            Check(Read(a)==19 && Ok(f.Files.ReadSystemFile(a)).IsDirty,"Cancel changed the unrelated file draft.");
            var register=Ok(f.Operations.RegisterLocalAction<int>(new LocalActionSpec("Transfer",1,ScopeKind.Runtime,"transfer.v1","both"),(stage,request)=>
            {
                Error(f.Files.ReplaceDraft(a,"{\"value\":99}"),CoreErrorCode.NotAuthorized);
                var first=f.Files.SaveSystemFile(stage,a,new Revision(1),"{\"value\":31}");
                if (!first.IsSuccess) return Result<Unit>.Failure(first.Error);
                Check(Read(a)==19,"Staging the first participant mutated its live draft.");
                if(request.Payload<0)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"second participant rejected");
                var second=f.Files.SaveSystemFile(stage,b,new Revision(1),"{\"value\":32}");
                return second.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(second.Error);
            }));
            var expected=new Dictionary<string,long>{{OperationTargets.File(f.Access.Provider,a.File),1},{OperationTargets.File(f.Access.Provider,b.File),1}};
            ActionRequest<int> Request(string id,int value)=>new ActionRequest<int>(f.Access.Runtime,id,f.Access.LocalPlayer,register.Kind,value,expected,target:"both");
            var rejected=Ok(f.Operations.SubmitAction(Request("reject-group",-1)));
            Check(Ok(f.Operations.GetOperationResult(rejected)).Status==OperationStatus.Rejected && Read(a)==19 && Read(b)==2,"Failed group published partial drafts.");
            var intent=Request("once-group",1); var committed=Ok(f.Operations.SubmitAction(intent));
            var receipt=Ok(f.Operations.GetOperationResult(committed)); Check(receipt.Status==OperationStatus.Committed && receipt.Steps.Count==2,"Real registered action did not persist both documents.");
            Check(Ok(f.Operations.SubmitAction(intent)).Equals(committed) && Read(a)==31 && Read(b)==32 &&
                Ok(f.Files.ReadSystemFile(a)).Revision.Value==2 && Ok(f.Files.ReadSystemFile(b)).Revision.Value==2,"Durable action replay repeated a write.");
        }

        private static void CheckSharedDeclarations(string root)
        {
            using var f=new Fixture(root);
            var one=new SessionAccess(f.Scopes,"Provider","A",f.Log.Add); var two=new SessionAccess(f.Scopes,"Provider","B",f.Log.Add);
            var a=f.Coordinator.Bind(one);var b=f.Coordinator.Bind(two); var af=f.Store.Bind(one);var bf=f.Store.Bind(two);
            int aCalls=0,bCalls=0,migrationsA=0,migrationsB=0;
            var spec=new LocalActionSpec("Increment",1,ScopeKind.Runtime,"increment.v1");
            var h=Ok(a.RegisterLocalAction<int>(spec,(_,__)=>{aCalls++;return Result<Unit>.Success(Unit.Value);}));
            Check(h==Ok(b.RegisterLocalAction<int>(spec,(_,__)=>{bCalls++;return Result<Unit>.Success(Unit.Value);})),"Equal provider actions failed to share their identity.");
            Error(b.RegisterLocalAction<int>(new LocalActionSpec("Increment",2,ScopeKind.Runtime,"increment.v2"),(_,__)=>Result<Unit>.Success(Unit.Value)),CoreErrorCode.Conflict);
            var schema=new SystemFileSchema("History",2,new[]{new SystemFileField("value",FileValueKind.Integer)},legacyVersionField:"v");
            Ok(af.RegisterSystemFile(schema));Ok(bf.RegisterSystemFile(schema));
            Error(bf.RegisterSystemFile(new SystemFileSchema("History",3,schema.Fields)),CoreErrorCode.Conflict);
            Ok(af.RegisterDataMigration("History",1,2,"upgrade",j=>{migrationsA++;return Result<string>.Success(j);}));
            Ok(bf.RegisterDataMigration("History",1,2,"upgrade",j=>{migrationsB++;return Result<string>.Success(j);}));
            Error(bf.RegisterDataMigration("History",1,2,"other",Result<string>.Success),CoreErrorCode.Conflict);
            var before=Ok(f.Operations.SubmitAction(new ActionRequest<int>(f.Access.Runtime,"before",f.Access.LocalPlayer,h.Kind,1)));
            Check(aCalls==1 && bCalls==0,"Provider action dispatched to more than one module.");
            var parent=f.Start("parent");Ok(f.Operations.Commit(parent));
            int completed=0;
            var child=Ok(f.Coordinator.RunChild(one,parent.Operation,f.Access.Runtime,"stable","{\"v\":1}",_=>{completed++;return Result<Unit>.Success(Unit.Value);}));
            one.Close();
            var reused=Ok(f.Coordinator.RunChild(two,parent.Operation,f.Access.Runtime,"stable","{\"v\":1}",_=>{completed++;return Result<Unit>.Success(Unit.Value);}));
            Check(reused.Operation.Equals(child.Operation) && completed==1,"A surviving holder re-executed the original child.");
            Error(b.GetOperationResult(child.Operation),CoreErrorCode.NotAuthorized);
            Error(f.Coordinator.RunChild(two,parent.Operation,f.Access.Runtime,"stable","{\"v\":2}",_=>Result<Unit>.Success(Unit.Value)),CoreErrorCode.Conflict);
            Ok(f.Operations.SubmitAction(new ActionRequest<int>(f.Access.Runtime,"after",f.Access.LocalPlayer,h.Kind,1)));
            Check(aCalls==1 && bCalls==1 && Ok(f.Operations.GetOperationResult(before)).Status==OperationStatus.Committed,"The remaining equal action was lost.");
            var id=new SystemFileId("History","remaining",two.LocalPlayer);
            var file=Ok(bf.ImportLegacySystemFile(id,Encoding.UTF8.GetBytes("{\"v\":1,\"value\":2}")));
            Check(migrationsA==0 && migrationsB==1 && Ok(bf.ReadSystemFile(file)).SchemaVersion==2,"Migration used a released registrar.");
            two.Close();
            Error(f.Operations.SubmitAction(new ActionRequest<int>(f.Access.Runtime,"after-final",f.Access.LocalPlayer,h.Kind,1)),CoreErrorCode.CapabilityUnavailable);
        }

        private static void CheckTableRevisions(string root)
        {
            using var f=new Fixture(root);var state=new TableStore(f.Coordinator,f.Log.Add).Bind(f.Access);
            var key=Ok(state.DefineTable(new TableSchema<string>("Scores",1,ScopeKind.Runtime,OwnerKind.Player,TableAuthority.LocalOwner,
                new[]{new TableField("name",FieldKind.Text)},fields=>(string)fields["name"]!)));
            var target=new TableTarget<string>(key,f.Access.Runtime,f.Access.LocalPlayer);
            string keyId=OperationTargets.Table(target);
            var insert=new TablePatch<string>(new RowMutation("r",RowChange.Insert,new Dictionary<string,object?>{{"name","one"}}));
            var stale=f.Start("expected on table",new Dictionary<string,long>{{keyId,7}});
            Ok(state.WriteTable(stale,target,new Revision(0),insert));
            var denied=f.Operations.Commit(stale);Error(denied,CoreErrorCode.StaleRevision);
            Check(denied.Error.CurrentRevision==0 && denied.Error.RelatedIds.Contains(keyId) && Ok(state.ReadTable(new TableQuery<string>(target))).Rows.Count==0,
                "Table did not reject its mismatched explicit revision before writing.");
            var wrong=f.Start("target not participating",new Dictionary<string,long>{{OperationTargets.File(f.Access.Provider,f.Id("other")),0}});
            Ok(state.WriteTable(wrong,target,new Revision(0),insert));Error(f.Operations.Commit(wrong),CoreErrorCode.InvalidInput);
            var valid=f.Start("matching on table",new Dictionary<string,long>{{keyId,0}});
            Ok(state.WriteTable(valid,target,new Revision(0),insert));Ok(f.Operations.Commit(valid));
            Check(Ok(state.ReadTable(new TableQuery<string>(target))).Revision.Value==1,"Correct explicit table revision was rejected.");
        }
    }
}
