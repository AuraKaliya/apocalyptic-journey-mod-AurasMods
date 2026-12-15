using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Settings
{
    internal sealed partial class SettingsService
    {
        private const string ConfigFormat = "Aura.ProviderConfig";
        private const int ConfigSchemaVersion = 1;
        private static readonly string[] WindowsReservedNames =
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        private string? configRoot;
        private readonly Dictionary<string, ProviderConfigState> providerConfigs = new Dictionary<string, ProviderConfigState>(StringComparer.Ordinal);

        private sealed class ConfigEntry
        {
            internal readonly bool HasValue;
            internal readonly string? ValueJson;
            internal ConfigEntry(bool hasValue, string? valueJson)
            {
                HasValue = hasValue;
                ValueJson = valueJson;
            }
        }

        private sealed class ProviderConfigState
        {
            internal readonly string Provider;
            internal readonly string Relative;
            internal readonly string CorruptRelative;
            internal string LastDigest = "";
            internal JObject Document;
            internal readonly Dictionary<string, ConfigEntry> Entries = new Dictionary<string, ConfigEntry>(StringComparer.Ordinal);
            internal readonly HashSet<string> LoggedFallbacks = new HashSet<string>(StringComparer.Ordinal);

            internal ProviderConfigState(string provider, string relative, string corruptRelative, JObject document)
            {
                Provider = provider;
                Relative = relative;
                CorruptRelative = corruptRelative;
                Document = document;
            }
        }

        private int configBatch;
        private readonly HashSet<string> checkedProviders=new(StringComparer.Ordinal);
        private readonly HashSet<string> readBlocked=new(StringComparer.Ordinal);
        private readonly HashSet<ProviderConfigState> pendingWrites=new();
        internal IDisposable BatchConfiguration()
        {
            configBatch++;
            return new ReleaseAction(()=>
            {
                if(--configBatch!=0)return;
                checkedProviders.Clear();
                foreach(var state in pendingWrites)WriteProviderConfig(state);
                pendingWrites.Clear();
            });
        }

        private void InitializeConfigRoot(string? explicitRoot, SystemFileStore files)
        {
            if (!string.IsNullOrWhiteSpace(explicitRoot))
            {
                configRoot = Path.GetFullPath(explicitRoot);
                return;
            }
            configRoot = files.DataRoot;
        }

        private static string ProviderConfigSegment(string provider)
        {
            if (!string.IsNullOrWhiteSpace(provider) &&
                provider == provider.Trim() &&
                provider != "." &&
                provider != ".." &&
                !provider.EndsWith(".", StringComparison.Ordinal) &&
                !provider.EndsWith(" ", StringComparison.Ordinal) &&
                provider.IndexOfAny(new[] { '/', '\\', ':' }) < 0 &&
                provider.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
            {
                int dot = provider.IndexOf('.');
                string stem = dot >= 0 ? provider.Substring(0, dot) : provider;
                if (!WindowsReservedNames.Any(r => string.Equals(r, stem, StringComparison.OrdinalIgnoreCase)))
                    return provider;
            }
            return "_" + AtomicFileStore.Key(provider).Substring(0, 16);
        }

        private static string ConfigRelativePath(string provider) => "Config/" + ProviderConfigSegment(provider) + "/settings.json";
        private static string ConfigCorruptPath(string provider) => "Config/" + ProviderConfigSegment(provider) + "/settings.json.corrupt";

        private static JObject EmptyConfigDocument(string provider) => new JObject
        {
            ["format"] = ConfigFormat,
            ["schemaVersion"] = ConfigSchemaVersion,
            ["provider"] = provider,
            ["settings"] = new JObject()
        };

        private static JObject BuildMetadata(SettingSpec spec, string normalizedDefault)
        {
            var entry = new JObject
            {
                ["title"] = spec.Title,
                ["kind"] = spec.Kind.ToString(),
                ["writer"] = spec.Writer.ToString(),
                ["default"] = OperationJournal.Parse(normalizedDefault)
            };
            if (spec.Minimum.HasValue) entry["minimum"] = spec.Minimum.Value;
            if (spec.Maximum.HasValue) entry["maximum"] = spec.Maximum.Value;
            if (spec.Choices.Count > 0) entry["choices"] = new JArray(spec.Choices);
            if (spec.NativeResource != null) entry["nativeResource"] = spec.NativeResource;
            return entry;
        }

        private static bool SyncMetadata(JObject target, SettingSpec spec, string normalizedDefault)
        {
            bool changed = false;
            var expected = BuildMetadata(spec, normalizedDefault);
            foreach (var prop in expected.Properties())
            {
                if (!JToken.DeepEquals(target[prop.Name], prop.Value))
                {
                    target[prop.Name] = prop.Value.DeepClone();
                    changed = true;
                }
            }
            foreach (string optional in new[] { "minimum", "maximum", "choices", "nativeResource" })
            {
                if (expected[optional] == null && target.Remove(optional))
                    changed = true;
            }
            return changed;
        }

        private static void IndexConfigEntries(ProviderConfigState state)
        {
            state.Entries.Clear();
            var settingsObj = state.Document["settings"] as JObject;
            if (settingsObj == null) return;
            foreach (var prop in settingsObj.Properties())
            {
                if (prop.Value is JObject obj && obj.TryGetValue("value", StringComparison.Ordinal, out var valueToken))
                    state.Entries[prop.Name] = new ConfigEntry(true, valueToken.ToString(Formatting.None));
                else
                    state.Entries[prop.Name] = new ConfigEntry(false, null);
            }
        }

        private ProviderConfigState? LoadOrRefreshProviderConfig(string provider, bool checkDisk, out bool recoveredOrChanged)
        {
            recoveredOrChanged = false;
            if (configRoot == null) return null;

            bool cached = providerConfigs.TryGetValue(provider, out var state);
            if (cached && !checkDisk) return state;
            if(configBatch!=0&&!checkedProviders.Add(provider))return state;
            readBlocked.Remove(provider);

            string relative = ConfigRelativePath(provider);
            string corruptRelative = ConfigCorruptPath(provider);
            string path = AtomicFileStore.Resolve(configRoot, relative);

            byte[]? diskBytes = null;
            string diskDigest = "";
            if (File.Exists(path))
            {
                try
                {
                    diskBytes = File.ReadAllBytes(path);
                    diskDigest = AtomicFileStore.Digest(diskBytes);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    readBlocked.Add(provider);
                    Diag.For(log, "settings.config.read-failed")?.Write(("provider", provider), ("reason", ex.GetBaseException().Message));
                    return state;
                }
            }

            if (cached && diskDigest == state!.LastDigest)
                return state;

            if (diskBytes == null)
            {
                if (cached)
                {
                    state!.Document = EmptyConfigDocument(provider);
                    state.Entries.Clear();
                    state.LoggedFallbacks.Clear();
                    state.LastDigest = "";
                    recoveredOrChanged = true;
                }
                return state;
            }

            if (TryParseConfigDocument(provider, diskBytes, out var parsedDoc, out string? errorReason))
            {
                if (state == null)
                {
                    state = new ProviderConfigState(provider, relative, corruptRelative, parsedDoc!);
                    providerConfigs[provider] = state;
                }
                else
                {
                    state.Document = parsedDoc!;
                    state.LoggedFallbacks.Clear();
                }
                state.LastDigest = diskDigest;
                IndexConfigEntries(state);
                recoveredOrChanged = cached;
                return state;
            }

            // Whole-file corruption recovery: back up broken content, rebuild from active declarations, and persist.
            BackupCorruptConfig(provider, corruptRelative, diskBytes);
            Diag.For(log, "settings.config.recovered")?.Write(("provider", provider), ("reason", errorReason ?? "Invalid config document."));
            if (state == null)
            {
                state = new ProviderConfigState(provider, relative, corruptRelative, EmptyConfigDocument(provider));
                providerConfigs[provider] = state;
            }
            else
            {
                state.Document = EmptyConfigDocument(provider);
                state.Entries.Clear();
                state.LoggedFallbacks.Clear();
            }
            PopulateRegisteredDefaults(provider, state);
            WriteProviderConfig(state);
            recoveredOrChanged = true;
            return state;
        }

        private static bool TryParseConfigDocument(string provider, byte[] bytes, out JObject? document, out string? reason)
        {
            document = null;
            reason = null;
            try
            {
                string json = AtomicFileStore.ReadUtf8(bytes);
                if (OperationJournal.Parse(json) is not JObject obj)
                {
                    reason = "Config root must be a JSON object.";
                    return false;
                }
                if ((string?)obj["format"] != ConfigFormat)
                {
                    reason = "Invalid or missing config format.";
                    return false;
                }
                if (obj["schemaVersion"]?.Type != JTokenType.Integer || (int)obj["schemaVersion"]! != ConfigSchemaVersion)
                {
                    reason = "Unsupported config schemaVersion.";
                    return false;
                }
                if ((string?)obj["provider"] != provider)
                {
                    reason = "Config provider mismatch.";
                    return false;
                }
                if (obj["settings"] is not JObject)
                {
                    reason = "Missing settings object.";
                    return false;
                }
                document = obj;
                return true;
            }
            catch (Exception ex) when (ex is JsonException || ex is InvalidDataException || ex is ArgumentException ||
                ex is FormatException || ex is OverflowException || ex is InvalidCastException)
            {
                reason = ex.GetBaseException().Message;
                return false;
            }
        }

        private void BackupCorruptConfig(string provider, string corruptRelative, byte[] diskBytes)
        {
            if (configRoot == null || diskBytes.Length == 0) return;
            try
            {
                string backupPath = AtomicFileStore.Resolve(configRoot, corruptRelative);
                AtomicFileStore.Write(backupPath, diskBytes);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                readBlocked.Add(provider);
                Diag.For(log, "settings.config.backup-failed")?.Write(("provider", provider), ("reason", ex.GetBaseException().Message));
            }
        }

        private void PopulateRegisteredDefaults(string provider, ProviderConfigState state)
        {
            var settingsObj = (JObject)state.Document["settings"]!;
            foreach (var pair in declarations.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (Provider(pair.Key) != provider) continue;
                var spec = pair.Value.Spec;
                var valid = spec.Kind == SettingValueKind.Resource && spec.DefaultJson?.Trim() == "null"
                    ? Result<string>.Success("null")
                    : Value(spec, spec.DefaultJson!);
                if (!valid.IsSuccess) continue;
                var entry = BuildMetadata(spec, valid.Value);
                entry["value"] = OperationJournal.Parse(valid.Value);
                settingsObj[spec.LocalId] = entry;
            }
            IndexConfigEntries(state);
        }

        private void WriteProviderConfig(ProviderConfigState state)
        {
            if (configRoot == null||readBlocked.Contains(state.Provider)) return;
            if(configBatch!=0){pendingWrites.Add(state);return;}
            try
            {
                string path = AtomicFileStore.Resolve(configRoot, state.Relative);
                byte[] bytes = AtomicFileStore.Utf8(state.Document.ToString(Formatting.Indented));
                AtomicFileStore.Write(path, bytes);
                state.LastDigest = AtomicFileStore.Digest(bytes);
                state.LoggedFallbacks.Clear();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                Diag.For(log, "settings.config.write-failed")?.Write(("provider", state.Provider), ("reason", ex.GetBaseException().Message));
            }
        }

        private bool EnsureProviderSetting(string provider, SettingSpec spec, string normalizedDefault)
        {
            if (configRoot == null) return false;
            var state = LoadOrRefreshProviderConfig(provider, checkDisk: true, out bool recoveredOrChanged);
            if (state == null)
            {
                state = new ProviderConfigState(provider, ConfigRelativePath(provider), ConfigCorruptPath(provider), EmptyConfigDocument(provider));
                providerConfigs[provider] = state;
            }

            var settingsObj = (JObject)state.Document["settings"]!;
            bool dirty = state.LastDigest.Length == 0;
            var existingToken = settingsObj[spec.LocalId];

            if (existingToken == null)
            {
                var entry = BuildMetadata(spec, normalizedDefault);
                entry["value"] = OperationJournal.Parse(normalizedDefault);
                settingsObj[spec.LocalId] = entry;
                state.Entries[spec.LocalId] = new ConfigEntry(true, normalizedDefault);
                dirty = true;
            }
            else if (existingToken is JObject existingObj)
            {
                if (!existingObj.TryGetValue("value", StringComparison.Ordinal, out var valueToken))
                {
                    existingObj["value"] = OperationJournal.Parse(normalizedDefault);
                    state.Entries[spec.LocalId] = new ConfigEntry(true, normalizedDefault);
                    dirty = true;
                }
                if (SyncMetadata(existingObj, spec, normalizedDefault))
                    dirty = true;
            }
            else
            {
                // Preserve malformed user token on disk while keeping per-field fallback active in memory.
                state.Entries[spec.LocalId] = new ConfigEntry(false, null);
            }

            if (dirty) WriteProviderConfig(state);
            return dirty || recoveredOrChanged;
        }

        private bool TryResolveConfigDefault(SessionAccess access, SettingSpec? spec, string provider, ScopeRef scope, bool checkDisk, out string? configJson)
        {
            configJson = null;
            if (spec == null || configRoot == null) return false;

            var state = LoadOrRefreshProviderConfig(provider, checkDisk, out _);
            if (state == null || !state.Entries.TryGetValue(spec.LocalId, out var entry))
                return false;

            if (!entry.HasValue || entry.ValueJson == null)
            {
                if (state.LoggedFallbacks.Add(spec.LocalId))
                    Diag.For(log, "settings.config.field-fallback")?.Write(("provider", provider), ("key", spec.LocalId), ("reason", "Missing or malformed field entry."));
                return false;
            }

            if (spec.Kind == SettingValueKind.Resource && entry.ValueJson == "null")
            {
                if (spec.DefaultJson?.Trim() == "null") return false;
                if (state.LoggedFallbacks.Add(spec.LocalId))
                    Diag.For(log, "settings.config.field-fallback")?.Write(("provider", provider), ("key", spec.LocalId), ("reason", "Null value for non-nullable resource setting."));
                return false;
            }

            var valid = Value(spec, entry.ValueJson);
            if (!valid.IsSuccess)
            {
                if (state.LoggedFallbacks.Add(spec.LocalId))
                    Diag.For(log, "settings.config.field-fallback")?.Write(("provider", provider), ("key", spec.LocalId), ("reason", valid.Error.Message));
                return false;
            }

            if (!Available(access, spec, valid.Value, scope))
                return false;

            configJson = valid.Value;
            return true;
        }

        private bool ReloadProviderConfigs(string? providerFilter)
        {
            if (configRoot == null) return false;
            var targets = new HashSet<string>(StringComparer.Ordinal);
            if (providerFilter != null)
            {
                targets.Add(providerFilter);
            }
            else
            {
                foreach (var p in providerConfigs.Keys) targets.Add(p);
                foreach (var k in declarations.Keys) targets.Add(Provider(k));
            }
            bool anyChanged = false;
            foreach (string provider in targets)
            {
                var before = providerConfigs.TryGetValue(provider, out var prev) ? prev.LastDigest : "";
                var state = LoadOrRefreshProviderConfig(provider, checkDisk: true, out bool changed);
                if (changed || (state != null && state.LastDigest != before))
                    anyChanged = true;
            }
            return anyChanged;
        }
    }
}
