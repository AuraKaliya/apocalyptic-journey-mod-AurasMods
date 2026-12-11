using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;

namespace Aura.Core.State.Tables
{
    using Rows = Dictionary<string, Dictionary<string, object?>>;

    internal sealed class TableStore
    {
        private readonly Dictionary<(string, string), Definition> definitions = new Dictionary<(string, string), Definition>();
        private readonly Dictionary<(string, string, ScopeRef, OwnerRef), Cell> cells = new Dictionary<(string, string, ScopeRef, OwnerRef), Cell>();
        private readonly Dictionary<(OperationId, Cell), Draft> drafts = new Dictionary<(OperationId, Cell), Draft>();
        private readonly OperationCoordinator operations;
        private readonly Action<string> log;
        internal TableStore(OperationCoordinator operations, Action<string> log) { this.operations = operations; this.log = log; }
        internal IStateApi Bind(SessionAccess access) => new Service(this, access);
        internal void CloseScope(ScopeRef scope)
        {
            foreach (var pair in cells.Where(p => p.Key.Item3.Equals(scope)).ToArray()) Drop(pair.Key, pair.Value);
        }

        private void Drop((string, string, ScopeRef, OwnerRef) key, Cell cell)
        {
            cell.Alive = false;
            Watch[] observers;
            lock (cell.Observers) observers = cell.Observers.ToArray();
            foreach (var observer in observers) observer.Dispose();
            cells.Remove(key);
        }

        private void ReleaseDefinition((string, string) key, Definition definition, SessionAccess access)
        {
            definition.Owners.Remove(access);
            if (definition.Owners.Count != 0) return;
            definitions.Remove(key);
            foreach (var p in cells.Where(p => p.Key.Item1 == key.Item1 && p.Key.Item2 == key.Item2).ToArray()) Drop(p.Key, p.Value);
        }

        private sealed class Cell
        {
            internal Rows Rows = new Rows(StringComparer.Ordinal);
            internal long Revision;
            internal bool Alive = true;
            internal readonly string Identity = Guid.NewGuid().ToString("N");
            internal readonly List<Watch> Observers = new List<Watch>();
        }
        private sealed class Draft
        {
            internal Rows Rows;
            internal StepId Step;
            internal readonly HashSet<string> Changed = new HashSet<string>(StringComparer.Ordinal);
            internal Draft(Rows rows) => Rows = rows;
        }
        private sealed class Watch : IDisposable
        {
            private Action? release;
            private readonly Action<long, Rows, string[]> notify;
            internal Watch(Action<long, Rows, string[]> notify, Action release) { this.notify = notify; this.release = release; }
            internal void Send(long before, Rows previous, string[] changed)
            {
                if (System.Threading.Volatile.Read(ref release) != null) notify(before, previous, changed);
            }
            public void Dispose() => System.Threading.Interlocked.Exchange(ref release, null)?.Invoke();
        }
        private abstract class Definition
        {
            internal readonly Type Type;
            internal readonly ScopeKind Lifetime;
            internal readonly OwnerKind Owner;
            internal readonly TableAuthority Authority;
            internal readonly int Version;
            internal readonly Dictionary<string, TableField> Fields;
            internal readonly HashSet<SessionAccess> Owners = new HashSet<SessionAccess>();
            protected Definition(Type type, ScopeKind lifetime, OwnerKind owner, TableAuthority authority, int version, IEnumerable<TableField> fields)
            {
                Type = type; Lifetime = lifetime; Owner = owner; Authority = authority; Version = version;
                Fields = fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
            }
            internal bool Equivalent(Definition other) => other.Type == Type && other.Lifetime == Lifetime && other.Owner == Owner &&
                other.Authority == Authority && other.Version == Version && other.Fields.Count == Fields.Count && Fields.All(p =>
                    other.Fields.TryGetValue(p.Key, out var f) && p.Value.Kind == f.Kind && p.Value.Required == f.Required &&
                    p.Value.PublicRead == f.PublicRead && p.Value.PublicWrite == f.PublicWrite && Equals(p.Value.DefaultValue, f.DefaultValue));
            internal abstract object Snapshot(string provider, string id, ScopeRef scope, OwnerRef owner, long revision, Rows rows,
                IReadOnlyList<string> fields);
        }
        private sealed class Definition<TRow> : Definition
        {
            private readonly Func<IReadOnlyDictionary<string, object?>, TRow> project;
            internal Definition(TableSchema<TRow> schema) : base(typeof(TRow), schema.Lifetime, schema.Owner, schema.Authority, schema.Version, schema.Fields)
                => project = schema.Project;
            internal override object Snapshot(string provider, string id, ScopeRef scope, OwnerRef owner, long revision, Rows rows,
                IReadOnlyList<string> fields)
            {
                var result = new Dictionary<string, TRow>(StringComparer.Ordinal);
                foreach (var pair in rows)
                {
                    var visible = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var name in fields) if (pair.Value.TryGetValue(name, out var value)) visible.Add(name, value);
                    result.Add(pair.Key, project(new ReadOnlyDictionary<string, object?>(visible)));
                }
                var target = new TableTarget<TRow>(new TableKey<TRow>(new ProviderId(provider), id), scope, owner);
                return new TableSnapshot<TRow>(target, revision, result);
            }
        }

