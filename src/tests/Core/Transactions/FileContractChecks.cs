using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json.Linq;

namespace Aura.Runtime.Tests
{
    public static partial class TransactionContractChecks
    {
        private static void CheckFiles(string root)
        {
            using var f=new Fixture(root);
            var first=f.New("first",1); var second=f.New("second",2);
            Check(ReferenceEquals(first,Ok(f.Files.OpenSystemFile(f.Id("first")))),"One writer was opened twice.");
            Check(!File.Exists(f.PathFor(f.Id("first"))),"Creating a draft wrote its target.");
            var expected=new Dictionary<string,long>{{OperationTargets.File(f.Access.Provider,f.Id("first")),0},{OperationTargets.File(f.Access.Provider,f.Id("second")),0}};
            var tx=f.Start("save both",expected); f.Save(tx,first); f.Save(tx,second);
            Check(!File.Exists(f.PathFor(f.Id("first"))),"Staging wrote a file.");
            var receipt=Ok(f.Operations.Commit(tx));
            Check(receipt.Status==OperationStatus.Committed && receipt.Steps.All(s=>s.Applied && s.AfterRevision==1 && s.BeforeRevision==0) &&
                receipt.Steps.Select(s=>s.ObjectId).OrderBy(x=>x).SequenceEqual(expected.Keys.OrderBy(x=>x)),"Missing file participant identities or versions.");
            Check(f.Coordinator.CacheUsage==(0,0,0L),"Persistent receipt retained file bytes, a session or an in-memory receipt.");
            var ledger=JObject.Parse(File.ReadAllText(Path.Combine(root,"Operations",tx.Operation.Value+".json")));
            Check(((JArray)ledger["Steps"]!).All(s=>s["Contents"]==null),"Terminal journal retained full file snapshots.");
            Check(!Ok(f.Operations.BeginOperation(f.Request("save both",expected))).IsNew,"Durable intent re-opened.");
            Check(Ok(f.Files.ReadSystemFile(first)).Revision.Value==1 && !Ok(f.Files.ReadSystemFile(first)).IsDirty,"Committed file handle stayed dirty.");
            var reader=Ok(f.Files.OpenSystemFile(f.Id("first"),true));
            Check(reader.Scope.Equals(first.Scope) && reader.IsReadOnly,"A reader failed to share the actual file lifecycle.");
            Error(f.Files.ReplaceDraft(reader,"{}"),CoreErrorCode.NotAuthorized);
            Ok(f.Files.ReplaceDraft(first,"{\"value\":8,\"extension\":{\"unavailable\":true}}"));
            var old=new Dictionary<string,long>{{OperationTargets.File(f.Access.Provider,f.Id("first")),0}};
            var stale=f.Start("stale expected file",old); f.Save(stale,first,1);
            var staleResult=f.Operations.Commit(stale);
            Error(staleResult,CoreErrorCode.StaleRevision);
            Check(staleResult.Error.CurrentRevision==1 && (int)JObject.Parse(File.ReadAllText(f.PathFor(f.Id("first"))))["payload"]!["value"]! == 1,
                "A stale expected revision overwrote the file or concealed the actual revision.");
            Error(f.Files.CloseSystemFile(first,DirtyFilePolicy.RequireClean),CoreErrorCode.Conflict);
            var close=f.Start("save on close");
            Ok(f.Files.CloseSystemFile(first,DirtyFilePolicy.Save,close)); Ok(f.Operations.Commit(close));
            Error(f.Files.ReadSystemFile(first),CoreErrorCode.ScopeClosed);
            Check(f.Scopes.IsLive(reader.Scope),"Closing one file handle destroyed an active reader.");
            var refreshed=Ok(f.Files.ReadSystemFile(reader));
            Check(refreshed.Revision.Value==2 && (int)JObject.Parse(refreshed.Json)["value"]! == 8,"A live reader kept the old committed revision.");
            Ok(f.Files.CloseSystemFile(reader,DirtyFilePolicy.RequireClean));
            Check(!f.Scopes.IsLive(reader.Scope),"Last close leaked the file scope.");
            var reopened=Ok(f.Files.OpenSystemFile(f.Id("first")));
            var snapshot=Ok(f.Files.ReadSystemFile(reopened));
            Check(!reader.Scope.Equals(reopened.Scope) && snapshot.Revision.Value==2 && (bool)JObject.Parse(snapshot.Json)["extension"]!["unavailable"]!,
                "Closed scope was reused or unknown data disappeared.");
            Error(f.Files.ReplaceDraft(reopened,"{\"enabled\":true}"),CoreErrorCode.InvalidInput);
            Error(f.Files.ReplaceDraft(reopened,"{\"value\":7,\"enabled\":null}"),CoreErrorCode.InvalidInput);
            Error(f.Files.ReplaceDraft(reopened,"{\"value\":7,\"info\":{}}"),CoreErrorCode.InvalidInput);
            var mix=f.Start("unsupported mixed durability");
            f.Save(mix,reopened,2);
            Error(f.Coordinator.StageMemory(f.Access,mix,"volatile",()=>Result<Unit>.Success(Unit.Value),()=>throw new Exception("unexpected apply")),CoreErrorCode.UnsupportedBoundary);
            Error(f.Operations.Commit(mix),CoreErrorCode.UnsupportedBoundary);
            Check(Ok(f.Files.ReadSystemFile(reopened)).Revision.Value==2,"Unsupported mixed write committed its first participant.");
            var otherOwner=f.Id("first",new OwnerRef(OwnerKind.Player,"private-B"));
            Error(f.Files.OpenSystemFile(otherOwner,true),CoreErrorCode.NotAuthorized);
        }

