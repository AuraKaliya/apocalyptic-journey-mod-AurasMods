using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Data.Save;
using AuraGameData.Shared.GameApi;
using AuraRole.Shared;
using AuraShared.Core;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.GameApi;
using AuraToolsExp.Dll.Infrastructure;
using Mirror;
using UnityEngine;
using Witch;
using Witch.Core;
using Witch.Mod;
using Witch.UI;
using Witch.UI.Window;
using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;

namespace AuraToolsExp.Dll.Features.RandomRole;

internal static class AuraToolsRandomRoleRuntime
{
    private static RandomRoleSelection selection = new();
    private static RandomRoleSelection partnerSelection = new();
    private static readonly Dictionary<string, RandomRoleChoiceCommand> members = new(StringComparer.Ordinal);
    private static readonly HashSet<string> capablePeers = new(StringComparer.Ordinal);
    private static readonly HashSet<string> incompatibleSelections = new(StringComparer.Ordinal);
    private static readonly AuraToolsProtocolContract Protocol = new("gameplay.random-role", 2, 2,
        new[] { "independent-role-partner-selection.v2", "host-start-barrier.v2" });
    private static string announcedMembership = "";
    private static GameEntryUI? entry;
    private static RandomRolePreparationView? view;
    private static RandomPartnerPreparationView? partnerView;
    private static RandomRoleStartBarrier? barrier;
    private static RandomRoleStartDriver? driver;
    private static string session = "", clientAttempt = "", abortedAttempt = "";
    private static long revision;
    private static bool initialized, applyingRole, continuing, nativeStarted;
    internal static bool Pending => selection.Pending;
    internal static int DrawCount => selection.DrawCount;
    internal static string ResolvedRoleId => selection.RoleId;
    internal static bool PartnerPending => partnerSelection.Pending;
    internal static int PartnerDrawCount => partnerSelection.DrawCount;
    internal static string ResolvedPartnerId => partnerSelection.RoleId;
    private static bool AnySelected => selection.Selected || partnerSelection.Selected;
    private static string CommitToken => AnySelected ? selection.Token + "|" + partnerSelection.Token : "";
    internal static bool Starting => barrier != null || clientAttempt.Length != 0;
    internal static bool Enabled => AuraToolsConfigService.RandomRole.Enabled;
    private static string LocalId => PlayerManager.Instance?.PlayerId ?? "";
    private static string CurrentSave
    {
        get
        {
            var save = GameSaveManager.GetNowSave();
            return save == null ? "" : save.Name + "|" + save.CreatedTime + "|" + save.Seed;
        }
    }

    internal static void Initialize(ModConfig config)
    {
        if (initialized) return;
        RandomRoleNativeApi.Install();
        // The host start coordinator remains available when its local option is off:
        // remote players own their own random selection, just like native role choice.
        AuraToolsHookRegistry.AfterRouted(config, "GameEntryUI.Init", c => Attach(c.Target as GameEntryUI), "RandomRole");
        AuraToolsHookRegistry.AfterRouted(config, "GameEntryUI.ShowCareer", c => Attach(c.Target as GameEntryUI), "RandomRole");
        // Init/Start may run before RpcNewGameInit supplies the local RoleTable.
        // Opening the native selector is the guaranteed role-ready boundary, including guest entry.
        AuraToolsHookRegistry.AfterRouted(config, "GameEntryUI.OpenWindow", c => Attach(c.Target as GameEntryUI), "RandomRole");
        // Restore hidden native controls before the new concrete choice updates their contents/visibility.
        AuraToolsHookRegistry.BeforeRouted(config, "GameEntryUI.ShowDetail", OnNativeChoice, "RandomRole");
        AuraToolsHookRegistry.AfterRouted(config, "GameEntryUI.DataUpdate", _ => RefreshView(), "RandomRole");
        AuraToolsHookRegistry.AfterRouted(config, "GameEntryUI.UpdateLobby", _ => { AnnounceCapabilities(); RefreshView(); }, "RandomRole");
        AuraToolsHookRegistry.AfterRouted(config, "AnimatorRole.Init", _ => RefreshView(), "RandomRole");
        AuraToolsHookRegistry.AfterRouted(config, "AnimatorRole.InitSprite", _ => RefreshView(), "RandomRole");
        AuraToolsHookRegistry.BeforeRouted(config, "GameApp.ReturnToMenu", _ => Reset(), "RandomRole");
        AuraToolsHookRegistry.AfterRouted(config, "GameEntryUI.NormalGame", _ => CloseView(), "RandomRole");
        initialized = true;
    }

