using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    private const string AwardField = "Aura.Core.RoleAward/1/";
    private static readonly OpeningPreparation NoEquipment = new OpeningPreparation(0, 0, new Dictionary<int, int>());
    private sealed class RoleAward
    {
        public string Id = "", Save = "", Player = "", Attribute = "", Permission = "", Seal = "";
        public long Sequence;
        public int Amount;
        public OpeningOrder? Native;
        public AwardResultProof? Outcome;
        public string TerminalStamp = "", ExecutionSite = "";
        internal string Field => AwardAddress(AwardField, Player, Sequence, Id);
        internal string Suffix => ".award." + Id;
    }
    private readonly Dictionary<string, RoleAward> roleAwards = new(StringComparer.Ordinal);
    private readonly Dictionary<string,long> awardBarriers = new(StringComparer.Ordinal);
    private readonly HashSet<string> damagedAwardIds = new(StringComparer.Ordinal);
    private SaveInfo? roleAwardSave;
    private string roleAwardSaveId = "";
    private RoleAward? replicaAward;
    private string lastAwardIssue = "";

    private bool AwardAuthority => host.HasLocalPlayer && host.IsAuthority && Mirror.NetworkServer.active;
    private bool LoadRoleAwards(SaveInfo save)
    {
        string id = CurrentSave;
        if (!AwardAuthority || string.IsNullOrEmpty(id) || !ReferenceEquals(save, GameSaveManager.GetNowSave())) return false;
        if (ReferenceEquals(save, roleAwardSave) && id == roleAwardSaveId) return true;
        var restored = new Dictionary<string, RoleAward>(StringComparer.Ordinal);
        awardBarriers.Clear(); damagedAwardIds.Clear();
        foreach (var pair in save.GameVars.Where(p => p.Key.StartsWith(AwardField, StringComparison.Ordinal)))
        {
            try
            {
                var row = JsonConvert.DeserializeObject<RoleAward>(pair.Value) ?? throw new InvalidDataException("本源收益原单损坏。");
                if (pair.Key != row.Field || row.Id.Length != 64 || row.Save != id || row.Sequence <= 0 ||
                    Array.IndexOf(OpeningBaseline.Names, row.Attribute) < 0 || row.Amount <= 0 ||
                    row.Native != null && (row.Native.Player != row.Player || row.Native.OperationSuffix != row.Suffix))
                    throw new InvalidDataException("本源收益原单身份无效。");
                restored.Add(row.Id, row);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
            {
                BlockDamagedOrder(pair.Key, AwardField, awardBarriers, damagedAwardIds);
                IssueAward(pair.Key + " " + ex.GetBaseException().Message);
            }
        }
        roleAwards.Clear();
        foreach (var item in restored) roleAwards.Add(item.Key, item.Value);
        roleAwardSave = save; roleAwardSaveId = id; return true;
    }
    internal bool AdmitOriginalOrigin(SaveInfo save, string id, string player, string attribute, int amount, string permission)
    {
        if (!LoadRoleAwards(save) || id.Length != 64 || permission.Length != 64 || !save.roleTable.ContainsKey(player) ||
            Array.IndexOf(OpeningBaseline.Names, attribute) < 0 || amount <= 0) return false;
        if (damagedAwardIds.Contains(id)) return false;
        if (roleAwards.TryGetValue(id, out var prior))
        {
            if (prior.Player != player || prior.Attribute != attribute || prior.Amount != amount || prior.Permission != permission)
                throw new InvalidDataException("同一原行动已锁定其他本源收益。");
            return true;
        }
        var row = new RoleAward { Id = id, Save = CurrentSave, Player = player, Attribute = attribute, Amount = amount,
            Permission = permission, Sequence = checked(roleAwards.Values.Select(g => g.Sequence).DefaultIfEmpty().Max() + 1) };
        PersistAward(save, row); return true;
    }
    private void PersistAward(SaveInfo save, RoleAward row)
    {
        string text = JsonConvert.SerializeObject(row);
        bool existed = save.GameVars.TryGetValue(row.Field, out string older);
        save.GameVars[row.Field] = text;
        try
        {
            NativeAdventureSave.Write(save);
            var disk = WalletNative.ReadAdventure(save);
            if ((string?)disk.Data["GameVars"]?[row.Field] != text || row.Seal.Length != 0 &&
                !OnDisk(disk.Data["roleTable"]?[row.Player], row))
                throw new IOException("原存档未同时确认本源收益及该玩家的实物回执。");
        }
        catch
        {
            if (existed) save.GameVars[row.Field] = older; else save.GameVars.Remove(row.Field);
            roleAwardSave = null;
            throw;
        }
        roleAwards[row.Id] = row;
        transport?.ProjectionsChanged();
    }
    private RoleAward? NextAward(string player) => roleAwards.Values.Where(x => x.Player == player && x.Seal.Length == 0 &&
        (!awardBarriers.TryGetValue(AwardOwnerKey(player), out long barrier) || x.Sequence < barrier))
        .OrderBy(x => x.Sequence).FirstOrDefault();
    private RoleAward? LocalAward()
    {
        if (!host.HasLocalPlayer || ActiveScope.Kind != ScopeKind.Adventure) return null;
        if (!AwardAuthority) return replicaAward?.Save == CurrentSave && replicaAward.Player == host.LocalPlayer.Id ? replicaAward : null;
        var save = GameSaveManager.GetNowSave();
        return save != null && LoadRoleAwards(save) ? NextAward(host.LocalPlayer.Id) : null;
    }
    private static bool Sealed(RoleTable role, RoleAward row) => row.Seal.Length != 0 &&
        role.SpecialVarMap.TryGetValue(OpeningNativeRole.Applied + row.Suffix, out var sig) && sig == row.Seal;
    internal bool HasOriginalAwards(string player) => AwardAuthority && GameSaveManager.GetNowSave() is SaveInfo save &&
        LoadRoleAwards(save) && roleAwards.Values.Any(r => r.Player == player);
    internal RoleTable PreserveRoleAwards(RoleTable incoming)
    {
        var save = GameSaveManager.GetNowSave();
        if (!AwardAuthority || incoming == null || save == null || !LoadRoleAwards(save) ||
            !save.roleTable.TryGetValue(incoming.Id, out var prior) || ReferenceEquals(incoming, prior)) return incoming!;
        foreach (var row in roleAwards.Values.Where(r => r.Player == incoming.Id))
        {
            if (Sealed(prior, row))
            {
                if (!Sealed(incoming, row) || row.Outcome == null ||
                    !incoming.SpecialVarMap.TryGetValue(AwardResult + row.Id, out string result) || result != row.Outcome.Encode()) return prior;
                var held = ReadAwardStamp(prior, row.Save);
                var offered = ReadAwardStamp(incoming, row.Save);
                if (offered.Revision < held.Revision || offered.Revision == 0 || offered.Body != ActualAwardBody(incoming) ||
                    offered.Revision == held.Revision && offered.Body != held.Body) return prior;
            }
            if (row.Native == null) continue;
            var old = OpeningNativeRole.Read(prior, row.Native);
            if (old == null) continue;
            var proposed = OpeningNativeRole.Read(incoming, row.Native);
            if (proposed == null || proposed.Step < old.Step || proposed.Step == old.Step &&
                (old.Issued && !proposed.Issued || old.Children.Any(p => !proposed.Children.TryGetValue(p.Key, out var item) || item != p.Value))) return prior;
            long accepted = OpeningNativeRole.ReadStamp(prior, row.Native, out _);
            if (accepted > 0 && (!OpeningNativeRole.CurrentReceipt(incoming, row.Native) ||
                OpeningNativeRole.ReadStamp(incoming, row.Native, out _) < accepted)) return prior;
        }
        return incoming;
    }
    internal void StampRoleAward(RoleTable role)
    {
        if (role != null && ReferenceEquals(RoleTable.Instance, role) && LocalAward()?.Native is OpeningOrder order)
            OpeningNativeRole.Stamp(role, order);
        if (role != null) StampAwardBody(role);
    }
    internal OpeningNativeRole.NativeBlessing? BeginAwardMilestone(ScriptExecutor executor, string script)
    {
        var role = RoleTable.Instance;
        return role != null && LocalAward()?.Native is OpeningOrder order && role.Id == order.Player
            ? OpeningNativeRole.BeginMilestone(role, order, executor, script) : null;
    }
    internal bool AllowOriginalAwardChild(RoleTable role, string definition)
    {
        if (!ReferenceEquals(role, RoleTable.Instance) || LocalAward() is not RoleAward row ||
            row.Native is not OpeningOrder order || role.Id != row.Player || row.ExecutionSite.Length == 0) return true;
        var state = OpeningNativeRole.Read(role, order);
        if (state == null || !state.Issued || !state.Waiting.Contains(definition)) return true;
        try { return OriginWriteJournal.Open(FinaleRoot, order, row.ExecutionSite).StartChild(definition); }
        catch (Exception error) { IssueAward(row.Id + " " + error.GetBaseException().Message); return false; }
    }
    internal bool CompleteAwardMilestone(OpeningNativeRole.NativeBlessing receipt)
    {
        if (receipt.Order.OperationSuffix?.StartsWith(".award.", StringComparison.Ordinal) != true) return false;
        if (ReferenceEquals(RoleTable.Instance, receipt.Role) && LocalAward() is RoleAward row && row.Native?.Signature == receipt.Order.Signature)
        {
            OpeningNativeRole.EndMilestone(receipt);
            var state = OpeningNativeRole.Read(receipt.Role, receipt.Order);
            if (row.ExecutionSite.Length != 0 && state != null)
                OriginWriteJournal.Open(FinaleRoot, receipt.Order, row.ExecutionSite).RecordChild(receipt.Role, state);
        }
        return true;
    }
    private void IssueAward(string reason)
    {
        if (reason == lastAwardIssue) return;
        lastAwardIssue = reason; Diag.For(Log, "adventure.origin-award")?.Write(("reason", reason));
    }
}
