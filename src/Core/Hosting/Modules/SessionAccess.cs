using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Hosting.Modules
{
    internal sealed class SessionAccess : IScopeLifecycle
    {
        private readonly ScopeCatalog scopes;
        private readonly Action<string> log;
        private readonly List<Action> cleanup = new List<Action>();
        private readonly HashSet<ScopeRef> interactions = new HashSet<ScopeRef>();
        private int active = 1;
        internal ProviderId Provider { get; }
        internal ModuleId Module { get; }
        internal Result<Unit> CheckContentControl()
        {
            var ready=CheckControl();
            return ready.IsSuccess&&this.IsTool()?
                Result<Unit>.Failure(CoreErrorCode.NotAuthorized,Provider+"/"+Module+" 不能登记主题内容。"):ready;
        }
        internal ScopeRef Runtime => scopes.Root;
        internal void ReportCallback(string operation,Exception error) => Diag.For(log, operation)?.Write(("provider", Provider.Value), ("reason", error.GetBaseException()));
        internal bool IsActive => Volatile.Read(ref active) != 0;
        internal void ReportCapability(string id,int major,Exception error) =>
            Diag.For(log,"capability.invoke-failed")?.Write(("provider",Provider.Value),("module",Module.Value),
                ("capability",id),("version",major),("reason",error.GetBaseException()));
        public bool HasLocalPlayer => scopes.ProfileReady;
        public OwnerRef LocalPlayer => scopes.LocalPlayer;
        public bool IsAuthority => scopes.IsAuthority;
        internal bool CanRecoverShared => scopes.RecoveryAuthority?.Invoke() ?? IsAuthority;
        internal bool IsProfileReady => scopes.ProfileReady;

        internal SessionAccess(ScopeCatalog scopes, string provider, string module, Action<string> log)
        {
            this.scopes = scopes;
            this.log = log;
            Provider = new ProviderId(provider);
            Module = new ModuleId(module);
            scopes.Released += Forget;
        }

        internal bool CanRead(OwnerRef owner) => owner.Equals(OwnerRef.System) || (scopes.ProfileReady && owner.Equals(LocalPlayer)) ||
            (scopes.ProfileReady && owner.Kind == OwnerKind.Team && owner.Id == "party" && scopes.HasTeam());
        internal bool CanWrite(OwnerRef owner, bool shared) => CanRead(owner) &&
            ((shared || owner.Kind != OwnerKind.Player) ? scopes.ProfileReady && IsAuthority : owner.Equals(LocalPlayer));

        internal Result<Unit> CheckRead(ScopeRef scope)
        {
            if (Thread.CurrentThread.ManagedThreadId != scopes.ThreadId)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "This Core service must be used on the host thread.");
            if (!IsActive || !scopes.IsLive(scope)) return Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "The module or scope has closed.");
            if (!CanRead(scope.Owner)) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "The scope belongs to another owner.");
            return Result<Unit>.Success(Unit.Value);
        }

        internal Result<Unit> CheckWrite(ScopeRef scope)
        {
            var health = CheckRead(scope);
            return health.IsSuccess ? ExecutionGuard.CheckControl() : health;
        }
        internal Result<Unit> CheckControl() => CheckWrite(Runtime);

        internal void OnClose(Action action)
        {
            lock (cleanup)
            {
                if (IsActive) { cleanup.Add(action); return; }
            }
            action();
        }
        internal void RemoveCleanup(Action action) { lock (cleanup) cleanup.Remove(action); }

        internal ScopeRef OpenSystemFileScope(OwnerRef owner, string document) =>
            scopes.Open(ScopeKind.SystemFile, Runtime, owner, document);
        internal void CloseSystemFileScope(ScopeRef scope) => scopes.Close(scope);

        public Result<IReadOnlyList<ScopeRef>> Find(ScopeKind kind, ScopeRef? parent, OwnerRef owner)
        {
            var health = CheckRead(parent ?? Runtime);
            if (!health.IsSuccess) return Result<IReadOnlyList<ScopeRef>>.Failure(health.Error);
            if (!CanRead(owner)) return Result<IReadOnlyList<ScopeRef>>.Failure(CoreErrorCode.NotAuthorized, "The requested owner is private.");
            return Result<IReadOnlyList<ScopeRef>>.Success(scopes.Find(kind, parent, owner));
        }

        internal Result<ScopeRef> Resolve(ScopeKind kind, ScopeRef? parent, OwnerRef owner)
        {
            var result = Find(kind, parent, owner);
            if (!result.IsSuccess) return Result<ScopeRef>.Failure(result.Error);
            var matches = result.Value;
            if (matches.Count == 1) return Result<ScopeRef>.Success(matches[0]);
            if (matches.Count == 0) return Result<ScopeRef>.Failure(CoreErrorCode.ScopeClosed, "No live instance matches the requested scope.");
            return Result<ScopeRef>.Failure(new CoreError(CoreErrorCode.Conflict, "Use the concrete scope delivered for this interaction.",
                "scope", null, matches.Select(s => s.InstanceId)));
        }

        public Result<IDisposable> Observe(Action<ScopeChange> listener)
        {
            var health = CheckRead(Runtime);
            if (!health.IsSuccess) return Result<IDisposable>.Failure(health.Error);
            if (listener == null) return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput, "Missing lifecycle observer.");
            int listening = 1;
            var token = scopes.Listen(change =>
            {
                if (Volatile.Read(ref listening) == 0 || !IsActive || !CanRead(change.Scope.Owner)) return;
                using (ExecutionGuard.Restrict(this)) listener(change);
            });
            Action? close = null;
            close = () => { Interlocked.Exchange(ref listening, 0); token.Dispose(); RemoveCleanup(close!); };
            OnClose(close);
            return Result<IDisposable>.Success(new ReleaseAction(close));
        }

        public Result<ScopeRef> OpenInteraction(ScopeRef parent, OwnerRef owner, string localId)
        {
            var health = CheckWrite(parent);
            if (!health.IsSuccess) return Result<ScopeRef>.Failure(health.Error);
            if (!CanWrite(owner, false)) return Result<ScopeRef>.Failure(CoreErrorCode.NotAuthorized, "Interaction owner unavailable.");
            if (string.IsNullOrWhiteSpace(localId)) return Result<ScopeRef>.Failure(CoreErrorCode.InvalidInput, "Missing interaction ID.");
            string identity = Provider.Value + "/" + Module.Value + "/" + localId;
            var scope = scopes.Open(ScopeKind.Interaction, parent, owner, identity);
            interactions.Add(scope);
            return Result<ScopeRef>.Success(scope);
        }

        public Result<Unit> CloseInteraction(ScopeRef interaction)
        {
            var health = CheckWrite(interaction);
            if (!health.IsSuccess) return health;
            if (!interactions.Contains(interaction)) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Interaction belongs to another issuer.");
            scopes.Close(interaction);
            return Result<Unit>.Success(Unit.Value);
        }

        private void Forget(ScopeRef scope) => interactions.Remove(scope);
        internal void Close()
        {
            if (Interlocked.Exchange(ref active, 0) == 0) return;
            scopes.Released -= Forget;
            Action[] callbacks;
            lock (cleanup) { callbacks = cleanup.ToArray(); cleanup.Clear(); }
            foreach (var action in callbacks)
            {
                try { action(); } catch (Exception ex) { Diag.For(log, "session.cleanup-failed")?.Write(("reason", ex.GetBaseException())); }
            }
            foreach (var scope in interactions.ToArray()) scopes.Close(scope);
            interactions.Clear();
        }
    }
}