    private static void EnsureSession()
    {
        var key = CurrentSave;
        if (key == session) return;
        Reset();
        session = key;
    }

    private static void Attach(GameEntryUI? value)
    {
        EnsureSession();
        if (value == null) return;
        if (entry != value) { CloseView(); entry = value; }
        AnnounceCapabilities();
        if (Enabled && RoleTable.Instance != null && !RoleTable.Instance.IsStarted)
        {
            view ??= new RandomRolePreparationView(value);
            partnerView ??= new RandomPartnerPreparationView(value);
        }
        view?.Attach();
        partnerView?.Attach();
        RefreshView();
    }

    internal static void ApplyModuleActivation(bool enabled)
    {
        if (!initialized) return;
        if (!enabled)
        {
            var restorePreview = selection.Pending;
            if (AnySelected) { selection.SelectConcrete(); partnerSelection.SelectConcrete(); PublishChoice(); }
            CloseView();
            if (restorePreview && entry != null)
            {
                var item = entry.showCareers.FirstOrDefault(role => role != null
                    && role.dataConfig == RoleTable.Instance?.Career) ?? entry.showCareers.FirstOrDefault();
                if (item != null) entry.ShowDetail(item, "职业选择", false);
            }
            if (barrier != null) AbortStart();
        }
        else Attach(UIManager.Instance?.GetUI<GameEntryUI>("GameEntryUI"));
    }

    internal static void SelectRandom()
        => SelectRandom(false);

    internal static void SelectRandomPartner()
        => SelectRandom(true);

    private static void SelectRandom(bool partner)
    {
        EnsureSession();
        if (!Enabled || Starting || RoleTable.Instance == null || RoleTable.Instance.IsStarted) return;
        if (!CheckPeerCompatibility()) return;
        if ((partner ? PartnerCandidates() : Candidates()).Count == 0) { ShowFailure(); return; }
        // A deliberate click is the only operation that replaces a resolved draw.
        (partner ? partnerSelection : selection).SelectRandom();
        PublishChoice();
        RefreshView();
    }

    private static void OnNativeChoice(ModHookContext context)
    {
        if (applyingRole || context.Arguments == null
            || context.Arguments.Length < 2
            || (context.Arguments.Length > 2 && context.Arguments[2] is bool apply && !apply)) return;
        var target = context.Arguments[1] as string == "职业选择" ? selection
            : context.Arguments[1] as string == "战备" ? partnerSelection : null;
        if (target == null || !target.Selected) return;
        target.SelectConcrete();
        PublishChoice();
        RefreshView();
    }

    private static IReadOnlyList<string> Candidates()
    {
        var catalog = AuraRoleRegistryRuntime.GetEffectiveSnapshot();
        if (!catalog.NativeReady || entry == null) return Array.Empty<string>();
        return RandomRoleSelection.BuildPool(
            entry.showCareers.Where(item => item != null && item.dataConfig != null).Select(item => item.dataConfig.data["Id"]),
            catalog.Entries.Select(role => role.RoleId), id => !Singleton<GameRuntimeData>.Instance.IsLocked(id));
    }

