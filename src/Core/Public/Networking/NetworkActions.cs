using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Networking
{
    public enum NetworkInitiator { RoomMember, HostOnly }

    /// <summary>Schema, semantic callback IDs and permissions are part of a provider's declaration identity.</summary>
    public sealed class NetworkActionSpec
    {
        public string LocalId { get; }
        public int PayloadVersion { get; }
        public ScopeKind Scope { get; }
        public NetworkInitiator Allowed { get; }
        public string ValidatorId { get; }
        public string HandlerId { get; }
        public string ReceiptSchema { get; }
        public NetworkActionSpec(string localId,int payloadVersion,ScopeKind scope,NetworkInitiator allowed,
            string validatorId,string handlerId,string receiptSchema="json.v1")
        { LocalId=localId;PayloadVersion=payloadVersion;Scope=scope;Allowed=allowed;ValidatorId=validatorId;HandlerId=handlerId;ReceiptSchema=receiptSchema; }
    }
    public sealed class NetworkActionRegistration
    {
        public string Action { get; }
        public Revision Revision { get; }
        internal NetworkActionRegistration(string action,Revision revision){Action=action;Revision=revision;}
    }
    public sealed class NetworkActionRequest<T>
    {
        public string Action { get; }
        public int PayloadVersion { get; }
        public ScopeRef Scope { get; }
        public string IntentId { get; }
        public T Payload { get; }
        public string? Target { get; }
        public IReadOnlyDictionary<string,long> ExpectedRevisions { get; }
        public NetworkActionRequest(string action,int version,ScopeRef scope,string intentId,T payload,string? target=null,
            IReadOnlyDictionary<string,long>? expectedRevisions=null)
        {
            Action=action;PayloadVersion=version;Scope=scope;IntentId=intentId;Payload=payload;Target=target;
            var values=new SortedDictionary<string,long>(StringComparer.Ordinal);
            if(expectedRevisions!=null)foreach(var item in expectedRevisions)values.Add(item.Key,item.Value);
            ExpectedRevisions=new ReadOnlyDictionary<string,long>(values);
        }
    }
    public sealed class NetworkActionContext<T>
    {
        public string Action { get; }
        public ScopeRef Scope { get; }
        public OwnerRef Player { get; }
        public bool IsHostPlayer { get; }
        public string IntentId { get; }
        public string? Target { get; }
        public T Payload { get; }
        public long AdmissionSequence { get; }
        internal Func<string,string,bool> SubmittedBy {get;}
        internal NetworkActionContext(string action,ScopeRef scope,OwnerRef player,bool host,string intent,string? target,T payload,long sequence,Func<string,string,bool> submittedBy)
        {Action=action;Scope=scope;Player=player;IsHostPlayer=host;IntentId=intent;Target=target;Payload=payload;AdmissionSequence=sequence;SubmittedBy=submittedBy;}
    }
    public sealed class NetworkTicket
    {
        public string Value { get; }
        internal NetworkTicket(string value){Value=value;}
    }
    /// <summary>Accepted means waiting for the host. ResultJson is the explicit business result released to this caller.</summary>
    public sealed class NetworkActionReceipt
    {
        public NetworkTicket Ticket { get; }
        public OperationStatus Status { get; }
        public OperationId? Operation { get; }
        public OwnerRef? Player { get; }
        public long AdmissionSequence { get; }
        public string? ResultJson { get; }
        public CoreError? Error { get; }
        internal NetworkActionReceipt(NetworkTicket ticket,OperationStatus status,OperationId? operation,OwnerRef? player,long sequence,string? json,CoreError? error)
        {Ticket=ticket;Status=status;Operation=operation;Player=player;AdmissionSequence=sequence;ResultJson=json;Error=error;}
    }
    public interface INetworkActionApi
    {
        Result<NetworkActionRegistration> RegisterNetworkAction<T>(NetworkActionSpec spec,
            Func<NetworkActionContext<T>,Result<Unit>> validate,Func<IStagingContext,NetworkActionContext<T>,Result<string>> execute);
        Result<NetworkActionRegistration> UpdateNetworkAction<T>(NetworkActionRegistration handle,NetworkActionSpec spec,
            Func<NetworkActionContext<T>,Result<Unit>> validate,Func<IStagingContext,NetworkActionContext<T>,Result<string>> execute);
        Result<Unit> UnregisterNetworkAction(NetworkActionRegistration handle);
        Result<NetworkTicket> SubmitNetworkAction<T>(NetworkActionRequest<T> request);
        Result<NetworkActionReceipt> GetNetworkResult(NetworkTicket ticket);
        Result<IDisposable> ObserveNetworkResult(NetworkTicket ticket, Action<NetworkActionReceipt> changed);
        /// <summary>Ask the authenticated host for this ticket's original decision without executing the action.</summary>
        Result<NetworkActionReceipt> RefreshNetworkResult(NetworkTicket ticket);
    }
}
