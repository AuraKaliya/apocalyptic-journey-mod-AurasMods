using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Data.Save;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes
{
    internal sealed class ExpeditionCheckpoint
    {
        public int Ordinal;
        public string Step="",Digest="";
    }

    internal sealed partial class AdventureModeService
    {
        private TimeSpan nextProgress;
        private NetworkTicket? progressTicket,choiceTicket;
        internal bool ChoicePending=>choiceTicket!=null;
        private string progressIntent="",choiceOrder="";

        internal void ClearProgressReceipts()
        {nextProgress=TimeSpan.MinValue;progressTicket=null;choiceTicket=null;progressIntent=choiceOrder="";expeditionChoices?.Reset();}

        internal void ObserveChoiceReceipt()
        {
            if(choiceTicket==null||choiceChannel==null)return;
            var observed=choiceChannel.GetNetworkResult(choiceTicket);
            if(observed.IsSuccess&&observed.Value.Status==OperationStatus.Accepted)return;
            string detail=observed.IsSuccess?(observed.Value.Status==OperationStatus.Committed?"":observed.Value.Error?.Message??"原选择已被拒绝。"):observed.Error.Message;
            choiceTicket=null;expeditionChoices?.Result(choiceOrder,detail);
        }

        internal bool SubmitExpeditionProgress(ExpeditionDecision row,string stage,int ordinal,string step,string fingerprint,RoleTable role,Dictionary<string,string>? draws=null)
        {
            if(choiceChannel==null||native==null||role.Id!=LocalMember)return false;
            string intent=OpeningOrder.Hash(new object?[]{row.Operation(role.Id),stage,ordinal,step,fingerprint,draws?.OrderBy(p=>p.Key,StringComparer.Ordinal).ToArray()});
            var answer=new ExpeditionAnswer{Order=row.Id,Action=stage,Intent=intent,Slot=ordinal,PhysicalStep=step,Target=fingerprint,Draws=draws};
            if(!IsRemote)
            {
                var result=native.ChangeExpeditionChoice(LocalMember,answer,true);
                if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
                return true;
            }
            if(progressIntent!=intent){progressIntent=intent;progressTicket=null;nextProgress=TimeSpan.MinValue;}
            if(progressTicket!=null)
            {
                var receipt=choiceChannel.GetNetworkResult(progressTicket);
                if(receipt.IsSuccess&&receipt.Value.Status==OperationStatus.Accepted)return false;
                progressTicket=null;
            }
            if(RuntimeClock.Elapsed<nextProgress)return false;
            // Native synchronization authenticates the current RoleTable. The following intent references only this receiver's observation.
            if(stage!="pack-offer")PlayerManager.Instance?.CmdSyncRoleTable(role);
            nextProgress=RuntimeClock.AfterSeconds(2);
            var submitted=choiceChannel.SubmitNetworkAction(new NetworkActionRequest<ExpeditionAnswer>("Core/ExpeditionChoice",1,ActiveScope,
                intent+"."+Guid.NewGuid().ToString("N"),answer));
            if(submitted.IsSuccess)progressTicket=submitted.Value;
            return false;
        }
    }

    internal sealed partial class NativeModes
    {
        private Result<Unit> VerifyRecipient(ExpeditionFloor f,ExpeditionChoiceBook book,ExpeditionDecision row,string actor,ExpeditionAnswer a,bool write)
        {
            if(!row.Accepted||!row.Members.Contains(actor)||a.Target.Length!=64||a.PhysicalStep==null||a.Draws?.Count>96||
                a.Intent!=OpeningOrder.Hash(new object?[]{row.Operation(actor),a.Action,a.Slot,a.PhysicalStep,a.Target,a.Draws?.OrderBy(p=>p.Key,StringComparer.Ordinal).ToArray()}))
                return AdventureModeService.No(CoreErrorCode.NotAuthorized,"只能核实本人在本次原选择中收到的实际步骤。");
            if(a.Action=="prepare"&&row.OriginalRoles.TryGetValue(actor,out var original))
                return original==a.Target&&a.Draws!=null&&row.Approvals.TryGetValue(actor,out var earlier)&&
                    earlier.Plan.Draws().OrderBy(p=>p.Key,StringComparer.Ordinal).SequenceEqual(a.Draws.OrderBy(p=>p.Key,StringComparer.Ordinal))?
                    AdventureModeService.Ok():AdventureModeService.No(CoreErrorCode.Conflict,"本次选择已经冻结另一份角色或抽取凭据。");
            row.Checkpoints.TryGetValue(actor,out var previous);
            if(a.Action=="checkpoint"&&previous?.Ordinal==a.Slot&&previous.Step==a.PhysicalStep&&previous.Digest==a.Target)return AdventureModeService.Ok();
            if(a.Action=="complete"&&row.Proofs.ContainsKey(actor))return AdventureModeService.Ok();
            var role=AdventureModeService.OriginalExpeditionRole(actor);
            if(role?.Id!=actor||!role.IsStarted||ExpeditionGrant.Fingerprint(role,a.Target)!=a.Target)
                return AdventureModeService.No(CoreErrorCode.StaleRevision,"正在等待原房主收到该玩家同一份真实角色。");
            if(a.Action=="prepare")
            {
                if(a.Slot!=0||a.PhysicalStep.Length!=0||row.Proofs.ContainsKey(actor)||a.Draws==null||installedPlan==null||Stamp(installedPlan)!=row.Source)
                    return AdventureModeService.No(CoreErrorCode.InvalidInput,"角色准备凭据的阶段无效。");
                if(!row.Hazard&&row.Picks.Count==1)
                {
                    var picked=row.Pool.Single(o=>o.Id==row.Picks[0]);
                    if(!ExpeditionGrant.Identified(role)||!ExpeditionGrant.Available(picked,role,actor==World.LocalMember)||
                        !ExpeditionGrant.TargetAllowed(picked,role,row.Target,actor==World.LocalMember))
                        return AdventureModeService.No(CoreErrorCode.StaleRevision,"原目标已不可用，请重新核对本人的奖励。");
                }
                if(row.CostKeys!=null&&(!row.CostKeys.TryGetValue(actor,out var key)||key!=ExpeditionGrant.CostKey(row,role)))
                    return AdventureModeService.No(CoreErrorCode.StaleRevision,"正在等待确认震荡时的装备与主牌组原件。");
                var planned=ExpeditionGrant.Plan(row,role,World.OpeningSource,a.Draws);
                row.OriginalRoles[actor]=a.Target;
                row.ExpectedMissing[actor]=planned.Missing;
                var captured=ExpeditionRoleState.Capture(role);
                captured.Baseline.NativeState=a.Target;
                row.Approvals[actor]=new ExpeditionApproval{Plan=planned,Last=captured};
            }
            else
            {
                if(!row.OriginalRoles.ContainsKey(actor)||!row.Approvals.TryGetValue(actor,out var approved)||approved.Last==null||a.Draws!=null)
                    return AdventureModeService.No(CoreErrorCode.NeedsReconciliation,"找不到房主冻结给原受益人的实物清单。");
                if(a.Action=="complete")
                {
                    string marker=GrantMark(row.Operation(actor));
                    if(a.Slot!=approved.Plan.Steps.Count||a.PhysicalStep!=""||!role.SpecialVarMap.TryGetValue(marker,out var raw))
                        return AdventureModeService.No(CoreErrorCode.NeedsReconciliation,"原角色尚未回传全部实物。");
                    var seal=JObject.Parse(raw);
                    string? afterSeal=(string?)seal["after"];
                    if(afterSeal!=PhysicalDigest(role,marker,afterSeal)||afterSeal!=approved.Last.Physical&&
                        approved.Last.Physical!=PhysicalDigest(role,marker,approved.Last.Physical)||!approved.VerifyEnd(row,actor,seal,previous))
                        return AdventureModeService.No(CoreErrorCode.NeedsReconciliation,"末次物理凭据与房主原单或连续回执不同。");
                    row.Proofs[actor]=OpeningOrder.Hash(seal);row.Missing[actor]=approved.Plan.Missing;
                    book.ReserveCards(row,actor,approved);
                }
                else
                {
                    if(a.Slot!=(previous?.Ordinal??0)+1||a.Slot>approved.Plan.Steps.Count||a.PhysicalStep.Length!=64||
                        approved.Plan.Steps[a.Slot-1].Id!=a.PhysicalStep||!role.SpecialVarMap.TryGetValue(GrantMark(a.PhysicalStep),out var mark)||
                        mark!=PhysicalDigest(role,GrantMark(a.PhysicalStep),mark))
                        return AdventureModeService.No(CoreErrorCode.NeedsReconciliation,"本人的资产步骤缺少连续的实际角色凭据。");
                    var after=ExpeditionRoleState.Capture(role);
                    after.Baseline.NativeState=a.Target;
                    if(!approved.Observe(row,role,approved.Plan.Steps[a.Slot-1],after,World.OpeningSource))
                        return AdventureModeService.No(CoreErrorCode.NeedsReconciliation,"原房主核对的实物、余额或原生脚本与该步批准不同。");
                    approved.Last=after;approved.Observed.Add(a.Target);
                    row.Checkpoints[actor]=new ExpeditionCheckpoint{Ordinal=a.Slot,Step=a.PhysicalStep,Digest=a.Target};
                }
            }
            if(write)
            {
                var save=GameSaveManager.GetNowSave();save.roleTable.TryGetValue(actor,out var prior);
                try{save.roleTable[actor]=role;PersistDecisions(f,book,a.Action=="complete"&&!row.TeamMissing.HasValue?row.Missing[actor]:0);}
                catch{if(prior==null)save.roleTable.Remove(actor);else save.roleTable[actor]=prior;throw;}
            }
            return AdventureModeService.Ok();
        }
    }
}
