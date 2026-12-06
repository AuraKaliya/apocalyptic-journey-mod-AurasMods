using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class AttackRead
    {
        public string Id="",Action="",Actor="",Room="",Source="";
        public long Members;
        public int Value;
    }
    private sealed class RequestedAttackRead
    {
        internal AttackRead Request=null!;
        internal DateTime Until;
        internal bool Settled;
        internal int Health=-1;
    }
    private sealed class OwnAttackRead
    {
        internal AttackRead Reply=null!;
        internal NetworkTicket? Ticket;
    }
    private readonly Dictionary<(ScopeRef Scope,string Id),RequestedAttackRead> attackHealthRequests=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),LocalAttack> ownerAttackFacts=new();
    private readonly Dictionary<(ScopeRef Scope,string Id),OwnAttackRead> ownerAttackReads=new();
    private IDisposable? attackReadSubscription;
    private void PrepareAttackRead(AttackBatch batch,string id)
    {
        var f=batch.Fact;
        var read=new AttackRead{Id=id,Action=f.Id,Actor=f.Player,Room=f.Room,Members=f.Members,Source=f.Source};
        attackHealthRequests.Add((batch.Fight.Scope,id),new RequestedAttackRead{Request=read,Until=DateTime.UtcNow.AddSeconds(20)});
        network.ProjectionsChanged();
    }
    private IReadOnlyDictionary<string,string> ProjectAttackHealth(ScopeRef scope,string member)=>attackHealthRequests
        .Where(p=>p.Key.Scope.Equals(scope)&&p.Value.Request.Actor==member&&!p.Value.Settled)
        .ToDictionary(p=>p.Key.Id,p=>JsonConvert.SerializeObject(p.Value.Request),StringComparer.Ordinal);
    private void ReceiveAttackHealth(ScopeRef scope,IReadOnlyDictionary<string,string?> data)
    {
        var m=network.CurrentMembership;
        if(scope.Kind!=ScopeKind.Battle||scopes.IsAuthority||!m.Connected)return;
        foreach(var pair in data)
        {
            var key=(scope,pair.Key);
            if(pair.Value==null){ownerAttackReads.Remove(key);continue;}
            if(ownerAttackReads.ContainsKey(key))continue;
            var r=JsonConvert.DeserializeObject<AttackRead>(pair.Value);
            if(r==null||r.Id!=pair.Key||!Signed(r.Id)||r.Actor!=m.LocalMember||r.Room!=m.RoomId||r.Members!=m.Generation)continue;
            r.Value=ownerAttackFacts.TryGetValue((scope,r.Action),out var original)&&original.Fact.Player==r.Actor&&original.Fact.Source==r.Source&&
                CurrentAttack(original)?Math.Max(0,original.Caster.CurHp):-1;
            ownerAttackReads.Add(key,new OwnAttackRead{Reply=r});
        }
    }
    private void SubmitAttackHealth()
    {
        foreach(var pair in ownerAttackReads)
        {
            var r=pair.Value;if(r.Ticket!=null)
            {
                var seen=commands.GetNetworkResult(r.Ticket);
                if(!seen.IsSuccess||seen.Value.Status is OperationStatus.Accepted or OperationStatus.Committed)continue;
            }
            var sent=commands.SubmitNetworkAction(new NetworkActionRequest<AttackRead>("Core/FamiliarAttackHealth",1,pair.Key.Scope,"familiar/attack-health/"+pair.Key.Id,r.Reply));
            if(sent.IsSuccess)r.Ticket=sent.Value;
        }
    }
    private void RegisterAttackHealth(OperationCoordinator op)
    {
        Result<Unit> Check(NetworkActionContext<AttackRead> call)
        {
            var r=call.Payload;var m=network.CurrentMembership;
            if(r==null||r.Value < -1||call.Player.Id!=r.Actor||r.Room!=m.RoomId||r.Members!=m.Generation||
                !attackHealthRequests.TryGetValue((call.Scope,r.Id),out var active)||active.Request.Actor!=r.Actor||active.Request.Source!=r.Source||
                active.Request.Action!=r.Action||active.Settled&&active.Health!=r.Value)
                return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"原攻击、请求读取的步骤或原本人不符。");
            return Trained();
        }
        var result=commands.RegisterNetworkAction<AttackRead>(new NetworkActionSpec("FamiliarAttackHealth",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
            "Familiar.OriginalAttackOwner.v1","Familiar.AfterAdditionalHits.v1","Familiar.ActualHealth.v1"),Check,(stage,c)=>
        {
            var saved=op.StageMemory(host,stage,"familiar/health/"+c.Payload.Id,()=>Check(c),()=>
            {var active=attackHealthRequests[(c.Scope,c.Payload.Id)];active.Settled=true;active.Health=c.Payload.Value;});
            return saved.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Id):Result<string>.Failure(saved.Error);
        });
        if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
    }
}
