using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Data.Save;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch.Core;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private const string MilestoneKey = "Aura.OriginMilestone/1/";
    private const string MilestonePatch = "Aura.Core.Career.OriginMilestones";
    private readonly Dictionary<(ScopeRef Scope, string Key), string> verifiedMilestones = new();
    private readonly Dictionary<ScopeRef, IReadOnlyDictionary<string, Grant>> ownMilestones = new();
    private readonly Dictionary<ScopeRef,(string Room,long Generation)> milestoneRoom = new();
    private IDisposable? milestoneProjection;
    private Harmony? milestoneHooks;
    private double nextMilestonePoll;

    private sealed class Grant
    {
        public string Save = "", Owner = "", Source = "", Attribute = "", Blessing = "", Instance = "";
        public int Minimum, OriginalValue;
        public bool Retired;
        internal string Key => MilestoneKey + RankHash(Owner, Source, Blessing);
        internal string Stamp => RankHash(Save, Owner, Source, Attribute, Minimum, OriginalValue, Blessing, Instance);
    }

    private sealed class MilestoneView
    {
        public string Room = "", Owner = "", Save = "";
        public long Generation;
        public Grant[] Items = Array.Empty<Grant>();
    }

    private static bool ValidMilestones(CareerRule rule) =>
        rule.Milestones.Count <= rule.Equipment.Count &&
        rule.Milestones.All(m => m != null && OpeningBaseline.Names.Contains(m.Attribute) && m.Minimum > 0 && rule.Equipment.Contains(m.Blessing)) &&
        rule.Milestones.Select(m => m.Blessing).Distinct(StringComparer.Ordinal).Count() == rule.Milestones.Count;

    private static bool SameMilestones(CareerRule a, CareerRule b) =>
        a.Milestones.Count == b.Milestones.Count && a.Milestones.All(x => b.Milestones.Any(y =>
            y.Blessing == x.Blessing && y.Attribute == x.Attribute && y.Minimum == x.Minimum));

    private void AttachMilestones()
    {
        milestoneProjection = network.RegisterMemberProjection("Adventure.OriginMilestones.v1", PublishMilestones, ReceiveMilestones);
        milestoneHooks = new Harmony(MilestonePatch);
        var preserve = new HarmonyMethod(typeof(CareerRuleService), nameof(PreserveMilestones)) { priority = Priority.Last };
        milestoneHooks.Patch(AccessTools.Method(typeof(GameServer), nameof(GameServer.ReceiveRoleTable)), prefix: preserve);
        milestoneHooks.Patch(AccessTools.Method(typeof(GameSaveManager), nameof(GameSaveManager.UpdateRoles)), prefix: preserve);
        AttachMilestoneOrigins(milestoneHooks);
        AttachCompiledDice(milestoneHooks);
        AttachLuaDieCalls(milestoneHooks);
        milestoneHooks.Patch(AccessTools.Method(typeof(ScriptExecutor.DiceWrapper), nameof(ScriptExecutor.DiceWrapper.Roll)),
            prefix: new HarmonyMethod(typeof(CareerRuleService), nameof(BeforeMilestoneRoll)),
            postfix: new HarmonyMethod(typeof(CareerRuleService), nameof(AfterMilestoneRoll)) {priority=Priority.Last},
            finalizer: new HarmonyMethod(typeof(CareerRuleService),nameof(LeaveDieDisplay)));
        AttachDieDisplay(milestoneHooks);
        ModHookRegistry.AddAfter("RoleTable.VarsCheck", input =>
        {
            var world = CareerScriptBridge.Current;
            if (world != null && ReferenceEquals(input.Target, RoleTable.Instance)) world.nextMilestonePoll = 0;
        });
        ModHookRegistry.AddBefore("BlessingRelic.Init", _ => CareerScriptBridge.Current?.PollMilestones(true));
    }

    private static bool ValidGrant(Grant g, string save, string owner) =>
        g != null && g.Save == save && g.Owner == owner && ValidId(g.Source) && ValidId(g.Blessing) &&
        OpeningBaseline.Names.Contains(g.Attribute) && g.Minimum > 0 && (g.Retired || g.OriginalValue >= g.Minimum || g.Instance.Length > 0) &&
        (Guid.TryParse(g.Instance, out _) || g.Retired && g.Instance.Length == 0);

    private static Grant ReadGrant(string text, string key, string save, string player)
    {
        var grant = JsonConvert.DeserializeObject<Grant>(text);
        if (grant == null || !ValidGrant(grant, save, player) || key != grant.Key)
            throw new InvalidOperationException("原存档的本源授予记录与角色或来源不同。");
        return grant;
    }

    private static DataConfig[] OriginalBlessings(RoleTable role, string definition) =>
        role.blessingConfigs.Where(b => b?.data != null && b.data.TryGetValue("Id", out var id) && id == definition).ToArray();

    private static void InstallGrant(RoleTable role, Grant grant)
    {
        if (role.Id != grant.Owner) throw new InvalidOperationException("错误的本源祝福受益人。");
        var matches = OriginalBlessings(role, grant.Blessing);
        if (matches.Count(x => x.InstanceID == grant.Instance) > 1)
            throw new InvalidOperationException("本源祝福原件的物理身份重复。");
        if (!role.ExtraordinaryBlessings.Contains(grant.Blessing)) role.ExtraordinaryBlessings.Add(grant.Blessing);
        var original = matches.SingleOrDefault(x => x.InstanceID == grant.Instance);
        if (grant.Retired)
        {
            if (original != null) role.blessingConfigs.Remove(original);
        }
        else if (original == null)
        {
            if (role.blessingConfigs.Any(x => x?.InstanceID == grant.Instance))
                throw new InvalidOperationException("本源祝福的原身份已被其他物品占用。");
            var item = new DataConfig(grant.Blessing, DataType.Bless);
            item.Vars["InstanceID"] = grant.Instance;
            role.blessingConfigs.Add(item);
        }
        role.SpecialVarMap[grant.Key] = grant.Stamp;
    }

    private static bool MatchesGrant(RoleTable role, Grant grant) =>
        role.ExtraordinaryBlessings.Contains(grant.Blessing) && role.SpecialVarMap.TryGetValue(grant.Key, out var mark) &&
        mark == grant.Stamp && OriginalBlessings(role, grant.Blessing).Count(x => x.InstanceID == grant.Instance) == (grant.Retired ? 0 : 1);

    // Native CollectRoleTables can save synchronously inside ReceiveRoleTable. Repair a stale independent upload before that save.
    private static bool PreserveMilestones(RoleTable __0)
    {
        var world = CareerScriptBridge.Current;
        if (world == null || !world.IsFieldAuthority || __0 == null || !Mirror.NetworkServer.active) return true;
        var save = GameSaveManager.GetNowSave();
        if (save?.roleTable == null || !save.roleTable.ContainsKey(__0.Id) || save.GameVars == null) return true;
        if (NativeModes.OriginalUploadOwner is string sender && sender != __0.Id) return false;
        try
        {
            if (NativeModes.HoldsRoleForOriginalOperation(__0.Id)) return true;
            foreach (var item in world.StoredMilestones(save, __0.Id))
            {
                // A role already carrying the original receipt may legitimately remove its own blessing.
                if (item.Retired || !__0.SpecialVarMap.TryGetValue(item.Key, out var mark) || mark != item.Stamp)
                    InstallGrant(__0, item);
            }
            return true;
        }
        catch (Exception e) { Diag.For(world.log, "origin.upload-rejected")?.Write(("owner", __0.Id), ("reason", e.GetBaseException())); return false; }
    }

    private IEnumerable<Grant> StoredMilestones(SaveInfo save, string member)
    {
        string run = WalletNative.SaveId(save);
        foreach (var kv in save.GameVars.Where(kv => kv.Key.StartsWith(MilestoneKey, StringComparison.Ordinal)))
        {
            var parsed = JsonConvert.DeserializeObject<Grant>(kv.Value);
            if (parsed?.Owner == member) yield return ReadGrant(kv.Value, kv.Key, run, member);
        }
    }

    private static Grant? PlanMilestone(SaveInfo save, RoleTable role, string provider, OriginMilestone spec)
    {
        if (!role.VarsMap.TryGetValue(spec.Attribute, out var value)) return null;
        bool marked = role.ExtraordinaryBlessings.Contains(spec.Blessing);
        if (value < spec.Minimum && !marked) return null;
        var native = GameConfigManager.Instance?.GetTable(DataType.Bless)?.GetOneById(spec.Blessing);
        if (native == null || native.TryGetValue("OwnScript", out var sideEffect) && !string.IsNullOrWhiteSpace(sideEffect))
            throw new InvalidOperationException("本源祝福缺少原生行或带有未声明的领取脚本　" + spec.Blessing);
        var existing = OriginalBlessings(role, spec.Blessing);
        if (existing.Length > 1) throw new InvalidOperationException("旧角色中有多件同定义祝福，无法确定原件　" + spec.Blessing);
        var grant = new Grant { Save = WalletNative.SaveId(save), Owner = role.Id, Source = provider, Attribute = spec.Attribute,
            Minimum = spec.Minimum, OriginalValue = value, Blessing = spec.Blessing, Retired = marked && existing.Length == 0 };
        grant.Instance = existing.FirstOrDefault()?.InstanceID ?? (grant.Retired ? "" : new Guid(RankHash(grant.Save, grant.Key).Substring(0, 32)).ToString());
        return grant;
    }

    private static void VerifyMilestoneFile(JObject disk, Grant grant, string raw)
    {
        var role = disk["roleTable"]?[grant.Owner];
        var held = role?["blessingConfigs"] as JArray;
        if ((string?)disk["GameVars"]?[grant.Key] != raw || (string?)role?["Id"] != grant.Owner ||
            (string?)role?["SpecialVarMap"]?[grant.Key] != grant.Stamp || role?["ExtraordinaryBlessings"] is not JArray history ||
            !history.Values<string>().Contains(grant.Blessing) || held == null ||
            held.Count(x => (string?)x["Vars"]?["Id"] == grant.Blessing && (string?)x["Vars"]?["InstanceID"] == grant.Instance) != (grant.Retired ? 0 : 1))
            throw new InvalidOperationException("原生存档尚未确认本源标记与祝福原件　" + grant.Blessing);
    }

    private void ReconcileMilestones(ScopeRef scope, SaveInfo save, RoleTable role)
    {
        var held = StoredMilestones(save, role.Id).ToDictionary(x => x.Key, StringComparer.Ordinal);
        foreach (var rule in declarations.Values.Where(x => x.Handlers.Keys.Any(o => o.IsActive)))
        foreach (var spec in rule.Spec.Milestones)
        {
            string key = MilestoneKey + RankHash(role.Id, rule.Provider, spec.Blessing);
            if (held.ContainsKey(key)) continue;
            var grant = PlanMilestone(save, role, rule.Provider, spec);
            if (grant != null) held.Add(key, grant);
        }

        var changed = new List<(Grant Grant, string Json)>();
        foreach (var g in held.Values)
        {
            bool existed = save.GameVars.ContainsKey(g.Key);
            if (existed && !g.Retired && role.SpecialVarMap.TryGetValue(g.Key, out var prior) && prior == g.Stamp &&
                role.ExtraordinaryBlessings.Contains(g.Blessing) && !OriginalBlessings(role, g.Blessing).Any(x => x.InstanceID == g.Instance))
                g.Retired = true;
            string json = JsonConvert.SerializeObject(g);
            if (MatchesGrant(role, g) && verifiedMilestones.TryGetValue((scope,g.Key),out var last) && last == json) continue;
            if (!MatchesGrant(role, g)) InstallGrant(role, g);
            save.GameVars[g.Key] = json;
            changed.Add((g, json));
        }
        if (changed.Count == 0) return;
        NativeAdventureSave.Write(save);
        var disk = WalletNative.ReadAdventure(save).Data;
        foreach (var change in changed)
        {
            VerifyMilestoneFile(disk, change.Grant, change.Json);
            verifiedMilestones[(scope, change.Grant.Key)] = change.Json;
            Diag.For(log, "origin.blessing-confirmed")?.Write(
                ("owner", role.Id), ("blessing", change.Grant.Blessing), ("instance", change.Grant.Instance),
                ("retired", change.Grant.Retired));
        }
        network.ProjectionsChanged();
    }

    private void PollMilestones(bool immediate = false)
    {
        if (!immediate && UnityEngine.Time.realtimeSinceStartup < nextMilestonePoll) return;
        nextMilestonePoll = UnityEngine.Time.realtimeSinceStartup + .5;
        var scopesNow = scopes.OfKind(ScopeKind.Adventure);
        if (scopesNow.Count != 1 || FightManager.Instance?.IsFake == true) return;
        var scope = scopesNow[0];
        var room = network.CurrentMembership;
        if (milestoneRoom.TryGetValue(scope, out var originalRoom) && originalRoom != (room.RoomId,room.Generation))
        { ownMilestones.Remove(scope); milestoneRoom.Remove(scope); }
        try
        {
            if (IsFieldAuthority && Mirror.NetworkServer.active)
            {
                var save = GameSaveManager.GetNowSave();
                if (save?.roleTable == null || save.GameVars == null || string.IsNullOrEmpty(save.CreatedTime)) return;
                foreach (var role in save.roleTable.Values.ToArray())
                {
                    if (role == null || !role.IsStarted || !save.roleTable.TryGetValue(role.Id, out var original) || !ReferenceEquals(original, role)) continue;
                    try
                    {
                        if (!NativeModes.HoldsRoleForOriginalOperation(role.Id)) ReconcileMilestones(scope, save, role);
                    }
                    catch (Exception error) { RankWarn(scope, "本源祝福　" + role.Id + "　" + error.GetBaseException().Message); }
                }
            }
            else if (ownMilestones.TryGetValue(scope, out var items) && RoleTable.Instance is RoleTable local && local.Id == scopes.LocalPlayer.Id &&
                !NativeModes.HoldsRoleForOriginalOperation(local.Id))
                foreach (var item in items.Values)
                    if (local.Id == item.Owner && (!local.SpecialVarMap.TryGetValue(item.Key,out var mark) || mark != item.Stamp || item.Retired) &&
                        !MatchesGrant(local, item)) InstallGrant(local, item);
        }
        catch (Exception e) { RankWarn(scope, "本源祝福　" + e.GetBaseException().Message); }
        ApplyMilestoneOpenings();
    }

    private IReadOnlyDictionary<string, string> PublishMilestones(ScopeRef scope, string member)
    {
        var result = new Dictionary<string, string>();
        if (scope.Kind != ScopeKind.Adventure || !IsFieldAuthority || !scopes.IsLive(scope)) return result;
        var save = GameSaveManager.GetNowSave();
        if (save?.roleTable == null || !save.roleTable.ContainsKey(member)) return result;
        var room = network.CurrentMembership;
        var awards = verifiedMilestones.Where(x => x.Key.Scope.Equals(scope)).Select(x => JsonConvert.DeserializeObject<Grant>(x.Value)!)
            .Where(x => x.Owner == member && x.Save == WalletNative.SaveId(save)).ToArray();
        if (awards.Length > 0) result["own"] = JsonConvert.SerializeObject(new MilestoneView { Room = room.RoomId, Generation = room.Generation,
            Owner = member, Save = WalletNative.SaveId(save), Items = awards });
        return result;
    }

    private void ReceiveMilestones(ScopeRef scope, IReadOnlyDictionary<string, string?> delta)
    {
        var room = network.CurrentMembership;
        if (scope.Kind != ScopeKind.Adventure || !scopes.IsLive(scope) || !room.Connected || room.IsHost || !delta.TryGetValue("own", out var text)) return;
        ownMilestones.Remove(scope);
        if (text == null) return;
        var view = JsonConvert.DeserializeObject<MilestoneView>(text);
        if (view == null || view.Room != room.RoomId || view.Generation != room.Generation || view.Owner != room.LocalMember ||
            !WalletNative.Digest(view.Save) || view.Items == null || view.Items.Any(x => !ValidGrant(x,view.Save,view.Owner))) return;
        milestoneRoom[scope] = (room.RoomId,room.Generation);
        ownMilestones[scope] = view.Items.ToDictionary(x => x.Key, StringComparer.Ordinal);
        PollMilestones(true);
    }

    private void ReleaseMilestones(ScopeRef scope)
    {
        ownMilestones.Remove(scope);
        milestoneRoom.Remove(scope);
        foreach (var key in pendingOpenings.Keys.Where(k => k.Scope.Equals(scope)).ToArray()) pendingOpenings.Remove(key);
        foreach (var key in verifiedMilestones.Keys.Where(k => k.Scope.Equals(scope)).ToArray()) verifiedMilestones.Remove(key);
        RemoveTemporarySeals(scope);
    }

    private void CloseMilestones()
    {
        milestoneProjection?.Dispose();
        milestoneHooks?.UnpatchAll(MilestonePatch);
        foreach (var key in issuedSeals.Keys.ToArray()) RemoveTemporarySeals(key);
        ownMilestones.Clear();
        milestoneRoom.Clear();
        verifiedMilestones.Clear();
    }
}
