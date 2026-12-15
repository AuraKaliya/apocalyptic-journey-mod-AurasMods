using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Settings
{
    internal sealed partial class SettingsService
    {
        private const string DefaultOverrideManagerProvider = "AuraTools";

        private sealed class DefaultOverrideEntry
        {
            internal readonly string Key;
            internal readonly string ValueJson;
            internal readonly Revision Revision;
            internal readonly ProviderId Declarer;
            internal readonly HashSet<SessionAccess> Holders = new HashSet<SessionAccess>();

            internal DefaultOverrideEntry(string key, string valueJson, Revision revision, ProviderId declarer)
            {
                Key = key;
                ValueJson = valueJson;
                Revision = revision;
                Declarer = declarer;
            }

            internal DefaultOverrideDeclaration ToDto() => new DefaultOverrideDeclaration(Key, ValueJson, Revision, Declarer);
        }

        private readonly Dictionary<string, DefaultOverrideEntry> defaultOverrides = new Dictionary<string, DefaultOverrideEntry>(StringComparer.Ordinal);
        private long nextOverrideRevision;
        private event Action? DefaultOverridesChanged;

        private static bool IsDefaultOverrideManager(SessionAccess access) =>
            string.Equals(access.Provider.Value, DefaultOverrideManagerProvider, StringComparison.Ordinal);

        private void NotifyDefaultOverridesChanged()
        {
            DefaultOverridesChanged?.Invoke();
            ResourcesChanged();
        }

        private void ReleaseDefaultOverrides(SessionAccess access)
        {
            bool changed = false;
            foreach (var pair in defaultOverrides.ToArray())
            {
                if (pair.Value.Holders.Remove(access) && pair.Value.Holders.Count == 0)
                {
                    defaultOverrides.Remove(pair.Key);
                    changed = true;
                }
            }
            if (changed) NotifyDefaultOverridesChanged();
        }

        private Result<DefaultOverrideDeclaration> DeclareDefaultOverride(SessionAccess access, string key, string valueJson)
        {
            var allowed = access.CheckControl();
            if (!allowed.IsSuccess) return Result<DefaultOverrideDeclaration>.Failure(allowed.Error);
            if (!IsDefaultOverrideManager(access))
                return Result<DefaultOverrideDeclaration>.Failure(CoreErrorCode.NotAuthorized, "Only AuraTools may declare cross-provider default overrides.");
            if (!Qualified(key) || valueJson == null)
                return Result<DefaultOverrideDeclaration>.Failure(CoreErrorCode.InvalidInput, "A qualified setting key and JSON value are required.");
            if (string.Equals(Provider(key), access.Provider.Value, StringComparison.Ordinal))
                return Result<DefaultOverrideDeclaration>.Failure(CoreErrorCode.InvalidInput, "Use the provider's own setting declaration or config file for own keys.");

            string normalized;
            try
            {
                normalized = OperationJournal.Parse(valueJson).ToString(Formatting.None);
            }
            catch (Exception ex) when (ex is JsonException || ex is ArgumentException || ex is FormatException ||
                ex is OverflowException || ex is InvalidCastException || ex is System.IO.InvalidDataException)
            {
                return Result<DefaultOverrideDeclaration>.Failure(CoreErrorCode.InvalidInput, ex.Message);
            }

            if (defaultOverrides.TryGetValue(key, out var existing) && string.Equals(existing.ValueJson, normalized, StringComparison.Ordinal))
            {
                existing.Holders.Add(access);
                return Result<DefaultOverrideDeclaration>.Success(existing.ToDto());
            }

            var next = new DefaultOverrideEntry(key, normalized, new Revision(++nextOverrideRevision), access.Provider);
            next.Holders.Add(access);
            defaultOverrides[key] = next;
            Diag.For(log, "settings.override.declared")?.Write(("provider", access.Provider), ("key", key), ("revision", next.Revision.Value));
            NotifyDefaultOverridesChanged();
            return Result<DefaultOverrideDeclaration>.Success(next.ToDto());
        }

        private Result<Unit> WithdrawDefaultOverride(SessionAccess access, string key)
        {
            var allowed = access.CheckControl();
            if (!allowed.IsSuccess) return allowed;
            if (!IsDefaultOverrideManager(access))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Only AuraTools may withdraw cross-provider default overrides.");
            if (!Qualified(key))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Settings use Provider/LocalId.");

            if (defaultOverrides.TryGetValue(key, out var existing))
            {
                existing.Holders.Remove(access);
                if (existing.Holders.Count == 0)
                {
                    defaultOverrides.Remove(key);
                    Diag.For(log, "settings.override.withdrawn")?.Write(("provider", access.Provider), ("key", key));
                    NotifyDefaultOverridesChanged();
                }
            }
            return Result<Unit>.Success(Unit.Value);
        }

        private bool IsVisibleOverride(SessionAccess access, string key) =>
            !declarations.TryGetValue(key, out var decl) ||
            string.Equals(Provider(key), access.Provider.Value, StringComparison.Ordinal) ||
            decl.Spec.VisibleToOtherProviders;

        private Result<DefaultOverrideDeclaration?> GetDefaultOverride(SessionAccess access, string key)
        {
            var live = access.CheckRead(access.Runtime);
            if (!live.IsSuccess) return Result<DefaultOverrideDeclaration?>.Failure(live.Error);
            if (!Qualified(key)) return Result<DefaultOverrideDeclaration?>.Failure(CoreErrorCode.InvalidInput, "Settings use Provider/LocalId.");
            if (!IsVisibleOverride(access, key))
                return Result<DefaultOverrideDeclaration?>.Failure(CoreErrorCode.NotAuthorized, "This setting is private to its provider.");
            return Result<DefaultOverrideDeclaration?>.Success(defaultOverrides.TryGetValue(key, out var entry) ? entry.ToDto() : null);
        }

        private Result<IReadOnlyList<DefaultOverrideDeclaration>> ListDefaultOverrides(SessionAccess access)
        {
            var live = access.CheckRead(access.Runtime);
            if (!live.IsSuccess) return Result<IReadOnlyList<DefaultOverrideDeclaration>>.Failure(live.Error);
            var list = defaultOverrides.Values
                .Where(e => IsVisibleOverride(access, e.Key))
                .OrderBy(e => e.Key, StringComparer.Ordinal)
                .Select(e => e.ToDto())
                .ToArray();
            return Result<IReadOnlyList<DefaultOverrideDeclaration>>.Success(Array.AsReadOnly(list));
        }

        private Result<IDisposable> ObserveDefaultOverrides(SessionAccess access, Action<IReadOnlyList<DefaultOverrideDeclaration>> listener)
        {
            var initial = ListDefaultOverrides(access);
            if (!initial.IsSuccess) return Result<IDisposable>.Failure(initial.Error);
            if (listener == null) return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput, "Missing override observer.");

            bool active = true;
            static string Fingerprint(IReadOnlyList<DefaultOverrideDeclaration> values) =>
                new JArray(values.Select(v => new JArray(v.Key, v.ValueJson, v.Revision.Value, v.Declarer.Value))).ToString(Formatting.None);

            string previous = Fingerprint(initial.Value);
            void Send(IReadOnlyList<DefaultOverrideDeclaration> values)
            {
                try
                {
                    using var guard = ExecutionGuard.Restrict(access);
                    listener(values);
                }
                catch (Exception ex)
                {
                    Diag.For(log, "settings.override-observer-failed")?.Write(("provider", access.Provider), ("reason", ex.GetBaseException()));
                }
            }

            void HandleChange()
            {
                if (!active) return;
                var next = ListDefaultOverrides(access);
                if (!next.IsSuccess) return;
                string current = Fingerprint(next.Value);
                if (current == previous) return;
                previous = current;
                Send(next.Value);
            }

            Action? release = null;
            release = () =>
            {
                if (!active) return;
                active = false;
                DefaultOverridesChanged -= HandleChange;
                Changed -= HandleChange;
                access.RemoveCleanup(release!);
            };

            DefaultOverridesChanged += HandleChange;
            Changed += HandleChange;
            access.OnClose(release);
            Send(initial.Value);
            return Result<IDisposable>.Success(new ReleaseAction(release));
        }

        private bool TryResolveDefaultOverride(SessionAccess access, string key, SettingSpec? spec, ScopeRef scope,
            out string? declaredOverrideJson, out string? effectiveOverrideJson)
        {
            declaredOverrideJson = null;
            effectiveOverrideJson = null;
            if (spec == null || !spec.VisibleToOtherProviders || !spec.Manageable) return false;
            if (!defaultOverrides.TryGetValue(key, out var entry)) return false;
            var valid = Value(spec, entry.ValueJson);
            if (!valid.IsSuccess) return false;
            declaredOverrideJson = valid.Value;
            if (!Available(access, spec, valid.Value, scope)) return false;
            effectiveOverrideJson = valid.Value;
            return true;
        }
    }
}