    private static IReadOnlyList<string> PartnerCandidates()
    {
        if (entry == null || !AuraGameDataHostApi.IsNativeCatalogReady) return Array.Empty<string>();
        var enabled = AuraGameDataHostApi.Query(DataType.Partner, includeAllCandidates: true).Items
            .Where(item => item.Enabled && !item.Retired).Select(item => item.Id);
        return RandomRoleSelection.BuildPool(
            entry.showPartners.Where(item => item != null && item.dataConfig != null).Select(item => item.dataConfig.data["Id"]),
            enabled, id => !Singleton<GameRuntimeData>.Instance.IsLocked(id));
    }

    // Cryptographic rejection sampling is independent of every game RNG stream.
    private static int NextIndex(int count)
    {
        using var random = RandomNumberGenerator.Create();
        var bytes = new byte[4];
        var limit = uint.MaxValue - uint.MaxValue % (uint)count;
        uint sample;
        do { random.GetBytes(bytes); sample = BitConverter.ToUInt32(bytes, 0); } while (sample >= limit);
        return (int)(sample % (uint)count);
    }

    public static bool ReadyPrefix(GameEntryUI __instance, bool ready)
    {
        if (!ready || !AnySelected || nativeStarted) return true;
        if ((!selection.Selected || Candidates().Count > 0)
            && (!partnerSelection.Selected || PartnerCandidates().Count > 0) && CheckPeerCompatibility()) return true;
        __instance.transform.Find("ForeBack/Button")?.GetComponent<SwitchButton>()?.SetOffImmediate();
        ShowFailure();
        return false;
    }

    public static bool StartPrefix(GameEntryUI __instance)
    {
        if (continuing) return true;
        try
        {
            EnsureSession();
            if (!RandomRoleNativeApi.CanStart(__instance)) return true;
            if (nativeStarted || barrier != null) return false;
            entry = __instance;
            var live = new HashSet<string>(GameServer.Instance.LobbyInfo.AddedPlayers.Select(player => player.Id), StringComparer.Ordinal);
            if (incompatibleSelections.Any(live.Contains))
            {
                RandomRoleNativeApi.AllowRetry(__instance);
                ShowPeerFailure();
                return false;
            }
            if (AnySelected && !CheckPeerCompatibility()) return false;
            var participants = members.Where(pair => live.Contains(pair.Key) && pair.Value.CommitToken.Length != 0)
                .ToDictionary(pair => pair.Key, pair => pair.Value.CommitToken, StringComparer.Ordinal);
            if (AnySelected && RoleTable.Instance != null && !RoleTable.Instance.IsStarted)
                participants[LocalId] = CommitToken;
            if (participants.Count == 0) return true;
            barrier = new RandomRoleStartBarrier(participants);
            var request = new RandomRoleStartCommand { SaveKey = session, StartToken = barrier.Token, Participants = participants };
            if (!AuraToolsRpcTransport.Send(PlayerManager.Instance, request, "RandomRole.Start"))
            {
                AbortStart();
                return false;
            }
            var root = new GameObject("AuraTools.RandomRole.Start");
            driver = root.AddComponent<RandomRoleStartDriver>();
            driver.StartCoroutine(WaitForResults(barrier));
            AuraToolsLog.Info("[RandomRole] host start requested; token=" + barrier.Token + ", players=" + participants.Count);
            return false;
        }
        catch (Exception error)
        {
            AuraToolsLog.Error("[RandomRole] start preflight failed", error);
            if (barrier != null) AbortStart();
            else { RandomRoleNativeApi.AllowRetry(__instance); ShowFailure(); }
            return false;
        }
    }

