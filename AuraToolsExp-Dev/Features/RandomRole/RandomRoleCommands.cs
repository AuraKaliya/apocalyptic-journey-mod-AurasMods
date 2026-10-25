using System;
using System.Collections.Generic;
using AuraToolsExp.Dll.Infrastructure;
using Network.Command;

namespace AuraToolsExp.Dll.Features.RandomRole;

[Serializable]
public sealed class RandomRoleChoiceCommand : RpcCommandBase, IAuraToolsServerBoundRpcCommand
{
    private AuraToolsRpcSender sender = AuraToolsRpcSender.Unbound;
    public int Protocol { get; set; } = 2;
    public bool CapabilityOnly { get; set; }
    public int MinimumProtocol { get; set; } = 2;
    public List<string> RequiredCapabilities { get; set; } = new();
    public string SaveKey { get; set; } = "";
    public string PlayerId { get; set; } = "";
    public long Revision { get; set; }
    public string SelectionToken { get; set; } = "";
    public string RoleId { get; set; } = "";
    public string PartnerSelectionToken { get; set; } = "";
    public string PartnerId { get; set; } = "";
    internal string CommitToken => SelectionToken.Length == 0 && PartnerSelectionToken.Length == 0
        ? "" : SelectionToken + "|" + PartnerSelectionToken;
    public string StartToken { get; set; } = "";
    public bool Succeeded { get; set; } = true;
    public bool Accepted { get; set; }
    public void BindServerSender(AuraToolsRpcSender value) => sender = value;
    public override void CmdExecute()
    {
        Accepted = AuraToolsRandomRoleRuntime.AcceptChoice(this, sender);
        PlayerId = Accepted ? sender.PlayerId : "";
    }
    public override void RpcExecute()
    {
        if (Accepted) AuraToolsRandomRoleRuntime.ReceiveChoice(this);
    }
}

[Serializable]
public sealed class RandomRoleStartCommand : RpcCommandBase, IAuraToolsServerBoundRpcCommand
{
    private AuraToolsRpcSender sender = AuraToolsRpcSender.Unbound;
    public int Protocol { get; set; } = 2;
    public string SaveKey { get; set; } = "";
    public string StartToken { get; set; } = "";
    public bool Cancelled { get; set; }
    public bool Accepted { get; set; }
    public Dictionary<string, string> Participants { get; set; } = new();
    public void BindServerSender(AuraToolsRpcSender value) => sender = value;
    public override void CmdExecute() => Accepted = sender.IsAvailable && sender.IsLobbyHost
        && AuraToolsRandomRoleRuntime.IsCurrentStart(this);
    public override void RpcExecute()
    {
        if (Accepted) AuraToolsRandomRoleRuntime.ReceiveStart(this);
    }
}
