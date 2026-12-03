#nullable enable
using System;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Hosting
{
    public readonly struct ProviderId : IEquatable<ProviderId>
    {
        public string Value { get; }

        public ProviderId(string value)
        {
            Value = string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Missing provider ID.", nameof(value)) : value;
        }

        public bool Equals(ProviderId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object? obj) => obj is ProviderId other && Equals(other);
        public override int GetHashCode() => Value?.GetHashCode() ?? 0;
        public override string ToString() => Value ?? string.Empty;
    }

    public readonly struct ModuleId : IEquatable<ModuleId>
    {
        public string Value { get; }

        public ModuleId(string value)
        {
            Value = string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Missing module ID.", nameof(value)) : value;
        }

        public bool Equals(ModuleId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object? obj) => obj is ModuleId other && Equals(other);
        public override int GetHashCode() => Value?.GetHashCode() ?? 0;
        public override string ToString() => Value ?? string.Empty;
    }

    public interface ICoreSession
    {
        ProviderId Provider { get; }
        ModuleId Module { get; }
        Result<TService> GetService<TService>() where TService : class;
        Result<ScopeRef> GetScope(ScopeKind kind, ScopeRef? parent, OwnerRef owner);
    }

    /// <summary>Identifies this loading generation. An old service handle stays closed after a reload.</summary>
    public interface IModuleLifecycle
    {
        string RuntimeId { get; }
        int Generation { get; }
        bool IsActive { get; }
        bool HasCapability(string capability);
    }
}
