using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using HarmonyLib;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        internal string ExpeditionMembership=>transport?.CurrentMembership.RoomId+"/"+transport?.CurrentMembership.Generation;
        private sealed class ExpeditionSeen {public string Token="";public bool Interrupted;}
        private NetworkTicket? expeditionReceipt;
        private string receiptToken="";
        private TimeSpan retryObservation;
        private void AttachExpeditionDelivery(NetworkActionService network,INetworkActionApi channel)
        {
            var spec=new NetworkActionSpec("ObserveExpeditionNode",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,"VerifyExpeditionNode.v1","ObserveExpeditionNode.v1");
            Result<Unit> Check(ScopeRef scope,string actor,ExpeditionSeen p)=>p!=null&&scopes.IsLive(scope)&&scope.Equals(ActiveScope)&&
                p.Token?.Length==64&&VerifiedFinaleMembers().Contains(actor)&&(p.Interrupted?native?.OriginalRosterToken():native?.DeliveryToken())==p.Token?
                Ok():No(CoreErrorCode.ScopeClosed,"楼层、原节点或房间成员代次已改变。");
            var result=channel.RegisterNetworkAction<ExpeditionSeen>(spec,c=>Check(c.Scope,c.Player.Id,c.Payload),(tx,c)=>
            {
                string who=c.Player.Id,token=c.Payload.Token;
                var op=operations.StageNativeStep(netOwner!,tx,"ExpeditionSeen."+token+"."+who+"."+c.Payload.Interrupted,()=>Check(c.Scope,who,c.Payload),()=>
                {if(c.Payload.Interrupted)native!.StopOriginalRoster(token);else native!.RememberExpeditionNode(who,token);});
                return op.IsSuccess?NetworkCommandWire.TextReceipt(token):Result<string>.Failure(op.Error);
            });
            if(!result.IsSuccess)throw new InvalidOperationException(result.Error.Message);
            network.Ticked+=TickExpeditionDelivery;
        }
        private void TickExpeditionDelivery(){native?.PollExpeditionDelivery();native?.TickDecisions();native?.TickDeckOrders();PumpCardDraws();native?.TickCardRules();}
        internal bool ReportExpeditionSeen(string token,bool interrupted=false)
        {
            if(!IsRemote||finaleChannel==null||transport?.CurrentMembership.Connected!=true)return false;
            var identity=token+(interrupted?"/stopped":"/seen");
            if(receiptToken!=identity){receiptToken=identity;expeditionReceipt=null;retryObservation=TimeSpan.MinValue;}
            if(expeditionReceipt!=null)
            {
                var receipt=finaleChannel.GetNetworkResult(expeditionReceipt);
                if(receipt.IsSuccess&&receipt.Value.Status==OperationStatus.Committed)return true;
                if(receipt.IsSuccess&&receipt.Value.Status==OperationStatus.Accepted)return false;
                expeditionReceipt=null;retryObservation=RuntimeClock.AfterSeconds(2);
            }
            if(RuntimeClock.Elapsed<retryObservation)return false;
            var r=finaleChannel.SubmitNetworkAction(new NetworkActionRequest<ExpeditionSeen>("Core/ObserveExpeditionNode",1,ActiveScope,
                "expedition."+token+"."+Guid.NewGuid().ToString("N"),new ExpeditionSeen{Token=token,Interrupted=interrupted}));
            if(r.IsSuccess)expeditionReceipt=r.Value;
            retryObservation=RuntimeClock.AfterSeconds(2);
            return false;
        }
    }
    internal sealed partial class NativeModes
    {
        private sealed class PendingMapDispatch
        {
            internal MapManager Map=null!;
            internal MapTree.Node Node=null!;
            internal string Stamp="";
            internal int Position;
        }
        private PendingMapDispatch? pendingMap;
        private readonly HashSet<string> readyForNode=new HashSet<string>(StringComparer.Ordinal);
        private string awaitingStamp="",dispatchedStamp="",replicaToken="",reportedToken="";
        private static string EncounterStamp(ExpeditionFloor floor)=>AtomicFileStore.Key(floor.Save+"\n"+floor.Mode+"\n"+JsonConvert.SerializeObject(floor.Visited));
        internal string? DeliveryToken()
        {
            if(ActiveExpedition()!=this||World.IsRemote||installedPlan?.Expedition?.Combat==null)return null;
            var floor=ReadFloor();if(floor?.Visited==null||boundMap?.Level!=floor.Visited.Position||!ReferenceEquals(boundMap,MapManager.Instance))return null;
            return AtomicFileStore.Key(EncounterStamp(floor)+"\n"+World.ExpeditionMembership);
        }
        internal void RememberExpeditionNode(string actor,string token){if(awaitingStamp==token)readyForNode.Add(actor);}
        internal string? OriginalRosterToken()
        {
            var f=ReadFloor();
            return f?.Visited?.EnemyTerms==null?null:AtomicFileStore.Key(EncounterStamp(f)+"\n"+World.ExpeditionMembership);
        }
        private bool GateExpeditionNode(ExpeditionFloor floor,MapManager map,MapTree.Node node)
        {
            if(installedPlan?.Expedition?.Combat==null||node.data["Type"]!="Fight")return true;
            string stamp=EncounterStamp(floor);
            if(dispatchedStamp==stamp)return false;
            string token=DeliveryToken()??throw new InvalidOperationException("缺少原节点的权威凭据。");
            if(awaitingStamp!=token){awaitingStamp=token;readyForNode.Clear();World.PublishFinale();}
            var members=World.VerifiedFinaleMembers();
            if(members.Length!=0&&members.All(id=>id==World.LocalMember||readyForNode.Contains(id))&&AcceptOriginalRoster(floor,token))
            {pendingMap=null;dispatchedStamp=stamp;return true;}
            pendingMap=new PendingMapDispatch{Map=map,Node=node,Stamp=stamp,Position=map.Level};
            return false;
        }
        internal void PollExpeditionDelivery()
        {
            if(ActiveExpedition()!=this)return;
            if(World.IsRemote)
            {
                if(stoppedRoster.Length==64&&stoppedRoster==OriginalRosterToken())
                {if(stoppedRoster!=reportedRosterFault&&World.ReportExpeditionSeen(stoppedRoster,true))reportedRosterFault=stoppedRoster;return;}
                if(replicaToken.Length==64&&replicaToken!=reportedToken&&remoteFloor!=null&&AcceptOriginalRoster(remoteFloor,replicaToken)&&
                    World.ReportExpeditionSeen(replicaToken))reportedToken=replicaToken;
                return;
            }
            var pending=pendingMap;if(pending==null)return;
            try
            {
                var floor=ReadFloor();
                if(floor?.Visited==null||!ReferenceEquals(boundMap,pending.Map)||boundMap!.Level!=pending.Position||
                    !ReferenceEquals(pending.Node,boundMap.ModeMapManager.MapTree?.currentNode)||EncounterStamp(floor)!=pending.Stamp||AuthorityFinale()!=null)
                {pendingMap=null;return;}
                string? token=DeliveryToken();
                if(awaitingStamp!=token){awaitingStamp=token??"";readyForNode.Clear();World.PublishFinale();return;}
                var members=World.VerifiedFinaleMembers();
                if(members.Length==0||members.Any(id=>id!=World.LocalMember&&!readyForNode.Contains(id))||token==null||!AcceptOriginalRoster(floor,token))return;
                // Resume the native command itself once, before its LevelCount, Dice and RpcLoadMap side effects.
                pendingMap=null;
                AccessTools.Method(typeof(MapManager),"UserCode_CmdNextMap").Invoke(pending.Map,null);
            }
            catch(Exception error){ExpeditionProblem(error);}
        }
        private void ClearExpeditionDelivery()
        {pendingMap=null;readyForNode.Clear();awaitingStamp=dispatchedStamp=replicaToken=reportedToken="";ClearEnemyRoster();}
    }
}