        // Called by the runner in its own OS process. This is the only code that terminates a process.
        public static void SeedAndExit(string root)
        {
            using var f=new Fixture(root,(id,index)=>
            {
                if (index!=0) return;
                File.WriteAllText(Path.Combine(root,"interrupted-operation.txt"),id.Value);
                Console.WriteLine("INTERRUPTED after durable participant 0 and before its journal acknowledgement: "+id);
                Console.Out.Flush();
                Environment.Exit(73);
            });
            var tx=f.Start("kill after first");
            f.Save(tx,f.New("left",10)); f.Save(tx,f.New("right",20));
            f.Operations.Commit(tx);
            throw new InvalidOperationException("Fault observer missed the first write.");
        }

        public static void RecoverAfterExit(string root)
        {
            var id=new OperationId(File.ReadAllText(Path.Combine(root,"interrupted-operation.txt")));
            var path=Path.Combine(root,"Operations",id.Value+".json");
            var prepared=JObject.Parse(File.ReadAllText(path));
            Check(!(bool)prepared["Steps"]![0]!["Applied"]! && (int)prepared["Status"]! == (int)OperationStatus.Accepted,
                "The seed process did not exit inside the unacknowledged write window.");
            using var f=new Fixture(root);
            var result=Ok(f.Operations.GetOperationResult(id));
            Check(result.Status==OperationStatus.Committed && result.Steps.All(s=>s.Applied),"Reopened process did not complete both participants.");
            Check(f.Log.Count(s=>s.Contains("event=operation.participant-written"))==1 && f.Log.Any(s=>s.Contains(" index=1 ")),"Recovery repeated an already visible effect.");
            foreach(var pair in new[]{("left",10),("right",20)})
            {
                var actual=Ok(f.Files.ReadSystemFile(Ok(f.Files.OpenSystemFile(f.Id(pair.Item1),true))));
                Check(actual.Revision.Value==1 && (int)JObject.Parse(actual.Json)["value"]! == pair.Item2,"Recovered asset or revision differs.");
            }
            f.Coordinator.RecoverAuthorized(f.Access);
            Check(f.Log.Count(s=>s.Contains("event=operation.participant-written"))==1,"Repeated recovery performed another write.");
            Console.WriteLine("RECOVERED "+id+" with one missing participant, preserving both revisions.");
        }

