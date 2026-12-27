using System;
using System.Collections.Generic;
using System.Diagnostics;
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
            internal readonly long Order;
            internal readonly bool Replace;
            internal Dictionary<int,(string Key,string? Body)>? Parts=new();
            internal bool NeedsReplacement;
            internal long RefreshAt,RequestedUntil;
            internal int Retries;
            internal ProjectionBatch(string id,int count,long order,bool replace){Id=id;Count=count;Order=order;Replace=replace;}
        }
        private readonly Dictionary<(string Channel,ScopeRef Scope),ProjectionBatch> incomingProjections=
            new Dictionary<(string,ScopeRef),ProjectionBatch>();
        private readonly Func<long> projectionClock;
        private long nextProjectionCheck=long.MaxValue,nextProjectionRequest;
        private void ClearProjectionBatches()
        {
            incomingProjections.Clear();nextProjectionCheck=long.MaxValue;nextProjectionRequest=0;
        }
        // A lost initial mode batch can prevent the gameplay listener from ever starting.
        // Schedule from received parts, independently of local edits or scene readiness.
        private void RecoverProjections()
        {
            if(nextProjectionCheck==long.MaxValue||serverRoom!=null||!CurrentMembership.Connected)return;
            long now=projectionClock();
            if(now<nextProjectionCheck||now<nextProjectionRequest)return;
            nextProjectionCheck=long.MaxValue;
            (string Channel,ScopeRef Scope) first=default;
            foreach(var pair in incomingProjections)
            {
                long due=pair.Value.RefreshAt;
                if(due==0||due>=nextProjectionCheck)continue;
                nextProjectionCheck=due;first=pair.Key;
            }
            if(first.Channel==null||now<nextProjectionCheck)return;
            // The host accepts one refresh per connection per second. Reserve the slot
            // before sending since loopback may run the entire replacement synchronously.
            nextProjectionRequest=now+Stopwatch.Frequency;
            RequestProjection(first.Channel,first.Scope);
        }
        internal event Action<NetworkTicket>? ReceiptChanged;
        internal string? ActiveProjectionBatch { get; private set; }
        internal IDisposable RegisterProjection(string channel,Func<ScopeRef,IReadOnlyDictionary<string,string>> publicSnapshot,Action<ScopeRef,IReadOnlyDictionary<string,string?>> applyReplica)
            =>RegisterMemberProjection(channel,(scope,_)=>publicSnapshot(scope),applyReplica);
        internal IDisposable RegisterMemberProjection(string channel,Func<ScopeRef,string,IReadOnlyDictionary<string,string>> memberSnapshot,Action<ScopeRef,IReadOnlyDictionary<string,string?>> applyReplica,
            Action<IReadOnlyDictionary<string,string>,string,bool>? report=null,Action<ScopeRef,IReadOnlyDictionary<string,string?>>? replace=null)
        {
            projections.Add(channel,new Projection(memberSnapshot,applyReplica){Report=report,Replace=replace});
            return new ReleaseAction(()=>{
                projections.Remove(channel);
                foreach(var key in incomingProjections.Keys.Where(k=>k.Channel==channel).ToArray())incomingProjections.Remove(key);
            });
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
            long now=projectionClock();
            if(incomingProjections.TryGetValue((channel,scope),out var pending))
            {
                if(now<pending.RequestedUntil)return Result<Unit>.Success(Unit.Value);
                pending.RequestedUntil=now+Stopwatch.Frequency;
                if(pending.RefreshAt!=0)
                {
                    pending.NeedsReplacement=true;
                    pending.RefreshAt=now+Stopwatch.Frequency*(1<<Math.Min(3,++pending.Retries));
                }
            }
            nextProjectionRequest=now+Stopwatch.Frequency;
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
            long now=projectionClock();
            if(now<peer.NextProjectionRefresh)return;
            peer.NextProjectionRefresh=now+Stopwatch.Frequency;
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
                    if(changes.Count==0&&!replacement.HasValue)continue;
                    string batch=NetworkCommandWire.NewNonce();
                    long order=registered.Value.Replace==null?0:++peer.ProjectionOrder;
                    try
                    {
                        // A complete replacement can be empty after the host withdrew
                        // the last field and the recipient missed its tombstone.
                        for(int i=0;i<Math.Max(1,changes.Count);i++)
                        {
                            var packet=NetworkCommandWire.Packet("projection");
                            packet["client"]=peer.Nonce;packet["room"]=serverRoom;packet["scope"]=token;packet["kind"]=(int)kind;packet["channel"]=channel;
                            if(order>0)packet["order"]=order;
                            if(replacement.HasValue)packet["replace"]=true;
                            packet["batch"]=batch;packet["index"]=i;packet["count"]=changes.Count;
                            if(changes.Count!=0){packet["key"]=changes[i].Key;packet["body"]=changes[i].Body;}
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
            int i=(int)frame["index"]!,count=(int)frame["count"]!;string batch=(string)frame["batch"]!;
            var identity=(channel,binding.Local.Value);
            bool replace=(bool?)frame["replace"]==true;
            // Replaceable sources can recover an interrupted batch. Keep one bounded
            // set of indexed fields and a watermark so late copies cannot roll it back.
            long order=(long?)frame["order"]??0;
            if(order<0||order>0&&(projection.Replace==null||count>4096))return;
            bool empty=replace&&order>0&&count==0&&i==0&&frame["key"]==null&&frame["body"]==null;
            if(!empty&&(i<0||i>=count||frame["body"]?.Type!=JTokenType.Null&&(frame["body"]?.Type!=JTokenType.String||!ValidBody((string?)frame["body"]))))return;
            string key=empty?"":NetworkCommandWire.Text(frame,"key",500);
            incomingProjections.TryGetValue(identity,out var pending);
            if(order==0&&i==0&&(pending==null||pending.Order==0)||order>(pending?.Order??0))
            {
                // A later delta omits unchanged fields. It cannot repair a missing
                // predecessor, even if every part of the later batch arrives.
                var prior=pending;
                incomingProjections[identity]=pending=new ProjectionBatch(batch,count,order,replace);
                pending.RequestedUntil=prior?.RequestedUntil??0;
                if(prior is {RefreshAt:>0})
                {
                    pending.NeedsReplacement=true;
                    pending.RefreshAt=prior.RefreshAt;pending.Retries=prior.Retries;
                }
                else if(order>0&&count>1)
                {
                    pending.RefreshAt=projectionClock()+Stopwatch.Frequency;
                    nextProjectionCheck=Math.Min(nextProjectionCheck,pending.RefreshAt);
                }
            }
            if(pending==null||pending.Order!=order||pending.Id!=batch||pending.Count!=count||pending.Replace!=replace||
                pending.Parts==null||order==0&&pending.Parts.Count!=i||!empty&&!pending.Parts.TryAdd(i,(key,(string?)frame["body"])))return;
            if(pending.Parts.Count!=count)return;
            var items=new Dictionary<string,string?>(StringComparer.Ordinal);
            for(int index=0;index<count;index++)
            {
                var item=pending.Parts[index];
                if(!items.TryAdd(item.Key,item.Body))return;
            }
            pending.Parts=null;
            if(order==0)incomingProjections.Remove(identity);
            if(pending.NeedsReplacement&&!replace)return;
            pending.RefreshAt=0;pending.NeedsReplacement=false;pending.Retries=0;
            Diag.For(log,"network.projection.received")?.Write(("batch",batch),("channel",channel),("count",count),("scope",binding.Local.Value.InstanceId));
            string? previous=ActiveProjectionBatch;
            ActiveProjectionBatch=batch;
            try
            {
                // No replacement occurs on a missing fragment. Existing delta subscribers keep their original contract.
                if(replace)projection.Replace?.Invoke(binding.Local.Value,items);
                else projection.Accept(binding.Local.Value,items);
            }
            finally { ActiveProjectionBatch=previous; }
        }
    }
}
