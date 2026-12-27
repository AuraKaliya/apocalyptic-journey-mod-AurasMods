using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class OriginDeclaration
    {
        internal string Plan = "", Kind = "", Signature = "";
        internal long Revision;
        internal readonly HashSet<SessionAccess> Holders = new();
    }
    private sealed class PaidOriginPermission
    {
        public string Id = "", Save = "", Player = "", Play = "", Card = "", Plan = "", Choice = "", Run = "",
            Partner = "", Signature = "", Trait = "", Declaration = "", Attribute = "";
        public int Index, Amount;
        public long Sequence;
        public bool Resolved, Selected;
        internal string Field => AdventureModeService.AwardAddress(PaidOriginPrefix, Player, Sequence, Id);
    }
    private const string PaidOriginPrefix = "Aura.Core.Familiar.PaidOrigin/1/";
    private readonly Dictionary<(string, string), OriginDeclaration> originDeclarations = new();
    private readonly Dictionary<(ScopeRef, string), OriginDeclaration> originHistory = new();
    private readonly Dictionary<string, PaidOriginPermission> originPermissions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (SaveInfo Save, PaidOriginPermission Permission)> unfiledPermissions = new(StringComparer.Ordinal);
    private readonly Dictionary<string,long> permissionBarriers = new(StringComparer.Ordinal);
    private readonly HashSet<string> damagedPermissions = new(StringComparer.Ordinal);
    private SaveInfo? permissionSave;
    private string permissionIdentity = "", lastPermissionIssue = "";
    private long originRevision;
    private TimeSpan nextPermission;
    internal AdventureModeService? OriginalRoleAwards;

    private sealed partial class TrainingApi : IFamiliarPaidOriginApi
    {
        public Result<Revision> RegisterPaidOrigin(string plan, string effectKind, string version, Revision? expected = null) =>
            service.BindPaidOrigin(owner, plan, effectKind, version, expected);
        public Result<Unit> WithdrawPaidOrigin(string plan, string effectKind, Revision expected)
        {
            var access = owner.CheckControl(); if (!access.IsSuccess) return access;
            if (!service.originDeclarations.TryGetValue((plan, effectKind), out var row) || row.Revision != expected.Value)
                return TrainingFail<Unit>(CoreErrorCode.StaleRevision, "原行动本源声明已改变。");
            if (!row.Holders.Contains(owner)) return TrainingFail<Unit>(CoreErrorCode.NotAuthorized, "当前模块没有持有该声明。");
            service.RemovePaidOrigin((plan, effectKind), owner); return Trained();
        }
    }
    private Result<Revision> BindPaidOrigin(SessionAccess issuer, string plan, string kind, string version, Revision? expected)
    {
        var access = issuer.CheckContentControl(); if (!access.IsSuccess) return Result<Revision>.Failure(access.Error);
        if (!PlanId(plan) || !plan.StartsWith(issuer.Provider.Value + "/", StringComparison.Ordinal) || !Key(kind) || !Key(version))
            return TrainingFail<Revision>(CoreErrorCode.InvalidInput, "请选择本提供者的方案、效果和有效版本。");
        originDeclarations.TryGetValue((plan, kind), out var old);
        if (expected.HasValue && old?.Revision != expected.Value.Value) return TrainingFail<Revision>(CoreErrorCode.StaleRevision, "原行动本源声明已改变。");
        if (expected.HasValue && !old!.Holders.Contains(issuer)) return TrainingFail<Revision>(CoreErrorCode.NotAuthorized, "当前模块没有持有该原声明。");
        string signature = FamiliarTrainingStore.Key("original-role-attribute", plan, kind, version);
        if (old != null && !expected.HasValue && old.Signature != signature) return TrainingFail<Revision>(CoreErrorCode.Conflict, "已有不同原行动本源声明。");
        var row = old?.Signature == signature ? old : new OriginDeclaration { Plan = plan, Kind = kind, Signature = signature, Revision = ++originRevision };
        if (old != null && old != row) row.Holders.UnionWith(old.Holders);
        originDeclarations[(plan, kind)] = row;
        if (row.Holders.Add(issuer)) issuer.OnClose(() => RemovePaidOrigin((plan, kind), issuer));
        if (battleCards?.Current is ScopeRef battle) originHistory[(battle, signature)] = row;
        return Result<Revision>.Success(new Revision(row.Revision));
    }
    private void RemovePaidOrigin((string, string) key, SessionAccess issuer)
    {
        if (originDeclarations.TryGetValue(key, out var rule) && rule.Holders.Remove(issuer) && rule.Holders.Count == 0)
            originDeclarations.Remove(key);
    }
    private void AttachPaidOrigins()
    {
        battleCards.CaptureAttributeSources = CapturePaidOrigins; battleCards.RecordPayment += ConsiderOriginalPayment;
        scopes.Changed += ObserveOriginBattle; scopes.Released += RetireOriginBattle; network.Ticked += PumpOriginPermissions;
    }
    private void DetachPaidOrigins()
    {
        battleCards.CaptureAttributeSources = null; battleCards.RecordPayment -= ConsiderOriginalPayment;
        scopes.Changed -= ObserveOriginBattle; scopes.Released -= RetireOriginBattle; network.Ticked -= PumpOriginPermissions;
        originDeclarations.Clear(); originHistory.Clear(); originPermissions.Clear(); unfiledPermissions.Clear(); permissionSave = null;
    }
    private void ObserveOriginBattle(ScopeChange change)
    {
        if (change.Kind != ScopeChangeKind.Opened || change.Scope.Kind != ScopeKind.Battle) return;
        foreach (var rule in originDeclarations.Values) originHistory[(change.Scope, rule.Signature)] = rule;
    }
    private void RetireOriginBattle(ScopeRef scope)
    {
        foreach (var key in originHistory.Keys.Where(k => k.Item1.Equals(scope)).ToArray()) originHistory.Remove(key);
        if (scope.Kind == ScopeKind.Adventure) { originPermissions.Clear(); permissionSave = null; }
    }
    private string[] CapturePaidOrigins(string definition) => originDeclarations.Values
        .Where(rule => sourceHistory.Values.Any(c => c.Traits.Values.Any(t => t.Effects.Any(e =>
            (string?)e["kind"] == rule.Kind && (string?)e["value"] == definition))))
        .Select(r => r.Signature).Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();

    private void LoadPermissions(SaveInfo save)
    {
        string id = WalletNative.SaveId(save);
        if (ReferenceEquals(permissionSave, save) && permissionIdentity == id) return;
        var rows = new Dictionary<string,PaidOriginPermission>(StringComparer.Ordinal);
        permissionBarriers.Clear(); damagedPermissions.Clear();
        foreach (var item in save.GameVars.Where(p => p.Key.StartsWith(PaidOriginPrefix, StringComparison.Ordinal)))
        {
            try
            {
                var row = JsonConvert.DeserializeObject<PaidOriginPermission>(item.Value);
                if (row == null || row.Save != id || row.Field != item.Key || row.Amount < 1 || row.Sequence < 1 ||
                    !OpeningBaseline.Names.Contains(row.Attribute, StringComparer.Ordinal)) throw new InvalidDataException("本源收益入场凭据损坏。");
                rows.Add(row.Id, row);
            }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or ArgumentException)
            {
                AdventureModeService.BlockDamagedOrder(item.Key, PaidOriginPrefix, permissionBarriers, damagedPermissions);
                PermissionIssue(new InvalidDataException(item.Key + " " + ex.Message, ex));
            }
        }
        originPermissions.Clear();
        foreach (var row in rows) originPermissions.Add(row.Key, row.Value);
        permissionSave = save; permissionIdentity = id;
    }
    private void SavePermission(SaveInfo save, PaidOriginPermission row)
    {
        string json = JsonConvert.SerializeObject(row); bool exists = save.GameVars.TryGetValue(row.Field, out var old);
        save.GameVars[row.Field] = json;
        try
        {
            NativeAdventureSave.Write(save);
            if ((string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[row.Field] != json) throw new IOException("未核实原行动的出发凭据。");
        }
        catch
        {
            if (exists) save.GameVars[row.Field] = old!; else save.GameVars.Remove(row.Field);
            permissionSave = null; throw;
        }
        originPermissions[row.Id] = row;
    }
    private void ConsiderOriginalPayment(ScopeRef scope, PublicCardPlay payment)
    {
        if (!host.IsAuthority || !Mirror.NetworkServer.active || !payment.NativeAdventure || !familiarFights.TryGetValue(scope, out var fight) ||
            !ReferenceEquals(fight.Save, GameSaveManager.GetNowSave()) || fight.Party.FirstOrDefault(p => p.Member == payment.Player.Id) is not OriginalFamiliar member) return;
        try
        {
            var save = fight.Save; LoadPermissions(save); string player = member.Member;
            var original = Stored(save, player) ?? OpeningCandidate(save, save.roleTable[player], fight.Original);
            if (original?.Training == null || original.Operation != member.Choice) return;
            foreach (var rule in originHistory.Where(k => k.Key.Item1.Equals(scope) && payment.WalletSources.Contains(k.Key.Item2)).Select(k => k.Value))
            {
                if (!original.Training.TryGetValue(rule.Plan, out var version) || !sourceHistory.TryGetValue(version, out var catalog)) continue;
                foreach (var trait in catalog.Traits.Values)
                    for (int i = 0; i < trait.Effects.Count; i++)
                    {
                        var e = trait.Effects[i];
                        if ((string?)e["kind"] != rule.Kind || (string?)e["value"] != payment.Definition) continue;
                        string attr = (string?)e["parameters"]?["origin"] ?? "Lucky";
                        if (!OpeningBaseline.Names.Contains(attr, StringComparer.Ordinal)) continue;
                        string id = FamiliarTrainingStore.Key("paid-origin", WalletNative.SaveId(save), scope.InstanceId, player, payment.PlayId,
                            original.Operation, rule.Signature, version, trait.Id, i);
                        if (originPermissions.ContainsKey(id) || damagedPermissions.Contains(id) || unfiledPermissions.ContainsKey(id)) continue;
                        unfiledPermissions[id] = (save, new PaidOriginPermission { Id = id, Save = WalletNative.SaveId(save), Player = player,
                            Play = payment.PlayId, Card = payment.Definition, Plan = rule.Plan, Choice = original.Operation, Run = original.Run,
                            Partner = member.Partner, Signature = version, Trait = trait.Id, Declaration = rule.Signature,
                            Index = i, Attribute = attr, Amount = Math.Max(1, (int?)e["amount"] ?? 1) });
                    }
            }
            if (unfiledPermissions.Count != 0) ResolveOriginPermissions(save);
        }
        catch (Exception ex) { PermissionIssue(ex); }
    }
    private void PumpOriginPermissions()
    {
        if (!host.IsAuthority || !Mirror.NetworkServer.active || RuntimeClock.Elapsed < nextPermission || TrainingAdventure() == null ||
            GameSaveManager.GetNowSave() is not SaveInfo save) return;
        nextPermission = RuntimeClock.AfterMilliseconds(400);
        try { ResolveOriginPermissions(save); } catch (Exception ex) { PermissionIssue(ex); }
    }
    private void ResolveOriginPermissions(SaveInfo save)
    {
        LoadPermissions(save);
        foreach (var entry in unfiledPermissions.Values.ToArray())
        {
            if (!ReferenceEquals(entry.Save, save)) { if (entry.Permission.Save != permissionIdentity) unfiledPermissions.Remove(entry.Permission.Id); continue; }
            var row = entry.Permission;
            if (!originPermissions.ContainsKey(row.Id))
            {
                row.Sequence = checked(originPermissions.Values.Select(p => p.Sequence).DefaultIfEmpty().Max() + 1);
                SavePermission(save, row);
            }
            unfiledPermissions.Remove(row.Id);
        }
        foreach (var r in originPermissions.Values.Where(p => !p.Resolved &&
            (!permissionBarriers.TryGetValue(AdventureModeService.AwardOwnerKey(p.Player), out long stop) || p.Sequence < stop)).OrderBy(p => p.Sequence).GroupBy(p => p.Player).Select(g => g.First()).ToArray())
        {
            try { ResolveOnePermission(save, r); }
            catch (Exception ex) { PermissionIssue(new InvalidDataException(r.Id + " " + ex.GetBaseException().Message)); }
        }
    }
    private void ResolveOnePermission(SaveInfo save, PaidOriginPermission r)
    {
        var key = new TrainingLoadout { Player = r.Player, Choice = r.Choice, Catalog = r.Plan };
        if (!save.GameVars.TryGetValue(key.Field, out var raw) || (string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[key.Field] != raw) return;
        var load = JsonConvert.DeserializeObject<TrainingLoadout>(raw);
        if (load?.Choice != r.Choice || load.Catalog != r.Plan || load.Player != r.Player || load.Profile != r.Player ||
            load.Run != r.Run || load.Partner != r.Partner || load.Signature != r.Signature) throw new InvalidDataException("原付款与签入的本人培养配置不同。");
        bool selected = load.Growth.Contains(r.Trait, StringComparer.Ordinal) || load.Final == r.Trait;
        string evidence = FamiliarTrainingStore.Key(r.Id, r.Declaration, load.Identity());
        if (selected && OriginalRoleAwards?.AdmitOriginalOrigin(save, r.Id, r.Player, r.Attribute, r.Amount, evidence) != true) return;
        var finished = JsonConvert.DeserializeObject<PaidOriginPermission>(JsonConvert.SerializeObject(r))!;
        finished.Selected = selected; finished.Resolved = true; SavePermission(save, finished);
        Diag.For(log, "familiar.paid-origin")?.Write(
            ("original", r.Id), ("player", r.Player), ("play", r.Play),
            ("selected", selected));
    }
    private void PermissionIssue(Exception ex)
    {
        string issue = ex.GetBaseException().Message;
        if (issue == lastPermissionIssue) return;
        lastPermissionIssue = issue; Diag.For(log, "familiar.paid-origin-pending")?.Write(("reason", issue));
    }
}
