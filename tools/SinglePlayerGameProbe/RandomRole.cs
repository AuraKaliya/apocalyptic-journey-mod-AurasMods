using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.RandomRole;
using Data.Save;
using HarmonyLib;
using Mirror;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private static bool dropRandomRoleAcknowledgements;
    private static bool failNativeRandomRoleStart;
    private static bool KeepRandomRoleAcknowledgement(RandomRoleChoiceCommand __instance) =>
        !dropRandomRoleAcknowledgements || __instance.StartToken.Length == 0;
    private static bool ThrowAtNativeRandomRoleStart()
    {
        if (failNativeRandomRoleStart && (bool)Read(Tools("RandomRole.AuraToolsRandomRoleRuntime"), "continuing")!)
            throw new InvalidOperationException("controlled native-start failure");
        return true;
    }
    private static string Argument(string prefix) => Environment.GetCommandLineArgs()
        .FirstOrDefault(value => value.StartsWith(prefix + "=", StringComparison.Ordinal))?.Substring(prefix.Length + 1) ?? "";

    private IEnumerator RandomRole()
    {
        var network = Kind == "random-role-network";
        var guest = Argument("-aura-peer") == "client";
        var exchange = Argument("-aura-peer-root");
        if (exchange.Length == 0) exchange = Output;
        var runtime = Tools("RandomRole.AuraToolsRandomRoleRuntime");
        int Draws() => (int)Read(runtime, "DrawCount")!;
        bool Pending() => (bool)Read(runtime, "Pending")!;
        bool Starting() => (bool)Read(runtime, "Starting")!;
        string Resolved() => (string)Read(runtime, "ResolvedRoleId")!;
        void Signal(string name, object value) => File.WriteAllText(Path.Combine(exchange, name + ".json"), JsonConvert.SerializeObject(value));
        bool Has(string name) => File.Exists(Path.Combine(exchange, name + ".json"));

        yield return PrepareChoiceLobby(network, guest, exchange);
        var entry = UIManager.Instance.GetUI<GameEntryUI>("GameEntryUI");
        // Follow the player's path. Rebuilding ShowCareer here masks late RoleTable arrival.
        entry.OpenChoice();
        yield return Until(() => entry.showCareers.Count > 0 && entry.transform.Find(
            "Window Manager/Windows/职业选择/Content/Middle/View/Content/AuraTools.RandomRole") != null, "random role selection tile");
        GameObject Tile() => entry.transform.Find("Window Manager/Windows/职业选择/Content/Middle/View/Content/AuraTools.RandomRole").gameObject;
        Check(entry.showCareers.Count > 0 && Tile() != null,
            "natural role-ready selector entry creates the random tile without rebuilding careers");
        // Let the native opening/closing transition settle as separate user actions.
        // Its reveal overlay is destroyed at end of frame when the window closes.
        yield return new WaitForSecondsRealtime(.5f);
        entry.CloseWindow();
        yield return new WaitForSecondsRealtime(.5f);
        entry.OpenChoice();
        yield return new WaitForSecondsRealtime(.5f);
        Check(Tile().transform.parent.Cast<Transform>().Count(child => child.name == "AuraTools.RandomRole") == 1,
            "reopening the native selector preserves exactly one random tile");
        void ChooseQuestion() => ExecuteEvents.Execute<IPointerClickHandler>(Tile(),
            new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
        VerifyRandomRolePool(entry, runtime);
        yield return VerifyRandomRoleLobby(entry, runtime, ChooseQuestion);
        entry.ShowDetail(entry.showCareers[0], "职业选择", true);
        yield return new WaitForSecondsRealtime(.4f);
        yield return Screenshot("native-selection-reference");
        details["nativeSelectionArt"] = new[] { "RoleBack", "Content/RoleParent/Role" }
            .Select(path =>
            {
                var node = entry.transform.Find("Window Manager/Windows/职业选择/" + path) as RectTransform;
                var image = node!.GetComponent<UnityEngine.UI.Image>();
                return new { path, x = node.position.x, y = node.position.y,
                    width = node.rect.width, height = node.rect.height,
                    scaleX = node.lossyScale.x, scaleY = node.lossyScale.y, sprite = image?.sprite?.name };
            }).ToArray();
        var original = RoleTable.Instance.Career.data["Id"];
        if (!network)
        {
            ChooseQuestion();
            AuraToolsConfigService.RandomRole.Enabled = false; AuraToolsConfigService.SaveRandomRole();
            yield return null;
            Check(entry.transform.Find("Window Manager/Windows/职业选择/Content/Middle/View/Content/AuraTools.RandomRole") == null,
                "disabling random role removes its native selection tile");
            Check(!Pending() && RoleTable.Instance.Career.data["Id"] == original,
                "disabling a pending random selection restores the real character");
            AuraToolsConfigService.RandomRole.Enabled = true; AuraToolsConfigService.SaveRandomRole();
            yield return null;
        }
        ChooseQuestion();
        Check(Pending() && Draws() == 0 && RoleTable.Instance.Career.data["Id"] == original,
            "question selection keeps the native career unchanged before host start");
        yield return new WaitForSecondsRealtime(.6f);
        var symbol = Tile().transform.Find("RandomSymbol") as RectTransform;
        var referenceIcon = entry.showCareers[0].transform.Find("Image") as RectTransform;
        details["randomRoleUi"] = new
        {
            questionX = symbol!.position.x, questionY = symbol.position.y,
            referenceX = referenceIcon!.position.x, referenceY = referenceIcon.position.y,
            questionWidth = symbol.rect.width, questionHeight = symbol.rect.height,
            components = Tile().transform.parent.GetComponents<UnityEngine.Component>().Select(component => component.GetType().Name).ToArray()
        };
        Check(Math.Abs(symbol.position.y - referenceIcon.position.y) < 35f,
            "random role icon participates in the native character row");
        var amelia = Singleton<GameConfigManager>.Instance.GetTable(DataType.Career).Getlines()
            .Single(role => role["Id"] == "career_1");
        var ameliaFrame = ResourceLoader.LoadAll<Sprite>(amelia["Animation"] + "/Idle")
            .OrderBy(frame => frame.name, new NaturalStringComparer()).First();
        var ameliaPortrait = ResourceLoader.Load<Sprite>(amelia["CareerImage"]);
        var ameliaAvatar = ResourceLoader.Load<Sprite>(amelia["ChoiceIcon"]);
        void CheckNativeArt(Transform root, Sprite expected, string surface)
        {
            var image = root.GetComponent<UnityEngine.UI.Image>();
            Check(image != null && image.sprite == expected && image.color == Color.black && image.preserveAspect,
                "random selection uses the correct native art for its surface: " + surface);
        }
        var portrait = entry.transform.Find("Window Manager/Windows/职业选择/AuraTools.RandomRole.Portrait");
        var smallPortrait = entry.transform.Find("Window Manager/Windows/职业选择/AuraTools.RandomRole.SmallPortrait");
        CheckNativeArt(symbol, ameliaAvatar, "filled hexagonal avatar");
        CheckNativeArt(portrait, ameliaPortrait, "large character illustration");
        var panel = entry.transform.Find("Window Manager/Windows/职业选择") as RectTransform;
        var panelCorners = new Vector3[4]; panel!.GetWorldCorners(panelCorners);
        var portraitCorners = new Vector3[4]; ((RectTransform)portrait).GetWorldCorners(portraitCorners);
        var railCorners = new Vector3[4]; symbol.GetWorldCorners(railCorners);
        Check(Math.Abs(portraitCorners[1].y - panelCorners[1].y) < .5f
            && portraitCorners[0].y >= railCorners[0].y && portraitCorners[0].y <= railCorners[1].y
            && portrait.GetSiblingIndex() < panel.Find("Content").GetSiblingIndex(),
            "large illustration crop aligns with the viewport and stays behind the avatar rail");
        CheckNativeArt(smallPortrait, ameliaFrame, "static small illustration");
        foreach (var questionRoot in new[] { symbol, portrait })
            Check(questionRoot.GetComponentsInChildren<TMPro.TMP_Text>().Any(text => text.text == "?"
                && text.fontSize >= 80f && text.color == (Color)new Color32(214, 197, 151, 255)),
                "random selection uses a large muted-gold question mark: " + questionRoot.name);
        Check(smallPortrait.GetComponentsInChildren<UnityEngine.UI.Image>().Length == 1
            && smallPortrait.GetComponentsInChildren<TMPro.TMP_Text>().Length == 0
            && smallPortrait.GetComponentsInChildren<AnimatorRole>().Length == 0,
            "selection corner contains exactly one static small illustration");
        details["silhouetteSource"] = new { role = "career_1", portrait = amelia["CareerImage"],
            avatar = amelia["ChoiceIcon"], small = amelia["Animation"] + "/Idle", frame = ameliaFrame.name };
        yield return Screenshot("question-before-start");
        entry.CloseWindow();
        yield return new WaitForSecondsRealtime(.4f);
        foreach (var hover in entry.GetComponentsInChildren<SelectMessage>(true))
            ExecuteEvents.Execute<IPointerExitHandler>(hover.gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerExitHandler);
        var lobbySilhouette = entry.GetComponentsInChildren<UnityEngine.UI.Image>(true)
            .First(image => image.name == "AuraTools.RandomRole.Lobby");
        CheckNativeArt(lobbySilhouette.transform, ameliaFrame, "preparation lobby");
        var lobbyNative = lobbySilhouette.transform.parent.Find("role") as RectTransform;
        var lobbyMask = lobbySilhouette.rectTransform;
        Check(lobbyMask.sizeDelta == ameliaFrame.rect.size && lobbyMask.localScale == lobbyNative!.localScale
            && lobbyMask.localRotation == lobbyNative.localRotation,
            "lobby static silhouette uses Amelia dimensions and native slot orientation");
        yield return Screenshot("lobby-pending");
        if (guest)
        {
            entry.ChangeReady(true); yield return new WaitForSecondsRealtime(.4f);
            entry.ChangeReady(false); yield return new WaitForSecondsRealtime(.4f);
            entry.ChangeReady(true); yield return new WaitForSecondsRealtime(.4f);
            Check(Pending() && Draws() == 0, "guest ready and unready do not reveal a character");
            Signal("guest-ready", new { player = PlayerManager.Instance.PlayerId });
            yield return Until(() => Has("ordinary-sync"), "ordinary pre-start synchronization", 60);
            Check(Pending() && Draws() == 0, "ordinary role synchronization before host start does not draw");
            Signal("guest-checked", new { pending = true });
            yield return Until(() => Draws() == 1, "host-authorized reveal", 60);
            var first = Resolved();
            Check(!Pending() && RoleTable.Instance.Career.data["Id"] == first,
                "guest reveals only after the host starts");
            yield return Until(() => !Starting(), "cancelled start releases guest without clearing its draw", 35);
            Check(Draws() == 1 && Resolved() == first, "cancelled network start retains the guest result");
            Signal("guest-retry-ready", new { role = first });
        }
        else
        {
            if (network) yield return Until(() => Has("guest-ready") && entry.waitCount == 2, "guest native ready state", 60);
            // A real generic collection is intentionally sent before any start signal.
            PlayerManager.Instance.RpcSyncRoleTables();
            PlayerManager.Instance.RpcSyncRoleTables();
            yield return new WaitForSecondsRealtime(.8f);
            Check(Pending() && Draws() == 0, "ordinary role synchronization before host start does not draw");
            if (network)
            {
                Signal("ordinary-sync", new { count = 2 });
                yield return Until(() => Has("guest-checked"), "guest confirms hidden pre-start state", 30);
            }
            var faults = new Harmony("AuraAcceptance.RandomRole.DropAcknowledgement");
            faults.Patch(AccessTools.Method(typeof(RandomRoleChoiceCommand), nameof(RandomRoleChoiceCommand.CmdExecute)),
                prefix: new HarmonyMethod(typeof(Probe), nameof(KeepRandomRoleAcknowledgement)));
            dropRandomRoleAcknowledgements = true;
            entry.ChangeReady(true);
            entry.StartGame(); // Duplicate submission while the same start is waiting.
            yield return Until(() => Draws() == 1, "host start reveals one character", 25);
            var first = Resolved();
            Check(!Pending() && !RoleTable.Instance.IsStarted, "reveal precedes native adventure initialization");
            yield return Until(() => !Starting(), "missing acknowledgement cancels start", 30);
            Check(Draws() == 1 && Resolved() == first && !RoleTable.Instance.IsStarted,
                "failed start retains the first draw without entering adventure");
            foreach (var modal in UnityEngine.Object.FindObjectsByType<Michsky.MUIP.ModalWindowManager>(FindObjectsSortMode.None))
                modal.confirmButton?.GetComponent<Michsky.MUIP.ButtonManager>()?.onClick.Invoke();
            if (network) yield return Until(() => Has("guest-retry-ready"), "guest retains its result for retry", 35);
            dropRandomRoleAcknowledgements = false;
            faults.UnpatchAll(faults.Id);
            if (!network)
            {
                var nativeFault = new Harmony("AuraAcceptance.RandomRole.NativeStartFailure");
                nativeFault.Patch(AccessTools.Method(typeof(GameEntryUI), nameof(GameEntryUI.StartGame)),
                    prefix: new HarmonyMethod(typeof(Probe), nameof(ThrowAtNativeRandomRoleStart)) { priority = Priority.Last });
                failNativeRandomRoleStart = true;
                entry.ChangeReady(true);
                yield return Until(() => !Starting(), "native start failure returns to preparation", 25);
                Check(!RoleTable.Instance.IsStarted && Draws() == 1 && Resolved() == first,
                    "native start exception preserves the draw and restores retry");
                failNativeRandomRoleStart = false;
                nativeFault.UnpatchAll(nativeFault.Id);
                foreach (var modal in UnityEngine.Object.FindObjectsByType<Michsky.MUIP.ModalWindowManager>(FindObjectsSortMode.None))
                    modal.confirmButton?.GetComponent<Michsky.MUIP.ButtonManager>()?.onClick.Invoke();
            }
            entry.ChangeReady(true);
            yield return Until(() => RoleTable.Instance.IsStarted, "retried native adventure starts", 60);
            Check(Draws() == 1 && Resolved() == first, "start retry does not reroll the host character");
        }

        yield return Until(() => RoleTable.Instance != null && RoleTable.Instance.IsStarted && UIManager.Instance.GetUI<MapSelectUI>("MapSelectUI") != null,
            "actual adventure map after random role commit", 60);
        var finalRole = Resolved();
        Check(Draws() == 1 && RoleTable.Instance.Career.data["Id"] == finalRole,
            "native adventure uses the original resolved role after retry");
        PlayerManager.Instance.CmdSyncRoleTable(RoleTable.Instance);
        PlayerManager.Instance.CmdSyncRoleTable(RoleTable.Instance);
        if (!guest) { PlayerManager.Instance.RpcSyncRoleTables(); PlayerManager.Instance.RpcSyncRoleTables(); }
        yield return new WaitForSecondsRealtime(1);
        Check(Draws() == 1 && Resolved() == finalRole && RoleTable.Instance.Career.data["Id"] == finalRole,
            "duplicate native role synchronization never rerolls the result");
        details["randomRole"] = new { network, peer = guest ? "client" : "host", role = finalRole, draws = Draws(),
            playerId = PlayerManager.Instance.PlayerId, started = RoleTable.Instance.IsStarted,
            maxSan = (int)RoleTable.Instance.MaxSan, nativeCareer = RoleTable.Instance.Career.data["Id"] };
        if (network)
        {
            if (guest)
            {
                Signal("guest-complete", new { role = finalRole, player = PlayerManager.Instance.PlayerId });
                yield return Until(() => Has("host-complete"), "host confirms received guest role", 30);
            }
            else
            {
                yield return Until(() => Has("guest-complete"), "guest finishes actual adventure verification", 45);
                var peer = JObject.Parse(File.ReadAllText(Path.Combine(exchange, "guest-complete.json")));
                Check(GameServer.Instance.RoleTables[(string)peer["player"]!].Career.data["Id"] == (string)peer["role"]!,
                    "host stores the exact role revealed by the remote client");
                Signal("host-complete", new { success = true });
            }
        }
    }

    private IEnumerator PrepareChoiceLobby(bool network, bool guest, string exchange)
    {
        var achievements = AchievementRuntimeService.Instance;
        foreach (var name in new[] { "userStatsReceivedCallback", "userStatsStoredCallback", "userAchievementStoredCallback" })
        {
            var field = achievements.GetType().GetField(name, All);
            (field?.GetValue(achievements) as IDisposable)?.Dispose(); field?.SetValue(achievements, null);
        }
        achievements.GetType().GetField("steamStatsReady", All)?.SetValue(achievements, false);
        achievements.GetType().GetField("steamStatsRequested", All)?.SetValue(achievements, true);
        GameApp.STEAMBUILD = false; GameApp.OFFLINE = true;
        Singleton<GameConfigManager>.Instance.PlayerId = guest ? "1000002" : "1000001";
        Singleton<GameConfigManager>.Instance.PlayerName = guest ? "Random role guest" : "Random role host";
        Singleton<GameRuntimeData>.Instance.playCount = Math.Max(1, Singleton<GameRuntimeData>.Instance.playCount);
        GameApp.Instance.ChangeTransportToKCP();
        if (ushort.TryParse(Argument("-aura-network-port"), out var port))
            GameObject.Find("Network Manager").GetComponent<kcp2k.KcpTransport>().Port = port;
        UIManager.Instance.GetUI<MainMenuUI>("MainMenuUI")?.Close();
        if (guest)
        {
            yield return Until(() => File.Exists(Path.Combine(exchange, "host-listening.json")), "host transport ready", 80);
            LobbyManager.Instance.SetLobbyModeType("Normal");
            GameEntryUI.selectedSave = null;
            UIManager.Instance.ShowUI<GameEntryUI>("GameEntryUI").Init();
            LobbyManager.Instance.networkAddress = "127.0.0.1";
            LobbyManager.Instance.StartClient();
        }
        else
        {
            ModeChoiceUI.beforeSave?.Remove("Normal");
            UIManager.Instance.ShowUI<ModeChoiceUI>("ModeChoiceUI").NormalMode();
        }
        yield return Until(() => PlayerManager.Instance != null && RoleTable.Instance != null && MapManager.Instance != null
            && GameSaveManager.GetNowSave() != null, "native preparation lobby", 60);
        if (!guest && network) File.WriteAllText(Path.Combine(exchange, "host-listening.json"), "{}");
        if (network)
            yield return Until(() => PlayerManager.Instance.LobbyInfos?.AddedPlayers.Count == 2, "two actual network players", 60);
    }

    private void VerifyRandomRolePool(GameEntryUI entry, Type runtime)
    {
        var pool = ((IReadOnlyList<string>)Call(runtime, "Candidates")!).ToArray();
        var native = Singleton<GameConfigManager>.Instance.GetTable(DataType.Career).Getlines()
            .Where(row => !Singleton<GameRuntimeData>.Instance.IsLocked(row["Id"]))
            .Select(row => row["Id"]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var enabled = AuraGameData.Shared.GameApi.AuraGameDataHostApi.Query(DataType.Career, includeAllCandidates: true).Items
            .Where(item => item.Enabled && !item.Retired).Select(item => item.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var expected = native.Where(enabled.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Check(expected.Count > 1 && expected.SetEquals(pool) && pool.Length == expected.Count,
            "random pool contains every enabled unlocked selectable career exactly once");
        Check(pool.Any(id => id.StartsWith("Terrias_", StringComparison.Ordinal)),
            "random pool includes enabled registered mod careers");
        // Exercise the actual RNG independently of the live selection. This is a smoke check,
        // not a proof of randomness; exact membership and equal index mapping are checked separately.
        var next = (Func<int, int>)Delegate.CreateDelegate(typeof(Func<int, int>), runtime.GetMethod("NextIndex", All)!);
        var counts = new int[pool.Length];
        var repeats = 0; var previous = -1; var samples = pool.Length * 2000;
        for (var i = 0; i < samples; i++)
        {
            var index = next(pool.Length);
            if (index < 0 || index >= pool.Length) throw new InvalidOperationException("Random index outside candidate pool.");
            counts[index]++;
            if (index == previous) repeats++;
            previous = index;
        }
        Check(counts.All(count => Math.Abs(count - 2000) < 400) && repeats > 0,
            "independent random sampling covers the full pool and permits consecutive repeats");
        details["randomPoolAudit"] = new { pool, expected = expected.ToArray(), samples, counts, repeats };
    }

    private IEnumerator VerifyRandomRoleLobby(GameEntryUI entry, Type runtime, Action chooseQuestion)
    {
        var samples = new List<(string role, Vector2 position, Vector2 size, float feet)>();
        Transform LocalRole() => Enumerable.Range(1, 4)
            .Select(index => entry.transform.Find("Content/" + index + "P/RoleParent/role"))
            .Single(role => role.GetComponent<AnimatorRole>().InstanceId == PlayerManager.Instance.PlayerId);
        var native = (RectTransform)LocalRole();
        float Feet(RectTransform rect)
        {
            var sprite = rect.GetComponent<UnityEngine.UI.Image>().sprite;
            var bottom = TextureTransparencyAnalyzer.AnalyzeAllEdges(sprite.texture).bottomTransparentHeight;
            return rect.TransformPoint(new Vector3(0f, rect.rect.yMin + bottom, 0f)).y;
        }
        void Capture(string label)
        {
            var masks = native.parent.GetComponentsInChildren<UnityEngine.UI.Image>(true)
                .Where(image => image.name == "AuraTools.RandomRole.Lobby").ToArray();
            Check(masks.Length == 1 && masks[0].gameObject.activeInHierarchy && !native.gameObject.activeSelf,
                "one visible lobby silhouette replaces the native character: " + label);
            var rect = masks[0].rectTransform;
            samples.Add((label, rect.anchoredPosition, rect.sizeDelta, Feet(rect)));
            Check((int)Read(runtime, "DrawCount")! == 0, "changing the pending silhouette never draws: " + label);
        }

        // First action is the question mark; no prior concrete-role selection may normalize the slot.
        chooseQuestion();
        entry.CloseWindow();
        yield return new WaitForSecondsRealtime(.5f);
        Capture("direct");
        yield return Screenshot("lobby-direct-question");
        Vector2 referencePosition = default, referenceSize = default;
        float referenceFeet = 0f;
        foreach (var item in entry.showCareers.ToArray())
        {
            var openingCareer = GameEntryUI.career?.data["Id"];
            var previousConfig = native.GetComponent<AnimatorRole>().dataConfig;
            entry.OpenChoice();
            // OpenWindow itself broadcasts the previous career. Wait for that native receipt
            // before a separate concrete-choice action; two in-flight previews can finish out of order.
            if (openingCareer != null)
                yield return Until(() => !ReferenceEquals(native.GetComponent<AnimatorRole>().dataConfig, previousConfig)
                    && native.GetComponent<AnimatorRole>().dataConfig?.data["Id"] == openingCareer,
                    "native selector reopening synchronizes its current career");
            else yield return new WaitForSecondsRealtime(.3f);
            entry.ShowDetail(item, "职业选择", true);
            var id = item.dataConfig.data["Id"];
            yield return Until(() =>
                {
                    var actual = native.GetComponent<AnimatorRole>().dataConfig?.data["Id"];
                    details["lobbySwitch"] = new { expected = id, actual, selected = RoleTable.Instance.Career.data["Id"],
                        preview = GameEntryUI.career?.data["Id"], started = RoleTable.Instance.IsStarted };
                    return actual == id;
                },
                "native lobby displays selected career " + id);
            yield return new WaitForSecondsRealtime(.15f);
            if (id == "career_1")
            {
                referencePosition = native.anchoredPosition; referenceSize = native.sizeDelta; referenceFeet = Feet(native);
            }
            chooseQuestion();
            entry.CloseWindow();
            yield return new WaitForSecondsRealtime(.2f);
            Capture(id);
        }
        Check(referenceSize != Vector2.zero && samples.All(sample =>
                Vector2.Distance(sample.position, referencePosition) < .1f
                && Vector2.Distance(sample.size, referenceSize) < .1f
                && Math.Abs(sample.feet - referenceFeet) < .1f),
            "direct and every career-to-question transition match native Amelia ground placement");
        details["lobbyPlacementAudit"] = new
        {
            reference = new { x = referencePosition.x, y = referencePosition.y, width = referenceSize.x, height = referenceSize.y, feet = referenceFeet },
            samples = samples.Select(sample => new { sample.role, x = sample.position.x, y = sample.position.y,
                width = sample.size.x, height = sample.size.y, sample.feet }).ToArray()
        };
        yield return Screenshot("lobby-after-career-switches");
        entry.OpenChoice();
        yield return new WaitForSecondsRealtime(.3f);
    }
}