    private static IEnumerator WaitForResults(RandomRoleStartBarrier attempt)
    {
        var deadline = Time.realtimeSinceStartup + 12f;
        while (barrier == attempt && !attempt.Failed && !attempt.Complete && Time.realtimeSinceStartup < deadline)
        {
            if (entry == null || !RandomRoleNativeApi.CanStart(entry)) break;
            yield return null;
        }
        if (barrier != attempt) yield break;
        if (!attempt.Complete || entry == null || !RandomRoleNativeApi.CanStart(entry)) { AbortStart(); yield break; }
        barrier = null;
        nativeStarted = true;
        continuing = true;
        try { entry.StartGame(); }
        catch (Exception error)
        {
            AuraToolsLog.Error("[RandomRole] native start failed; keeping resolved careers for retry", error);
            AbortStart(attempt);
        }
        finally { continuing = false; DestroyDriver(); }
    }

    internal static bool IsCurrentStart(RandomRoleStartCommand command) => command.Protocol == 2
        && command.SaveKey == CurrentSave && (command.Cancelled
            ? command.StartToken == abortedAttempt && abortedAttempt.Length > 0
            : barrier != null && command.StartToken == barrier.Token)
        && command.Participants != null && command.Participants.Count <= 4;

    internal static void ReceiveStart(RandomRoleStartCommand command)
    {
        EnsureSession();
        if (command.Protocol != 2 || command.SaveKey != session) return;
        if (command.Cancelled)
        {
            if (clientAttempt == command.StartToken) clientAttempt = "";
            return;
        }
        if (!command.Participants.TryGetValue(LocalId, out var token) || token != CommitToken
            || !AnySelected || RoleTable.Instance == null || RoleTable.Instance.IsStarted) return;
        clientAttempt = command.StartToken;
        var succeeded = false;
        try
        {
            succeeded = Resolve(selection, Candidates(), "role") && Resolve(partnerSelection, PartnerCandidates(), "partner");
            if (succeeded)
            {
                applyingRole = true;
                view?.SetPending(false);
                partnerView?.SetPending(false);
                if (selection.Selected)
                {
                    var item = entry!.showCareers.First(role => role != null && role.dataConfig?.data["Id"] == selection.RoleId);
                    entry.ShowDetail(item, "职业选择", true);
                    GameEntryUI.career = item.dataConfig;
                    RoleTable.Instance.Career = item.dataConfig;
                }
                if (partnerSelection.Selected)
                {
                    var item = entry!.showPartners.First(partner => partner != null && partner.dataConfig?.data["Id"] == partnerSelection.RoleId);
                    if (!item.dataConfig.data.TryGetValue("Bless", out var bless)
                        || !AuraGameDataHostApi.TryGet(DataType.Bless, bless, out _))
                        throw new InvalidOperationException("Selected companion has no available Bless: " + partnerSelection.RoleId);
                    entry.ShowDetail(item, "战备", true);
                    GameEntryUI.partner = item.dataConfig;
                    // NormalGame/CheckCareer owns applying the selected Bless exactly once.
                }
            }
        }
        catch (Exception error) { succeeded = false; AuraToolsLog.Error("[RandomRole] role resolution failed", error); }
        finally { applyingRole = false; }
        PublishChoice(command.StartToken, succeeded);
        RefreshView();
        if (!succeeded) ShowFailure();
    }

    private static bool Resolve(RandomRoleSelection choice, IReadOnlyList<string> candidates, string kind)
    {
        if (!choice.Selected) return true;
        AuraToolsLog.Info("[RandomRole] resolve; kind=" + kind + ", mode=" + (choice.RoleId.Length != 0 ? "reuse" : "draw")
            + ", selection=" + choice.Token + ", candidates=" + candidates.Count
            + ", pool=" + string.Join("|", candidates.OrderBy(id => id, StringComparer.Ordinal)));
        if (!choice.Resolve(candidates, NextIndex)) return false;
        AuraToolsLog.Info("[RandomRole] revealed; kind=" + kind + ", player=" + LocalId + ", result=" + choice.RoleId
            + ", selection=" + choice.Token + ", draws=" + choice.DrawCount);
        return true;
    }