        private sealed class Service : IStateApi
        {
            private readonly TableStore store;
            private readonly SessionAccess access;
            internal Service(TableStore store, SessionAccess access) { this.store = store; this.access = access; }

            public Result<TableKey<TRow>> DefineTable<TRow>(TableSchema<TRow> schema)
            {
                var control = access.CheckControl();
                if (!control.IsSuccess) return Result<TableKey<TRow>>.Failure(control.Error);
                if (schema == null || string.IsNullOrWhiteSpace(schema.LocalId) || schema.Version < 1 || schema.Project == null ||
                    !Enum.IsDefined(typeof(ScopeKind), schema.Lifetime) || !Enum.IsDefined(typeof(OwnerKind), schema.Owner) ||
                    !Enum.IsDefined(typeof(TableAuthority), schema.Authority) || schema.Fields.Count == 0)
                    return Result<TableKey<TRow>>.Failure(CoreErrorCode.InvalidInput, "Invalid state table schema.");
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var field in schema.Fields)
                    if (field == null || string.IsNullOrWhiteSpace(field.Name) || !names.Add(field.Name) ||
                        !Enum.IsDefined(typeof(FieldKind), field.Kind) || (field.DefaultValue != null && !ConvertField(field, field.DefaultValue, out _)))
                        return Result<TableKey<TRow>>.Failure(CoreErrorCode.InvalidInput, "Invalid table field " + field?.Name);
                var key = (access.Provider.Value, schema.LocalId);
                var candidate = new Definition<TRow>(schema);
                if (!store.definitions.TryGetValue(key, out var current)) store.definitions.Add(key, current = candidate);
                else if (!current.Equivalent(candidate)) return Result<TableKey<TRow>>.Failure(CoreErrorCode.Conflict, "Table schema differs: " + schema.LocalId);
                if (current.Owners.Add(access)) access.OnClose(() => store.ReleaseDefinition(key, current, access));
                return Result<TableKey<TRow>>.Success(new TableKey<TRow>(access.Provider, schema.LocalId));
            }

