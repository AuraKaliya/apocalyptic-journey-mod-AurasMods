using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Content.Catalog;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.Settings;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal static class LayeredConfigContractChecks
{
    private static T Ok<T>(Result<T> result) =>
        result.IsSuccess ? result.Value : throw new InvalidOperationException(result.Error.Code + ": " + result.Error.Message);

    private static void Fail<T>(Result<T> result, CoreErrorCode code)
    {
        if (result.IsSuccess || result.Error.Code != code)
            throw new InvalidOperationException("Expected " + code + ", got " + (result.IsSuccess ? "success" : result.Error.Code + ": " + result.Error.Message));
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static readonly string Native = GameMedia.Sprite("Game/Original");
    private static readonly ResourceTarget SkinTarget = new(ResourceUse.RoleSkin, "Hero");

    private sealed class Harness : IDisposable
    {
        internal readonly string Root;
        internal readonly ScopeCatalog Scopes;
        internal readonly OperationCoordinator Coordinator;
        internal readonly SystemFileStore Files;
        internal readonly SettingsService Service;
        internal readonly SessionAccess ArtistAccess, TerriasAccess, AuraToolsAccess, ToolsAccess;
        internal readonly ISettingsApi Artist, Terrias, AuraTools, Tools;
        internal readonly IOperationApi Operations;
        private readonly ContentCatalog content;
        private readonly SessionAccess publisher;
        private readonly IResourceApi resources;
        private readonly Dictionary<string, PublishedFile> files;
        private readonly Dictionary<string, CatalogHandle> handles = new(StringComparer.Ordinal);
        internal bool Authority = true;

        internal Harness(string root, string player = "Player1")
        {
            Root = root;
            Directory.CreateDirectory(root);
            Scopes = new ScopeCatalog("layered-config-test", 1, _ => { })
            {
                LocalPlayer = new OwnerRef(OwnerKind.Player, player),
                Authority = () => Authority
            };
            Coordinator = new OperationCoordinator(root, _ => { });
            Files = new SystemFileStore(root, Coordinator);
            string package = Path.Combine(root, "m" + Guid.NewGuid().ToString("N").Substring(0, 5));
            content = new ContentCatalog(package, _ => { });
            files = ResourcePanelChecks.InstallFiles(content, package, "Art", "Blue", "Gold", "Silver");
            publisher = new SessionAccess(Scopes, "Art", "Skin", _ => { });
            resources = content.BindResources(publisher);
            Install("Blue");
            Install("Gold");
            Service = new SettingsService(Scopes, Coordinator, Files, _ => { },
                () => content.ResourceRevision.Value,
                content.GetPublishedResource,
                (_, id, __) => id == Native ? ResourceKind.Image : (ResourceKind?)null,
                root);
            content.ResourcesChanged += Service.ResourcesChanged;
            ArtistAccess = new SessionAccess(Scopes, "Artist", "Primary", _ => { });
            TerriasAccess = new SessionAccess(Scopes, "Terrias", "CoreContent", _ => { });
            AuraToolsAccess = new SessionAccess(Scopes, "AuraTools", "Manager", _ => { });
            ToolsAccess = new SessionAccess(Scopes, "OtherMod", "Reader", _ => { });
            Artist = Service.Bind(ArtistAccess);
            Terrias = Service.Bind(TerriasAccess);
            AuraTools = Service.Bind(AuraToolsAccess);
            Tools = Service.Bind(ToolsAccess);
            Operations = Coordinator.Bind(AuraToolsAccess);
        }

        internal IWriteTransaction Begin(string intent, ScopeRef? scope = null) =>
            Ok(Operations.BeginOperation(new OperationRequest(scope ?? Scopes.Root, intent, AuraToolsAccess.LocalPlayer, "LayeredConfigEdit"))).Transaction!;

        private ResourceDescriptor Asset(string id)
        {
            string path = "Resources/" + id + ".bin";
            return new ResourceDescriptor(id, ResourceKind.Skin, new Version(1, 0, 0), path, files[path].Digest, ResourceSyncPolicy.SyncFromHost)
                .WithUsage(SkinTarget);
        }

        internal void Install(string id) => handles[id] = Ok(resources.RegisterResource(Asset(id)));

        internal void Remove(string id)
        {
            var old = handles[id];
            Ok(resources.Unregister(old, old.Revision));
            handles.Remove(id);
        }

        internal string ConfigFile(string provider) => Path.Combine(Root, "Config", provider, "settings.json");
        internal string CorruptFile(string provider) => Path.Combine(Root, "Config", provider, "settings.json.corrupt");

        public void Dispose()
        {
            content.ResourcesChanged -= Service.ResourcesChanged;
            ToolsAccess.Close();
            AuraToolsAccess.Close();
            TerriasAccess.Close();
            ArtistAccess.Close();
            publisher.Close();
            content.Close();
            Service.Close();
            Scopes.Close(Scopes.Root);
        }
    }

    private static SettingSpec Skin() => new("Skin", "Skin", SettingValueKind.Resource, "\"Art/Blue\"", nativeResource: Native, resourceTarget: SkinTarget);
    private static SettingSpec Volume() => new("Volume", "Volume", SettingValueKind.Integer, "6", minimum: 0, maximum: 10);
    private static SettingSpec Gain() => new("Gain", "Gain", SettingValueKind.Number, "1.5", minimum: 0, maximum: 5);
    private static SettingSpec Mode() => new("Mode", "Mode", SettingValueKind.Text, "\"a\"", choices: new[] { "a", "b", "c" });
    private static SettingSpec Note() => new("Note", "Note", SettingValueKind.Text, "\"hello\"");
    private static SettingSpec NativeOnly() => new("NativeOnly", "NativeOnly", SettingValueKind.Resource, "null", nativeResource: Native);
    private static SettingSpec InternalFlag() => new("Internal", "Internal", SettingValueKind.Boolean, "true", manageable: false);
    private static SettingSpec HiddenText() => new("Hidden", "Hidden", SettingValueKind.Text, "\"secret\"", visibleToOtherProviders: false);

    internal static void Run(string root)
    {
        CheckConfigGenerationIncrementalAndIdempotent(Path.Combine(root, "config-gen"));
        CheckPerFieldFallbackAndCorruptionRecovery(Path.Combine(root, "config-recovery"));
        CheckPrecedenceAndOrderIndependence(Path.Combine(root, "precedence"));
        CheckManagerLifecycleNotificationsAndNegativeCases(Path.Combine(root, "manager"));
        CheckRealUiToConsumption(Path.Combine(root, "real-ui"));
    }

    private static void CheckConfigGenerationIncrementalAndIdempotent(string root)
    {
        using (var h = new Harness(root))
        {
            Ok(h.Artist.RegisterSetting(Skin()));
            Ok(h.Artist.RegisterSetting(Volume()));
            Ok(h.Artist.RegisterSetting(NativeOnly()));
            Ok(h.Terrias.RegisterSetting(new SettingSpec("Battle.OpeningDirector", "战斗开场演出", SettingValueKind.Boolean, "true")));

            string artistPath = h.ConfigFile("Artist");
            string terriasPath = h.ConfigFile("Terrias");
            Assert(File.Exists(artistPath) && File.Exists(terriasPath), "Per-provider config files were not generated under Config/<Provider>/settings.json.");

            var artistDoc = JObject.Parse(File.ReadAllText(artistPath));
            Assert((string?)artistDoc["format"] == "Aura.ProviderConfig" && (int?)artistDoc["schemaVersion"] == 1 &&
                (string?)artistDoc["provider"] == "Artist" && (int?)artistDoc["settings"]!["Volume"]!["value"] == 6 &&
                artistDoc["settings"]!["NativeOnly"]!["value"]!.Type == JTokenType.Null,
                "Generated provider config JSON structure or initial defaults were incorrect.");
            Assert(Ok(h.Tools.GetEffectiveSetting("Artist/NativeOnly", h.Scopes.Root)).Source == SettingSource.Native,
                "Nullable resource default in config did not resolve to Native.");

            // Hand-edit Volume and add an unknown future field.
            artistDoc["settings"]!["Volume"]!["value"] = 4;
            ((JObject)artistDoc["settings"]!)["Future.Option"] = new JObject { ["value"] = 99 };
            File.WriteAllText(artistPath, artistDoc.ToString(Formatting.Indented));

            // Incrementally add Gain and Note; existing edits and unknown keys must survive.
            Ok(h.Artist.RegisterSetting(Gain()));
            Ok(h.Artist.RegisterSetting(Note()));

            var updatedDoc = JObject.Parse(File.ReadAllText(artistPath));
            Assert((int?)updatedDoc["settings"]!["Volume"]!["value"] == 4 &&
                (double?)updatedDoc["settings"]!["Gain"]!["value"] == 1.5 &&
                (string?)updatedDoc["settings"]!["Note"]!["value"] == "hello" &&
                (int?)updatedDoc["settings"]!["Future.Option"]!["value"] == 99,
                "Incremental registration overwrote existing value or dropped unknown key.");

            Assert(Ok(h.Tools.GetEffectiveSetting("Artist/Volume", h.Scopes.Root)).EffectiveJson == "4",
                "Hand-edited provider config value did not take effect.");

            // Equivalent re-registration from another module of the same provider must be idempotent.
            var secondary = new SessionAccess(h.Scopes, "Artist", "Secondary", _ => { });
            try
            {
                var secondApi = h.Service.Bind(secondary);
                string beforeBytes = File.ReadAllText(artistPath);
                Ok(secondApi.RegisterSetting(Volume()));
                Assert(File.ReadAllText(artistPath) == beforeBytes, "Idempotent registration rewrote the provider config file.");
            }
            finally
            {
                secondary.Close();
            }

            // UpdateSetting widens range and updates title without clobbering existing config value.
            var volSnap = Ok(h.Artist.GetEffectiveSetting("Artist/Volume", h.Scopes.Root));
            Ok(h.Artist.UpdateSetting("Artist/Volume", volSnap.DeclarationRevision,
                new SettingSpec("Volume", "Master Volume", SettingValueKind.Integer, "6", minimum: 0, maximum: 12)));
            var afterUpdate = JObject.Parse(File.ReadAllText(artistPath));
            Assert((int?)afterUpdate["settings"]!["Volume"]!["value"] == 4 &&
                (int?)afterUpdate["settings"]!["Volume"]!["maximum"] == 12 &&
                (string?)afterUpdate["settings"]!["Volume"]!["title"] == "Master Volume",
                "UpdateSetting overwrote existing config value or failed to update metadata.");
        }

        // Restarting on the same directory keeps hand-edited values intact.
        using (var restarted = new Harness(root))
        {
            Ok(restarted.Artist.RegisterSetting(Volume()));
            Ok(restarted.Artist.RegisterSetting(Gain()));
            Assert(Ok(restarted.Tools.GetEffectiveSetting("Artist/Volume", restarted.Scopes.Root)).EffectiveJson == "4",
                "Restart overwrote hand-edited provider config.");
        }
    }

    private static void CheckPerFieldFallbackAndCorruptionRecovery(string root)
    {
        using (var h = new Harness(root))
        {
            Ok(h.Artist.RegisterSetting(Skin()));
            Ok(h.Artist.RegisterSetting(Volume()));
            Ok(h.Artist.RegisterSetting(Gain()));
            Ok(h.Artist.RegisterSetting(Mode()));
            Ok(h.Artist.RegisterSetting(Note()));

            string path = h.ConfigFile("Artist");
            var doc = JObject.Parse(File.ReadAllText(path));
            doc["settings"]!["Volume"]!["value"] = 999;          // out of range
            doc["settings"]!["Gain"]!["value"] = "bad-float";    // wrong type
            doc["settings"]!["Mode"]!["value"] = "z";            // invalid choice
            doc["settings"]!["Skin"]!["value"] = "Art/Missing";  // unavailable resource
            ((JObject)doc["settings"]!)["Note"]!["value"] = "kept-valid";
            File.WriteAllText(path, doc.ToString(Formatting.Indented));
            Ok(h.Artist.ReloadConfig("Artist"));

            // Bad fields fall back per-field while valid fields in the same file remain effective.
            Assert(Ok(h.Tools.GetEffectiveSetting("Artist/Volume", h.Scopes.Root)).EffectiveJson == "6", "Out-of-range config field did not fall back.");
            Assert(Ok(h.Tools.GetEffectiveSetting("Artist/Gain", h.Scopes.Root)).EffectiveJson == "1.5", "Wrong-type config field did not fall back.");
            Assert(Ok(h.Tools.GetEffectiveSetting("Artist/Mode", h.Scopes.Root)).EffectiveJson == "\"a\"", "Invalid-choice config field did not fall back.");
            Assert(Ok(h.Tools.GetEffectiveSetting("Artist/Skin", h.Scopes.Root)).EffectiveJson == "\"Art/Blue\"", "Unavailable-resource config field did not fall back.");
            Assert(Ok(h.Tools.GetEffectiveSetting("Artist/Note", h.Scopes.Root)).EffectiveJson == "\"kept-valid\"", "Bad sibling field broke valid config field.");

            // Malformed non-object field entry also falls back per-field without discarding valid fields.
            doc["settings"]!["Volume"] = "not-an-object";
            File.WriteAllText(path, doc.ToString(Formatting.Indented));
            Ok(h.Artist.ReloadConfig("Artist"));
            Assert(Ok(h.Tools.GetEffectiveSetting("Artist/Volume", h.Scopes.Root)).EffectiveJson == "6" &&
                Ok(h.Tools.GetEffectiveSetting("Artist/Note", h.Scopes.Root)).EffectiveJson == "\"kept-valid\"",
                "Non-object field entry broke per-field fallback.");

            // Mid-session whole-file corruption recovers, backs up .corrupt, and notifies observers on ReloadConfig.
            int signals = 0;
            using var watch = Ok(h.Tools.ObserveSettings(h.Scopes.Root, _ => signals++));
            Assert(signals == 1, "Initial observation baseline missing.");
            File.WriteAllText(path, "{ broken json !!!");
            Ok(h.Artist.ReloadConfig("Artist"));
            Assert(File.Exists(h.CorruptFile("Artist")) && File.ReadAllText(h.CorruptFile("Artist")) == "{ broken json !!!",
                "Corrupt config backup was not preserved.");
            Assert(Ok(h.Tools.GetEffectiveSetting("Artist/Note", h.Scopes.Root)).EffectiveJson == "\"hello\"",
                "Whole-file corruption did not recover registered defaults.");
            Assert(signals == 2, "ReloadConfig after corruption recovery did not notify observers.");
        }

        // Pre-startup whole-file corruption recovers cleanly during registration.
        File.WriteAllText(Path.Combine(root, "Config", "Artist", "settings.json"), "[]");
        using (var recovered = new Harness(root))
        {
            Ok(recovered.Artist.RegisterSetting(Volume()));
            Ok(recovered.Artist.RegisterSetting(Note()));
            Assert(Ok(recovered.Tools.GetEffectiveSetting("Artist/Volume", recovered.Scopes.Root)).EffectiveJson == "6" &&
                Ok(recovered.Tools.GetEffectiveSetting("Artist/Note", recovered.Scopes.Root)).EffectiveJson == "\"hello\"",
                "Pre-startup corrupt config did not recover during registration.");
        }
    }

    private static void CheckPrecedenceAndOrderIndependence(string root)
    {
        // Order A: Provider registers first, then AuraTools declares override.
        string rootA = Path.Combine(root, "order-a");
        using (var h = new Harness(rootA))
        {
            Ok(h.Terrias.RegisterSetting(new SettingSpec("Battle.OpeningDirector", "战斗开场演出", SettingValueKind.Boolean, "true")));
            var cfg = JObject.Parse(File.ReadAllText(h.ConfigFile("Terrias")));
            cfg["settings"]!["Battle.OpeningDirector"]!["value"] = true;
            File.WriteAllText(h.ConfigFile("Terrias"), cfg.ToString(Formatting.Indented));
            Ok(h.Terrias.ReloadConfig("Terrias"));

            Ok(h.AuraTools.DeclareDefaultOverride("Terrias/Battle.OpeningDirector", "false"));
            var snap = Ok(h.Terrias.GetEffectiveSetting("Terrias/Battle.OpeningDirector", h.Scopes.Root));
            Assert(snap.Source == SettingSource.DefaultOverride && snap.EffectiveJson == "false" &&
                snap.DefaultOverrideJson == "false" && snap.PlayerJson == null,
                "Order A: AuraTools override did not override provider config/default.");
        }

        // Order B: AuraTools declares override first, then Provider registers.
        string rootB = Path.Combine(root, "order-b");
        using (var h = new Harness(rootB))
        {
            Ok(h.AuraTools.DeclareDefaultOverride("Terrias/Battle.OpeningDirector", "false"));
            Ok(h.Terrias.RegisterSetting(new SettingSpec("Battle.OpeningDirector", "战斗开场演出", SettingValueKind.Boolean, "true")));

            var snap = Ok(h.Terrias.GetEffectiveSetting("Terrias/Battle.OpeningDirector", h.Scopes.Root));
            Assert(snap.Source == SettingSource.DefaultOverride && snap.EffectiveJson == "false" &&
                snap.DefaultOverrideJson == "false" && snap.PlayerJson == null,
                "Order B: Pre-declared AuraTools override did not apply after provider registration.");
            var cfg = JObject.Parse(File.ReadAllText(h.ConfigFile("Terrias")));
            Assert((bool?)cfg["settings"]!["Battle.OpeningDirector"]!["value"] == true,
                "AuraTools override polluted Terrias provider config file.");
        }

        // Full 4-tier hierarchy for both Personal and Host settings.
        string rootTier = Path.Combine(root, "tiers");
        using (var h = new Harness(rootTier))
        {
            Ok(h.Artist.RegisterSetting(Skin()));
            Ok(h.Artist.RegisterSetting(NativeOnly()));
            Ok(h.Artist.RegisterSetting(new SettingSpec("RoomMode", "RoomMode", SettingValueKind.Integer, "1", writer: SettingWriter.Host, minimum: 1, maximum: 5)));

            // Hand-edit Skin config to Art/Gold -> ProviderDefault beats Native.
            var cfg = JObject.Parse(File.ReadAllText(h.ConfigFile("Artist")));
            cfg["settings"]!["Skin"]!["value"] = "Art/Gold";
            cfg["settings"]!["RoomMode"]!["value"] = 2;
            File.WriteAllText(h.ConfigFile("Artist"), cfg.ToString(Formatting.Indented));
            Ok(h.Artist.ReloadConfig("Artist"));

            Assert(Ok(h.Artist.GetEffectiveSetting("Artist/NativeOnly", h.Scopes.Root)).Source == SettingSource.Native, "Tier 4 Native failed.");
            var skinTier3 = Ok(h.Artist.GetEffectiveSetting("Artist/Skin", h.Scopes.Root));
            Assert(skinTier3.Source == SettingSource.ProviderDefault && skinTier3.EffectiveJson == "\"Art/Gold\"", "Tier 3 config failed.");

            // Install Silver & let AuraTools override Skin -> Silver, NativeOnly -> Native, RoomMode -> 3.
            h.Install("Silver");
            Ok(h.AuraTools.DeclareDefaultOverride("Artist/Skin", "\"Art/Silver\""));
            Ok(h.AuraTools.DeclareDefaultOverride("Artist/RoomMode", "3"));

            var skinTier2 = Ok(h.Artist.GetEffectiveSetting("Artist/Skin", h.Scopes.Root));
            Assert(skinTier2.Source == SettingSource.DefaultOverride && skinTier2.EffectiveJson == "\"Art/Silver\"" && skinTier2.PlayerJson == null,
                "Tier 2 DefaultOverride failed on Personal setting.");
            var hostTier2 = Ok(h.Artist.GetEffectiveSetting("Artist/RoomMode", h.Scopes.Root));
            Assert(hostTier2.Source == SettingSource.DefaultOverride && hostTier2.EffectiveJson == "3" && hostTier2.PlayerJson == null,
                "Tier 2 DefaultOverride failed on Host setting.");

            // If Silver disappears, Skin gracefully falls back from Tier 2 to Tier 3 (Gold), then back to Silver on reinstall.
            h.Remove("Silver");
            Assert(Ok(h.Artist.GetEffectiveSetting("Artist/Skin", h.Scopes.Root)).EffectiveJson == "\"Art/Gold\"",
                "Missing DefaultOverride resource did not fall back to Tier 3 config.");
            h.Install("Silver");
            Assert(Ok(h.Artist.GetEffectiveSetting("Artist/Skin", h.Scopes.Root)).EffectiveJson == "\"Art/Silver\"",
                "Reinstalled DefaultOverride resource did not resume Tier 2.");

            // Tier 1: Explicit Personal override & Host override beat Tier 2.
            var tx1 = h.Begin("personal override");
            Ok(h.AuraTools.SetPlayerOverride(tx1, "Artist/Skin", skinTier2.Revision, "\"Art/Blue\""));
            Ok(h.Operations.Commit(tx1));
            Assert(Ok(h.Artist.GetEffectiveSetting("Artist/Skin", h.Scopes.Root)).Source == SettingSource.PlayerOverride &&
                Ok(h.Artist.GetEffectiveSetting("Artist/Skin", h.Scopes.Root)).EffectiveJson == "\"Art/Blue\"",
                "Tier 1 Personal PlayerOverride did not beat Tier 2 DefaultOverride.");

            // Guest cannot write Host setting; Host can write Host setting and beat Tier 2.
            h.Authority = false;
            h.Service.RefreshProfile();
            var guestTx = h.Begin("guest denied");
            Fail(h.AuraTools.SetPlayerOverride(guestTx, "Artist/RoomMode", hostTier2.Revision, "4"), CoreErrorCode.NotAuthorized);
            Ok(h.Operations.Cancel(guestTx, CancelReason.Requested));
            h.Authority = true;
            h.Service.RefreshProfile();

            var hostTx = h.Begin("host override");
            Ok(h.AuraTools.SetPlayerOverride(hostTx, "Artist/RoomMode", hostTier2.Revision, "4"));
            Ok(h.Operations.Commit(hostTx));
            var hostTier1 = Ok(h.Artist.GetEffectiveSetting("Artist/RoomMode", h.Scopes.Root));
            Assert(hostTier1.Source == SettingSource.PlayerOverride && hostTier1.EffectiveJson == "4",
                "Tier 1 Host PlayerOverride did not beat Tier 2 DefaultOverride.");

            // ClearPlayerOverride falls back cleanly to Tier 2, then WithdrawDefaultOverride falls back to Tier 3.
            var clearTx = h.Begin("clear host override");
            Ok(h.AuraTools.ClearPlayerOverride(clearTx, "Artist/RoomMode", hostTier1.Revision));
            Ok(h.Operations.Commit(clearTx));
            Assert(Ok(h.Artist.GetEffectiveSetting("Artist/RoomMode", h.Scopes.Root)).Source == SettingSource.DefaultOverride &&
                Ok(h.Artist.GetEffectiveSetting("Artist/RoomMode", h.Scopes.Root)).EffectiveJson == "3",
                "Clearing Tier 1 did not fall back to Tier 2.");

            Ok(h.AuraTools.WithdrawDefaultOverride("Artist/RoomMode"));
            Assert(Ok(h.Artist.GetEffectiveSetting("Artist/RoomMode", h.Scopes.Root)).Source == SettingSource.ProviderDefault &&
                Ok(h.Artist.GetEffectiveSetting("Artist/RoomMode", h.Scopes.Root)).EffectiveJson == "2",
                "Withdrawing Tier 2 did not fall back to Tier 3 config.");
        }
    }

    private static void CheckManagerLifecycleNotificationsAndNegativeCases(string root)
    {
        using (var h = new Harness(root))
        {
            Ok(h.Artist.RegisterSetting(Volume()));
            Ok(h.Artist.RegisterSetting(Mode()));
            Ok(h.Artist.RegisterSetting(InternalFlag()));
            string hiddenKey = Ok(h.Artist.RegisterSetting(HiddenText()));

            // Negative cases: unauthorized callers, self-provider, invalid inputs.
            Fail(h.Artist.DeclareDefaultOverride("Terrias/Foo", "true"), CoreErrorCode.NotAuthorized);
            Fail(h.Tools.WithdrawDefaultOverride("Artist/Volume"), CoreErrorCode.NotAuthorized);
            Fail(h.AuraTools.DeclareDefaultOverride("AuraTools/OwnSetting", "true"), CoreErrorCode.InvalidInput);
            Fail(h.AuraTools.DeclareDefaultOverride("InvalidKey", "true"), CoreErrorCode.InvalidInput);
            Fail(h.AuraTools.DeclareDefaultOverride("Artist/Volume", "{bad"), CoreErrorCode.InvalidInput);
            Fail(h.Tools.ReloadConfig("Artist"), CoreErrorCode.NotAuthorized);

            // Private/non-manageable settings cannot be overridden by AuraTools regardless of order.
            Ok(h.AuraTools.DeclareDefaultOverride("Artist/Internal", "false"));
            Ok(h.AuraTools.DeclareDefaultOverride(hiddenKey, "\"hijacked\""));
            Assert(Ok(h.Artist.GetEffectiveSetting("Artist/Internal", h.Scopes.Root)).EffectiveJson == "true",
                "Non-manageable setting was overridden by AuraTools.");
            Assert(Ok(h.Artist.GetEffectiveSetting(hiddenKey, h.Scopes.Root)).EffectiveJson == "\"secret\"",
                "Private setting was overridden by AuraTools.");
            Fail(h.AuraTools.GetDefaultOverride(hiddenKey), CoreErrorCode.NotAuthorized);

            // Invalid value type/range/choice in AuraTools override is ignored safely.
            Ok(h.AuraTools.DeclareDefaultOverride("Artist/Volume", "999"));
            Assert(Ok(h.Artist.GetEffectiveSetting("Artist/Volume", h.Scopes.Root)).EffectiveJson == "6" &&
                Ok(h.Artist.GetEffectiveSetting("Artist/Volume", h.Scopes.Root)).Source == SettingSource.ProviderDefault,
                "Out-of-range AuraTools override was applied.");

            // Change notifications for ObserveDefaultOverrides and ObserveSettings + ExecutionGuard.
            int overrideEvents = 0;
            int settingEvents = 0;
            CoreErrorCode? reentrantError = null;
            IReadOnlyList<DefaultOverrideDeclaration>? lastOverrides = null;
            using var overrideWatch = Ok(h.AuraTools.ObserveDefaultOverrides(list =>
            {
                overrideEvents++;
                lastOverrides = list;
                var nested = h.AuraTools.DeclareDefaultOverride("Artist/Mode", "\"c\"");
                if (!nested.IsSuccess) reentrantError = nested.Error.Code;
            }));
            using var settingsWatch = Ok(h.Artist.ObserveSettings(h.Scopes.Root, _ => settingEvents++));

            Assert(overrideEvents == 1 && settingEvents == 1 && reentrantError == CoreErrorCode.NotAuthorized,
                "Observer baseline or ExecutionGuard failed.");

            int beforeOverrideEvents = overrideEvents;
            int beforeSettingEvents = settingEvents;
            Ok(h.AuraTools.DeclareDefaultOverride("Artist/Volume", "3"));
            Assert(overrideEvents == beforeOverrideEvents + 1 && settingEvents == beforeSettingEvents + 1 &&
                lastOverrides!.Any(x => x.Key == "Artist/Volume" && x.ValueJson == "3"),
                "DeclareDefaultOverride did not fire change notifications.");

            // Idempotent declare must not emit duplicate events.
            Ok(h.AuraTools.DeclareDefaultOverride("Artist/Volume", "3"));
            Assert(overrideEvents == beforeOverrideEvents + 1 && settingEvents == beforeSettingEvents + 1,
                "Idempotent DeclareDefaultOverride fired redundant notifications.");

            // Synchronous effective value query reflects override immediately.
            var volSnap = Ok(h.Artist.GetEffectiveSetting("Artist/Volume", h.Scopes.Root));
            Assert(volSnap.EffectiveJson == "3" && volSnap.Source == SettingSource.DefaultOverride,
                "Synchronous GetEffectiveSetting did not reflect declared override.");

            // Player saves explicit override on Mode while AuraTools has override "b".
            Ok(h.AuraTools.DeclareDefaultOverride("Artist/Mode", "\"b\""));
            var modeBefore = Ok(h.Artist.GetEffectiveSetting("Artist/Mode", h.Scopes.Root));
            var tx = h.Begin("save player mode");
            Ok(h.AuraTools.SetPlayerOverride(tx, "Artist/Mode", modeBefore.Revision, "\"c\""));
            Ok(h.Operations.Commit(tx));

            // Closing AuraTools withdraws its default overrides, reverts Volume, and preserves player's Mode override.
            h.AuraToolsAccess.Close();
            Fail(h.AuraTools.DeclareDefaultOverride("Artist/Volume", "2"), CoreErrorCode.ScopeClosed);
            Assert(Ok(h.Artist.GetEffectiveSetting("Artist/Volume", h.Scopes.Root)).EffectiveJson == "6" &&
                Ok(h.Artist.GetEffectiveSetting("Artist/Volume", h.Scopes.Root)).Source == SettingSource.ProviderDefault,
                "Closing AuraTools did not revert non-overridden setting to provider default.");
            Assert(Ok(h.Artist.GetEffectiveSetting("Artist/Mode", h.Scopes.Root)).EffectiveJson == "\"c\"" &&
                Ok(h.Artist.GetEffectiveSetting("Artist/Mode", h.Scopes.Root)).Source == SettingSource.PlayerOverride,
                "Closing AuraTools lost player's saved override.");
        }

        // Restarting without AuraTools installed/active still preserves the player's explicit override.
        using (var withoutManager = new Harness(root))
        {
            Ok(withoutManager.Artist.RegisterSetting(Volume()));
            Ok(withoutManager.Artist.RegisterSetting(Mode()));
            Assert(Ok(withoutManager.Artist.GetEffectiveSetting("Artist/Mode", withoutManager.Scopes.Root)).EffectiveJson == "\"c\"" &&
                Ok(withoutManager.Artist.GetEffectiveSetting("Artist/Mode", withoutManager.Scopes.Root)).Source == SettingSource.PlayerOverride,
                "Player override was lost after removing manager across restart.");
            Assert(Ok(withoutManager.Artist.GetEffectiveSetting("Artist/Volume", withoutManager.Scopes.Root)).EffectiveJson == "6" &&
                Ok(withoutManager.Artist.GetEffectiveSetting("Artist/Volume", withoutManager.Scopes.Root)).Source == SettingSource.ProviderDefault,
                "Setting without player override did not stay at provider default without manager.");
        }
    }

    private static void CheckRealUiToConsumption(string root)
    {
        var world = new RoundServices("layered-ui", 1, root, _ => { });
        var ui = world.Bind("AuraTools", "Runtime");
        var terrias = world.Bind("Terrias", "Content");
        var type = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "AuraTools.Runtime")
            .GetType("AuraTools.AuraToolsModule", true)!;
        var module = (ICoreModule)Activator.CreateInstance(type)!;
        try
        {
            Ok(module.Activate(ui));
            Assert(File.Exists(Path.Combine(root, "Config", "AuraTools", "settings.json")),
                "AuraTools module activation did not create Config/AuraTools/settings.json.");

            var uiSettings = Ok(ui.GetService<ISettingsApi>());
            var terriasSettings = Ok(terrias.GetService<ISettingsApi>());

            // AuraTools declares default override before Terrias registers, then Terrias registers.
            Ok(uiSettings.DeclareDefaultOverride("Terrias/Battle.OpeningDirector", "false"));
            Ok(terriasSettings.RegisterSetting(new SettingSpec("Battle.OpeningDirector", "战斗开场演出", SettingValueKind.Boolean, "true")));
            Ok(terriasSettings.RegisterSetting(new SettingSpec("Visual.SolarOrbit", "乌娜的战斗轨道火", SettingValueKind.Boolean, "false")));
            Ok(uiSettings.DeclareDefaultOverride("Terrias/Visual.SolarOrbit", "true"));

            // Open real SettingsPanel -> MOD内容设置 -> verify switch shows AuraTools override value (false).
            Ok(world.Views.Navigation!.Settings());
            ViewHost.Instance Page() => Ok(world.Views.Mount(
                world.Views.Visible(ViewSurface.SettingsPage).Single(v => v.Id.LocalId == "SettingsPanel"), world.Scopes.Root));
            Ok(world.Views.Input(Page(), "Category/extensions"));
            Ok(world.Views.Input(Page(), "Fold/extensions/provider.Terrias"));

            string toggleKey = Page().Components.Keys.Single(k => k.StartsWith("Toggle/Terrias/Battle.OpeningDirector@", StringComparison.Ordinal));
            Assert(!Page().Components[toggleKey].Selected, "Real UI switch did not display AuraTools default override.");

            // Player toggles switch in real UI -> commits PlayerOverride ("true") above AuraTools override.
            Ok(world.Views.Input(Page(), toggleKey));
            var afterToggle = Ok(terriasSettings.GetEffectiveSetting("Terrias/Battle.OpeningDirector", world.Scopes.Root));
            Assert(afterToggle.Source == SettingSource.PlayerOverride && afterToggle.EffectiveJson == "true" &&
                Page().Components[Page().Components.Keys.Single(k => k.StartsWith("Toggle/Terrias/Battle.OpeningDirector@", StringComparison.Ordinal))].Selected,
                "Real UI toggle did not save PlayerOverride.");

            // Unload AuraTools -> player-toggled setting keeps "true", untoggled setting reverts to Terrias default "false".
            module.Deactivate(ModuleStopReason.Reload);
            ui.Close();
            var directorAfterUnload = Ok(terriasSettings.GetEffectiveSetting("Terrias/Battle.OpeningDirector", world.Scopes.Root));
            var orbitAfterUnload = Ok(terriasSettings.GetEffectiveSetting("Terrias/Visual.SolarOrbit", world.Scopes.Root));
            Assert(directorAfterUnload.Source == SettingSource.PlayerOverride && directorAfterUnload.EffectiveJson == "true",
                "Real UI player override did not persist after AuraTools closed.");
            Assert(orbitAfterUnload.Source == SettingSource.ProviderDefault && orbitAfterUnload.EffectiveJson == "false",
                "Untoggled setting did not revert to Terrias default after AuraTools closed.");
        }
        finally
        {
            if (ui.GetService<ISettingsApi>().IsSuccess) module.Deactivate(ModuleStopReason.Reload);
            ui.Close();
            terrias.Close();
            world.Close();
        }
    }
}
