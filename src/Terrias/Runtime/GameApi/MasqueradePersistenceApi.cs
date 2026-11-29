using System;
using AuraShared.Core;
using Data.Save;
using Terrias.Dll.Infrastructure;

namespace Terrias.Dll.GameApi;

public static class MasqueradePersistenceApi
{
    public static string AdventureId => AuraNetworkIdentityRuntime.AdventureId ?? "";
    public static bool Ready => AuraNetworkIdentityRuntime.EnsureCurrentAdventure()
        && RoleTable.Instance != null && GameSaveManager.GetNowSave() != null;

    public static bool Owns(IStatusManager? owner) => owner != null && RoleTable.Instance != null
        && ReferenceEquals(owner, FightPlayer.Instance?.Status)
        && string.Equals(owner.InstanceId, RoleTable.Instance.Id, StringComparison.Ordinal);

    public static string Read() => RoleTable.Instance?.SpecialVarMap != null
        && RoleTable.Instance.SpecialVarMap.TryGetValue(MasqueradeIds.ArchiveKey, out var value) ? value : "";

    public static void Write(IStatusManager owner, string json)
    {
        if (!Owns(owner) || !Ready) throw new InvalidOperationException("Masquerade adventure owner is unavailable.");
        var role = RoleTable.Instance;
        // Native SaveGame collects each owner's RoleTable before serializing it.
        // SpecialVarMap already participates in that path, including multiplayer.
        role.SpecialVarMap[MasqueradeIds.ArchiveKey] = json;
        GameSaveManager.UpdateRoles(role);
    }
}
