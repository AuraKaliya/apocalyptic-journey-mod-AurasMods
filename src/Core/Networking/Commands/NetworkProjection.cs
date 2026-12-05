using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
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
        internal IDisposable RegisterProjection(string channel,Func<ScopeRef,IReadOnlyDictionary<string,string>> publicSnapshot,Action<ScopeRef,IReadOnlyDictionary<string,string?>> applyReplica)
            =>RegisterMemberProjection(channel,(scope,_)=>publicSnapshot(scope),applyReplica);
        internal IDisposable RegisterMemberProjection(string channel,Func<ScopeRef,string,IReadOnlyDictionary<string,string>> memberSnapshot,Action<ScopeRef,IReadOnlyDictionary<string,string?>> applyReplica)
        {
            projections.Add(channel,new Projection(memberSnapshot,applyReplica));
            return new ReleaseAction(()=>projections.Remove(channel));
        }
        internal void ProjectionsChanged()
        {
            if(serverRoom==null||!CurrentMembership.IsHost)return;
            foreach(var peer in routes.Values.ToArray())SendProjections(peer);
        }
        private void SendProjections(PeerRoute peer)
        {
            if(serverRoom==null||peer.Sender.IsHost||!peer.Sender.StillMember())return;
            var live=new HashSet<string>(StringComparer.Ordinal);
            foreach(var kind in NetworkCommandWire.Scopes)
            {
                if(One(kind) is not ScopeRef scope)continue;
                string token=ScopeToken(serverRoom,scope);live.Add(token);
                if(!peer.Ready.Contains(token))continue;
                foreach(var registered in projections)
                {
                    var items=registered.Value.Read(scope,peer.Sender.Player);
                    string channel=registered.Key;
                    var keys=peer.Published.Keys.Where(k=>k.Channel==channel&&k.Token==token).Select(k=>k.Key).Concat(items.Keys).Distinct(StringComparer.Ordinal).ToArray();
                    var changes=new List<(string Key,string? Body,string? Digest)>();
                    foreach(string key in keys)
                    {
                        items.TryGetValue(key,out string? body);
                        if(body!=null&&!ValidBody(body)){log("event=network.projection-too-large channel="+channel+" field="+key);continue;}
                        var identity=(channel,token,key);
                        string? digest=body==null?null:AtomicFileStore.Key(body);
                        if(peer.Published.TryGetValue(identity,out var previous)&&previous==digest)continue;
                        changes.Add((key,body,digest));
                    }
                    if(changes.Count==0)continue;
                    string batch=NetworkCommandWire.NewNonce();
                    try
                    {
                        for(int i=0;i<changes.Count;i++)
                        {
                            var item=changes[i];var packet=NetworkCommandWire.Packet("projection");
                            packet["client"]=peer.Nonce;packet["room"]=serverRoom;packet["scope"]=token;packet["kind"]=(int)kind;packet["channel"]=channel;
                            packet["batch"]=batch;packet["index"]=i;packet["count"]=changes.Count;packet["key"]=item.Key;packet["body"]=item.Body;
                            peer.Reply(NetworkCommandWire.Encode(packet));
                        }
                        foreach(var item in changes)
                        {
                            var identity=(channel,token,item.Key);
                            if(item.Digest==null)peer.Published.Remove(identity);else peer.Published[identity]=item.Digest;
                        }
                    }
                    catch(Exception ex){log("event=network.projection-deferred channel="+channel+" reason="+ex.GetBaseException().Message);}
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
            projection.Accept(binding.Local.Value,pending.Items);
        }
    }
}
