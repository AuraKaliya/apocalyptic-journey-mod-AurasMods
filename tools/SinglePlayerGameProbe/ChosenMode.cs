using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using Witch.UI;
using Witch.UI.Window;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.RandomRole;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private static readonly List<(string partner, string[] blessings)> chosenNativeCommits = new();
    private static void ObserveNativeCompanionCommit() => chosenNativeCommits.Add((GameEntryUI.partner.data["Id"],
        RoleTable.Instance.blessingConfigs.Select(item => item.data["Id"]).ToArray()));

    private IEnumerator ChosenMode()
    {
        var network = Kind.EndsWith("network", StringComparison.Ordinal);
        var guest = Argument("-aura-peer") == "client";
        var mixed = Kind.Contains("mixed");
        var randomRole = Kind.Contains("both") || (mixed && !guest);
        var randomPartner = !mixed || guest;
        var exchange = Argument("-aura-peer-root");
        if (exchange.Length == 0) exchange = Output;
        void Signal(string name, object value) => File.WriteAllText(Path.Combine(exchange, name + ".json"), JsonConvert.SerializeObject(value));
        bool Has(string name) => File.Exists(Path.Combine(exchange, name + ".json"));
        var runtime = Tools("RandomRole.AuraToolsRandomRoleRuntime");
        int RoleDraws() => (int)Read(runtime, "DrawCount")!;
        int PartnerDraws() => (int)Read(runtime, "PartnerDrawCount")!;
        bool Starting() => (bool)Read(runtime, "Starting")!;
        string RoleResult() => (string)Read(runtime, "ResolvedRoleId")!;
        string PartnerResult() => (string)Read(runtime, "ResolvedPartnerId")!;
        yield return PrepareChoiceLobby(network, guest, exchange);
        chosenNativeCommits.Clear();
        var commitObserver = new Harmony("AuraAcceptance.ChosenMode.ObserveCommit");
        // Observe the native body before MOD after-hooks legitimately replace technical placeholder blessings.
        var nativeCommit = typeof(GameEntryUI).GetMethods(All).Single(method => method.Name.EndsWith("CheckCareer", StringComparison.Ordinal)
            && method.Name != "CheckCareer");
        commitObserver.Patch(nativeCommit, postfix: new HarmonyMethod(typeof(Probe), nameof(ObserveNativeCompanionCommit)));
        var entry = UIManager.Instance.GetUI<GameEntryUI>("GameEntryUI");
        entry.OpenChoice();
        yield return new WaitForSecondsRealtime(.4f);
        Check(AuraToolsExp.Dll.Modules.AuraToolModuleHost.Catalog.VisibleModules
                .Single(module => module.Descriptor.ModuleId == "gameplay.random-role").Descriptor.DisplayName == "天选模式",
            "chosen mode renames the existing module without changing its persisted identity");
        if (mixed)
        {
            if (guest)
            {
                AuraToolsExp.Dll.Infrastructure.AuraToolsRpcTransport.Send(PlayerManager.Instance,
                    new RandomRoleChoiceCommand { Protocol = 1, SaveKey = (string)Read(runtime, "session")!,
                        SelectionToken = Guid.NewGuid().ToString("N"), Revision = 1 }, "Acceptance.LegacyIntent");
                entry.CloseWindow(); yield return new WaitForSecondsRealtime(.3f);
                entry.ChangeReady(true);
                Signal("legacy-intent", new { sent = true });
                yield return Until(() => Has("legacy-blocked"), "host rejects unsupported random intent", 30);
                Call(runtime, "PublishChoice", "", true);
                entry.ChangeReady(false);
                Signal("legacy-cleared", new { sent = true });
            }
            else
            {
                yield return Until(() => Has("legacy-intent") && entry.waitCount == 2
                    && ((HashSet<string>)Read(runtime, "incompatibleSelections")!).Count == 1,
                    "host receives unsupported random intent", 30);
                entry.CloseWindow(); yield return new WaitForSecondsRealtime(.3f);
                entry.ChangeReady(true);
                yield return new WaitForSecondsRealtime(.4f);
                Check(!RoleTable.Instance.IsStarted && !Starting() && chosenNativeCommits.Count == 0,
                    "unsupported random intent blocks native start instead of silently choosing a default");
                foreach (var modal in UnityEngine.Object.FindObjectsByType<Michsky.MUIP.ModalWindowManager>(FindObjectsSortMode.None))
                    modal.confirmButton?.GetComponent<Michsky.MUIP.ButtonManager>()?.onClick.Invoke();
                Signal("legacy-blocked", new { blocked = true });
                yield return Until(() => Has("legacy-cleared")
                    && ((HashSet<string>)Read(runtime, "incompatibleSelections")!).Count == 0,
                    "ordinary selection clears incompatible intent", 30);
            }
            entry.OpenChoice(); yield return new WaitForSecondsRealtime(.4f);
        }
        GameObject Tile(bool partner) => entry.transform.Find("Window Manager/Windows/" +
            (partner ? "战备" : "职业选择") + "/Content/Middle/View/Content/AuraTools.Random" + (partner ? "Partner" : "Role"))?.gameObject!;
        void Choose(bool partner) => ExecuteEvents.Execute<IPointerClickHandler>(Tile(partner),
            new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
        var windows = entry.transform.Find("Window Manager").GetComponent<Michsky.MUIP.WindowManager>();
        Check(Tile(false) != null && Tile(true) != null, "chosen mode attaches both choices on natural entry");
        var pool = ((IReadOnlyList<string>)Call(runtime, "PartnerCandidates")!).ToArray();
        var expected = Singleton<GameConfigManager>.Instance.GetTable(DataType.Partner).Getlines()
            .Where(row => !Singleton<GameRuntimeData>.Instance.IsLocked(row["Id"]))
            .Select(row => row["Id"]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var enabled = AuraGameData.Shared.GameApi.AuraGameDataHostApi.Query(DataType.Partner, includeAllCandidates: true).Items
            .Where(item => item.Enabled && !item.Retired).Select(item => item.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        expected.IntersectWith(enabled);
        Check(pool.Length > 1 && pool.Length == expected.Count && expected.SetEquals(pool),
            "partner pool contains every enabled unlocked selectable companion exactly once");
        var originalRole = RoleTable.Instance.Career.data["Id"];
        var originalPartner = GameEntryUI.partner.data["Id"];
        var origins = new[] { (Read(entry, "MainVar") as Transform)?.name, (Read(entry, "SecondVar") as Transform)?.name };
        var baselineBlessings = RoleTable.Instance.blessingConfigs.Select(item => item.data["Id"]).ToHashSet();
        var partnerBlesses = entry.showPartners.Select(item => item.dataConfig.data["Bless"]).ToHashSet();
        if (!network)
        {
            Choose(false);
            windows.OpenWindowByIndex(1); yield return new WaitForSecondsRealtime(.4f);
            Choose(true);
            Check((bool)Read(runtime, "Pending")! && (bool)Read(runtime, "PartnerPending")!,
                "both random choices can be selected independently");
            AuraToolsConfigService.RandomRole.Enabled = false; AuraToolsConfigService.SaveRandomRole();
            yield return null;
            Check(Tile(false) == null && Tile(true) == null && !(bool)Read(runtime, "Pending")!
                && !(bool)Read(runtime, "PartnerPending")!, "one switch disables and clears both random choices");
            AuraToolsConfigService.RandomRole.Enabled = true; AuraToolsConfigService.SaveRandomRole();
            yield return null;
        }
        windows.OpenWindowByIndex(0);
        yield return new WaitForSecondsRealtime(.4f);
        if (randomRole) Choose(false);
        windows.OpenWindowByIndex(1);
        yield return new WaitForSecondsRealtime(.4f);
        Check(entry.partnerChoiceParent.gameObject.activeInHierarchy, "native companion tab opens through its window controller");
        var originRects = new[] { "Main", "Second" }.Select(name =>
            (RectTransform)entry.partnerChoiceParent.Find("Content/Top/SkillList/" + name)).ToArray();
        var originPositions = originRects.Select(rect => rect.position).ToArray();
        if (randomPartner) Choose(true);
        Check(RoleDraws() == 0 && PartnerDraws() == 0 && GameEntryUI.partner.data["Id"] == originalPartner
            && RoleTable.Instance.Career.data["Id"] == originalRole, "chosen mode keeps concrete selections unchanged before start");
        if (randomPartner)
        {
            details["partnerView"] = new { pending = Read(runtime, "PartnerPending"), panel = entry.partnerChoiceParent.name,
                children = entry.partnerChoiceParent.Cast<Transform>().Select(child => child.name).ToArray(),
                actualPanel = entry.transform.Find("Window Manager/Windows/战备").Cast<Transform>().Select(child => child.name).ToArray(),
                originsActive = entry.partnerChoiceParent.Find("Content/Top/SkillList").gameObject.activeSelf };
            yield return Screenshot("partner-question-before-start");
            Check(originRects.Select((rect, index) => Vector3.Distance(rect.position, originPositions[index])).All(distance => distance < .1f),
                "partner question preserves native origin-control positions");
            Check(entry.partnerChoiceParent.Find("AuraTools.RandomPartner.Portrait") != null
                && entry.partnerChoiceParent.Find("Content/Top/SkillList").gameObject.activeSelf,
                "partner question shows its own silhouette and preserves origin controls");
        }
        Check(origins.SequenceEqual(new[] { (Read(entry, "MainVar") as Transform)?.name, (Read(entry, "SecondVar") as Transform)?.name }),
            "random companion does not change selected origins");
        entry.CloseWindow();
        yield return new WaitForSecondsRealtime(.5f);
        if (guest) { entry.ChangeReady(true); Signal("chosen-ready", new { ready = true }); }
        if (!guest && network) yield return Until(() => Has("chosen-ready") && entry.waitCount == 2, "chosen guest ready", 60);
        if (!guest) { PlayerManager.Instance.RpcSyncRoleTables(); PlayerManager.Instance.RpcSyncRoleTables(); }
        yield return new WaitForSecondsRealtime(.6f);
        Check(RoleDraws() == 0 && PartnerDraws() == 0, "chosen mode ready and duplicate synchronization do not draw");
        var faults = new Harmony("AuraAcceptance.ChosenMode.DropAck");
        if (!guest) faults.Patch(AccessTools.Method(typeof(RandomRoleChoiceCommand), nameof(RandomRoleChoiceCommand.CmdExecute)),
            prefix: new HarmonyMethod(typeof(Probe), nameof(KeepRandomRoleAcknowledgement)));
        dropRandomRoleAcknowledgements = true;
        string firstRole = "", firstPartner = "";
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (attempt == 1)
            {
                if (randomPartner)
                {
                    entry.OpenChoice(); windows.OpenWindowByIndex(1);
                    yield return new WaitForSecondsRealtime(.4f);
                    Choose(true);
                    Check(PartnerResult().Length == 0 && RoleResult() == firstRole,
                        "reselecting only the partner preserves the committed role");
                    entry.CloseWindow(); yield return new WaitForSecondsRealtime(.4f);
                }
                if (guest) Signal("chosen-rearmed", new { ready = true });
                else if (network) yield return Until(() => Has("chosen-rearmed"), "guest independently rearms partner", 35);
                yield return new WaitForSecondsRealtime(.5f);
            }
            if (!guest) { entry.ChangeReady(true); entry.StartGame(); }
            var expectedPartnerDraws = randomPartner ? attempt + 1 : 0;
            yield return Until(() => RoleDraws() == (randomRole ? 1 : 0) && PartnerDraws() == expectedPartnerDraws
                && Starting(), "host reveals chosen results", 35);
            if (attempt == 0) { firstRole = RoleResult(); firstPartner = PartnerResult(); }
            Check(!RoleTable.Instance.IsStarted && (!randomPartner || GameEntryUI.partner.data["Id"] == PartnerResult()),
                "chosen results reveal before native adventure initialization");
            yield return Until(() => !Starting(), "chosen failed start releases retry", 35);
            Check(RoleResult() == firstRole && RoleDraws() == (randomRole ? 1 : 0)
                && PartnerDraws() == expectedPartnerDraws && chosenNativeCommits.Count == 0,
                "chosen start failure retains independent results");
            foreach (var modal in UnityEngine.Object.FindObjectsByType<Michsky.MUIP.ModalWindowManager>(FindObjectsSortMode.None))
                modal.confirmButton?.GetComponent<Michsky.MUIP.ButtonManager>()?.onClick.Invoke();
            if (guest) Signal("chosen-failed-" + attempt, new { ready = true });
            else if (network) yield return Until(() => Has("chosen-failed-" + attempt), "guest retains chosen results", 35);
        }
        var committedPartner = randomPartner ? PartnerResult() : originalPartner;
        var committedRole = randomRole ? RoleResult() : originalRole;
        if (guest) Signal("chosen-retry-ready", new { ready = true });
        else
        {
            if (network) yield return Until(() => Has("chosen-retry-ready"), "chosen final retry ready", 35);
            dropRandomRoleAcknowledgements = false; faults.UnpatchAll(faults.Id);
            entry.ChangeReady(true);
        }
        yield return Until(() => RoleTable.Instance.IsStarted && UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") != null,
            "chosen native adventure starts", 60);
        var selected = Singleton<GameConfigManager>.Instance.GetTable(DataType.Partner).Getlines()
            .Single(row => row["Id"] == committedPartner);
        var selectedBless = selected["Bless"];
        yield return Until(() =>
        {
            details["companionCommit"] = new { committedPartner, selectedBless, currentPartner = GameEntryUI.partner?.data["Id"],
                blessings = RoleTable.Instance.blessingConfigs.Select(item => item.data["Id"]).ToArray(),
                activeFamiliar = Terrias.Dll.GameApi.FamiliarGrowthApi.Active()?.FullSpeciesId,
                preparationOpen = UIManager.Instance.GetUI<GameEntryUI>("GameEntryUI") != null };
            return UIManager.Instance.GetUI<GameEntryUI>("GameEntryUI") == null;
        }, "native preparation commit completes", 30);
        Check(RoleTable.Instance.Career.data["Id"] == committedRole && RoleDraws() == (randomRole ? 1 : 0)
            && PartnerDraws() == (randomPartner ? 2 : 0), "chosen final retry preserves both committed results");
        Check(chosenNativeCommits.Count == 1 && chosenNativeCommits[0].partner == committedPartner
            && chosenNativeCommits[0].blessings.Count(id => id == selectedBless) == 1,
            "native initialization applies exactly one selected companion blessing");
        var technical = Terrias.Dll.Infrastructure.TerriasIds.IsTechnicalBlessingId(selectedBless);
        var expectedBlessCount = technical ? 0 : 1;
        Check(RoleTable.Instance.blessingConfigs.Count(item => item.data["Id"] == selectedBless) == expectedBlessCount
            && Terrias.Dll.GameApi.PartnerApi.CurrentPartnerId() == committedPartner
            && Terrias.Dll.GameApi.FamiliarGrowthApi.Active()?.FullSpeciesId == committedPartner,
            "content owner retains the chosen familiar and cleans only its technical placeholder");
        commitObserver.UnpatchAll(commitObserver.Id);
        Check(!RoleTable.Instance.blessingConfigs.Any(item => partnerBlesses.Contains(item.data["Id"])
            && item.data["Id"] != selectedBless && !baselineBlessings.Contains(item.data["Id"])),
            "native initialization does not retain unselected companion blessings");
        PlayerManager.Instance.CmdSyncRoleTable(RoleTable.Instance);
        PlayerManager.Instance.CmdSyncRoleTable(RoleTable.Instance);
        if (!guest) { PlayerManager.Instance.RpcSyncRoleTables(); PlayerManager.Instance.RpcSyncRoleTables(); }
        yield return new WaitForSecondsRealtime(1);
        Check(RoleDraws() == (randomRole ? 1 : 0) && PartnerDraws() == (randomPartner ? 2 : 0)
            && RoleTable.Instance.blessingConfigs.Count(item => item.data["Id"] == selectedBless) == expectedBlessCount,
            "duplicate synchronization neither rerolls choices nor duplicates companion effects");
        details["chosenMode"] = new { randomRole, randomPartner, peer = guest ? "client" : "host", pool,
            role = committedRole, partner = committedPartner, blessing = selectedBless,
            roleDraws = RoleDraws(), partnerDraws = PartnerDraws(), firstPartner, technical, expectedBlessCount,
            nativeCommits = chosenNativeCommits.Select(commit => new { commit.partner, commit.blessings }).ToArray() };
        if (network)
        {
            if (guest)
            {
                Signal("chosen-complete", new { player = PlayerManager.Instance.PlayerId, role = committedRole,
                    partner = committedPartner, blessing = selectedBless, expectedBlessCount });
                yield return Until(() => Has("chosen-host-complete"), "host confirms companion effect", 40);
            }
            else
            {
                yield return Until(() => Has("chosen-complete"), "guest confirms companion effect", 40);
                var peer = JObject.Parse(File.ReadAllText(Path.Combine(exchange, "chosen-complete.json")));
                var table = GameServer.Instance.RoleTables[(string)peer["player"]!];
                var choices = (Dictionary<string, RandomRoleChoiceCommand>)Read(runtime, "members")!;
                Check(table.Career.data["Id"] == (string)peer["role"]! &&
                    choices[(string)peer["player"]!].PartnerId == (string)peer["partner"]!
                    && table.blessingConfigs.Count(item => item.data["Id"] == (string)peer["blessing"]!) == (int)peer["expectedBlessCount"]!,
                    "host receives the guest's actual character and committed companion outcome");
                Signal("chosen-host-complete", new { ready = true });
            }
        }
    }
}
