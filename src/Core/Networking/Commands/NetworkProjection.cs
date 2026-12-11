using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Networking.Commands
{
    internal sealed partial class NetworkActionService
    {
        private sealed class Projection
        {
            internal readonly Func<ScopeRef,string,IReadOnlyDictionary<string,string>> Read;
            internal readonly Action<ScopeRef,IReadOnlyDictionary<string,string?>> Accept;
            internal Action<ScopeRef,IReadOnlyDictionary<string,string?>>? Replace;
            internal Action<IReadOnlyDictionary<string,string>,string,bool>? Report;
            internal void ReportDelivery(IReadOnlyDictionary<string,string> items,string batch,bool sent)
            {
                try { Report?.Invoke(items,batch,sent); }
                catch (Exception) { /* Diagnostics do not participate in delivery. */ }
            }
            internal Projection(Func<ScopeRef,string,IReadOnlyDictionary<string,string>> read,Action<ScopeRef,IReadOnlyDictionary<string,string?>> accept)
            { Read=read;Accept=accept; }
        }
        private readonly Dictionary<string,Projection> projections=new Dictionary<string,Projection>(StringComparer.Ordinal);
        private sealed class ProjectionBatch
        {
            internal readonly string Id;
            internal readonly int Count;
            internal readonly Dictionary<string,string?> Items=new Dictionary<string,string?>(StringComparer.Ordinal);
            internal ProjectionBatch(string id,int count){Id=id;Count=count;}
        }
        private readonly Dictionary<(string Channel,ScopeRef Scope),ProjectionBatch> incomingProjections=
            new Dictionary<(string,ScopeRef),ProjectionBatch>();
        internal event Action<NetworkTicket>? ReceiptChanged;
        internal string? ActiveProjectionBatch { get; private set; }
        internal IDisposable RegisterProjection(string channel,Func<ScopeRef,IReadOnlyDictionary<string,string>> publicSnapshot,Action<ScopeRef,IReadOnlyDictionary<string,string?>> applyReplica)
            =>RegisterMemberProjection(channel,(scope,_)=>publicSnapshot(scope),applyReplica);
        internal IDisposable RegisterMemberProjection(string channel,Func<ScopeRef,string,IReadOnlyDictionary<string,string>> memberSnapshot,Action<ScopeRef,IReadOnlyDictionary<string,string?>> applyReplica,
            Action<IReadOnlyDictionary<string,string>,string,bool>? report=null,Action<ScopeRef,IReadOnlyDictionary<string,string?>>? replace=null)
        {
            projections.Add(channel,new Projection(memberSnapshot,applyReplica){Report=report,Replace=replace});
            return new ReleaseAction(()=>projections.Remove(channel));
        }
        internal void ProjectionsChanged()
        {
            if(serverRoom==null||!CurrentMembership.IsHost)return;
            foreach(var peer in routes.Values.ToArray())SendProjections(peer);
        }
        internal void ProjectionChanged(string channel)
        {
            if(serverRoom==null||!CurrentMembership.IsHost||!projections.ContainsKey(channel))return;
            foreach(var peer in routes.Values.ToArray())SendProjections(peer,channel);
        }
        internal void RetryMemberProjection(string channel,string member)
        {
            if(serverRoom==null||!CurrentMembership.IsHost||!projections.ContainsKey(channel)||!routes.TryGetValue(member,out var peer))return;
            SendProjections(peer,channel,true);
        }
        // Only an explicitly replaceable channel accepts a request for a fresh, member-scoped snapshot.
        internal Result<Unit> RequestProjection(string channel,ScopeRef scope)
        {
            if(!projections.TryGetValue(channel,out var p)||p.Replace==null||!scopes.IsLive(scope)||outbound==null||
                peerRoom==null||clientNonce==null||!bindings.TryGetValue(scope.Kind,out var b)||!b.Local.Equals(scope))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"本局同步连接尚未就绪。");
            var request=NetworkCommandWire.Packet("projection-refresh");
            request["room"]=peerRoom;request["client"]=clientNonce;request["scope"]=b.Token;
            request["kind"]=(int)scope.Kind;request["channel"]=channel;
            try{outbound(NetworkCommandWire.Encode(request));return Result<Unit>.Success(Unit.Value);}
            catch(Exception e){return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
        }
        private void RefreshProjection(PeerRoute peer,JObject request)
        {
            if(serverRoom==null||(string?)request["room"]!=serverRoom||request["kind"]?.Type!=JTokenType.Integer)return;
            string channel=NetworkCommandWire.Text(request,"channel");
            var kind=(ScopeKind)(int)request["kind"]!;
            if(!projections.TryGetValue(channel,out var p)||p.Replace==null||!NetworkCommandWire.Scopes.Contains(kind)||
                One(kind) is not ScopeRef scope||ScopeToken(serverRoom,scope)!=(string?)request["scope"])return;
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(now<peer.NextProjectionRefresh)return;
            peer.NextProjectionRefresh=now+System.Diagnostics.Stopwatch.Frequency;
            SendProjections(peer,channel,true,scope);
        }
        private void SendProjections(PeerRoute peer,string? changed=null,bool resend=false,ScopeRef? replacement=null)
        {
            if(serverRoom==null||peer.Sender.IsHost||!peer.Sender.StillMember())return;
            var live=new HashSet<string>(StringComparer.Ordinal);
            foreach(var kind in NetworkCommandWire.Scopes)
            {
                if(One(kind) is not ScopeRef scope)continue;
                string token=ScopeToken(serverRoom,scope);live.Add(token);
                if(!peer.Ready.Contains(token)||replacement.HasValue&&!replacement.Equals(scope))continue;
                foreach(var registered in projections)
                {
                    if(changed!=null&&changed!=registered.Key)continue;
                    var items=registered.Value.Read(scope,peer.Sender.Player);
                    string channel=registered.Key;
                    var keys=peer.Published.Keys.Where(k=>k.Channel==channel&&k.Token==token).Select(k=>k.Key).Concat(items.Keys).Distinct(StringComparer.Ordinal).ToArray();
                    var changes=new List<(string Key,string? Body,string? Digest)>();
                    bool complete=true;
                    foreach(string key in keys)
                    {
                        items.TryGetValue(key,out string? body);
                        if(body!=null&&!ValidBody(body)){complete=false;Diag.For(log, "network.projection-too-large")?.Write(("channel", channel), ("field", key));continue;}
                        var identity=(channel,token,key);
                        string? digest=body==null?null:AtomicFileStore.Key(body);
                        if(!resend&&peer.Published.TryGetValue(identity,out var previous)&&previous==digest)continue;
                        changes.Add((key,body,digest));
                    }
                    if(replacement.HasValue&&!complete)continue;
                    if(changes.Count==0)continue;
                    string batch=NetworkCommandWire.NewNonce();
                    try
                    {
                        for(int i=0;i<changes.Count;i++)
                        {
                            var item=changes[i];var packet=NetworkCommandWire.Packet("projection");
                            packet["client"]=peer.Nonce;packet["room"]=serverRoom;packet["scope"]=token;packet["kind"]=(int)kind;packet["channel"]=channel;
                            if(replacement.HasValue)packet["replace"]=true;
                            packet["batch"]=batch;packet["index"]=i;packet["count"]=changes.Count;packet["key"]=item.Key;packet["body"]=item.Body;
                            string encoded=NetworkCommandWire.Encode(packet);
                            peer.Reply(encoded);
                            var metrics=Diag.Owner(log);
                            if(Records.RecordPerformance.Active!=null || metrics?.MetricsEnabled==true)
                            {
                                int bytes=System.Text.Encoding.UTF8.GetByteCount(encoded);
                                Records.RecordPerformance.Active?.Count("sync/"+channel,bytes);
                                metrics?.Measure("network.projection",1,0,bytes);
                            }
                        }
                        registered.Value.ReportDelivery(items,batch,complete);
                        Diag.For(log,"network.projection.sent")?.Write(("batch",batch),("channel",channel),("count",changes.Count),("resend",resend));
                        foreach(var item in changes)
                        {
                            var identity=(channel,token,item.Key);
                            if(item.Digest==null)peer.Published.Remove(identity);else peer.Published[identity]=item.Digest;
                        }
                    }
                    catch(Exception ex)
                    {
                        registered.Value.ReportDelivery(items,batch,false);
                        Diag.For(log, "network.projection-deferred")?.Write(("channel",channel),("batch",batch),("reason",ex));
                    }
                }
            }
            foreach(var key in peer.Published.Keys.Where(k=>!live.Contains(k.Token)).ToArray())peer.Published.Remove(key);
        }
        private void ReceiveProjection(JObject frame)
        {
            string channel=NetworkCommandWire.Text(frame,"channel");
            if(serverRoom!=null||peerRoom!=(string?)frame["room"]||frame["kind"]?.Type!=JTokenType.Integer||
                !bindings.TryGetValue((ScopeKind)(int)frame["kind"]!,out var binding)||!binding.Local.HasValue||
                !scopes.IsLive(binding.Local.Value)||binding.Token!=(string?)frame["scope"]||
                !projections.TryGetValue(channel,out var projection)||frame["index"]?.Type!=JTokenType.Integer||
                frame["count"]?.Type!=JTokenType.Integer||!NetworkCommandWire.Nonce((string?)frame["batch"]))return;
            string key=NetworkCommandWire.Text(frame,"key",500);
            int i=(int)frame["index"]!,count=(int)frame["count"]!;string batch=(string)frame["batch"]!;
            if(i<0||i>=count||frame["body"]?.Type!=JTokenType.Null&&(frame["body"]?.Type!=JTokenType.String||!ValidBody((string?)frame["body"])))return;
            var identity=(channel,binding.Local.Value);
            if(i==0)incomingProjections[identity]=new ProjectionBatch(batch,count);
            if(!incomingProjections.TryGetValue(identity,out var pending)||pending.Id!=batch||pending.Count!=count||pending.Items.Count!=i||
                !pending.Items.TryAdd(key,(string?)frame["body"]))return;
            if(pending.Items.Count!=count)return;
            incomingProjections.Remove(identity);
            Diag.For(log,"network.projection.received")?.Write(("batch",batch),("channel",channel),("count",count),("scope",binding.Local.Value.InstanceId));
            string? previous=ActiveProjectionBatch;
            ActiveProjectionBatch=batch;
            try
            {
                // No replacement occurs on a missing fragment. Existing delta subscribers keep their original contract.
                if((bool?)frame["replace"]==true)projection.Replace?.Invoke(binding.Local.Value,pending.Items);
                else projection.Accept(binding.Local.Value,pending.Items);
            }
            finally { ActiveProjectionBatch=previous; }
        }
    }
}
