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
        private readonly ScopeCatalog scopes;
        private readonly OperationCoordinator operations;
        private SessionAccess authority;
        private OwnerRef? authorityOwner;
        private readonly Action<string> log;
        private readonly Dictionary<string,Definition> actions=new Dictionary<string,Definition>(StringComparer.Ordinal);
        private readonly Dictionary<string,Pending> requests=new Dictionary<string,Pending>(StringComparer.Ordinal);
        private readonly Dictionary<string,ServerResult> decisions=new Dictionary<string,ServerResult>(StringComparer.Ordinal);
        private readonly Dictionary<ScopeKind,Binding> bindings=new Dictionary<ScopeKind,Binding>();
        private readonly Dictionary<ScopeKind,string> retiredTokens=new Dictionary<ScopeKind,string>();
        private readonly Dictionary<ScopeKind,ScopeRef> excludedLocals=new Dictionary<ScopeKind,ScopeRef>();
        private readonly Queue<Action> fifo=new Queue<Action>();
        private string? serverRoom,peerRoom,clientNonce;
        private Action<string>? outbound;
        private MirrorCommandDriver? driver;
        private bool dispatching,closed,authorityBound;
        private long sequence,revision,directorySequence,lastDirectorySequence;

        internal NetworkActionService(ScopeCatalog scopes,OperationCoordinator operations,Action<string> log,Func<long>? projectionClock=null)
        {
            this.scopes=scopes;this.operations=operations;this.log=log;
            this.projectionClock=projectionClock??System.Diagnostics.Stopwatch.GetTimestamp;
            authority=new SessionAccess(scopes,"Core/Networking","Authority",log);
            scopes.Released+=ScopeClosed;
        }
        internal void RecoverAuthorized()
        {
            if(closed||serverRoom==null||!CurrentMembership.Connected||!CurrentMembership.IsHost||
                !authority.IsProfileReady||!authority.IsAuthority||!authority.CanRecoverShared||
                CurrentMembership.HostMember!=authority.LocalPlayer.Id)return;
            var profile=authority.LocalPlayer;
            if(!authorityBound||!authorityOwner.HasValue||!authorityOwner.Value.Equals(profile))
            {
                authority.Close();
                // A shared ledger uses the team's write permission; its recovery must still be
                // owned by the host profile that created it, including after a Player restart.
                authority=new SessionAccess(scopes,"Core/Networking","Authority."+AtomicFileStore.Key(profile.Id),log);
                authorityBound=true;authorityOwner=profile;operations.Bind(authority);
            }
            else operations.RecoverAuthorized(authority);
        }
        internal INetworkActionApi Bind(SessionAccess access)=>new Api(this,access);
        private readonly object tickGate=new();
        private Action? ticked;
        private volatile Delegate[]? tickSnapshot;
        internal event Action? Ticked
        {
            add {lock(tickGate){if(closed)return;ticked+=value;tickSnapshot=null;}}
            remove {lock(tickGate){ticked-=value;tickSnapshot=null;}}
        }
        private Delegate[] TickListeners()
        {
            lock(tickGate)return tickSnapshot??=ticked?.GetInvocationList()??Array.Empty<Delegate>();
        }
        // Intervals within this runtime share the transport clock. Never persist its ticks.
        internal long MonotonicNow=>projectionClock();
        internal void FrameTick()
        {
            if(closed)return;
            MaintainUploads();
            RecoverProjections();
            var listeners=tickSnapshot??TickListeners();
            if(listeners.Length==0)return;
            using var timing=Diag.Time(log,"frame.listeners");
            // Reentrant changes invalidate the next snapshot. The current frame keeps its original order.
            foreach(Action listener in listeners)
                try{listener();}catch(Exception ex){Diag.For(log, "network.tick-failed")?.Write(("reason", ex.GetBaseException()));}
        }
        internal void AttachMirror(){if(!closed&&driver==null)driver=MirrorCommandDriver.Attach(this);}
        internal void Close()
        {
            if(closed)return;closed=true;
            driver?.Detach();driver=null;scopes.Released-=ScopeClosed;SetClient(null);SetServer(false);
            actions.Clear();outgoingUploads.Clear();requests.Clear();fifo.Clear();authority.Close();MembershipChanged=null;ConsistencyReceived=null;PresentationReceived=null;RecordWindowReceived=null;WorkshopReceived=null;JourneyReceived=null;ReceiptChanged=null;projections.Clear();
            lock(tickGate){ticked=null;tickSnapshot=null;}
        }

        internal readonly struct Sender
        {
            internal readonly string Player;
            internal readonly bool IsHost;
            internal readonly Func<bool> StillMember;
            internal Sender(string player,bool host,Func<bool> stillMember){Player=player;IsHost=host;StillMember=stillMember;}
        }
        private sealed class Binding
        {
            internal readonly string Token;
            internal ScopeRef? Local;
            internal Binding(string token,ScopeRef? local){Token=token;Local=local;}
        }
        private sealed class Callback
        {
            internal readonly Func<JToken,ScopeRef,Sender,string,string?,long,Func<string,string,bool>,bool,object> Decode;
            internal readonly Func<object,Result<Unit>> Validate;
            internal readonly Func<IStagingContext,object,Result<string>> Apply;
            internal Callback(Func<JToken,ScopeRef,Sender,string,string?,long,Func<string,string,bool>,bool,object> decode,Func<object,Result<Unit>> validate,Func<IStagingContext,object,Result<string>> apply)
            {Decode=decode;Validate=validate;Apply=apply;}
        }
        private sealed class Definition
        {
            internal readonly NetworkActionSpec Spec;
            internal readonly Type Payload;
            internal readonly NetworkActionRegistration Handle;
            internal readonly Dictionary<SessionAccess,Callback> Holders=new Dictionary<SessionAccess,Callback>();
            internal Definition(NetworkActionSpec spec,Type payload,NetworkActionRegistration handle){Spec=spec;Payload=payload;Handle=handle;}
            internal bool Same(NetworkActionSpec s,Type type)=>Payload==type && Spec.PayloadVersion==s.PayloadVersion && Spec.Scope==s.Scope &&
                Spec.Allowed==s.Allowed&&Spec.ValidatorId==s.ValidatorId&&Spec.HandlerId==s.HandlerId&&Spec.ReceiptSchema==s.ReceiptSchema;
        }
        private sealed class Pending
        {
            internal readonly NetworkTicket Ticket;
            internal readonly SessionAccess Owner;
            internal readonly OwnerRef Player;
            internal readonly ScopeRef Scope;
            internal readonly string Hash,Room,ScopeToken,Intent,Action;
            internal string[]? Wire;
            internal long NextUpload;
            internal int UploadRetries;
            internal readonly long Submitted,Generation;
            internal bool Sending;
            internal NetworkActionReceipt Receipt;
            internal bool HasHostDecision;
            internal Pending(NetworkTicket ticket,SessionAccess owner,ScopeRef scope,string[] wire,string hash,string room,string token,string intent,string action,long submitted,long generation)
            {Submitted=submitted;Generation=generation;Ticket=ticket;Owner=owner;Player=owner.LocalPlayer;Scope=scope;Wire=wire;Hash=hash;Room=room;ScopeToken=token;Intent=intent;Action=action;
             Receipt=new NetworkActionReceipt(ticket,OperationStatus.Accepted,null,null,0,null,null);}
            internal void Send(Action<string> send)
            {
                if(Wire==null||Sending)return;
                Sending=true;
                try
                {
                    foreach(var frame in Wire)
                    {
                        // Loopback can retire the upload while a callback is executing.
                        if(Wire==null)break;
                        send(frame);
                    }
                }
                finally{Sending=false;}
            }
        }
        private sealed class ServerResult
        {
            internal readonly string Hash;
            internal readonly JObject Reply;
            internal ServerResult(string hash,JObject reply){Hash=hash;Reply=reply;}
        }
        private static JsonSerializer Serializer()=>JsonSerializer.Create(new JsonSerializerSettings{
            TypeNameHandling=TypeNameHandling.None,MetadataPropertyHandling=MetadataPropertyHandling.Ignore,
            MissingMemberHandling=MissingMemberHandling.Error,DateParseHandling=DateParseHandling.None,MaxDepth=48});
        private static string Fingerprint(JObject frame)
        {
            var approved=new JArray();
            foreach(string key in new[]{"action","version","target","payload","expected"})
                approved.Add(frame[key]?.DeepClone()??JValue.CreateNull());
            return AtomicFileStore.Key(OperationJournal.Canonical(approved).ToString(Formatting.None));
        }
        private static string CallerTicket(string provider,string module,string intentKey)=>
            AtomicFileStore.Key(new JArray(provider,module,intentKey).ToString(Formatting.None));
        private static string Identify(string room,string token,string player,string intent) =>
            AtomicFileStore.Key(new JArray(room,token,player,intent).ToString(Formatting.None));
        private static string ScopeToken(string room,ScopeRef scope)=>AtomicFileStore.Key(room+"/"+OperationJournal.ScopeKey(scope));
        private ScopeRef? One(ScopeKind kind)
        {
            var matches=scopes.OfKind(kind);return matches.Count==1?matches[0]:(ScopeRef?)null;
        }
        private void ScopeClosed(ScopeRef scope)
        {
            foreach(var route in routes.Values)route.DiscardUploads(scope,projectionClock());
            foreach(var key in incomingProjections.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())incomingProjections.Remove(key);
            if(excludedLocals.TryGetValue(scope.Kind,out var excluded)&&excluded.Equals(scope))excludedLocals.Remove(scope.Kind);
            if(bindings.TryGetValue(scope.Kind,out var binding)&&binding.Local.HasValue&&binding.Local.Value.Equals(scope))
            {retiredTokens[scope.Kind]=binding.Token;bindings.Remove(scope.Kind);}
            foreach(var pending in requests.Values.Where(r=>r.Scope.Equals(scope)&&r.Receipt.Status==OperationStatus.Accepted))
                Invalidate(pending,"The original scope ended.");
        }
        private void Invalidate(Pending pending,string reason)
        {
            Diag.For(log,"network.command.invalidated")?.Write(("ticket",pending.Ticket.Value),("intent",pending.Intent),("action",pending.Action));
            pending.Receipt=new NetworkActionReceipt(pending.Ticket,OperationStatus.Cancelled,null,pending.Player,0,null,new CoreError(CoreErrorCode.ScopeClosed,reason));
            RetireWire(pending);
            Deliver(ReceiptChanged,pending.Ticket);
        }
        internal void SetServer(bool active)
        {
            serverRoom=active?NetworkCommandWire.NewNonce():null;decisions.Clear();fifo.Clear();sequence=0;directorySequence=0;
            routes.Clear();hostMembers=Array.Empty<string>();hostMember="";memberGeneration=0;
            Publish(NetworkMembership.Offline);
        }
        internal void SetClient(Action<string>? send)
        {
            foreach(var request in requests.Values.Where(v=>v.Receipt.Status==OperationStatus.Accepted))Invalidate(request,"The network connection left the original room.");
            foreach(var pair in bindings)
                if(pair.Key!=ScopeKind.Runtime&&pair.Value.Local.HasValue&&scopes.IsLive(pair.Value.Local.Value))
                    excludedLocals[pair.Key]=pair.Value.Local.Value;
            bindings.Clear();retiredTokens.Clear();ClearProjectionBatches();peerRoom=null;lastDirectorySequence=0;
            outbound=send;clientNonce=send==null?null:NetworkCommandWire.NewNonce();
            if(serverRoom==null)Publish(NetworkMembership.Offline);
        }
        internal void Hello()
        {
            if(outbound==null||clientNonce==null)return;
            var hello=NetworkCommandWire.Packet("hello");hello["client"]=clientNonce;
            hello["ready"]=new JArray(bindings.Values.Where(b=>b.Local.HasValue&&scopes.IsLive(b.Local.Value)).Select(b=>b.Token));
            outbound(NetworkCommandWire.Encode(hello));
        }
        internal void ReceiveFromHost(string wire)
        {
            if(closed||outbound==null)return;
            try
            {
                var msg=NetworkCommandWire.Parse(wire);
                if((string?)msg["client"]!=clientNonce)return;
                if((string?)msg["type"]=="map"){ReadDirectory(msg);return;}
                if((string?)msg["type"]=="consistency-down"){ReceivePeerDown("consistency",msg);return;}
                if((string?)msg["type"]=="presentation-down"){ReceivePeerDown("presentation",msg);return;}
                if((string?)msg["type"]=="records-down"){ReceivePeerDown("records",msg);return;}
                if((string?)msg["type"]=="workshop-down"){ReceivePeerDown("workshop",msg);return;}
                if((string?)msg["type"]=="journey-down"){ReceivePeerDown("journey",msg);return;}
                if((string?)msg["type"]=="projection"){ReceiveProjection(msg);return;}
                if((string?)msg["type"]!="receipt"||!requests.TryGetValue((string?)msg["ticket"]??"",out var request)||
                    request.Room!=(string?)msg["room"] || request.ScopeToken!=(string?)msg["scope"] || request.Hash!=(string?)msg["hash"] ||
                    request.HasHostDecision || !request.Player.Equals(request.Owner.LocalPlayer))return;
                var status=(OperationStatus)(int)msg["status"]!;
                if(status==OperationStatus.Accepted||!Enum.IsDefined(typeof(OperationStatus),status))return;
                var error=msg["error"] as JObject;
                string? op=(string?)msg["operation"];
                string actual=NetworkCommandWire.Text(msg,"actor");
                request.Receipt=new NetworkActionReceipt(request.Ticket,status,op==null?null:new OperationId(op),new OwnerRef(OwnerKind.Player,actual),
                    (long?)msg["seq"]??0,(string?)msg["result"],error==null?null:NetworkCommandWire.ReadError(error));
                using var correlation=Diag.Owner(log)?.Correlate(request.Ticket.Value);
                Diag.For(log,"network.receipt.received")?.Write(("ticket",request.Ticket.Value),("intent",request.Intent),("actor",actual),
                    ("operation",op),("action",request.Action),("status",status),("scope",request.Scope.InstanceId),
                    ("rttMs",(projectionClock()-request.Submitted)*1000d/System.Diagnostics.Stopwatch.Frequency));
                request.HasHostDecision=true;
                RetireWire(request);
                Deliver(ReceiptChanged,request.Ticket);
            }
            catch(Exception ex){Diag.For(log, "network.reply-rejected")?.Write(("reason", ex.GetBaseException()));}
        }
        private void ReadDirectory(JObject packet)
        {
            string room=NetworkCommandWire.Text(packet,"room");
            if(!NetworkCommandWire.Nonce(room)||packet["scopes"] is not JObject directory||packet["serial"]?.Type!=JTokenType.Integer)return;
            long serial=(long)packet["serial"]!;
            if(peerRoom!=room)
            {
                foreach(var p in requests.Values.Where(v=>v.Receipt.Status==OperationStatus.Accepted))Invalidate(p,"The host entered a new room.");
                foreach(var pair in bindings)
                    if(pair.Key!=ScopeKind.Runtime&&pair.Value.Local.HasValue&&scopes.IsLive(pair.Value.Local.Value))
                        excludedLocals[pair.Key]=pair.Value.Local.Value;
                peerRoom=room;bindings.Clear();retiredTokens.Clear();ClearProjectionBatches();lastDirectorySequence=0;
            }
            if(serial<=lastDirectorySequence)return;
            lastDirectorySequence=serial;
            foreach(var kind in NetworkCommandWire.Scopes)
            {
                string? token=(string?)directory[kind.ToString()];
                bindings.TryGetValue(kind,out var current);
                if(current!=null&&current.Token!=token)
                {
                    foreach(var key in incomingProjections.Keys.Where(k=>k.Scope.Kind==kind).ToArray())incomingProjections.Remove(key);
                    if(current.Local.HasValue&&scopes.IsLive(current.Local.Value))excludedLocals[kind]=current.Local.Value;
                    retiredTokens[kind]=current.Token;bindings.Remove(kind);
                    foreach(var p in requests.Values.Where(v=>v.ScopeToken==current.Token&&v.Receipt.Status==OperationStatus.Accepted))
                        Invalidate(p,"The original host scope ended.");
                    current=null;
                }
                if(token==null)continue;
                if(token.Length!=64||!token.All(Uri.IsHexDigit)||(retiredTokens.TryGetValue(kind,out var old)&&old==token))continue;
                if(current==null)bindings[kind]=new Binding(token,EligibleLocal(kind));
                else if(!current.Local.HasValue)current.Local=EligibleLocal(kind);
            }
            ReadMembership(packet,room);
        }
        private ScopeRef? EligibleLocal(ScopeKind kind)
        {
            var local=One(kind);
            return local.HasValue&&excludedLocals.TryGetValue(kind,out var excluded)&&local.Value.Equals(excluded)?null:local;
        }
        internal void ReceiveFromClient(Sender sender,string wire,Action<string> reply)
        {
            if(closed||serverRoom==null||!NetworkCommandWire.Part(sender.Player)||!sender.StillMember())return;
            fifo.Enqueue(()=>{
                if(serverRoom==null||!sender.StillMember())return;
                try
                {
                    var msg=NetworkCommandWire.Parse(wire);
                    string client=NetworkCommandWire.Text(msg,"client");
                    if(!NetworkCommandWire.Nonce(client))return;
                    if((string?)msg["type"]=="hello")
                    {
                        Advertise(sender,client,msg["ready"] as JArray,reply);return;
                    }
                    string? type=(string?)msg["type"];
                    if(type=="consistency-up"){ReceivePeerUp("consistency",sender,client,msg);return;}
                    if(type=="presentation-up"){ReceivePeerUp("presentation",sender,client,msg);return;}
                    if(type=="records-up"){ReceivePeerUp("records",sender,client,msg);return;}
                    if(type=="workshop-up"){ReceivePeerUp("workshop",sender,client,msg);return;}
                    if(type=="journey-up"){ReceivePeerUp("journey",sender,client,msg);return;}
                    if(!routes.TryGetValue(sender.Player,out var current)||current.Nonce!=client||!current.Sender.StillMember())return;
                    if(type=="projection-refresh"){RefreshProjection(current,msg);return;}
                    bool fragmented=type=="command-part";
                    if(fragmented)
                    {
                        var complete=ReceiveCommandPart(current,msg);
                        if(complete==null)return;
                        msg=complete;type="command";
                    }
                    if(type!="command"&&type!="query")return;
                    var response=Decide(sender,msg,type=="query",fragmented);
                    if(response==null)return;
                    response["client"]=client;response["ticket"]=msg["ticket"]?.DeepClone();
                    if(sender.StillMember())
                    {
                        reply(NetworkCommandWire.Encode(response));
                        Diag.For(log,"network.receipt.sent")?.Write(("ticket",(string?)response["ticket"]),
                            ("intent",(string?)msg["intent"]),("operation",(string?)response["operation"]),("actor",sender.Player));
                    }
                }
                catch(Exception ex){Diag.For(log, "network.request-rejected")?.Write(("reason", ex.GetBaseException()));}
            });
            if(dispatching)return;
            dispatching=true;
            try{while(fifo.Count>0)fifo.Dequeue()();}
            finally{dispatching=false;}
        }
    }
}
