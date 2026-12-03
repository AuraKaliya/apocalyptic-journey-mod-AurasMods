#nullable enable
using System;

namespace Aura.Core.Api.Hosting
{
    public enum ScopeKind { Runtime, Lobby, Adventure, Battle, Interaction, SystemFile }
    public enum OwnerKind { System, Player, Team }

    public readonly struct OwnerRef
    {
        public OwnerKind Kind { get; }
        public string Id { get; }
        public static OwnerRef System => new OwnerRef(OwnerKind.System, "Core");

        public OwnerRef(OwnerKind kind, string id)
        {
            Kind = kind;
            Id = string.IsNullOrWhiteSpace(id) ? throw new ArgumentException("Missing owner ID.", nameof(id)) : id;
        }
    }

    public readonly struct ScopeRef
    {
        public ScopeKind Kind { get; }
        public string InstanceId { get; }
        public int Generation { get; }
        public OwnerRef Owner { get; }

        public ScopeRef(ScopeKind kind, string instanceId, int generation, OwnerRef owner)
        {
            Kind = kind;
            InstanceId = string.IsNullOrWhiteSpace(instanceId) ? throw new ArgumentException("Missing scope ID.", nameof(instanceId)) : instanceId;
            Generation = generation;
            Owner = owner;
        }
    }
}
