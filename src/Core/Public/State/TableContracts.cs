using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.State
{
    public enum FieldKind { Text, Integer, Number, Boolean }
    public enum TableAuthority { LocalOwner, Host }
    public enum RowChange { Insert, Update, Delete }
    public enum StateUpdateKind { Baseline, Rebased, Committed }

    /// <summary>Required fields with no default must be present on insert. Only scalar values cross the state boundary.</summary>
    public sealed class TableField
    {
        public string Name { get; }
        public FieldKind Kind { get; }
        public bool Required { get; }
        public object? DefaultValue { get; }
        public bool PublicRead { get; }
        public bool PublicWrite { get; }
        public TableField(string name, FieldKind kind, bool required = true, object? defaultValue = null,
            bool publicRead = true, bool publicWrite = false)
        {
            Name = name; Kind = kind; Required = required; DefaultValue = defaultValue;
            PublicRead = publicRead; PublicWrite = publicWrite;
        }
    }

    public sealed class TableSchema<TRow>
    {
        public string LocalId { get; }
        public int Version { get; }
        public ScopeKind Lifetime { get; }
        public OwnerKind Owner { get; }
        public TableAuthority Authority { get; }
        public IReadOnlyList<TableField> Fields { get; }
        // Projection is part of the named schema version. Core supplies only fields visible to the reader.
        public Func<IReadOnlyDictionary<string, object?>, TRow> Project { get; }
        public TableSchema(string localId, int version, ScopeKind lifetime, OwnerKind owner, TableAuthority authority,
            IEnumerable<TableField> fields, Func<IReadOnlyDictionary<string, object?>, TRow> project)
        {
            LocalId = localId; Version = version; Lifetime = lifetime; Owner = owner; Authority = authority;
            Fields = Array.AsReadOnly(fields.ToArray()); Project = project;
        }
    }

    public readonly struct TableKey<TRow>
    {
        public ProviderId Provider { get; }
        public string LocalId { get; }
        public TableKey(ProviderId provider, string localId) { Provider = provider; LocalId = localId; }
    }

    public readonly struct TableTarget<TRow>
    {
        public TableKey<TRow> Key { get; }
        public ScopeRef Scope { get; }
        public OwnerRef Owner { get; }
        public TableTarget(TableKey<TRow> key, ScopeRef scope, OwnerRef owner) { Key = key; Scope = scope; Owner = owner; }
    }

    public abstract class StateQuery<TSnapshot>
    {
        internal string Provider { get; }
        internal string Id { get; }
        internal Type RowType { get; }
        public ScopeRef Scope { get; }
        public OwnerRef Owner { get; }
        public IReadOnlyList<string> Fields { get; }
        public IStagingContext? Staged { get; }
        internal StateQuery(string provider, string id, Type rowType, ScopeRef scope, OwnerRef owner,
            IEnumerable<string>? fields, IStagingContext? staged)
        {
            Provider = provider; Id = id; RowType = rowType; Scope = scope; Owner = owner; Staged = staged;
            Fields = Array.AsReadOnly((fields ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        }
    }

    public sealed class TableQuery<TRow> : StateQuery<TableSnapshot<TRow>>
    {
        public TableQuery(TableTarget<TRow> target, IEnumerable<string>? fields = null, IStagingContext? staged = null)
            : base(target.Key.Provider.Value, target.Key.LocalId, typeof(TRow), target.Scope, target.Owner, fields, staged) { }
    }

    public sealed class RowMutation
    {
        public string RowId { get; }
        public RowChange Change { get; }
        public IReadOnlyDictionary<string, object?> Fields { get; }
        public RowMutation(string rowId, RowChange change, IReadOnlyDictionary<string, object?>? fields = null)
        {
            RowId = rowId; Change = change;
            Fields = new ReadOnlyDictionary<string, object?>((fields ?? new Dictionary<string, object?>())
                .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
        }
    }

    public sealed class TablePatch<TRow>
    {
        public IReadOnlyList<RowMutation> Changes { get; }
        public TablePatch(params RowMutation[] changes) => Changes = Array.AsReadOnly((RowMutation[])changes.Clone());
    }

    public sealed class TableSnapshot<TRow>
    {
        public Revision Revision { get; }
        public TableTarget<TRow> Target { get; }
        public IReadOnlyDictionary<string, TRow> Rows { get; }
        internal TableSnapshot(TableTarget<TRow> target, long revision, Dictionary<string, TRow> rows)
        { Target = target; Revision = new Revision(revision); Rows = new ReadOnlyDictionary<string, TRow>(rows); }
    }

    public readonly struct Cursor
    {
        public long Revision { get; }
        internal string Binding { get; }
        internal Cursor(string binding, long revision) { Binding = binding; Revision = revision; }
    }

    public sealed class StateUpdate<TSnapshot>
    {
        public StateUpdateKind Kind { get; }
        public TSnapshot Snapshot { get; }
        public Cursor Before { get; }
        public Cursor After { get; }
        public IReadOnlyList<string> ChangedRows { get; }
        internal StateUpdate(StateUpdateKind kind, TSnapshot snapshot, Cursor before, Cursor after, string[] changes)
        { Kind = kind; Snapshot = snapshot; Before = before; After = after; ChangedRows = Array.AsReadOnly(changes); }
    }

    public sealed class Subscription : IDisposable
    {
        private Action? release;
        internal Subscription(Action release) => this.release = release;
        public void Dispose() => System.Threading.Interlocked.Exchange(ref release, null)?.Invoke();
    }

    public interface IStateApi
    {
        Result<TableKey<TRow>> DefineTable<TRow>(TableSchema<TRow> schema);
        Result<TableSnapshot<TRow>> ReadTable<TRow>(TableQuery<TRow> query);
        Result<StepId> WriteTable<TRow>(IStagingContext write, TableTarget<TRow> target, Revision expected, TablePatch<TRow> changes);
        Result<Subscription> Observe<TSnapshot>(StateQuery<TSnapshot> query, Cursor? after, Action<StateUpdate<TSnapshot>> listener);
    }
}
