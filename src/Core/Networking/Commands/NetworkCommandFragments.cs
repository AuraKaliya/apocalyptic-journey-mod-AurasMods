using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Networking.Commands;

// Internal opt-in. Ordinary module actions and every transport frame retain the 24 KiB limit.
internal interface IFragmentedCommand
{
    bool AllowFragments { get; }
    bool RetryDelivery { get; }
}

internal sealed partial class NetworkActionService
{
    internal const int MaximumSnapshotBytes=2*1024*1024;
    private const int PartBytes=12*1024, MaxUploads=4;
    private static readonly long UploadLifetime=30*Stopwatch.Frequency;

    private string[] EncodeCommand(JObject packet,object payload)
    {
        // A paid grant without a snapshot and a small snapshot both travel as one command.
        // Freeze the same generation before choosing the wire format or measuring its size.
        if(payload is IFragmentedCommand {RetryDelivery:true})packet["generation"]=CurrentMembership.Generation;
        if(payload is not IFragmentedCommand {AllowFragments:true})return new[]{NetworkCommandWire.Encode(packet)};
        string json=packet.ToString(Formatting.None);
        int length=Encoding.UTF8.GetByteCount(json);
        if(length<=NetworkCommandWire.MaximumBytes)return new[]{json};
        if(length>MaximumSnapshotBytes)throw new FormatException("投影战斗快照超过单次传输上限。");
        if(packet["generation"]==null)
        {
            packet["generation"]=CurrentMembership.Generation;
            json=packet.ToString(Formatting.None);
        }
        byte[] bytes=AtomicFileStore.Utf8(json);
        length=bytes.Length;
        if(length>MaximumSnapshotBytes)throw new FormatException("投影战斗快照超过单次传输上限。");
        var part=NetworkCommandWire.Packet("command-part");
        foreach(string field in new[]{"client","room","scope","kind","action","ticket"})part[field]=packet[field]!.DeepClone();
        part["generation"]=packet["generation"]!.DeepClone();
        part["digest"]=AtomicFileStore.Digest(bytes);
        part["length"]=length;
        var frames=new string[(length+PartBytes-1)/PartBytes];
        for(int i=0;i<frames.Length;i++)
        {
            part["index"]=i;
            part["data"]=Convert.ToBase64String(bytes,i*PartBytes,Math.Min(PartBytes,length-i*PartBytes));
            frames[i]=NetworkCommandWire.Encode(part);
        }
        return frames;
    }

    // Keep the (bounded) upload set separate from the full receipt history. Expiry retires
    // only the original bytes: a late authoritative decision can still complete the ticket.
    private readonly HashSet<Pending> outgoingUploads=new();
    private long nextUploadExpiry=long.MaxValue;
    private long nextIncomingExpiry=long.MaxValue;
    private void RetireWire(Pending request)
    {
        request.Wire=null;
        if(outgoingUploads.Remove(request)&&outgoingUploads.Count==0)nextUploadExpiry=long.MaxValue;
    }

    private void MaintainUploads(bool membershipChanged=false)
    {
        if(nextUploadExpiry==long.MaxValue&&nextIncomingExpiry==long.MaxValue)return;
        long now=projectionClock();
        if(membershipChanged||now>=nextUploadExpiry)
        {
            nextUploadExpiry=long.MaxValue;
            foreach(var item in outgoingUploads.ToArray())
            {
                if(now-item.Submitted>=UploadLifetime||item.Generation!=CurrentMembership.Generation||
                    item.Room!=CurrentMembership.RoomId)RetireWire(item);
                else nextUploadExpiry=Math.Min(nextUploadExpiry,item.Submitted+UploadLifetime);
            }
        }
        if(now>=nextIncomingExpiry)
        {
            nextIncomingExpiry=long.MaxValue;
            foreach(var route in routes.Values)
            {
                route.DiscardUploads(null,now);
                foreach(var part in route.Uploads.Values)nextIncomingExpiry=Math.Min(nextIncomingExpiry,part.Expires);
            }
        }
    }

    private bool UploadCapacity()
    {
        MaintainUploads();
        return outgoingUploads.Count(item=>item.Wire is {Length:>1})<MaxUploads;
    }

    private void TrackUpload(Pending request)
    {
        if(request.Wire is {Length:1})request.NextUpload=request.Submitted+Stopwatch.Frequency;
        outgoingUploads.Add(request);
        nextUploadExpiry=Math.Min(nextUploadExpiry,request.Submitted+UploadLifetime);
    }

