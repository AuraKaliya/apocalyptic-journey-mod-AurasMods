#nullable enable
using System;
using System.Threading;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Hosting.Modules
{
    internal sealed class ModuleSession : ICoreSession, IModuleLifecycle
    {
        internal const string LifecycleCapability = "Hosting.ModuleLifecycle";
        private int open = 1;

        public string RuntimeId { get; }
        public int Generation { get; }
        public ProviderId Provider { get; }
        public ModuleId Module { get; }
        public bool IsActive => Volatile.Read(ref open) != 0;

        internal ModuleSession(string runtimeId, int generation, string provider, string module)
        {
            RuntimeId = runtimeId;
            Generation = generation;
            Provider = new ProviderId(provider);
            Module = new ModuleId(module);
        }

        public bool HasCapability(string capability) =>
            IsActive && string.Equals(capability, LifecycleCapability, StringComparison.Ordinal);

        public Result<TService> GetService<TService>() where TService : class
        {
            if (!IsActive) return Result<TService>.Failure(CoreErrorCode.ScopeClosed, "The module's loading generation ended.");
            if (typeof(TService) == typeof(IModuleLifecycle)) return Result<TService>.Success((TService)(object)this);
            return Result<TService>.Failure(CoreErrorCode.CapabilityUnavailable, typeof(TService).FullName ?? typeof(TService).Name);
        }

        public Result<ScopeRef> GetScope(ScopeKind kind, ScopeRef? parent, OwnerRef owner)
        {
            if (IsActive && kind == ScopeKind.Runtime && !parent.HasValue && owner.Equals(OwnerRef.System))
                return Result<ScopeRef>.Success(new ScopeRef(kind, RuntimeId, Generation, owner));
            return Result<ScopeRef>.Failure(CoreErrorCode.ScopeClosed, "No active scope matches this request.");
        }

        internal void Close() => Interlocked.Exchange(ref open, 0);
    }
}