            private Result<Cell> Resolve(string provider, string id, Type rowType, ScopeRef scope, OwnerRef owner, out Definition definition)
            {
                definition = null!;
                var health = access.CheckRead(scope);
                if (!health.IsSuccess) return Result<Cell>.Failure(health.Error);
                if (!store.definitions.TryGetValue((provider, id), out definition!) || definition.Type != rowType)
                    return Result<Cell>.Failure(CoreErrorCode.SourceUnavailable, "Unknown schema or row type.");
                if (scope.Kind != definition.Lifetime || owner.Kind != definition.Owner)
                    return Result<Cell>.Failure(CoreErrorCode.InvalidInput, "Table lifetime or owner is invalid.");
                if (!access.CanRead(owner)) return Result<Cell>.Failure(CoreErrorCode.NotAuthorized, "This table owner is private.");
                var key = (provider, id, scope, owner);
                if (!store.cells.TryGetValue(key, out var cell)) store.cells.Add(key, cell = new Cell());
                return Result<Cell>.Success(cell);
            }

            public Result<TableSnapshot<TRow>> ReadTable<TRow>(TableQuery<TRow> query)
                => Read(query, out _, out _);

            private Result<TSnapshot> Read<TSnapshot>(StateQuery<TSnapshot> query, out Cell? cell, out string binding)
            {
                cell = null; binding = string.Empty;
                if (query == null) return Result<TSnapshot>.Failure(CoreErrorCode.InvalidInput, "Missing table query.");
                var resolved = Resolve(query.Provider, query.Id, query.RowType, query.Scope, query.Owner, out var def);
                if (!resolved.IsSuccess) return Result<TSnapshot>.Failure(resolved.Error);
                cell = resolved.Value;
                bool own = query.Provider == access.Provider.Value;
                var fields = VisibleFields(query.Fields, def, own);
                if (fields.Length == 0) return Result<TSnapshot>.Failure(CoreErrorCode.NotAuthorized, "The table has no readable fields.");
                foreach (var name in fields)
                {
                    if (name == null || !def.Fields.TryGetValue(name, out var field)) return Result<TSnapshot>.Failure(CoreErrorCode.InvalidInput, "Unknown field: " + name);
                    if (!own && !field.PublicRead) return Result<TSnapshot>.Failure(CoreErrorCode.NotAuthorized, "Private field: " + name);
                }
                binding = cell.Identity + ":" + access.Provider.Value.Length + ":" + access.Provider.Value + ":" + string.Concat(fields.Select(f => f.Length + ":" + f));
                Rows rows = cell.Rows;
                if (query.Staged != null)
                {
                    var scope = store.operations.ValidateStaging(access, query.Staged);
                    if (!scope.IsSuccess) return Result<TSnapshot>.Failure(scope.Error);
                    if (!scope.Value.Equals(query.Scope)) return Result<TSnapshot>.Failure(CoreErrorCode.NotAuthorized, "Transaction scope mismatch.");
                    if (store.drafts.TryGetValue((query.Staged.Operation, cell), out var draft)) rows = draft.Rows;
                }
                try
                {
                    using (ExecutionGuard.Restrict(access))
                        return Result<TSnapshot>.Success((TSnapshot)def.Snapshot(query.Provider, query.Id, query.Scope, query.Owner, cell.Revision, rows, fields));
                }
                catch (Exception ex) { return Result<TSnapshot>.Failure(CoreErrorCode.InvalidInput, "Row projection failed: " + ex.GetBaseException().Message); }
            }

            private static string[] VisibleFields(IReadOnlyList<string> requested, Definition definition, bool own) =>
                requested.Count > 0 ? requested.ToArray() : definition.Fields.Values.Where(f => own || f.PublicRead)
                    .Select(f => f.Name).OrderBy(x => x, StringComparer.Ordinal).ToArray();

