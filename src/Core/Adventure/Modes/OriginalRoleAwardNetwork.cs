using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    private sealed class AwardProof
    {
        public string Id = "", Save = "", Expected = "", Digest = "", Phase = "";
    }
    private const string AwardAction = "OriginalRoleAward";
    private IDisposable? awardProjection;
    private INetworkActionApi? awardActions;
    private readonly Dictionary<string, string> awardParts = new(StringComparer.Ordinal);
    private ScopeRef? awardScope;
    private TimeSpan nextAwardTick;
    private NetworkTicket? awardTicket;
    private string lastAwardTicket = "", lastAwardSync = "";
    private bool insideAward;
    private void AttachRoleAwards(NetworkActionService network, INetworkActionApi api)
    {
        var action = api.RegisterNetworkAction<AwardProof>(new NetworkActionSpec(AwardAction, 1, ScopeKind.Adventure,
            NetworkInitiator.RoomMember, "MatchOriginalAward.1", "SealOriginalRole.1"), ValidateAwardProof, (write, command) =>
        {
            var step = operations.StageMemory(netOwner!, write, "origin/" + command.Payload.Id,
                () => ValidateAwardProof(command), () => ApplyAwardProof(command));
            return step.IsSuccess ? NetworkCommandWire.TextReceipt(command.Payload.Id) : Result<string>.Failure(step.Error);
        });
        if (!action.IsSuccess) throw new InvalidOperationException(action.Error.Message);
        awardActions = api;
        awardProjection = network.RegisterMemberProjection("Adventure.OriginalRoleAward.v1", ProjectAward, ReceiveAward);
        network.Ticked += TickRoleAward;
    }
    private void CloseRoleAwards()
    {
        if (transport != null) transport.Ticked -= TickRoleAward;
        awardProjection?.Dispose(); awardProjection = null; awardActions = null;
        ClearAwardReplica(); roleAwards.Clear(); roleAwardSave = null;
    }
    private void ClearAwardReplica()
    { awardScope = null; replicaAward = null; awardParts.Clear(); awardTicket = null; lastAwardTicket = lastAwardSync = ""; }
    private IReadOnlyDictionary<string,string> ProjectAward(ScopeRef scope, string member)
    {
        var parts = new Dictionary<string,string>(StringComparer.Ordinal);
        if (scope.Kind != ScopeKind.Adventure || !AwardAuthority || GameSaveManager.GetNowSave() is not SaveInfo save || !LoadRoleAwards(save)) return parts;
        var row = NextAward(member);
        if (row == null) return parts;
        string payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(row)));
        int count = (payload.Length + 3999) / 4000;
        if (count > 256) { IssueAward("角色原单超过投影容量 " + row.Id); return parts; }
        parts["order"] = new JArray(row.Save, member, row.Id, count, AtomicFileStore.Key(payload)).ToString(Formatting.None);
        for (int i = 0; i < count; i++) parts["p/" + i] = payload.Substring(4000 * i, Math.Min(4000, payload.Length - 4000 * i));
        return parts;
    }
    private void ReceiveAward(ScopeRef scope, IReadOnlyDictionary<string,string?> delta)
    {
        if (scope.Kind != ScopeKind.Adventure) return;
        if (!awardScope.Equals(scope)) { ClearAwardReplica(); awardScope = scope; }
        foreach (var pair in delta) if (pair.Value == null) awardParts.Remove(pair.Key); else awardParts[pair.Key] = pair.Value;
        replicaAward = null;
        if (!awardParts.TryGetValue("order", out var header) || !host.HasLocalPlayer) return;
        var h = JArray.Parse(header);
        if (h.Count != 5 || (string?)h[1] != host.LocalPlayer.Id || h[3]?.Type != JTokenType.Integer) return;
        int n = (int)h[3]!; if (n < 1 || n > 256) return;
        var text = new StringBuilder();
        for (int i = 0; i < n; i++) { if (!awardParts.TryGetValue("p/" + i, out var part)) return; text.Append(part); }
        string raw = text.ToString(); if (AtomicFileStore.Key(raw) != (string?)h[4]) return;
        var row = JsonConvert.DeserializeObject<RoleAward>(AtomicFileStore.ReadUtf8(Convert.FromBase64String(raw)));
        if (row?.Id != (string?)h[2] || row!.Player != host.LocalPlayer.Id || row.Save != (string?)h[0] ||
            row.Native != null && (row.Native.OperationSuffix != row.Suffix || row.Native.Player != row.Player)) return;
        replicaAward = row;
    }

    private Result<Unit> ValidateAwardProof(NetworkActionContext<AwardProof> command)
    {
        var p = command.Payload;
        var save = GameSaveManager.GetNowSave();
        if (p == null || !AwardAuthority || save == null || !LoadRoleAwards(save) || command.Scope.Kind != ScopeKind.Adventure ||
            !scopes.IsLive(command.Scope) || p.Save != CurrentSave || !roleAwards.TryGetValue(p.Id, out var row) ||
            row.Player != command.Player.Id || p.Digest.Length != 64)
            return No(CoreErrorCode.NotAuthorized, "原本源单或当前玩家身份不符。");
        if (row.Seal.Length != 0) return p.Phase == "done" && row.Seal == p.Expected ? Ok() : No(CoreErrorCode.Conflict, "原本源已结清。");
        if (NextAward(row.Player)?.Id != row.Id || !save.roleTable.TryGetValue(row.Player, out var role) || role.Id != row.Player || !role.IsStarted)
            return No(CoreErrorCode.SourceUnavailable, "等待较早原单或当前真实角色。");
        if (p.Phase == "start" && row.Native != null && p.Expected == row.Native.Signature)
            return (row.ExecutionSite.Length == 0 || row.ExecutionSite == p.Digest) &&
                OpeningBaseline.Read(role, operation: row.Suffix, expected:row.Native.Before.NativeState).NativeState == row.Native.Before.NativeState
                ? Ok() : No(CoreErrorCode.Conflict, "原操作已绑定另一凭据或原角色已有变化。");
        if (p.Phase == "done" && row.Native != null && p.Expected == row.Native.Signature)
            return ReadAwardOutcome(role, row) is AwardResultProof physical && HasPhysicalOutcome(role, physical) &&
                ReadAwardStamp(role, row.Save).Body == ActualAwardBody(role) && OpeningNativeRole.HasSeal(role, row.Native) && OpeningNativeRole.ReadStamp(role, row.Native, out _) > 0 &&
                OpeningNativeRole.Read(role, row.Native)!.Last == p.Digest ? Ok() : No(CoreErrorCode.StaleRevision, "房主等待本人本源实值回执。");
        if (p.Phase != "prepare" || row.ExecutionSite.Length != 0 || p.Expected != (row.Native?.Signature ?? "") ||
            row.Native != null && (OpeningNativeRole.Read(role, row.Native) != null || OpeningNativeRole.HasSeal(role, row.Native)))
            return No(CoreErrorCode.Conflict, "已有本源原生进度，不能更换准备凭据。");
        return OpeningBaseline.Read(role, operation: row.Suffix).NativeState == p.Digest ? Ok() :
            No(CoreErrorCode.StaleRevision, "等待房主收到该玩家同一份原角色。");
    }
    private void ApplyAwardProof(NetworkActionContext<AwardProof> command)
    {
        var p = command.Payload; var row = roleAwards[p.Id];
        if (row.Seal.Length != 0) return;
        var save = GameSaveManager.GetNowSave(); var role = save.roleTable[row.Player];
        var updated = JsonConvert.DeserializeObject<RoleAward>(JsonConvert.SerializeObject(row))!;
        if (p.Phase == "prepare")
        {
            var before = OpeningBaseline.Read(role, operation: row.Suffix);
            int i = Array.IndexOf(OpeningBaseline.Names, row.Attribute);
            var draft = new OpeningDraft { Save = row.Save, Mode = "OriginalRoleAward", Intent = row.Id,
                Revision = before.NativeState, OriginAdds = new int[4] };
            draft.OriginAdds[i] = Math.Min(row.Amount, Math.Max(0, before.Caps[i] - before.OriginValues[i]));
            updated.Native = OpeningOrder.Authorize(draft, row.Player, before, NoEquipment, OpeningSource);
            updated.Native.OperationSuffix = row.Suffix;
        }
        else if (p.Phase == "start") updated.ExecutionSite = p.Digest;
        else
        {
            updated.Outcome = ReadAwardOutcome(role, row) ?? throw new InvalidDataException("缺少本人原物回执。");
            updated.TerminalStamp = role.SpecialVarMap[BodyStamp];
            updated.Seal = row.Native!.Signature; updated.Native = null;
        }
        PersistAward(save, updated);
        Diag.For(Log, "adventure.origin-award")?.Write(
            ("phase", p.Phase), ("original", row.Id), ("owner", row.Player),
            ("attribute", row.Attribute), ("actual", role.VarsMap[row.Attribute]));
    }
    private void TickRoleAward()
    {
        if (insideAward || RuntimeClock.Elapsed < nextAwardTick || !host.HasLocalPlayer || awardActions == null) return;
        nextAwardTick = RuntimeClock.AfterMilliseconds(300);
        insideAward = true;
        try
        {
            var row = LocalAward(); var role = RoleTable.Instance;
            if (row == null || role == null || !role.IsStarted || role.Id != row.Player || NativeModes.HoldsRoleForOriginalOperation(role.Id)) return;
            var scope = ActiveScope;
            var proof = new AwardProof { Id = row.Id, Save = row.Save, Expected = row.Native?.Signature ?? "", Phase = "prepare" };
            if (row.Native is OpeningOrder order)
            {
                if (!order.HasSources(OpeningSource)) { IssueAward(row.Id + " 原阈值来源已换版"); return; }
                var state = OpeningNativeRole.Read(role, order);
                var baseline = OpeningBaseline.Read(role, operation: row.Suffix, expected:order.Before.NativeState);
                if (row.ExecutionSite.Length == 0 && state == null && baseline.NativeState == order.Before.NativeState)
                {
                    if (!OriginWriteJournal.Available) { IssueAward(row.Id + " 原生通知或阈值观察器不可用"); return; }
                    proof.Phase = "start"; proof.Digest = OriginWriteJournal.Open(FinaleRoot, order, "").Site;
                }
                else if (row.ExecutionSite.Length != 0 || state != null)
                {
                    var result = OpeningNativeRole.HasSeal(role, order) ? Ok() :
                        OpeningNativeRole.Apply(role, order, OriginWriteJournal.Open(FinaleRoot, order, row.ExecutionSite));
                    if (result.IsSuccess) RecordAwardOutcome(role, row);
                    OpeningNativeRole.Stamp(role, order);
                    StampAwardBody(role);
                    SynchronizeAward(role, row);
                    if (!result.IsSuccess) { IssueAward(row.Id + " " + result.Error.Message); return; }
                    state = OpeningNativeRole.Read(role, order);
                    if (state == null || !OpeningNativeRole.HasSeal(role, order) || OpeningNativeRole.ReadStamp(role, order, out _) <= 0) return;
                    proof.Phase = "done"; proof.Digest = state.Last;
                }
                else proof.Digest = baseline.NativeState;
            }
            else proof.Digest = OpeningBaseline.Read(role, operation: row.Suffix).NativeState;
            string key = OpeningOrder.Hash(proof);
            if (lastAwardTicket == key && awardTicket != null)
            {
                var seen = awardActions.GetNetworkResult(awardTicket);
                if (seen.IsSuccess && seen.Value.Status is OperationStatus.Accepted or OperationStatus.Committed) return;
            }
            if (proof.Phase != "done" && !AwardAuthority) PlayerManager.Instance?.CmdSyncRoleTable(role);
            var request = awardActions.SubmitNetworkAction(new NetworkActionRequest<AwardProof>("Core/" + AwardAction, 1, scope,
                "award/" + key + "/" + Guid.NewGuid().ToString("N"), proof));
            if (request.IsSuccess) { lastAwardTicket = key; awardTicket = request.Value; }
            else IssueAward(row.Id + " " + request.Error.Message);
        }
        catch (Exception ex) { IssueAward(ex.GetBaseException().Message); }
        finally { insideAward = false; }
    }
    private void SynchronizeAward(RoleTable role, RoleAward row)
    {
        var order = row.Native!;
        var state = OpeningNativeRole.Read(role, order);
        if (state == null) return;
        string digest = OpeningOrder.Hash(new object[] { row.Id, state, OpeningNativeRole.ReadStamp(role, order, out _) });
        if (lastAwardSync == digest && AwardAuthority) return;
        GameSaveManager.UpdateRoles(role);
        if (AwardAuthority) NativeAdventureSave.Write(GameSaveManager.GetNowSave());
        else PlayerManager.Instance?.CmdSyncRoleTable(role);
        lastAwardSync = digest;
    }
}
