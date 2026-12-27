using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Companions;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;

namespace Aura.Companions.Tests
{
    internal static class CompanionProjectionChecks
    {
        private sealed class Host:ICompanionHost
        {
            internal readonly Dictionary<string,string> Roster=new Dictionary<string,string>();
            internal int Added;
            public IReadOnlyDictionary<string,string> Active()=>Roster;
            public Result<Unit> CanAdd(OwnerRef player,string def)=>Roster.Count<2?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,"Full");
            public string Add(OwnerRef player,string def){string id="p"+Added++;Roster[id]=def;return id;}
        }
        private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new Exception(result.Error.Message);
        private static void Check(bool value,string reason){if(!value)throw new Exception(reason);}
        internal static void Run(string root)
        {
            SeatCardChecks.Run();
            Check(CompanionProjectionService.ReceiptPlan(OperationStatus.Accepted,false,29100,30000,29100)==CompanionProjectionService.ReceiptStep.Refresh&&
                CompanionProjectionService.ReceiptPlan(OperationStatus.Accepted,false,29200,30000,30100)==CompanionProjectionService.ReceiptStep.Wait&&
                CompanionProjectionService.ReceiptPlan(OperationStatus.Committed,false,29300,30000,30100)==CompanionProjectionService.ReceiptStep.Consume&&
                CompanionProjectionService.ReceiptPlan(OperationStatus.Committed,true,30000,30000,30100)==CompanionProjectionService.ReceiptStep.Consume&&
                CompanionProjectionService.ReceiptPlan(OperationStatus.Accepted,false,30000,30000,30100)==CompanionProjectionService.ReceiptStep.Expire&&
                CompanionProjectionService.ReceiptPlan(OperationStatus.Accepted,true,30200,30000,30100)==CompanionProjectionService.ReceiptStep.Wait&&
                CompanionProjectionService.ReceiptPlan(OperationStatus.Committed,true,30300,30000,30100)==CompanionProjectionService.ReceiptStep.Consume,
                "payment backoff never delays a local terminal result; expiry stops sending but preserves local settlement");
            Check(CompanionIntentScoring.Urgency(20)==60&&CompanionIntentScoring.Urgency(21)==30&&
                CompanionIntentScoring.Urgency(35)==30&&CompanionIntentScoring.Urgency(36)==0,"recovery urgency boundaries");
            Check(!CompanionIntentScoring.ResourcesAllow("full-magic-and-no-overflow",4,4,1)&&
                CompanionIntentScoring.ResourcesAllow("full-magic-and-no-overflow",4,4,0)&&
                !CompanionIntentScoring.ResourcesAllow("missing-magic-at-least-2",3,4,0)&&
                CompanionIntentScoring.ResourcesAllow("missing-magic-at-least-2",2,4,0),"intent resource eligibility");
            Check(CompanionIntentScoring.Priority(10,"Attack","execute_low_hp",2,160,true,20,30,0,20,false)==56&&
                CompanionIntentScoring.Priority(10,"Attack","execute_low_hp",2,160,true,20,30,0,19,false)==31&&
                CompanionIntentScoring.Priority(10,"Defense","low_hp_or_no_block",2,0,false,20,35,0,0,false)==75&&
                CompanionIntentScoring.Priority(1,"Support","",2,0,false,20,35,12,0,true)==1,
                "intent scoring uses actual hit total, pressure, shield and clamped status penalty");
            var scopes=new ScopeCatalog("projection",1,Console.WriteLine);
            var parent=scopes.Open(ScopeKind.Adventure,scopes.Root,OwnerRef.System,"run");
            var battle=scopes.Open(ScopeKind.Battle,parent,OwnerRef.System,"fight");
            var actor=new SessionAccess(scopes,"Atlas","Projector",Console.WriteLine);
            var other=new OwnerRef(OwnerKind.Player,"guest");
            var operations=new OperationCoordinator(root,Console.WriteLine);
            var source=new Host();long generation=1;OwnerRef controller=actor.LocalPlayer;
            Result<CombatSnapshot> Snapshot(ScopeRef b)=>Result<CombatSnapshot>.Success(new CombatSnapshot(b,1,source.Roster.Select(p=>
                new CombatUnitSnapshot(new CombatUnitRef(b,p.Key,generation),p.Value,controller,CombatTeam.Players,35,35,0,false,Array.Empty<BuffSnapshot>()))));
            var world=new CompanionProjectionService(scopes,operations,Snapshot,source);var api=world.Bind(actor);var ops=operations.Bind(actor);
            var request=new OperationRequest(battle,"cast",actor.LocalPlayer,"Summon");
            var tx=Ok(ops.BeginOperation(request)).Transaction!;
            Ok(api.ProjectUnit(tx,actor.LocalPlayer,"dragon",new CompanionOrigin("individual","play","effect/1")));
            Check(Ok(ops.Commit(tx)).Status==OperationStatus.Committed,"native creation");
            var first=Ok(api.GetProjectionResult(battle,tx.Operation));
            Check(first.Unit.InstanceId=="p0"&&first.Origin?.IndividualId=="individual"&&first.Origin.PlayId=="play"&&source.Added==1,"same source and materialized id");
            Check(!Ok(ops.BeginOperation(request)).IsNew&&source.Added==1,"one payment one summon");
            source.Add(other,"dragon");controller=other;
            var rows=Ok(api.GetUnits(battle));
            Check(rows.Count==2&&rows[0].Owner.Equals(actor.LocalPlayer)&&rows[0].Controller.Equals(other)&&rows[1].Unit.InstanceId!=rows[0].Unit.InstanceId,"two identical species and separate control");
            source.Roster.Remove("p0");Check(!api.GetUnit(first.Unit).IsSuccess,"retired unit handle");
            generation++;source.Roster["p0"]="dragon";
            Check(!api.GetUnit(first.Unit).IsSuccess&&Ok(api.GetUnits(battle)).Single(x=>x.Unit.InstanceId=="p0").Origin==null,"recycled native slot");
            scopes.Close(battle);Check(!api.GetProjectionResult(battle,tx.Operation).IsSuccess,"fight end");
            world.Close();actor.Close();
        }
    }
}
