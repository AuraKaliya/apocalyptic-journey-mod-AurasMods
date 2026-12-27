using System;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;

namespace Aura.Core.Networking.Commands;

// The caller owns the business operation and scope. Only a query for an existing
// ticket can be delayed here, never a local result or a resubmission.
internal sealed class NetworkReceiptPoll
{
    private NetworkMembership origin;
    private readonly NetworkTicket ticket;
    private TimeSpan next;
    private int delay=1;

    internal NetworkReceiptPoll(NetworkTicket ticket,NetworkMembership origin,TimeSpan now)
    {
        this.ticket=ticket;this.origin=origin;next=now+TimeSpan.FromSeconds(delay);
    }

    internal bool SameParties(NetworkMembership room)=>room.Connected&&room.RoomId==origin.RoomId&&
        room.LocalMember==origin.LocalMember&&room.HostMember==origin.HostMember;
    internal bool Matches(NetworkMembership room)=>room.Generation==origin.Generation&&SameParties(room);

    internal bool QueryDue(NetworkMembership room,TimeSpan now,OperationStatus status)
    {
        if(status!=OperationStatus.Accepted||now<next||!Matches(room))return false;
        delay=Math.Min(8,delay*2);
        next=now+TimeSpan.FromSeconds(delay);
        return true;
    }

    internal Result<NetworkActionReceipt> Read(INetworkActionApi channel,NetworkMembership room,bool allowRosterChange=false)
    {
        var local=channel.GetNetworkResult(ticket);
        // A durable owner can still ask the same host about an open ticket
        // when a bystander leaves. Keep the original deadline and never resend.
        if(allowRosterChange&&local.IsSuccess&&local.Value.Status==OperationStatus.Accepted&&
            room.Generation>origin.Generation&&SameParties(room))origin=room;
        return local.IsSuccess&&QueryDue(room,RuntimeClock.Elapsed,local.Value.Status)
            ?channel.RefreshNetworkResult(ticket):local;
    }
}