            public Result<StepId> WriteTable<TRow>(IStagingContext write, TableTarget<TRow> target, Revision expected, TablePatch<TRow> changes)
            {
                var scope = store.operations.ValidateStaging(access, write);
                if (!scope.IsSuccess) return Result<StepId>.Failure(scope.Error);
                if (!scope.Value.Equals(target.Scope)) return Result<StepId>.Failure(CoreErrorCode.NotAuthorized, "Transaction scope mismatch.");
                var resolved = Resolve(target.Key.Provider.Value, target.Key.LocalId, typeof(TRow), target.Scope, target.Owner, out var def);
                if (!resolved.IsSuccess) return Result<StepId>.Failure(resolved.Error);
                if (!access.CanWrite(target.Owner, def.Authority == TableAuthority.Host)) return Result<StepId>.Failure(CoreErrorCode.NotAuthorized, "Table write authority is unavailable.");
                var cell = resolved.Value;
                if (cell.Revision != expected.Value) return Result<StepId>.Failure(Stale(cell));
                if (changes == null || changes.Changes.Count == 0) return Result<StepId>.Failure(CoreErrorCode.InvalidInput, "Empty patch.");
                var key = (write.Operation, cell);
                bool existing = store.drafts.TryGetValue(key, out var draft);
                var next = new Rows(existing ? draft!.Rows : cell.Rows, StringComparer.Ordinal);
                bool own = access.Provider.Equals(target.Key.Provider);
                foreach (var mutation in changes.Changes)
                {
                    var valid = Apply(next, def, own, mutation);
                    if (!valid.IsSuccess) return Result<StepId>.Failure(valid.Error);
                }
                if (!existing)
                {
                    var previous = cell.Rows;
                    var staged = new Draft(next);
                    var step = store.operations.StageMemory(access, write, OperationTargets.Table(target),
                        () => !cell.Alive ? Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "Table closed before commit.") :
                            cell.Revision != expected.Value ? Result<Unit>.Failure(Stale(cell)) :
                            !access.CanWrite(target.Owner, def.Authority == TableAuthority.Host) ? Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Table authority changed.") : Result<Unit>.Success(Unit.Value),
                        () => { cell.Rows = staged.Rows; cell.Revision++; },
                        () =>
                        {
                            var ids = staged.Changed.OrderBy(x => x, StringComparer.Ordinal).ToArray();
                            Watch[] observers;
                            lock (cell.Observers) observers = cell.Observers.ToArray();
                            foreach (var observer in observers) observer.Send(expected.Value, previous, ids);
                        },
                        () => store.drafts.Remove(key), currentRevision: () => cell.Revision);
                    if (!step.IsSuccess) return step;
                    staged.Step = step.Value;
                    store.drafts.Add(key, staged);
                    draft = staged;
                }
                draft!.Rows = next;
                foreach (var change in changes.Changes) draft.Changed.Add(change.RowId);
                return Result<StepId>.Success(draft.Step);
            }

            public Result<Subscription> Observe<TSnapshot>(StateQuery<TSnapshot> query, Cursor? after, Action<StateUpdate<TSnapshot>> listener)
            {
                if (listener == null || query?.Staged != null) return Result<Subscription>.Failure(CoreErrorCode.InvalidInput, "Only committed tables can be observed.");
                var snapshot = Read(query!, out var found, out string binding);
                if (!snapshot.IsSuccess) return Result<Subscription>.Failure(snapshot.Error);
                var cell = found!;
                var cursor = new Cursor(binding, cell.Revision);
                Watch? watch = null;
                var definition = store.definitions[(query!.Provider, query.Id)];
                var fields = VisibleFields(query.Fields, definition, query.Provider == access.Provider.Value);
                watch = new Watch((before, previous, ids) =>
                {
                    var fresh = Read(query!, out _, out _);
                    if (!fresh.IsSuccess) return;
                    var next = new Cursor(binding, cell.Revision);
                    var visibleChanges = ids.Where(id => ViewChanged(previous, cell.Rows, id, fields)).ToArray();
                    try { using (ExecutionGuard.Restrict(access)) listener(new StateUpdate<TSnapshot>(StateUpdateKind.Committed, fresh.Value, new Cursor(binding, before), next, visibleChanges)); }
                    catch (Exception ex) { Diag.For(store.log, "state.observer-failed")?.Write(("reason", ex.GetBaseException())); }
                }, () => { lock (cell.Observers) cell.Observers.Remove(watch!); access.RemoveCleanup(watch!.Dispose); });
                lock (cell.Observers) cell.Observers.Add(watch);
                access.OnClose(watch.Dispose);
                bool missed = after.HasValue && (after.Value.Binding != binding || after.Value.Revision != cell.Revision);
                try
                {
                    using (ExecutionGuard.Restrict(access))
                        listener(new StateUpdate<TSnapshot>(missed ? StateUpdateKind.Rebased : StateUpdateKind.Baseline, snapshot.Value, cursor, cursor, Array.Empty<string>()));
                }
                catch (Exception ex) { watch.Dispose(); return Result<Subscription>.Failure(CoreErrorCode.InvalidInput, "Initial observer failed: " + ex.GetBaseException().Message); }
                return Result<Subscription>.Success(new Subscription(watch.Dispose));
            }

            private static bool ViewChanged(Rows before, Rows after, string id, string[] fields)
            {
                before.TryGetValue(id, out var oldRow);
                after.TryGetValue(id, out var newRow);
                if (oldRow == null || newRow == null) return oldRow != newRow;
                return fields.Any(field => !Equals(oldRow[field], newRow[field]));
            }
        }

        private static CoreError Stale(Cell cell) => new CoreError(CoreErrorCode.StaleRevision, "Table revision has changed.", "revision", cell.Revision, null);
        private static Result<Unit> Apply(Rows rows, Definition definition, bool owns, RowMutation mutation)
        {
            if (mutation == null || string.IsNullOrWhiteSpace(mutation.RowId) || !Enum.IsDefined(typeof(RowChange), mutation.Change))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Invalid row mutation.");
            bool exists = rows.TryGetValue(mutation.RowId, out var original);
            if (exists == (mutation.Change == RowChange.Insert)) return Result<Unit>.Failure(CoreErrorCode.Conflict, "Unexpected row existence: " + mutation.RowId);
            if (mutation.Change == RowChange.Delete)
            {
                if (mutation.Fields.Count != 0) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Delete has no field patch.");
                if (!owns && definition.Fields.Values.Any(f => !f.PublicWrite)) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Cannot delete a partially writable row.");
                rows.Remove(mutation.RowId);
                return Result<Unit>.Success(Unit.Value);
            }
            var updated = original == null ? new Dictionary<string, object?>(StringComparer.Ordinal) : new Dictionary<string, object?>(original, StringComparer.Ordinal);
            foreach (var p in mutation.Fields)
            {
                if (!definition.Fields.TryGetValue(p.Key, out var field)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Unknown field: " + p.Key);
                if (!owns && !field.PublicWrite) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Read-only field: " + p.Key);
                if (!ConvertField(field, p.Value, out var normalized)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Invalid value: " + p.Key);
                updated[p.Key] = normalized;
            }
            foreach (var field in definition.Fields.Values)
            {
                if (updated.ContainsKey(field.Name)) continue;
                if (!ConvertField(field, field.DefaultValue, out var value)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Missing required field: " + field.Name);
                updated[field.Name] = value;
            }
            rows[mutation.RowId] = updated;
            return Result<Unit>.Success(Unit.Value);
        }

        private static bool ConvertField(TableField field, object? value, out object? normalized)
        {
            normalized = value;
            if (value == null) return !field.Required;
            if (field.Kind == FieldKind.Text) return value is string;
            if (field.Kind == FieldKind.Boolean) return value is bool;
            bool integral = value is long || value is int || value is short || value is byte || value is sbyte || value is ushort || value is uint;
            if (field.Kind == FieldKind.Integer && integral) { normalized = Convert.ToInt64(value, CultureInfo.InvariantCulture); return true; }
            if (field.Kind != FieldKind.Number || (!integral && !(value is double) && !(value is float) && !(value is decimal))) return false;
            double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            normalized = number;
            return !double.IsNaN(number) && !double.IsInfinity(number);
        }
    }
}
