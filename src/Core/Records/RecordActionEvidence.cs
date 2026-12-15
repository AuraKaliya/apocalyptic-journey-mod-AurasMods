using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Records;
using Aura.Core.Networking.Commands;

namespace Aura.Core.Records
{
    internal sealed partial class AdventureRecordService
    {
        private sealed class SlotEvidence
        {
            internal readonly Dictionary<string,(long Generation,CombatTeam Team)> Targets=new Dictionary<string,(long,CombatTeam)>(StringComparer.Ordinal);
            internal string? Round;internal bool Opening;
        }
        internal sealed class Transfer
        {
            internal string Nonce="",Actor="",Card="",Target="",Data="",Room="";
            internal long Generation;
        }
        private sealed class PaymentEvidence
        {
            internal RecordFact Fact=null!;internal CombatUnitRef Actor=null!,Target=null!;
            internal Transfer Native=null!;
        }
        private sealed class OriginClaim
        {
            internal string Sender="",Action="",Actor="",Card="",Target="",Data="";
        }
        private readonly Dictionary<(ScopeRef,string),SlotEvidence> originalSlots=new Dictionary<(ScopeRef,string),SlotEvidence>();
        private readonly Dictionary<string,PaymentEvidence> pendingTransfers=new Dictionary<string,PaymentEvidence>(StringComparer.Ordinal);
        private readonly Dictionary<string,OriginClaim> transferClaims=new Dictionary<string,OriginClaim>(StringComparer.Ordinal);
        private readonly HashSet<string> spentTransfers=new HashSet<string>(StringComparer.Ordinal);
        private void ClearTransfers(){pendingTransfers.Clear();transferClaims.Clear();spentTransfers.Clear();originalSlots.Clear();}
        private void CaptureSlot(ScopeRef scope,string action)=>Safe(()=>
        {
            if(!ShouldCapture||!Authority||!battle.Equals(scope)||originalSlots.ContainsKey((scope,action)))return;
            var state=combat.GetCombatSnapshot(scope);if(!state.IsSuccess)return;
            var slot=new SlotEvidence{Round=currentRound.Length>0?currentRound:null,Opening=openingKnown&&currentRound.Length==0};
            foreach(var unit in state.Value.Units)slot.Targets[unit.InstanceId]=(unit.Unit.Generation,companions.RecordTargetSide(unit.Unit,unit.Team));
            originalSlots[(scope,action)]=slot;
        });
        internal static string DamageInputs(string[] fields)=>RecordJson.Key(fields);
        internal string? ClaimTransfer(CompanionActionFact action,string target,string[] inputs)
        {
            if(!ShouldCapture||!battle.Equals(action.Unit.Battle)||action.Skipped||!core.HasLocalPlayer)return null;
            var room=network.CurrentMembership;
            if(!room.Connected||room.LocalMember!=action.Executor||action.CardDefinition!=inputs[1]||action.Unit.InstanceId!=inputs[2])return null;
            string nonce=Guid.NewGuid().ToString("N");
            string[] fields={"role-proof.v1",nonce,action.ActionId,action.Unit.InstanceId,action.CardDefinition,target,DamageInputs(inputs)};
            if(room.IsHost)AcceptClaim(fields,room.LocalMember);
            else if(!network.SendRecordWindow(room.HostMember,RecordJson.Encode(fields)).IsSuccess)return null;
            return nonce;
        }
        internal Transfer? ReceiveNativeTransfer(string nonce,string actor,string card,string target,string[] inputs)
        {
            var room=network.CurrentMembership;
            if(!room.Connected||!room.IsHost||!Guid.TryParseExact(nonce,"N",out _)||!battle.HasValue||inputs.Length!=4||
                inputs[1]!=card||inputs[2]!=actor||spentTransfers.Contains(nonce)||pendingTransfers.ContainsKey(nonce))return null;
            return new Transfer{Nonce=nonce,Actor=actor,Card=card,Target=target,Data=DamageInputs(inputs),Room=room.RoomId,Generation=room.Generation};
        }
        private void AcceptClaim(string[] f,string sender)
        {
            if(f.Length!=7||!Guid.TryParseExact(f[1],"N",out _)||!Digest(f[2])||!Digest(f[6])||f.Skip(3).Take(3).Any(v=>string.IsNullOrEmpty(v)||v.Length>256)||
                !battle.HasValue||transferClaims.ContainsKey(f[1])||spentTransfers.Contains(f[1])||transferClaims.Count>=2048)return;
            transferClaims[f[1]]=new OriginClaim{Sender=sender,Action=f[2],Actor=f[3],Card=f[4],Target=f[5],Data=f[6]};
        }
        private void WatchUnobservedDestination(string actor,string card,string target)
        {
            var f=Fact(RecordEventKind.CoverageGap,"native-route/"+Guid.NewGuid().ToString("N"),"target-owner");
            f.ExecutorId=actor;f.TargetId=target;f.Source=card;f.Gap=RecordGapKind.State;
            f.Detail="原生伤害请求已转交目标所属客机，主机没有该端的最终实扣回执。";Append(f);
        }
        internal void Routed(string actor,string card,string target)=>Safe(()=>
        {
            var room=network.CurrentMembership;
            if(!room.Connected||!room.IsHost||!Authority||!nativeOrigin||active==null||!battle.HasValue)return;
            var map=TempDataManager.Instance?.RoleStatusMap;if(map==null)return;
            var recipients=room.Members.Where(m=>m==target||map.TryGetValue(m,out var units)&&units!=null&&units.Contains(target)).ToArray();
            if(recipients.Length==1&&recipients[0]!=room.LocalMember)WatchUnobservedDestination(actor,card,target);
        });
        private void TrackRemoteOrigin(RecordFact fact,CombatUnitRef actor,CombatUnitRef target)
        {
            var native=NativeRecordTransfers.Current;
            if(native==null||fact.Effect!=CombatEffectKind.Damage||native.Actor!=actor.InstanceId||native.Card!=fact.Source||native.Target!=target.InstanceId||
                spentTransfers.Contains(native.Nonce)||pendingTransfers.ContainsKey(native.Nonce))return;
            MarkAttributionUnknown(fact);fact.Before!.Team=CombatTeam.Unknown;
            if(pendingTransfers.Count>=2048)return;
            pendingTransfers[native.Nonce]=new PaymentEvidence{Fact=fact,Actor=actor,Target=target,Native=native};
        }
        private void ResolveTransfers()
        {
            var room=network.CurrentMembership;if(!ShouldCapture||!room.Connected||!room.IsHost||active==null||!nativeOrigin)return;
            foreach(var pair in pendingTransfers.ToArray())
            {
                var payment=pair.Value;var tag=payment.Native;var original=payment.Fact;
                if(original.Sequence<=0||!transferClaims.TryGetValue(pair.Key,out var claim)||claim.Actor!=tag.Actor||claim.Card!=tag.Card||
                    claim.Target!=tag.Target||claim.Data!=tag.Data||room.RoomId!=tag.Room||room.Generation!=tag.Generation||
                    !originalSlots.TryGetValue((payment.Actor.Battle,claim.Action),out var slot)||
                    !slot.Targets.TryGetValue(payment.Target.InstanceId,out var target)||target.Generation!=payment.Target.Generation)continue;
                var action=companions.ConfirmedRecordAction(payment.Actor,claim.Action,claim.Sender,claim.Card,tag.Room,tag.Generation);
                if(action==null)continue;
                companions.ConfirmDamageOwner(payment.Actor.Battle,original.OperationId,original.StepId,action);
                var attributed=Fact(RecordEventKind.AttributionResolved,original.OperationId,"attribution/"+original.StepId);
                attributed.AttributionSourceSequence=original.Sequence;attributed.ActionId=action.ActionId;attributed.OwnerId=action.OriginalOwner?.Id;
                attributed.ControllerId=action.Controller?.Id;attributed.CompanionId=action.Individual;attributed.ExecutorId=payment.Actor.InstanceId;
                attributed.ExecutorGeneration=payment.Actor.Generation;attributed.OriginalTeam=action.OriginalTeam;attributed.ExecutorTeam=action.ActingTeam;
                attributed.Source=original.Source;attributed.TargetId=payment.Target.InstanceId;attributed.TargetEffectiveTeam=target.Team;
                attributed.RoundId=slot.Round;attributed.Opening=slot.Opening;Append(attributed);
                spentTransfers.Add(pair.Key);pendingTransfers.Remove(pair.Key);transferClaims.Remove(pair.Key);
            }
        }
    }
}
