using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class IssuedOwnerStatus
        {
            internal string Anchor="",Subject="";internal int Amount,NativeLimit,LastMirror;
            internal long Seen;internal int SeenAmount;internal bool MirrorCaught;
        }
        private sealed class OwnerReport
        {
            public string Anchor="";public long Revision;public int Amount;
        }
        private sealed class OriginalStatus
        {
            public string Career="",Buff="";public int Amount;public OwnerReport? Evidence;
        }
        private sealed class OriginalOwnerFrame
        {
            internal string Room="";internal long Membership;
            internal readonly Dictionary<(string Career,string Buff),int> Values=new Dictionary<(string,string),int>();
        }
        private sealed class WitnessedOwnerStatus
        {
            internal ScopeRef Scope;internal string Anchor="",Buff="",Member="",Room="";internal long Membership;
            internal IStatusManager Body=null!;internal int Amount;internal long Revision,Sent,Confirmed;internal double Retry;
            internal NetworkTicket? Ticket;
            internal OwnerReport Proof()=>new OwnerReport{Anchor=Anchor,Revision=Revision,Amount=Amount};
        }
        private readonly Dictionary<(ScopeRef Scope,long Unit,string Source,string Status),IssuedOwnerStatus> ownerLevels=new Dictionary<(ScopeRef,long,string,string),IssuedOwnerStatus>();
        private readonly Dictionary<(ScopeRef Scope,string Career,string Buff),WitnessedOwnerStatus> ownerWitnesses=new Dictionary<(ScopeRef,string,string),WitnessedOwnerStatus>();
        private readonly Dictionary<(ScopeRef Scope,string Play),string?> frozenOwnerObservations=new Dictionary<(ScopeRef,string),string?>();
        private readonly Dictionary<(ScopeRef Scope,string Actor,string Play),OriginalOwnerFrame> actionOwnerFrames=new Dictionary<(ScopeRef,string,string),OriginalOwnerFrame>();

        private int ObserveOwnerMirror(IssuedOwnerStatus state,int mirror)
        {
            if(state.Seen==0)return state.Amount;
            if(mirror==state.Amount)state.MirrorCaught=true;
            else if(state.MirrorCaught&&mirror!=state.LastMirror)
            {
                state.Amount=Math.Max(0,Math.Min(state.NativeLimit,mirror));
                Diag.For(log, "career.owner-status-native")?.Write(("original", state.Anchor), ("player", state.Subject), ("actual", state.Amount));
            }
            state.LastMirror=mirror;return state.Amount;
        }
        private void ConfigureOwnerStatus()
        {
            cards.ReadOriginalOwnerObservations=(scope,play)=>frozenOwnerObservations.TryGetValue((scope,play),out var packet)?packet:null;
            cards.ReceiveOriginalOwnerObservations=ReceiveOriginalStatuses;
            var action=commands.RegisterNetworkAction<OwnerReport>(new NetworkActionSpec("CareerOwnerStatus",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "OwnerStatus.AuthenticOriginal.v1","OwnerStatus.RecordActual.v1","OwnerStatus.Receipt.v1"),
                c=>CheckOwnerReport(c.Scope,c.Player.Id,c.Payload),(stage,c)=>
                {
                    var report=c.Payload;
                    var write=transactions.StageMemory(system,stage,"career/owner-proof/"+report.Anchor,()=>CheckOwnerReport(c.Scope,c.Player.Id,report),
                        ()=>AcceptOwnerReport(c.Scope,c.Player.Id,report));
                    return write.IsSuccess?NetworkCommandWire.TextReceipt(report.Anchor):Result<string>.Failure(write.Error);
                });
            if(!action.IsSuccess)throw new InvalidOperationException(action.Error.Message);
        }
        private Result<Unit> CheckOwnerReport(ScopeRef scope,string sender,OwnerReport? report)
        {
            if(report==null||report.Anchor==null||report.Anchor.Length!=64||report.Revision<1||report.Amount<0||!IsFieldAuthority||!scopes.IsLive(scope)||
                !benefits.TryGetValue((scope,report.Anchor),out var original)||original.OwnerStatus==null||original.Actor!=sender||
                original.Room!=network.CurrentMembership.RoomId||original.Membership!=network.CurrentMembership.Generation)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The actor, original status issue or room is unavailable.");
            var state=MatchingOwnerIssue(scope,sender,report.Anchor);
            if(state!=null&&(report.Amount>state.NativeLimit||report.Revision==state.Seen&&report.Amount!=state.SeenAmount))
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"The original owner status confirmation differs.");
            return Result<Unit>.Success(Unit.Value);
        }
        private IssuedOwnerStatus? MatchingOwnerIssue(ScopeRef scope,string sender,string anchor)
            =>ownerLevels.Where(p=>p.Key.Scope.Equals(scope)&&p.Value.Subject==sender&&p.Value.Anchor==anchor).Select(p=>p.Value).FirstOrDefault();
        private void AcceptOwnerReport(ScopeRef scope,string sender,OwnerReport report)
        {
            var state=MatchingOwnerIssue(scope,sender,report.Anchor);
            if(state==null||report.Revision<=state.Seen)return;
            state.Seen=report.Revision;state.SeenAmount=report.Amount;state.Amount=report.Amount;state.MirrorCaught=false;
            var native=PlayerBody(scope,sender);
            if(native!=null&&benefits.TryGetValue((scope,report.Anchor),out var fact))
                ObserveOwnerMirror(state,native.Buffs.FirstOrDefault(b=>b.Id==fact.OwnerStatus)?.Level??0);
            Diag.For(log, "career.owner-status-confirmed")?.Write(
                ("original", report.Anchor), ("player", sender), ("revision", report.Revision),
                ("actual", report.Amount));
        }
        private WitnessedOwnerStatus TrackOwnerStatus(ScopeRef scope,Benefit benefit,IStatusManager actual)
        {
            var witness=new WitnessedOwnerStatus{Scope=scope,Anchor=benefit.Key,Buff=benefit.OwnerStatus!,Member=benefit.Actor,
                Room=benefit.Room,Membership=benefit.Membership,Body=actual};
            ownerWitnesses[(scope,benefit.Career,witness.Buff)]=witness;return witness;
        }
        private bool SampleOwnerStatus(WitnessedOwnerStatus witness)
        {
            var room=network.CurrentMembership;
            if(!scopes.IsLive(witness.Scope)||!cards.Current.Equals(witness.Scope)||witness.Room!=room.RoomId||witness.Membership!=room.Generation||
                scopes.LocalPlayer.Id!=witness.Member||!ReferenceEquals(FightPlayer.Instance?.Status,witness.Body))return false;
            try
            {
                int observed=witness.Body.GetBuff(witness.Buff)?.buffConfig.Level??0;
                if(witness.Revision==0||witness.Amount!=observed){witness.Amount=observed;witness.Revision++;witness.Retry=0;}
                return true;
            }
            catch(Exception e){Diag.For(log, "career.owner-observation-unavailable")?.Write(("original", witness.Anchor), ("reason", e.GetBaseException()));return false;}
        }
        private void FreezeOwnerObservations(ScopeRef scope,string play)
        {
            if(frozenOwnerObservations.ContainsKey((scope,play))||FightPlayer.Instance?.Status is not IStatusManager body)return;
            var reports=new List<OriginalStatus>();var room=network.CurrentMembership;
            var frame=new OriginalOwnerFrame{Room=room.RoomId,Membership=room.Generation};
            foreach(var rule in authorityRules.Values.OrderBy(r=>r.Career,StringComparer.Ordinal))
            {
                foreach(var buff in rule.OwnerStatuses.OrderBy(b=>b,StringComparer.Ordinal))
                {
                    int amount=body.GetBuff(buff)?.buffConfig.Level??0;
                    ownerWitnesses.TryGetValue((scope,rule.Career,buff),out var witness);
                    var proof=witness!=null&&ReferenceEquals(witness.Body,body)&&SampleOwnerStatus(witness)?witness.Proof():null;
                    frame.Values[(rule.Career,buff)]=amount;reports.Add(new OriginalStatus{Career=rule.Career,Buff=buff,Amount=amount,Evidence=proof});
                }
            }
            actionOwnerFrames[(scope,scopes.LocalPlayer.Id,play)]=frame;
            var packet=reports.Count==0?null:JsonConvert.SerializeObject(reports);
            if(packet?.Length>8192){Diag.For(log, "career.owner-proof-unavailable")?.Write(("action", play), ("reason", "registered-status-observations-exceed-wire-limit"));packet=null;}
            frozenOwnerObservations[(scope,play)]=packet;
        }
        private void ReceiveOriginalStatuses(ScopeRef scope,OwnerRef actor,string play,string packet)
        {
            var key=(scope,actor.Id,play);if(actionOwnerFrames.ContainsKey(key))return;
            var room=network.CurrentMembership;var original=new OriginalOwnerFrame{Room=room.RoomId,Membership=room.Generation};
            try
            {
                var reports=JsonConvert.DeserializeObject<OriginalStatus[]>(packet);
                if(reports==null||reports.Length>256)return;
                foreach(var row in reports)
                {
                    if(row==null||row.Career==null||row.Buff==null||row.Amount<0||!authorityRules.TryGetValue(row.Career,out var rule)||!rule.OwnerStatuses.Contains(row.Buff)||
                        !ReadOwnerLimit(row.Buff,out int maximum)||row.Amount>maximum||original.Values.ContainsKey((row.Career,row.Buff)))continue;
                    if(row.Evidence is OwnerReport report)
                    {
                        if(report.Amount!=row.Amount||!CheckOwnerReport(scope,actor.Id,report).IsSuccess||
                            !benefits.TryGetValue((scope,report.Anchor),out var source)||source.Career!=row.Career||source.OwnerStatus!=row.Buff)continue;
                        AcceptOwnerReport(scope,actor.Id,report);
                    }
                    original.Values[(row.Career,row.Buff)]=row.Amount;
                }
            }
            catch(JsonException e){Diag.For(log, "career.owner-proof-invalid")?.Write(("member", actor.Id), ("reason", e));}
            actionOwnerFrames[key]=original;
        }
        private static bool ReadOwnerLimit(string buff,out int maximum)
        {
            maximum=0;var row=GameConfigManager.Instance?.GetOne(DataType.Buff,buff);
            return row!=null&&row.TryGetValue("UpperBound",out var raw)&&int.TryParse(raw,out maximum)&&maximum>=0;
        }
        private OriginalOwnerFrame? OriginalOwnerAt(ScopeRef scope,string member,string action)
        {
            if(!actionOwnerFrames.TryGetValue((scope,member,action),out var frame))return null;
            var room=network.CurrentMembership;return frame.Room==room.RoomId&&frame.Membership==room.Generation?frame:null;
        }
        private void PumpOwnerReports()
        {
            if(IsFieldAuthority)return;
            foreach(var row in ownerWitnesses.Values.ToArray())
            {
                if(!SampleOwnerStatus(row)||row.Revision<=row.Confirmed||UnityEngine.Time.realtimeSinceStartup<row.Retry)continue;
                row.Retry=UnityEngine.Time.realtimeSinceStartup+.30;
                if(row.Ticket!=null)
                {
                    var result=commands.GetNetworkResult(row.Ticket);
                    if(!result.IsSuccess||result.Value.Status==OperationStatus.Accepted)continue;
                    if(result.Value.Status==OperationStatus.Committed)row.Confirmed=Math.Max(row.Confirmed,row.Sent);
                    else Diag.For(log, "career.owner-observation-refused")?.Write(("original", row.Anchor), ("revision", row.Sent), ("reason", result.Value.Error?.Message));
                    row.Ticket=null;
                }
                if(row.Confirmed>=row.Revision)continue;
                var proof=row.Proof();var sent=commands.SubmitNetworkAction(new NetworkActionRequest<OwnerReport>(system.Provider.Value+"/CareerOwnerStatus",1,row.Scope,
                    "owner-status/"+row.Anchor+"/"+proof.Revision,proof));
                if(sent.IsSuccess){row.Ticket=sent.Value;row.Sent=proof.Revision;}
            }
        }
        private void ReleaseOwnerStatus(ScopeRef scope)
        {
            foreach(var k in ownerLevels.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())ownerLevels.Remove(k);
            foreach(var k in ownerWitnesses.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())ownerWitnesses.Remove(k);
            foreach(var k in frozenOwnerObservations.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())frozenOwnerObservations.Remove(k);
            foreach(var k in actionOwnerFrames.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())actionOwnerFrames.Remove(k);
        }
        private void CloseOwnerStatus(){cards.ReadOriginalOwnerObservations=null;cards.ReceiveOriginalOwnerObservations=null;ownerLevels.Clear();ownerWitnesses.Clear();frozenOwnerObservations.Clear();actionOwnerFrames.Clear();}
    }
}
