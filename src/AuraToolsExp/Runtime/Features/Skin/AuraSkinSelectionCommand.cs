using System;
using AuraSkin.Shared.Models;
using AuraToolsExp.Dll.Infrastructure;
using Network.Command;
namespace AuraToolsExp.Dll.Features.Skin;

[Serializable]
public sealed class AuraSkinSelectionCommand : RpcCommandBase, IAuraToolsServerBoundRpcCommand
{
    private AuraToolsRpcSender sender = AuraToolsRpcSender.Unbound;
    public bool Accepted { get; set; }
    public void BindServerSender(AuraToolsRpcSender value) => sender = value;
    public override void CmdExecute()
    {
        Accepted = AuraToolsSkinSync.AcceptOnServer(this,sender);
        if (!Accepted) { Snapshot = new SkinSelectionSnapshot(); return; }
        Snapshot!.PlayerId = sender.PlayerId;
        Snapshot.PlayerName = sender.PlayerName;
    }
    public AuraSkinSelectionCommand()
    {
        Snapshot = new SkinSelectionSnapshot();
    }

    public AuraSkinSelectionCommand(SkinSelectionSnapshot snapshot)
    {
        Snapshot = snapshot ?? new SkinSelectionSnapshot();
    }

    public SkinSelectionSnapshot Snapshot { get; set; }
    // Optional fields on the existing wire type. Older peers can still decode the ordinary snapshot.
    public int SyncProtocol { get; set; }
    public string ClientEpoch { get; set; } = "";
    public long ClientRevision { get; set; }
    public string RoomSession { get; set; } = "";
    public long ServerRevision { get; set; }
    public string RequestToken { get; set; } = "";
    public string ReplyToken { get; set; } = "";

    public override void RpcExecute()
    {
        if (Accepted) AuraToolsSkinSync.Receive(this);
    }
}
