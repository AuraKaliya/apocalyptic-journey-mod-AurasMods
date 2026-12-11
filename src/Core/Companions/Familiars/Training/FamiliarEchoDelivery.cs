using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class EchoPermit
    {
        public string Id="",Primary="",Member="",Enemy="",Birth="",Room="",Type="",Trait="";
        public long Members;
        public int Requested;
    }
    private sealed class EchoOrder
    {
        internal EchoPermit Permit=null!;
        internal ScopeRef Scope;
        internal StatusManager Source=null!,Enemy=null!;
        internal Func<bool> Valid=null!;
        internal string Parent="",Step="";
        internal string Native="";
        internal bool Terminal;
    }
    private sealed class EchoExecution
    {
        internal ScopeRef Scope;
        internal EchoPermit Request=null!;
        internal StatusManager Source=null!,Enemy=null!;
        internal ScriptExecutor Script=null!;
        internal bool Entered,NativeSent;
        internal int Depth;
        internal string Failure="";
        internal NetworkTicket? Report;
        internal string Order=>Request.Id;
    }
    private readonly Dictionary<string,EchoOrder> remoteEchoes=new(StringComparer.Ordinal);
    private readonly Dictionary<string,EchoExecution> receivedEchoes=new(StringComparer.Ordinal);
    private readonly HashSet<(ScopeRef Scope,string Id)> admittedHitNonces=new();
    [ThreadStatic] private static EchoExecution? emittingEcho;
    private void OfferRemoteEcho(HitOpportunity original,HitRule rule,string trait,string order,int amount)
    {
        var m=network.CurrentMembership;
        if(remoteEchoes.ContainsKey(order)||!m.IsHost||!m.Members.Contains(original.Owner.Member))return;
        string birth=controllers.FamiliarHitTarget(original.Fight.Scope,original.Enemy);
        if(birth.Length==0){Report(original.Owner.Member,"echo original enemy unavailable "+order);return;}
        var p=new EchoPermit{Id=order,Primary=original.Nonce,Member=original.Owner.Member,Enemy=original.Enemy.InstanceId,Birth=birth,
            Room=m.RoomId,Members=m.Generation,Type=rule.Spec.DamageType,Trait=trait,Requested=amount};
        remoteEchoes[order]=new EchoOrder{Permit=p,Scope=original.Fight.Scope,Source=original.Source,Enemy=original.Enemy,Valid=()=>InOriginalHit(original),
            Parent=original.Fact.Operation.Value,Step=original.Fact.Step.Value};network.ProjectionsChanged();
        Diag.For(log, "familiar.hit-echo-authorized")?.Write(
            ("order", order), ("member", p.Member), ("target", p.Enemy),
            ("amount", amount), ("parent", original.Fact.Operation.Value), ("step", original.Fact.Step.Value));
    }
    private IReadOnlyDictionary<string,string> ProjectEcho(ScopeRef scope,string member)
    {
        var result=new Dictionary<string,string>(StringComparer.Ordinal);
        if(scope.Kind!=ScopeKind.Battle||!scopes.IsAuthority)return result;
        foreach(var pair in remoteEchoes.Where(x=>x.Value.Scope.Equals(scope)&&!x.Value.Terminal&&x.Value.Permit.Member==member))
            result[pair.Key]=JsonConvert.SerializeObject(pair.Value.Permit);
        return result;
    }
    private void ReceiveEcho(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        if(scope.Kind!=ScopeKind.Battle||scopes.IsAuthority)return;
        foreach(var item in delta)
        {
            if(item.Value==null){receivedEchoes.Remove(item.Key);continue;}
            if(receivedEchoes.ContainsKey(item.Key))continue;
            try
            {
                var p=JsonConvert.DeserializeObject<EchoPermit>(item.Value);var m=network.CurrentMembership;
                if(p==null||p.Id!=item.Key||!Signed(p.Id)||!m.Connected||p.Room!=m.RoomId||p.Members!=m.Generation||
                    p.Member!=m.LocalMember||p.Member!=host.LocalPlayer.Id||p.Requested<=0||!Key(p.Type)||
                    !sentPrimary.TryGetValue(p.Primary,out var original)||!original.Scope.Equals(scope)||original.Room!=p.Room||
                    original.Members!=p.Members||p.Enemy!=original.Enemy.InstanceId||!original.TargetProven||p.Birth!=original.Target)continue;
                var entry=new EchoExecution{Scope=scope,Request=p,Source=original.Source,Enemy=original.Enemy};
                if(OriginalEchoCaster(original))entry.Script=original.OriginalScript!;
                else {entry.Entered=true;entry.Failure="OriginalCasterOrTargetEnded";}
                receivedEchoes[p.Id]=entry;
            }
            catch(Exception error){Diag.For(log, "familiar.hit-permit-unavailable")?.Write(("order", item.Key), ("reason", error.GetBaseException()));}
        }
    }
    private void TickHitDeliveries()
    {
        if(scopes.IsAuthority)
        {
            foreach(var order in remoteEchoes.Values.Where(v=>!v.Terminal).ToArray())
            {
                if(order.Valid()&&network.CurrentMembership.RoomId==order.Permit.Room&&network.CurrentMembership.Generation==order.Permit.Members)continue;
                order.Terminal=true;network.ProjectionsChanged();
                Diag.For(log, "familiar.hit-echo-unavailable")?.Write(("order", order.Permit.Id), ("reason", "OriginalBattleMemberOrBodyEnded"));
            }
            return;
        }
        foreach(var owner in receivedEchoes.Values.ToArray())
        {
            if(owner.Entered){if(owner.Failure.Length!=0)ReportEchoFailure(owner);continue;}
            var p=owner.Request;var original=sentPrimary[p.Primary];
            if(!scopes.IsLive(owner.Scope)||!ReferenceEquals(FightManager.Instance,original.Fight)||
                !ReferenceEquals(original.Epoch,original.Fight.TempVarsMap)||original.Fight.IsFake||Witch.UI.Window.FightUI.IsReset||
                !ReferenceEquals(FightPlayer.Instance?.Status,owner.Source)||!NativeCompanions.IsRoleWriter(owner.Source)||owner.Source.CurHp<=0||
                !original.Fight.statuses.TryGetValue(p.Enemy,out var enemy)||!ReferenceEquals(enemy,owner.Enemy)||enemy.CurHp<=0||
                !OriginalEchoCaster(original)||!ReferenceEquals(original.OriginalScript,owner.Script)||
                !ReferenceEquals(owner.Script.Self,owner.Source)||!owner.Script.dataConfig.data.ContainsKey("Id"))
            {owner.Entered=true;owner.Failure="OriginalCasterOrTargetEnded";ReportEchoFailure(owner);continue;}
            string observed=controllers.FamiliarHitTarget(owner.Scope,enemy);if(observed.Length==0)continue;
            owner.Entered=true;
            if(observed!=p.Birth){owner.Failure="OriginalTargetReplaced";ReportEchoFailure(owner);continue;}
            var old=emittingEcho;var objects=owner.Script.Object;var target=owner.Script.Target;var status=owner.Script.status;
            try
            {
                emittingEcho=owner;owner.Depth=FamiliarHitNative.DamageDepth+1;
                owner.Script.Object=new List<IStatusManager>{enemy};owner.Script.Target=enemy;owner.Script.status=null;
                owner.Script.Damage(p.Requested.ToString(CultureInfo.InvariantCulture),p.Type);
                if(!owner.NativeSent)owner.Failure="NoOriginalNativeDispatch";
                Diag.For(log, "familiar.hit-echo-executed")?.Write(
                    ("order", p.Id), ("native", owner.NativeSent), ("member", p.Member),
                    ("amount", p.Requested));
            }
            catch(Exception ex){if(!owner.NativeSent)owner.Failure="OriginalDamageInterrupted";Diag.For(log, "familiar.hit-echo-reconcile")?.Write(("order", p.Id), ("reason", ex.GetBaseException()));}
            finally{owner.Script.Object=objects;owner.Script.Target=target;owner.Script.status=status;emittingEcho=old;}
        }
    }
    private sealed class EchoFailure
    {public string Id="",Primary="",Reason="";}
    private void ConfigureEchoFailure(OperationCoordinator operations)
    {
        Result<Unit> Valid(NetworkActionContext<EchoFailure> c)
        {
            var f=c.Payload;
            if(f==null||!remoteEchoes.TryGetValue(f.Id,out var row)||!row.Scope.Equals(c.Scope)||row.Permit.Member!=c.Player.Id||
                row.Permit.Primary!=f.Primary||row.Permit.Room!=network.CurrentMembership.RoomId||row.Permit.Members!=network.CurrentMembership.Generation||
                f.Reason is not ("OriginalCasterOrTargetEnded" or "OriginalTargetReplaced" or "NoOriginalNativeDispatch" or "OriginalDamageInterrupted"))
                return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"原追加伤害的受理人或失败凭据不符。");
            return Trained();
        }
        var r=commands.RegisterNetworkAction<EchoFailure>(new NetworkActionSpec("FamiliarEchoResult",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
            "Familiar.OriginalEcho.v1","Familiar.EchoFailure.v1","Familiar.EchoResult.v1"),Valid,(stage,c)=>
        {
            var done=operations.StageMemory(host,stage,"familiar/echo-result/"+c.Payload.Id,()=>Valid(c),()=>
            {
                var row=remoteEchoes[c.Payload.Id];if(row.Terminal||row.Native.Length!=0)return;
                row.Terminal=true;network.ProjectionsChanged();Diag.For(log, "familiar.hit-echo-unavailable")?.Write(("order", c.Payload.Id), ("reason", c.Payload.Reason));
            });
            return done.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Id):Result<string>.Failure(done.Error);
        });
        if(!r.IsSuccess)throw new InvalidOperationException(r.Error.Message);
    }
    private void ReportEchoFailure(EchoExecution owner)
    {
        if(owner.Report!=null)
        {
            var result=commands.GetNetworkResult(owner.Report);if(result.IsSuccess&&result.Value.Status is OperationStatus.Accepted or OperationStatus.Committed)return;
            owner.Report=null;
        }
        var p=owner.Request;var sent=commands.SubmitNetworkAction(new NetworkActionRequest<EchoFailure>("Core/FamiliarEchoResult",1,owner.Scope,
            "familiar/echo-result/"+p.Id,new EchoFailure{Id=p.Id,Primary=p.Primary,Reason=owner.Failure}));
        if(sent.IsSuccess)owner.Report=sent.Value;
    }
    private void FinishRemoteEcho(string order,CombatSettlement result)
    {
        if(!remoteEchoes.TryGetValue(order,out var original)||original.Terminal)return;
        original.Terminal=true;network.ProjectionsChanged();
        Diag.For(log, "familiar.hit-echo-settled")?.Write(
            ("order", order), ("parent", original.Parent), ("originalStep", original.Step),
            ("effect", result.Operation.Value), ("effectStep", result.Step.Value), ("member", original.Permit.Member),
            ("approved", original.Permit.Requested), ("input", result.HitInput), ("shield", result.ShieldAbsorbed),
            ("health", result.HealthLost), ("result", result.Outcome));
    }
    private void ClearHitDeliveries(ScopeRef scope)
    {
        foreach(var k in remoteEchoes.Where(x=>x.Value.Scope.Equals(scope)).ToArray())
        {
            if(!k.Value.Terminal)Diag.For(log, "familiar.hit-echo-reconcile")?.Write(("order", k.Key), ("reason", "OriginalBattleEnded"));
            remoteEchoes.Remove(k.Key);
        }
        foreach(var k in receivedEchoes.Where(x=>x.Value.Scope.Equals(scope)).Select(x=>x.Key).ToArray())receivedEchoes.Remove(k);
        foreach(var k in sentPrimary.Where(x=>x.Value.Scope.Equals(scope)).Select(x=>x.Key).ToArray())sentPrimary.Remove(k);
        foreach(var k in routedHits.Where(x=>x.Value.Scope.Equals(scope)).Select(x=>x.Key).ToArray())routedHits.Remove(k);
        admittedHitNonces.RemoveWhere(x=>x.Scope.Equals(scope));
    }
}