        private static void CheckRecovery(string root)
        {
            var team=new OwnerRef(OwnerKind.Team,"party");
            for (int stop=0;stop<2;stop++)
            {
                string data=Path.Combine(root,"phase-"+stop);
                OperationId operation; string leftPath,rightPath; byte[] leftBytes;
                using (var first=new Fixture(data,(_,index)=>{if(index==stop)throw new IOException("simulated loss of acknowledgement");}))
                {
                    var tx=first.Start("persistent");
                    first.Save(tx,first.New("left",21)); first.Save(tx,first.New("right",45,team));
                    var result=Ok(first.Operations.Commit(tx)); operation=tx.Operation;
                    Check(result.Status==OperationStatus.NeedsReconciliation,"Injected interruption was reported as committed.");
                    leftPath=first.PathFor(first.Id("left"));rightPath=first.PathFor(first.Id("right",team));leftBytes=File.ReadAllBytes(leftPath);
                    Check(first.Coordinator.CacheUsage==(0,0,0L),"Pending recovery pinned live sessions or file payloads in memory.");
                }
                using(var wrong=new Fixture(data,player:"B"))
                {
                    Check(!wrong.Log.Any(s=>s.Contains("participant-written")) && File.ReadAllBytes(leftPath).SequenceEqual(leftBytes),"Wrong profile repaired a private operation.");
                    Error(wrong.Operations.GetOperationResult(operation),CoreErrorCode.NotAuthorized);
                }
                using(var client=new Fixture(data,authority:false))
                    Check(!client.Log.Any(s=>s.Contains("participant-written")),"Client repaired a shared participant.");
                using(var unknown=new Fixture(data,profileReady:false))
                {
                    Check(!unknown.Log.Any(s=>s.Contains("participant-written")),"An unresolved local identity repaired a journal.");
                    unknown.Scopes.ProfileReady=true;
                    unknown.Scopes.RecoveryAuthority=()=>false;
                    unknown.Coordinator.RecoverAuthorized(unknown.Access);
                    Check(!unknown.Log.Any(s=>s.Contains("participant-written")),"Offline menu repaired a shared participant.");
                }
                Check(File.Exists(rightPath)==(stop==1),"Unauthorized recovery changed the second participant.");
                using(var recovered=new Fixture(data))
                {
                    Check(Ok(recovered.Operations.GetOperationResult(operation)).Status==OperationStatus.Committed,"Authorized recovery did not complete the intent.");
                    Check(recovered.Log.Count(s=>s.Contains("participant-written"))==(stop==0?1:0),"Recovery repeated a previously written participant.");
                    Check(File.ReadAllBytes(leftPath).SequenceEqual(leftBytes),"Recovery rewrote the first file.");
                }
            }

            string divergence=Path.Combine(root,"divergence"); string right; OperationId divergent;
            using(var f=new Fixture(divergence,(_,index)=>{if(index==0)throw new IOException("pause");}))
            {
                var tx=f.Start("competing external edit");
                f.Save(tx,f.New("left",1)); f.Save(tx,f.New("right",2)); Ok(f.Operations.Commit(tx));
                divergent=tx.Operation; right=f.PathFor(f.Id("right"));
            }
            var evidence=new byte[]{1,2,99,7};
            File.WriteAllBytes(right,evidence);
            using(var f=new Fixture(divergence))
            {
                Check(Ok(f.Operations.GetOperationResult(divergent)).Status==OperationStatus.NeedsReconciliation &&
                    File.ReadAllBytes(right).SequenceEqual(evidence),"Recovery overwrote a value matching neither before nor after.");
                var independent=f.Start("independent"); f.Save(independent,f.New("unrelated",4)); Ok(f.Operations.Commit(independent));
                var blocked=f.Start("reserved");
                var original=Ok(f.Files.OpenSystemFile(f.Id("left")));
                Error(f.Files.ReadSystemFile(original),CoreErrorCode.NeedsReconciliation);
                Ok(f.Files.ReplaceDraft(original,"{\"value\":81}")); f.Save(blocked,original,1);
                Error(f.Operations.Commit(blocked),CoreErrorCode.NeedsReconciliation);
            }
        }
    }
}
