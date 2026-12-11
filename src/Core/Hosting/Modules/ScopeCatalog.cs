using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Hosting.Modules
{
    internal sealed class ScopeCatalog
    {
        private readonly Dictionary<ScopeRef, Entry> entries = new Dictionary<ScopeRef, Entry>();
        private readonly Dictionary<(ScopeKind, ScopeRef?, OwnerRef, string), ScopeRef> byIdentity =
            new Dictionary<(ScopeKind, ScopeRef?, OwnerRef, string), ScopeRef>();
        private readonly List<Action<ScopeChange>> listeners = new List<Action<ScopeChange>>();
        private readonly Action<string> log;
        private int nextGeneration;
        internal int ThreadId { get; } = Thread.CurrentThread.ManagedThreadId;
        internal ScopeRef Root { get; }
        internal OwnerRef LocalPlayer { get; set; } = new OwnerRef(OwnerKind.Player, "local");
        internal bool ProfileReady { get; set; } = true;
        internal Func<bool> Authority { get; set; } = () => true;
        internal bool IsAuthority => Authority();
        internal event Action<ScopeRef>? NativeBattleEnded;
        internal void ConfirmNativeBattleEnd(ScopeRef scope)
        {
            if(scope.Kind==ScopeKind.Battle&&IsLive(scope))NativeBattleEnded?.Invoke(scope);
        }
        internal Func<bool>? RecoveryAuthority { get; set; }
        internal Func<bool> HasTeam { get; set; } = () => true;
        internal event Action<ScopeRef>? Released;
        internal event Action<ScopeChange>? Changed;

        internal ScopeCatalog(string runtime, int generation, Action<string> log)
        {
            this.log = log;
            nextGeneration = generation;
            Root = new ScopeRef(ScopeKind.Runtime, runtime, generation, OwnerRef.System);
            entries.Add(Root, new Entry(Root, null, runtime, "", Array.Empty<string>()));
        }

        internal bool IsLive(ScopeRef scope) => entries.ContainsKey(scope);

        internal bool HasKind(ScopeKind kind)
        {
            foreach(var entry in entries.Values)if(entry.Scope.Kind==kind)return true;
            return false;
        }

        internal IReadOnlyList<ScopeRef> OfKind(ScopeKind kind) =>
            entries.Values.Where(e => e.Scope.Kind == kind).Select(e => e.Scope).OrderBy(s => s.Generation).ToArray();

        internal bool Contains(ScopeRef ancestor, ScopeRef child)
        {
            while (entries.TryGetValue(child, out var entry))
            {
                if (ancestor.Equals(child)) return true;
                if (!entry.Parent.HasValue) return false;
                child = entry.Parent.Value;
            }
            return false;
        }

        internal ScopeRef Open(ScopeKind kind, ScopeRef parent, OwnerRef owner, string localId, string source = "", string[]? tags = null)
        {
            if (!IsLive(parent) || kind == ScopeKind.Runtime) throw new InvalidOperationException("Invalid scope parent or kind.");
            var key = (kind, (ScopeRef?)parent, owner, localId);
            if (byIdentity.TryGetValue(key, out var existing)) return existing;
            int generation = checked(++nextGeneration);
            var scope = new ScopeRef(kind, Guid.NewGuid().ToString("N"), generation, owner);
            var entry = new Entry(scope, parent, localId, string.IsNullOrWhiteSpace(source) ? "Hosting." + kind : source, tags ?? Array.Empty<string>());
            entries.Add(scope, entry);
            byIdentity.Add(key, scope);
            Notify(entry, ScopeChangeKind.Opened);
            return scope;
        }

        internal void Close(ScopeRef scope)
        {
            if (!entries.TryGetValue(scope, out var entry)) return;
            foreach (var child in entries.Values.Where(e => e.Parent.Equals(scope)).ToArray()) Close(child.Scope);
            entries.Remove(scope);
            byIdentity.Remove((scope.Kind, entry.Parent, scope.Owner, entry.LocalId));
            Released?.Invoke(scope);
            Notify(entry, ScopeChangeKind.Closed);
        }

        internal void CloseOwner(OwnerRef owner)
        {
            foreach (var entry in entries.Values.Where(e => e.Scope.Owner.Equals(owner)).ToArray()) Close(entry.Scope);
        }

        internal IReadOnlyList<ScopeRef> Find(ScopeKind kind, ScopeRef? parent, OwnerRef owner)
            => Array.AsReadOnly(entries.Values.Where(e => e.Scope.Kind == kind && e.Parent.Equals(parent) && e.Scope.Owner.Equals(owner))
                .Select(e => e.Scope).OrderBy(s => s.Generation).ToArray());

        internal IDisposable Listen(Action<ScopeChange> listener)
        {
            lock (listeners) listeners.Add(listener);
            var handle = new ReleaseAction(() => { lock (listeners) listeners.Remove(listener); });
            foreach (var entry in entries.Values.OrderBy(e => e.Scope.Generation).ToArray())
                Deliver(listener, entry.Change(ScopeChangeKind.Opened));
            return handle;
        }

        private void Notify(Entry entry, ScopeChangeKind kind)
        {
            Diag.For(log, kind == ScopeChangeKind.Opened ? "scope.opened" : "scope.closed")?.Write(
                ("kind", entry.Scope.Kind), ("scope", entry.Scope.InstanceId), ("scopeGeneration", entry.Scope.Generation),
                ("parent", entry.Parent?.InstanceId));
            var change = entry.Change(kind);
            Action<ScopeChange>[] observers;
            lock (listeners) observers = listeners.ToArray();
            foreach (var listener in observers) Deliver(listener, change);
            Changed?.Invoke(change);
        }

        private void Deliver(Action<ScopeChange> listener, ScopeChange change)
        {
            try { listener(change); }
            catch (Exception ex) { Diag.For(log, "scope.observer-failed")?.Write(("reason", ex.GetBaseException())); }
        }

        private sealed class Entry
        {
            internal ScopeRef Scope { get; }
            internal ScopeRef? Parent { get; }
            internal string LocalId { get; }
            private readonly string source;
            private readonly string[] tags;
            internal Entry(ScopeRef scope, ScopeRef? parent, string localId, string source, string[] tags)
            { Scope = scope; Parent = parent; LocalId = localId; this.source = source; this.tags = (string[])tags.Clone(); }
            internal ScopeChange Change(ScopeChangeKind kind) => new ScopeChange(Scope, Parent, kind, source, tags);
        }
    }

    internal sealed class ReleaseAction : IDisposable
    {
        private Action? release;
        internal ReleaseAction(Action release) => this.release = release;
        public void Dispose() => Interlocked.Exchange(ref release, null)?.Invoke();
    }
}