    private static void PublishChoice(string attempt = "", bool succeeded = true)
    {
        if (LocalId.Length == 0 || session.Length == 0) return;
        var command = new RandomRoleChoiceCommand
        {
            SaveKey = session, PlayerId = LocalId, Revision = ++revision, SelectionToken = selection.Token,
            RoleId = selection.RoleId, PartnerSelectionToken = partnerSelection.Token, PartnerId = partnerSelection.RoleId,
            StartToken = attempt, Succeeded = succeeded
        };
        AuraToolsRpcTransport.Send(PlayerManager.Instance, command, "RandomRole.Choice");
    }

    internal static bool AcceptChoice(RandomRoleChoiceCommand command, AuraToolsRpcSender sender)
    {
        EnsureSession();
        if (!NetworkServer.active || !sender.IsAvailable || !sender.IsLobbyMember || command.SaveKey != session) return false;
        // Rejection must not turn an older peer's explicit question choice into a concrete default.
        // Remember only the blocked intent; no legacy draw or commit path is retained.
        if (!command.CapabilityOnly && command.Protocol != 2)
        {
            if (!string.IsNullOrEmpty(command.SelectionToken) || !string.IsNullOrEmpty(command.PartnerSelectionToken))
                incompatibleSelections.Add(sender.PlayerId);
            else incompatibleSelections.Remove(sender.PlayerId);
            return false;
        }
        if (command.CapabilityOnly)
        {
            if (!NetworkServer.active || !sender.IsAvailable || !sender.IsLobbyMember || command.SaveKey != session
                || command.RequiredCapabilities == null || command.RequiredCapabilities.Count > 8
                || !Protocol.Negotiate(command.Protocol, command.MinimumProtocol, command.RequiredCapabilities).Compatible
                || Protocol.SupportedCapabilities.Any(capability => !command.RequiredCapabilities.Contains(capability))) return false;
            command.PlayerId = sender.PlayerId;
            return true;
        }
        if (!NetworkServer.active || !sender.IsAvailable || !sender.IsLobbyMember || command.Protocol != 2
            || command.SaveKey != session || command.SelectionToken.Length > 64 || command.RoleId.Length > 256
            || command.PartnerSelectionToken.Length > 64 || command.PartnerId.Length > 256
            || command.Revision < 1 || (members.TryGetValue(sender.PlayerId, out var prior) && command.Revision <= prior.Revision)) return false;
        if (command.StartToken.Length != 0)
        {
            if (barrier == null || !barrier.Accept(command.StartToken, sender.PlayerId, command.CommitToken,
                command.Succeeded && ValidResult(command.SelectionToken, command.RoleId, DataType.Career)
                && ValidResult(command.PartnerSelectionToken, command.PartnerId, DataType.Partner))) return false;
        }
        else if (barrier != null && (!barrier.Participants.TryGetValue(sender.PlayerId, out var token)
            || token != command.CommitToken)) { AbortStart(); }
        command.PlayerId = sender.PlayerId;
        incompatibleSelections.Remove(sender.PlayerId);
        members[sender.PlayerId] = command;
        return true;
    }

    internal static void ReceiveChoice(RandomRoleChoiceCommand command)
    {
        EnsureSession();
        if (command.Protocol != 2 || command.SaveKey != session || command.PlayerId.Length == 0) return;
        if (command.CapabilityOnly)
        {
            if (capablePeers.Add(command.PlayerId)) AnnounceCapabilities(force: true);
            return;
        }
        if (!members.TryGetValue(command.PlayerId, out var prior) || command.Revision >= prior.Revision)
            members[command.PlayerId] = command;
        RefreshView();
    }

    private static bool ValidResult(string token, string id, DataType type) => token.Length == 0 ? id.Length == 0
        : id.Length > 0 && AuraGameDataHostApi.TryGet(type, id, out _);

