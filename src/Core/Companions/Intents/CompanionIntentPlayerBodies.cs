using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class PlayerBodyProof
    {
        public string Member="",Career="",Room="",Challenge="",Personal="";public long Members,Serial;
        internal string Stamp()=>Personal.Length==0?"":Hash("intent-player-v1",Room,Invariant(Members),Member,Career,Challenge,Personal);
    }
    private sealed class IntentPlayerBinding
    {
        internal FightManager Fight=null!;internal object Epoch=null!;
        internal StatusManager Body=null!;internal FightObject Player=null!;internal FightManager.RoleData Seat=null!;internal DataConfig Career=null!;
        internal string Id="",Personal="",BoundStamp="",RefusedStamp="";internal long Serial,LocalGeneration;
        internal NetworkTicket? Acknowledgement;
    }
    private readonly Dictionary<(ScopeRef Scope,string Member),IntentPlayerBinding> intentBodies=new();
    private readonly Dictionary<(ScopeRef Scope,string Member),PlayerBodyProof> intentPlayerProofs=new();
    internal Func<bool>? NeedsVisualBodies;
    internal string OriginalVisualBodyStamp(ScopeRef scope,StatusManager body)=>IntentPlayerStamp(scope,body);
    private void RefreshIntentPlayers(ScopeRef scope)
    {
        if(actionTables.Count==0&&FamiliarHitTargets?.Invoke()!=true&&NeedsVisualBodies?.Invoke()!=true&&NeedsWorkshopBodies?.Invoke()!=true||network==null||FightManager.Instance is not FightManager fight||fight.IsFake||FightUI.IsReset)return;
        var membership=network.CurrentMembership;
        foreach(string member in membership.Members)
            if(fight.statuses.TryGetValue(member,out var target))IntentPlayerStamp(scope,target);
    }
    private string IntentPlayerStamp(ScopeRef scope,StatusManager status)
        =>OriginalPlayerBodyStamp(scope,status);
    internal string OriginalPlayerBodyStamp(ScopeRef scope,StatusManager status)
    {
        if(!scopes.IsLive(scope)||network==null||FightManager.Instance is not FightManager fight||fight.IsFake||FightUI.IsReset||
            status?.fatherObject is not (FightPlayer or OtherPlayer)||!fight.statuses.TryGetValue(status.InstanceId,out var current)||!ReferenceEquals(status,current)||
            !Alive(status)||!ReferenceEquals(status.fatherObject.Status,status))return "";
        var m=network.CurrentMembership;string member=status.InstanceId;
        if(!m.Connected||!m.Members.Contains(member))return "";
        var seat=fight.roleQueue?.SingleOrDefault(r=>r.InstanceId==member);
        if(seat?.career?.data==null||!seat.career.data.TryGetValue("Id",out string careerId)||!Named(careerId))return "";
        var roster=snapshot(scope);var localUnit=roster.IsSuccess?roster.Value.Units.SingleOrDefault(u=>u.InstanceId==member&&!u.Dead&&u.CurHp>0):null;
        if(localUnit==null)return "";
        bool owner=member==m.LocalMember;
        if(owner&&(!ReferenceEquals(FightPlayer.Instance,status.fatherObject)||RoleTable.Instance?.Id!=member))return "";
        var key=(scope,member);intentBodies.TryGetValue(key,out var local);intentPlayerProofs.TryGetValue(key,out var remote);
        bool changed=local==null||!ReferenceEquals(local.Fight,fight)||!ReferenceEquals(local.Epoch,fight.TempVarsMap)||!ReferenceEquals(local.Body,status)||
            !ReferenceEquals(local.Player,status.fatherObject)||!ReferenceEquals(local.Seat,seat)||!ReferenceEquals(local.Career,seat.career)||local.Id!=careerId||
            local.LocalGeneration!=localUnit.Unit.Generation;
        if(changed)
        {
            local=new IntentPlayerBinding{Fight=fight,Epoch=fight.TempVarsMap,Body=status,Player=status.fatherObject,Seat=seat,Career=seat.career,Id=careerId,
                Personal=owner?Guid.NewGuid().ToString("N"):"",RefusedStamp=local?.BoundStamp??"",Serial=checked((local?.Serial??0)+1),LocalGeneration=localUnit.Unit.Generation};
            intentBodies[key]=local;
        }
        if(m.IsHost&&(changed||remote==null||remote.Room!=m.RoomId||remote.Members!=m.Generation))
        {
            remote=new PlayerBodyProof{Room=m.RoomId,Members=m.Generation,Member=member,Career=careerId,Challenge=Guid.NewGuid().ToString("N"),
                Personal=owner?local!.Personal:"",Serial=owner?local!.Serial:0};intentPlayerProofs[key]=remote;dirty=true;
        }
        if(remote==null||remote.Room!=m.RoomId||remote.Members!=m.Generation||remote.Career!=careerId)return "";
        if(owner&&remote.Personal!=local!.Personal)
        {
            if(!m.IsHost)SubmitIntentPlayerProof(scope,local,remote);return "";
        }
        string stamp=remote.Stamp();
        if(stamp.Length==0||stamp==local!.RefusedStamp)return "";
        local.BoundStamp=stamp;return stamp;
    }
    private void SubmitIntentPlayerProof(ScopeRef scope,IntentPlayerBinding local,PlayerBodyProof proposed)
    {
        if(sender==null)return;
        if(local.Acknowledgement!=null)
        {
            var prior=sender.GetNetworkResult(local.Acknowledgement);if(prior.IsSuccess&&prior.Value.Status==OperationStatus.Accepted)return;
            local.Acknowledgement=null;
        }
        var own=new PlayerBodyProof{Room=proposed.Room,Members=proposed.Members,Member=proposed.Member,Career=proposed.Career,Challenge=proposed.Challenge,
            Personal=local.Personal,Serial=local.Serial};
        var sent=sender.SubmitNetworkAction(new NetworkActionRequest<PlayerBodyProof>(commandPrefix+"IntentPlayerBody",1,scope,
            "personal-body/"+own.Challenge+"/"+own.Personal,own));
        if(sent.IsSuccess)local.Acknowledgement=sent.Value;
    }
    private Result<Unit> CheckIntentPlayer(NetworkActionContext<PlayerBodyProof> c)
    {
        var p=c.Payload;var m=network?.CurrentMembership;
        if(p==null||m==null||!m.Connected||!m.IsHost||p.Member!=c.Player.Id||!m.Members.Contains(p.Member)||p.Room!=m.RoomId||p.Members!=m.Generation||
            !Guid.TryParseExact(p.Challenge,"N",out _)||!Guid.TryParseExact(p.Personal,"N",out _)||p.Serial<1||
            !intentPlayerProofs.TryGetValue((c.Scope,p.Member),out var offered)||offered.Challenge!=p.Challenge||offered.Career!=p.Career||
            !intentBodies.TryGetValue((c.Scope,p.Member),out var actual)||!ReferenceEquals(actual.Fight,FightManager.Instance)||!ReferenceEquals(actual.Fight.TempVarsMap,actual.Epoch)||
            !actual.Fight.statuses.TryGetValue(p.Member,out var body)||!ReferenceEquals(body,actual.Body)||!ReferenceEquals(body.fatherObject,actual.Player)||
            !Alive(body)||!actual.Fight.roleQueue.Contains(actual.Seat)||!ReferenceEquals(actual.Seat.career,actual.Career)||actual.Id!=p.Career)
            return Fail<Unit>(CoreErrorCode.StaleRevision,"原玩家的房间、战斗、身份或身体提议已失效。");
        if(offered.Serial>p.Serial||offered.Serial==p.Serial&&offered.Personal!=p.Personal)
            return Fail<Unit>(CoreErrorCode.Conflict,"此玩家的原身体凭据已更新。");
        return Ok();
    }
    private Result<string> StageIntentPlayer(IStagingContext stage,NetworkActionContext<PlayerBodyProof> c)
    {
        var p=c.Payload;var r=operations.StageMemory(authority!,stage,"intent-player/"+p.Challenge,()=>CheckIntentPlayer(c),()=>
        {var ticket=intentPlayerProofs[(c.Scope,p.Member)];ticket.Personal=p.Personal;ticket.Serial=p.Serial;dirty=true;network?.ProjectionsChanged();});
        return r.IsSuccess?NetworkCommandWire.TextReceipt(p.Personal):Result<string>.Failure(r.Error);
    }
    private void AcceptIntentPlayer(ScopeRef scope,string member,string? json)
    {
        var key=(scope,member);if(json==null){intentPlayerProofs.Remove(key);return;}
        var p=JsonConvert.DeserializeObject<PlayerBodyProof>(json);var m=network?.CurrentMembership;
        if(p==null||m==null||m.IsHost||p.Member!=member||!m.Members.Contains(member)||p.Room!=m.RoomId||p.Members!=m.Generation||!Named(p.Career)||
            !Guid.TryParseExact(p.Challenge,"N",out _)||p.Personal.Length>0&&!Guid.TryParseExact(p.Personal,"N",out _)||p.Serial<0)return;
        if(intentPlayerProofs.TryGetValue(key,out var old)&&p.Challenge==old.Challenge&&p.Serial<old.Serial)return;
        intentPlayerProofs[key]=p;
    }
    private void CloseIntentPlayers(ScopeRef scope)
    {
        foreach(var k in intentBodies.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())intentBodies.Remove(k);
        foreach(var k in intentPlayerProofs.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())intentPlayerProofs.Remove(k);
    }
}
