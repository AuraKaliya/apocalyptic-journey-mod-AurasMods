#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Content.Catalog
{
    // Identity is provider/kind/local ID in this runtime. A module holds a share, never the provider's identity.
    internal sealed class CatalogDeclarations<T> where T : class
    {
        internal sealed class Entry
        {
            internal readonly string Key;
            internal readonly T Value;
            internal readonly CatalogHandle Handle;
            internal readonly HashSet<SessionAccess> Holders;
            internal Entry(string key, T value, CatalogHandle handle, HashSet<SessionAccess> holders)
            { Key = key; Value = value; Handle = handle; Holders = holders; }
        }

        private readonly Dictionary<string,Entry> entries = new Dictionary<string,Entry>(StringComparer.Ordinal);
        private readonly Func<T,T,bool> equal;
        private readonly Func<Entry?,Entry?,Result<Unit>> publish;
        private readonly CatalogDeclarationKind kind;
        private readonly Func<Revision> next;
        private readonly Action<string> log;
        private readonly Action? changed;
        internal IEnumerable<Entry> Entries => entries.Values;

        internal CatalogDeclarations(CatalogDeclarationKind kind, Func<T,T,bool> equal, Func<Revision> next,
            Func<Entry?,Entry?,Result<Unit>> publish, Action<string> log, Action? changed = null)
        { this.kind = kind; this.equal = equal; this.next = next; this.publish = publish; this.log = log; this.changed = changed; }

        internal Result<CatalogHandle> Set(SessionAccess access, string key, string localId, T value,
            CatalogHandle? update = null, Revision? expected = null)
        {
            var allowed = access.CheckControl();
            if (!allowed.IsSuccess) return Result<CatalogHandle>.Failure(allowed.Error);
            if (!access.CanDeclare(value))
                return Result<CatalogHandle>.Failure(CoreErrorCode.NotAuthorized,access.Provider+"/"+access.Module+" 无权登记主题 "+localId);
            if (!CatalogRules.Identifier(localId)) return Result<CatalogHandle>.Failure(CoreErrorCode.InvalidInput, "Invalid declaration ID.");
            string full = access.Provider + "/" + key;
            RetryPending(full);
            entries.TryGetValue(full, out var old);
            if (old!=null && old.Holders.Count==0 && update==null && !equal(old.Value,value))
            {
                var removed=Withdraw(old);
                if (!removed.IsSuccess) return Result<CatalogHandle>.Failure(removed.Error);
                old=null;
            }
            if (update != null)
            {
                var guard = Validate(access, old, update, expected);
                if (!guard.IsSuccess) return Result<CatalogHandle>.Failure(guard.Error);
            }
            if (old != null && equal(old.Value, value))
            {
                if (old.Holders.Add(access)) Track(access, full, old.Handle.Lease);
                return Result<CatalogHandle>.Success(old.Handle);
            }
            if (old != null && update == null)
                return Result<CatalogHandle>.Failure(CoreErrorCode.Conflict, "Existing declaration differs: " + full);
            var handle = new CatalogHandle(old?.Handle.Lease ?? Guid.NewGuid(), access.Provider, kind, localId, next());
            var holders = old?.Holders ?? new HashSet<SessionAccess>();
            var added = new Entry(full, value, handle, holders);
            var result = publish(old, added);
            if (!result.IsSuccess) return Result<CatalogHandle>.Failure(result.Error);
            entries[full] = added;
            if (holders.Add(access)) Track(access, full, added.Handle.Lease);
            changed?.Invoke();
            return Result<CatalogHandle>.Success(handle);
        }

        internal Result<Unit> Remove(SessionAccess access, CatalogHandle handle, Revision expected)
        {
            var allowed = access.CheckControl();
            if (!allowed.IsSuccess) return allowed;
            var entry = handle == null ? null : entries.Values.FirstOrDefault(x => x.Handle.Lease == handle.Lease);
            var guard = Validate(access, entry, handle, expected);
            if (!guard.IsSuccess) return guard;
            RetryPending(entry!.Key);
            return Release(access, entry!);
        }

        private Result<Unit> Validate(SessionAccess access, Entry? entry, CatalogHandle? handle, Revision? expected)
        {
            if (handle == null || handle.Kind != kind) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Invalid declaration handle.");
            if (!handle.Provider.Equals(access.Provider)) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Another provider owns this declaration.");
            if (entry == null || entry.Handle.Lease != handle.Lease) return Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "Declaration no longer exists.");
            if (entry.Holders.Count!=0 && !entry.Holders.Contains(access)) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Module does not hold this declaration.");
            if (!expected.HasValue || !entry.Handle.Revision.Equals(expected.Value))
                return Result<Unit>.Failure(new CoreError(CoreErrorCode.StaleRevision, "Declaration changed.", "revision", entry.Handle.Revision.Value, null));
            return Result<Unit>.Success(Unit.Value);
        }

        private Result<Unit> Release(SessionAccess access, Entry entry)
        {
            if (entry.Holders.Count > 1) { entry.Holders.Remove(access); return Result<Unit>.Success(Unit.Value); }
            return Withdraw(entry);
        }
        private Result<Unit> Withdraw(Entry entry)
        {
            var result = publish(entry, null);
            if (!result.IsSuccess) return result;
            entry.Holders.Clear(); entries.Remove(entry.Key);
            changed?.Invoke();
            return Result<Unit>.Success(Unit.Value);
        }
        // A failed native withdrawal remains represented until an equivalent declaration adopts it or a later write restores it.
        private void RetryPending(string except)
        {
            foreach (var pending in entries.Values.Where(e=>e.Holders.Count==0 && e.Key!=except).ToArray())
            {
                var result=Withdraw(pending);
                if (!result.IsSuccess) Diag.For(log, "content.cleanup-pending")?.Write(("declaration", pending.Key), ("reason", result.Error.Message));
            }
        }

        private void Track(SessionAccess access, string full, Guid lease) => access.OnClose(() =>
        {
            if (!entries.TryGetValue(full, out var entry) || entry.Handle.Lease != lease || !entry.Holders.Remove(access) || entry.Holders.Count!=0) return;
            var result = Withdraw(entry);
            if (!result.IsSuccess) Diag.For(log, "content.cleanup-pending")?.Write(("declaration", full), ("reason", result.Error.Message));
        });
    }

    internal static class CatalogRules
    {
        internal static bool Identifier(string? text) => !string.IsNullOrWhiteSpace(text) && text!.Length <= 160 &&
            text != "." && text != ".." && text.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.');
        internal static bool FieldsEqual(IReadOnlyDictionary<string,string> left, IReadOnlyDictionary<string,string> right) =>
            left.Count == right.Count && left.All(x => right.TryGetValue(x.Key, out var value) && x.Value == value);
        internal static bool Equal(ContentDefinition a, ContentDefinition b) =>
            a.Kind == b.Kind && a.LocalId == b.LocalId && a.PackageRow?.FileStem == b.PackageRow?.FileStem &&
            a.PackageRow?.RowId == b.PackageRow?.RowId && FieldsEqual(a.Fields,b.Fields) && a.Requires.SequenceEqual(b.Requires);
        internal static bool Equal(CardTableOverride a, CardTableOverride b) => a.LocalId == b.LocalId &&
            a.NativeId == b.NativeId && FieldsEqual(a.Fields,b.Fields);
        internal static bool Equal(ResourceDescriptor a, ResourceDescriptor b) => a.LocalId == b.LocalId && a.Kind == b.Kind &&
            Equals(a.Version,b.Version) && a.PackagePath == b.PackagePath && a.Sha256 == b.Sha256 && a.Policy == b.Policy &&
            a.Dependencies.SequenceEqual(b.Dependencies);
    }
}