    private static void RefreshView()
    {
        partnerView?.SetPending(partnerSelection.Pending);
        if (view == null) return;
        view.SetPending(selection.Pending);
        var hidden = new HashSet<string>(members.Where(pair => pair.Value.SelectionToken.Length != 0 && pair.Value.RoleId.Length == 0)
            .Select(pair => pair.Key), StringComparer.Ordinal);
        if (selection.Pending) hidden.Add(LocalId); else hidden.Remove(LocalId);
        view.MaskLobby(hidden);
    }

    private static void AbortStart(RandomRoleStartBarrier? failedAttempt = null)
    {
        var attempt = failedAttempt ?? barrier;
        abortedAttempt = attempt?.Token ?? "";
        if (attempt != null)
            AuraToolsRpcTransport.Send(PlayerManager.Instance, new RandomRoleStartCommand
            { SaveKey = session, StartToken = attempt.Token, Cancelled = true }, "RandomRole.Cancel");
        barrier = null;
        nativeStarted = false;
        clientAttempt = "";
        if (entry != null) RandomRoleNativeApi.AllowRetry(entry);
        DestroyDriver();
        ShowFailure();
    }
    private static void ShowFailure() => UIManager.Instance?.ShowModalWindow(
        TextCatalog.Text("天选模式"), TextCatalog.Text("天选模式未能完成，请检查可选角色、使魔或等待玩家重新准备后重试。已抽出的结果会保留。"));
    private static bool CheckPeerCompatibility()
    {
        AnnounceCapabilities();
        var peers = GameServer.Instance?.LobbyInfo?.AddedPlayers ?? PlayerManager.Instance?.LobbyInfos?.AddedPlayers;
        var compatible = AuraToolsRpcTransport.IsLobbyCompatible(out _) && (peers == null || peers.Count <= 1
            || peers.All(peer => peer.Id == LocalId || capablePeers.Contains(peer.Id)));
        if (compatible) return true;
        ShowPeerFailure();
        return false;
    }

    private static void ShowPeerFailure() => UIManager.Instance?.ShowModalWindow(TextCatalog.Text("天选模式"),
        TextCatalog.Text("联机天选模式需要所有玩家启用支持角色与使魔随机选择的 AuraToolsExp，并完成房间能力确认。"));

    private static void AnnounceCapabilities(bool force = false)
    {
        if (session.Length == 0 || LocalId.Length == 0 || session != CurrentSave) return;
        var peers = GameServer.Instance?.LobbyInfo?.AddedPlayers ?? PlayerManager.Instance?.LobbyInfos?.AddedPlayers;
        if (peers == null || peers.Count == 0) return;
        var live = peers.Select(peer => peer.Id).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        capablePeers.RemoveWhere(id => !live.Contains(id));
        incompatibleSelections.RemoveWhere(id => !live.Contains(id));
        var membership = string.Join("|", live);
        if (!force && membership == announcedMembership) return;
        if (AuraToolsRpcTransport.Send(PlayerManager.Instance, new RandomRoleChoiceCommand
            { CapabilityOnly = true, SaveKey = session, PlayerId = LocalId,
                RequiredCapabilities = Protocol.SupportedCapabilities.ToList() }, "ChosenMode.Capabilities"))
            announcedMembership = membership;
    }
    private static void DestroyDriver()
    {
        if (driver != null) UnityEngine.Object.Destroy(driver.gameObject);
        driver = null;
    }
    private static void CloseView() { view?.Dispose(); view = null; partnerView?.Dispose(); partnerView = null; }
    private static void Reset()
    {
        CloseView(); DestroyDriver();
        entry = null; barrier = null; selection = new RandomRoleSelection(); partnerSelection = new RandomRoleSelection(); members.Clear();
        session = ""; clientAttempt = ""; abortedAttempt = ""; nativeStarted = false; continuing = false;
        capablePeers.Clear(); announcedMembership = "";
        incompatibleSelections.Clear();
    }
}

internal sealed class RandomRoleStartDriver : MonoBehaviour { }