    // Explicit resubmission after a failed send and retry after a lost reply share
    // the same deadline, membership and backoff. A read-only receipt query never sends bytes.
    internal void RetryUpload(SessionAccess owner,NetworkTicket ticket)
    {
        if(!owner.CheckControl().IsSuccess||!requests.TryGetValue(ticket.Value,out var request)||
            request.Ticket!=ticket||request.Owner!=owner||!outgoingUploads.Contains(request)||request.Wire==null||outbound==null||
            !owner.HasLocalPlayer||!owner.LocalPlayer.Equals(request.Player)||peerRoom!=request.Room||
            !scopes.IsLive(request.Scope)||!bindings.TryGetValue(request.Scope.Kind,out var binding)||
            binding.Token!=request.ScopeToken||!binding.Local.Equals(request.Scope))return;
        long now=projectionClock();
        if(now-request.Submitted>=UploadLifetime||request.Generation!=CurrentMembership.Generation||
            request.Room!=CurrentMembership.RoomId||!CurrentMembership.Connected){RetireWire(request);return;}
        if(now<request.NextUpload||request.Sending)return;
        request.NextUpload=now+Stopwatch.Frequency*(1<<Math.Min(3,++request.UploadRetries));
        try
        {
            Diag.For(log,"network.transfer.retried")?.Write(("intent",request.Intent),("ticket",ticket.Value),("action",request.Action));
            request.Send(outbound);
        }
        catch(Exception ex){Diag.For(log,"network.command.send-failed")?.Write(("ticket",ticket.Value),("intent",request.Intent),("reason",ex));}
    }

    private sealed class Upload
    {
        internal readonly ScopeRef Scope;
        internal readonly long Expires;
        internal readonly int Length;
        internal readonly byte[]?[] Parts;
        internal int Received;
        internal Upload(ScopeRef scope,int length,long now)
        {
            Scope=scope;Length=length;Expires=now+UploadLifetime;
            Parts=new byte[(length+PartBytes-1)/PartBytes][];
        }
    }

    private sealed partial class PeerRoute
    {
        internal readonly Dictionary<string,Upload> Uploads=new(StringComparer.Ordinal);
        internal void DiscardUploads(ScopeRef? closedScope,long now)
        {
            if(Uploads.Count==0)return;
            foreach(var p in Uploads.Where(x=>x.Value.Expires<=now||closedScope.Equals(x.Value.Scope)).ToArray())
                Uploads.Remove(p.Key);
        }
    }

    // The authenticated route owns incomplete bytes. No reservation, admission number or
    // gameplay callback exists until the complete command passes through Decide in the FIFO.
    private JObject? ReceiveCommandPart(PeerRoute route,JObject part)
    {
        var room=CurrentMembership;
        if(!room.Connected||!room.IsHost||!room.Members.Contains(route.Sender.Player)||
            (string?)part["room"]!=room.RoomId||part["generation"]?.Type!=JTokenType.Integer||
            (long)part["generation"]! !=room.Generation||part["kind"]?.Type!=JTokenType.Integer||
            part["length"]?.Type!=JTokenType.Integer||part["index"]?.Type!=JTokenType.Integer||
            part["data"]?.Type!=JTokenType.String||!NetworkCommandWire.Digest((string?)part["ticket"]))return null;
        string action=NetworkCommandWire.Text(part,"action",301);
        string digest=NetworkCommandWire.Text(part,"digest");
        var kind=(ScopeKind)(int)part["kind"]!;
        if(!NetworkCommandWire.Digest(digest)||!actions.TryGetValue(action,out var definition)||
            !typeof(IFragmentedCommand).IsAssignableFrom(definition.Payload)||definition.Spec.Scope!=kind||
            One(kind) is not ScopeRef scope||ScopeToken(room.RoomId,scope)!=(string?)part["scope"])return null;
        int length=(int)part["length"]!,index=(int)part["index"]!;
        if(length<=NetworkCommandWire.MaximumBytes||length>MaximumSnapshotBytes||index<0||index>=(length+PartBytes-1)/PartBytes)return null;
        int size=Math.Min(PartBytes,length-index*PartBytes);
        string data=(string)part["data"]!;
        if(data.Length!=(size+2)/3*4)return null;
        byte[] piece=Convert.FromBase64String(data);
        if(piece.Length!=size)return null;
        long now=projectionClock();
        if(!route.Uploads.TryGetValue(digest,out var upload))
        {
            route.DiscardUploads(null,now);
            if(route.Uploads.Count>=MaxUploads)return null;
            route.Uploads[digest]=upload=new Upload(scope,length,now);
            nextIncomingExpiry=Math.Min(nextIncomingExpiry,upload.Expires);
        }
        if(upload.Expires<=now){route.Uploads.Remove(digest);return null;}
        if(upload.Length!=length||!upload.Scope.Equals(scope)||upload.Parts[index]!=null)return null;
        upload.Parts[index]=piece;
        if(++upload.Received!=upload.Parts.Length)return null;
        route.Uploads.Remove(digest);
        byte[] bytes=new byte[length];
        for(int i=0;i<upload.Parts.Length;i++)
            Buffer.BlockCopy(upload.Parts[i]!,0,bytes,i*PartBytes,upload.Parts[i]!.Length);
        if(AtomicFileStore.Digest(bytes)!=digest||OperationJournal.Parse(AtomicFileStore.ReadUtf8(bytes)) is not JObject command||
            (string?)command["type"]!="command")return null;
        foreach(string field in new[]{"protocol","client","room","scope","kind","action","ticket","generation"})
            if(!JToken.DeepEquals(command[field],part[field]))return null;
        return command;
    }
}
