using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Networking.Commands
{
    internal sealed partial class NetworkActionService
    {
        private sealed class Api : INetworkActionApi
        {
            private readonly NetworkActionService service;
            private readonly SessionAccess owner;
            internal Api(NetworkActionService service,SessionAccess access)
            {
                this.service=service;owner=access;
                owner.OnClose(()=>{
                    foreach(var item in service.actions.ToArray())
                    {item.Value.Holders.Remove(owner);if(item.Value.Holders.Count==0)service.actions.Remove(item.Key);}
                    foreach(var item in service.requests.Values.Where(p=>p.Owner==owner).ToArray())
                    {
                        service.RetireWire(item);
                        service.requests.Remove(item.Ticket.Value);
                    }
                });
            }
            public Result<NetworkActionRegistration> RegisterNetworkAction<T>(NetworkActionSpec spec,Func<NetworkActionContext<T>,Result<Unit>> validate,
                Func<IStagingContext,NetworkActionContext<T>,Result<string>> execute)=>Declare(null,spec,validate,execute);
            public Result<NetworkActionRegistration> UpdateNetworkAction<T>(NetworkActionRegistration handle,NetworkActionSpec spec,
                Func<NetworkActionContext<T>,Result<Unit>> validate,Func<IStagingContext,NetworkActionContext<T>,Result<string>> execute) =>
                handle==null?Result<NetworkActionRegistration>.Failure(CoreErrorCode.InvalidInput,"Missing registration."):Declare(handle,spec,validate,execute);
            private Result<NetworkActionRegistration> Declare<T>(NetworkActionRegistration? replacing,NetworkActionSpec spec,
                Func<NetworkActionContext<T>,Result<Unit>> validate,Func<IStagingContext,NetworkActionContext<T>,Result<string>> execute)
            {
                var allowed=owner.CheckControl();if(!allowed.IsSuccess)return Result<NetworkActionRegistration>.Failure(allowed.Error);
                if(spec==null||!NetworkCommandWire.Local(spec.LocalId)||spec.PayloadVersion<1||!NetworkCommandWire.Scopes.Contains(spec.Scope)||
                    !Enum.IsDefined(typeof(NetworkInitiator),spec.Allowed)||!NetworkCommandWire.Part(spec.ValidatorId)||!NetworkCommandWire.Part(spec.HandlerId)||
                    !NetworkCommandWire.Part(spec.ReceiptSchema)||validate==null||execute==null)
                    return Result<NetworkActionRegistration>.Failure(CoreErrorCode.InvalidInput,"Invalid network action declaration.");
                string key=owner.Provider.Value+"/"+spec.LocalId;
                service.actions.TryGetValue(key,out var old);
                if(replacing!=null && (old?.Handle!=replacing||!old.Holders.ContainsKey(owner)))return Result<NetworkActionRegistration>.Failure(CoreErrorCode.NotAuthorized,"Foreign or stale action registration.");
                if(old!=null&&!old.Same(spec,typeof(T)))
                {
                    if(replacing==null||old.Holders.Count!=1)return Result<NetworkActionRegistration>.Failure(CoreErrorCode.Conflict,"Action has another declaration.");
                    old=null;
                }
                if(old==null)
                {
                    old=new Definition(spec,typeof(T),new NetworkActionRegistration(key,new Revision(++service.revision)));
                    service.actions[key]=old;
                }
                var callback=new Callback((command,scope,player,intent,target,seq,submittedBy,fragmented)=>{
                    var typed=command["payload"]!.ToObject<T>(Serializer());
                    if(typed==null||fragmented&&typed is not IFragmentedCommand {AllowFragments:true}||
                        typed is IFragmentedCommand {RetryDelivery:true}&&command["generation"]==null)
                        throw new FormatException("Network action payload is null or incompatible.");
                    return new NetworkActionContext<T>(key,scope,new OwnerRef(OwnerKind.Player,player.Player),player.IsHost,intent,target,typed,seq,submittedBy);
                },c=>validate((NetworkActionContext<T>)c),(s,c)=>execute(s,(NetworkActionContext<T>)c));
                old.Holders.TryAdd(owner,callback);
                return Result<NetworkActionRegistration>.Success(old.Handle);
            }
            public Result<Unit> UnregisterNetworkAction(NetworkActionRegistration handle)
            {
                var allowed=owner.CheckControl();if(!allowed.IsSuccess)return allowed;
                if(handle==null||!service.actions.TryGetValue(handle.Action,out var current)||current.Handle!=handle||!current.Holders.Remove(owner))
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Foreign or stale action registration.");
                if(current.Holders.Count==0)service.actions.Remove(handle.Action);return Result<Unit>.Success(Unit.Value);
            }
            public Result<NetworkTicket> SubmitNetworkAction<T>(NetworkActionRequest<T> request)
            {
                var allowed=owner.CheckControl();if(!allowed.IsSuccess)return Result<NetworkTicket>.Failure(allowed.Error);
                if(request==null||!NetworkCommandWire.Action(request.Action)||!NetworkCommandWire.Part(request.IntentId)||
                    request.PayloadVersion<1||request.Payload==null||(request.Target!=null&&!NetworkCommandWire.Part(request.Target,500))||
                    request.ExpectedRevisions.Count>64||request.ExpectedRevisions.Any(p=>!NetworkCommandWire.Part(p.Key,700)||p.Value<0))
                    return Result<NetworkTicket>.Failure(CoreErrorCode.InvalidInput,"Invalid action, intent, payload or revisions.");
                var live=owner.CheckRead(request.Scope);if(!live.IsSuccess)return Result<NetworkTicket>.Failure(live.Error);
                if(!owner.HasLocalPlayer||service.outbound==null||service.peerRoom==null||service.clientNonce==null)
                    return Result<NetworkTicket>.Failure(CoreErrorCode.SourceUnavailable,"Waiting for the authenticated host room.");
                if(!service.bindings.TryGetValue(request.Scope.Kind,out var binding)||binding.Local!=null&&!binding.Local.Value.Equals(request.Scope))
                    return Result<NetworkTicket>.Failure(CoreErrorCode.ScopeClosed,"No host scope corresponds to this local scope.");
                if(!binding.Local.HasValue)binding.Local=service.EligibleLocal(request.Scope.Kind);
                if(!binding.Local.HasValue||!binding.Local.Value.Equals(request.Scope))return Result<NetworkTicket>.Failure(CoreErrorCode.ScopeClosed,"The current host scope is unavailable.");
                var packet=NetworkCommandWire.Packet("command");
                packet["client"]=service.clientNonce;packet["room"]=service.peerRoom;packet["scope"]=binding.Token;packet["kind"]=(int)request.Scope.Kind;
                packet["intent"]=request.IntentId;packet["action"]=request.Action;packet["version"]=request.PayloadVersion;packet["target"]=request.Target;
                try
                {
                    using(var guard=ExecutionGuard.Restrict(owner))packet["payload"]=JToken.FromObject(request.Payload!,Serializer());
                    var expected=new JObject();foreach(var item in request.ExpectedRevisions)expected[item.Key]=item.Value;packet["expected"]=expected;
                    string hash=Fingerprint(packet);
                    string id=CallerTicket(owner.Provider.Value,owner.Module.Value,Identify(service.peerRoom,binding.Token,owner.LocalPlayer.Id,request.IntentId));
                    packet["ticket"]=id;packet["hash"]=hash;
                    if(service.requests.TryGetValue(id,out var previous))
                    {
                        if(previous.Owner!=owner)return Result<NetworkTicket>.Failure(CoreErrorCode.NotAuthorized,"Ticket belongs to another module session.");
                        if(previous.Hash!=hash)return Result<NetworkTicket>.Failure(CoreErrorCode.Conflict,"The intent already has a different payload.");
                        if(service.outgoingUploads.Contains(previous))service.RetryUpload(owner,previous.Ticket);
                        else if(previous.Receipt.Status==OperationStatus.Accepted&&previous.Wire!=null)
                            try
                            {
                                Diag.For(service.log,"network.transfer.retried")?.Write(("intent",request.IntentId),("ticket",id),("action",request.Action));
                                previous.Send(service.outbound);
                            }catch(Exception ex){return Result<NetworkTicket>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message);}
                        return Result<NetworkTicket>.Success(previous.Ticket);
                    }
                    if(!service.actions.TryGetValue(request.Action,out var definition))return Result<NetworkTicket>.Failure(CoreErrorCode.CapabilityUnavailable,"Unregistered network action.");
                    if(definition.Payload!=typeof(T)||definition.Spec.PayloadVersion!=request.PayloadVersion)return Result<NetworkTicket>.Failure(CoreErrorCode.UnsupportedVersion,"Incompatible network payload/version.");
                    if(definition.Spec.Scope!=request.Scope.Kind)return Result<NetworkTicket>.Failure(CoreErrorCode.InvalidInput,"Wrong scope for registered action.");
                    var wire=service.EncodeCommand(packet,request.Payload);
                    if(wire.Length>1&&!service.UploadCapacity())
                        return Result<NetworkTicket>.Failure(CoreErrorCode.SourceUnavailable,"等待原有快照传输完成。");
                    var ticket=new NetworkTicket(id);
                    var pending=new Pending(ticket,owner,request.Scope,wire,hash,service.peerRoom,binding.Token,request.IntentId,request.Action,
                        service.projectionClock(),service.CurrentMembership.Generation);
                    service.requests.Add(id,pending);
                    if(wire.Length>1||request.Payload is IFragmentedCommand {RetryDelivery:true})service.TrackUpload(pending);
                    Diag.For(service.log,"network.command.submitted")?.Write(("provider",owner.Provider),("module",owner.Module),
                        ("scope",request.Scope.InstanceId),("intent",request.IntentId),("action",request.Action),("ticket",id),("originTrace",Diag.Owner(service.log)?.CurrentTrace));
                    Diag.For(service.log,"network.payload.encoded")?.Write(("ticket",id),("intent",request.IntentId),
                        ("version",request.PayloadVersion),("bytes",wire.Sum(frame=>System.Text.Encoding.UTF8.GetByteCount(frame))),("frames",wire.Length));
                    try
                    {
                        pending.Send(service.outbound);
                        Diag.For(service.log,"network.command.sent")?.Write(("ticket",id),("intent",request.IntentId),("action",request.Action));
                    }
                    catch(Exception ex)
                    {
                        Diag.For(service.log,"network.command.send-failed")?.Write(("ticket",id),("intent",request.IntentId),("reason",ex));
                        return Result<NetworkTicket>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message);
                    }
                    return Result<NetworkTicket>.Success(ticket);
                }
                catch(Exception ex){return Result<NetworkTicket>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
            }
            public Result<NetworkActionReceipt> GetNetworkResult(NetworkTicket ticket)
            {
                var allowed=owner.CheckRead(owner.Runtime);if(!allowed.IsSuccess)return Result<NetworkActionReceipt>.Failure(allowed.Error);
                if(ticket==null || !service.requests.TryGetValue(ticket.Value,out var item)||item.Ticket!=ticket||item.Owner!=owner||
                    !owner.HasLocalPlayer||!item.Player.Equals(owner.LocalPlayer))
                    return Result<NetworkActionReceipt>.Failure(CoreErrorCode.NotAuthorized,"Unknown, foreign or obsolete network ticket.");
                return Result<NetworkActionReceipt>.Success(item.Receipt);
            }
            public Result<IDisposable> ObserveNetworkResult(NetworkTicket ticket,Action<NetworkActionReceipt> changed)
            {
                var initial=GetNetworkResult(ticket);
                if(!initial.IsSuccess)return Result<IDisposable>.Failure(initial.Error);
                if(changed==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"Missing receipt observer.");
                void Receive(NetworkTicket update)
                {
                    if(!ReferenceEquals(update,ticket))return;
                    var result=GetNetworkResult(ticket);if(!result.IsSuccess)return;
                    using var guard=ExecutionGuard.Restrict(owner);changed(result.Value);
                }
                Action? cleanup=null;
                cleanup=()=>{service.ReceiptChanged-=Receive;owner.RemoveCleanup(cleanup!);};
                service.ReceiptChanged+=Receive;owner.OnClose(cleanup);
                try{Receive(ticket);return Result<IDisposable>.Success(new ReleaseAction(cleanup));}
                catch(Exception ex){cleanup();return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
            }
            public Result<NetworkActionReceipt> RefreshNetworkResult(NetworkTicket ticket)
            {
                var current=GetNetworkResult(ticket);
                if(!current.IsSuccess)return current;
                var item=service.requests[ticket.Value];
                if(item.HasHostDecision)return current;
                if(service.outbound==null||service.peerRoom==null||service.clientNonce==null)
                    return Result<NetworkActionReceipt>.Failure(CoreErrorCode.SourceUnavailable,"The authenticated host is unavailable.");
                if(service.peerRoom!=item.Room)
                    return Result<NetworkActionReceipt>.Failure(CoreErrorCode.ScopeClosed,"This ticket belongs to another room.");
                try
                {
                    var query=NetworkCommandWire.Packet("query");query["client"]=service.clientNonce;
                    query["room"]=item.Room;query["scope"]=item.ScopeToken;query["kind"]=(int)item.Scope.Kind;
                    query["ticket"]=item.Ticket.Value;query["hash"]=item.Hash;query["intent"]=item.Intent;query["action"]=item.Action;
                    service.outbound(NetworkCommandWire.Encode(query));
                    return GetNetworkResult(ticket);
                }
                catch(Exception ex){return Result<NetworkActionReceipt>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message);}
            }
        }

        private JObject? Decide(Sender sender,JObject request,bool query,bool fragmented)
        {
            string hostRoom=serverRoom!, clientRoom=NetworkCommandWire.Text(request,"room");
            string token=NetworkCommandWire.Text(request,"scope"),intent=NetworkCommandWire.Text(request,"intent");
            string action=NetworkCommandWire.Text(request,"action",301),clientHash=NetworkCommandWire.Text(request,"hash");
            var response=NetworkCommandWire.Packet("receipt");response["room"]=clientRoom;response["scope"]=token;response["hash"]=clientHash;response["actor"]=sender.Player;
            string? ticket=(string?)request["ticket"];
            Diag.For(log,"network.command.received")?.Write(("action",action),("intent",intent),("ticket",ticket),("actor",sender.Player),("query",query));
            JObject Reject(CoreError error)
            {
                Diag.For(log,"network.command.rejected")?.Write(("ticket",ticket),("action",action),("actor",sender.Player),
                    ("intent",intent),("code",error.Code),("revision",error.CurrentRevision));
                response["status"]=(int)OperationStatus.Rejected;response["error"]=NetworkCommandWire.Error(error);return response;
            }
            if(request["kind"]?.Type!=JTokenType.Integer || !NetworkCommandWire.Scopes.Contains((ScopeKind)(int)request["kind"]!) ||
                !NetworkCommandWire.Action(action)||!NetworkCommandWire.Nonce(clientRoom)||!NetworkCommandWire.Digest(token)||
                !NetworkCommandWire.Digest(clientHash)||!NetworkCommandWire.Digest((string?)request["ticket"]))
                return Reject(new CoreError(CoreErrorCode.InvalidInput,"Invalid action, scope or ticket identity."));
            var kind=(ScopeKind)(int)request["kind"]!;
            if(clientRoom!=hostRoom)return Reject(new CoreError(CoreErrorCode.ScopeClosed,"The original host room has ended."));
            string hash=query?clientHash:Fingerprint(request),id=Identify(hostRoom,token,sender.Player,intent);
            if(hash!=clientHash)return Reject(new CoreError(CoreErrorCode.Conflict,"Network request fingerprint mismatch."));
            if(decisions.TryGetValue(id,out var prior))
            {
                if(prior.Hash!=hash)return Reject(new CoreError(CoreErrorCode.Conflict,"This player already used the intent with another request."));
                Diag.For(log,"network.command.reused")?.Write(("ticket",ticket),("intent",intent),
                    ("operation",(string?)prior.Reply["operation"]),("action",action));
                return (JObject)prior.Reply.DeepClone();
            }
            var local=One(kind);
            if(!local.HasValue || ScopeToken(hostRoom,local.Value)!=token)
                return Reject(new CoreError(CoreErrorCode.ScopeClosed,"The original host room or scope has ended."));
            if(query)return null; // A query can precede admission; it must never create or reject an otherwise valid intent.
            // A surviving connection may still deliver a complete old command after a roster change.
            // Prior decisions above remain readable. A stale first delivery cannot take an admission number.
            if(request["generation"] is {} generation&&
                (generation.Type!=JTokenType.Integer||(long)generation!=CurrentMembership.Generation))return null;
            var scope=local.Value;
            using var correlation=Diag.Owner(log)?.Correlate(ticket);
            long order=++sequence;response["seq"]=order;
            JObject Remember(JObject answer)
            {
                decisions[id]=new ServerResult(hash,(JObject)answer.DeepClone());
                Diag.For(log, "network.decided")?.Write(
                    ("room", hostRoom), ("scope", scope.InstanceId), ("actor", sender.Player), ("ticket",ticket),
                    ("action", action), ("intent", intent), ("sequence", order),
                    ("operation", (string?)answer["operation"]), ("status", (OperationStatus)(int)answer["status"]!));
                return answer;
            }
            JObject Deny(CoreErrorCode code,string reason)=>Remember(Reject(new CoreError(code,reason)));
            if(!actions.TryGetValue(action,out var definition))return Deny(CoreErrorCode.CapabilityUnavailable,"The host has not registered this action.");
            if(request["version"]?.Type!=JTokenType.Integer || (int)request["version"]! !=definition.Spec.PayloadVersion)
                return Deny(CoreErrorCode.UnsupportedVersion,"Incompatible host payload version.");
            if(definition.Spec.Scope!=kind || (request["target"]?.Type!=JTokenType.Null&&request["target"]?.Type!=JTokenType.String) ||
                (request["target"]?.Type==JTokenType.String&&!NetworkCommandWire.Part((string?)request["target"],500)) ||
                request["payload"]==null || request["expected"] is not JObject revisions || revisions.Count>64)
                return Deny(CoreErrorCode.InvalidInput,"Action scope, target or payload is invalid.");
            if(definition.Spec.Allowed==NetworkInitiator.HostOnly&&!sender.IsHost)
                return Deny(CoreErrorCode.NotAuthorized,"The action requires the host's local connection.");
            if(!authorityOwner.HasValue||!authorityOwner.Value.Equals(authority.LocalPlayer))RecoverAuthorized();
            if(!authority.IsAuthority||!authority.HasLocalPlayer||!CurrentMembership.IsHost||!CurrentMembership.Connected||
                !authorityOwner.HasValue||!authorityOwner.Value.Equals(authority.LocalPlayer)||
                CurrentMembership.HostMember!=authority.LocalPlayer.Id||!CurrentMembership.Members.Contains(sender.Player)||
                !sender.StillMember())return Deny(CoreErrorCode.NotAuthorized,"Host authority or connection was lost.");
            var currentHost=authority.LocalPlayer;
            var executor=definition.Holders.OrderBy(p=>p.Key.Module.Value,StringComparer.Ordinal).First();
            var expected=new Dictionary<string,long>(StringComparer.Ordinal);
            try
            {
                foreach(var pair in revisions.Properties())
                {
                    if(!NetworkCommandWire.Part(pair.Name,700)||pair.Value.Type!=JTokenType.Integer||(long)pair.Value<0)return Deny(CoreErrorCode.InvalidInput,"Invalid expected revision.");
                    expected.Add(pair.Name,(long)pair.Value);
                }
                object context;
                using(ExecutionGuard.Restrict(executor.Key))
                {
                    context=executor.Value.Decode(request,scope,sender,intent,(string?)request["target"],order,
                        (provider,module)=>CallerTicket(provider,module,id)==ticket,fragmented);
                    var valid=executor.Value.Validate(context);
                    if(valid==null)return Deny(CoreErrorCode.InvalidInput,"Validator returned no result.");
                    if(!valid.IsSuccess)return Remember(Reject(valid.Error));
                    Diag.For(log,"network.command.validated")?.Write(("ticket",ticket),("intent",intent),("actor",sender.Player),
                        ("action",action),("scope",scope.InstanceId),("sequence",order));
                }
                if(!sender.StillMember()||!executor.Key.IsActive||!scopes.IsLive(scope)||!currentHost.Equals(authority.LocalPlayer))return Deny(CoreErrorCode.ScopeClosed,"The sender, handler, host profile or scope is no longer active.");
                string? resultJson=null;
                CoreError? failed=null;
                var operation=new OperationRequest(scope,"Networking/"+id,new OwnerRef(OwnerKind.Team,"party"),action,
                    new JArray(sender.Player,hostRoom,token,hash).ToString(Formatting.None),expected);
                var executed=operations.RunNetwork(authority,executor.Key,operation,write=>{
                    var output=executor.Value.Apply(write,context);
                    if(output==null)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Handler returned no result.");
                    if(!output.IsSuccess){failed=output.Error;return Result<Unit>.Failure(failed);}
                    if(output.Value==null||System.Text.Encoding.UTF8.GetByteCount(output.Value)>8192)
                        return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid business receipt size.");
                    resultJson=OperationJournal.Canonical(OperationJournal.Parse(output.Value)).ToString(Formatting.None);
                    if(!sender.StillMember()||!authority.IsAuthority||!currentHost.Equals(authority.LocalPlayer))return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Authority changed during execution.");
                    return Result<Unit>.Success(Unit.Value);
                },error=>failed=error);
                if(!executed.IsSuccess)return Remember(Reject(executed.Error));
                var receipt=executed.Value;response["status"]=(int)receipt.Status;response["operation"]=receipt.Operation.Value;
                if(receipt.Status==OperationStatus.Committed)
                {
                    response["result"]=resultJson;
                    Diag.For(log,"network.command.committed")?.Write(("ticket",ticket),("intent",intent),("actor",sender.Player),
                        ("action",action),("scope",scope.InstanceId),("operation",receipt.Operation),("status",receipt.Status));
                }
                else
                {
                    var code=receipt.Status==OperationStatus.NeedsReconciliation?CoreErrorCode.NeedsReconciliation:CoreErrorCode.InvalidInput;
                    if(Enum.TryParse(receipt.Reason.Split(':')[0],out CoreErrorCode reported))code=reported;
                    response["error"]=NetworkCommandWire.Error(failed??new CoreError(code,receipt.Reason));
                }
                return Remember(response);
            }
            catch(Exception ex){return Deny(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
        }
    }
}
