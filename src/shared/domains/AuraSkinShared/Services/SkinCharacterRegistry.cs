using System;
using System.Collections.Generic;
using System.Linq;
using AuraSkin.Shared.GameApi;
using AuraSkin.Shared.Models;

namespace AuraSkin.Shared.Services;

public static class SkinCharacterRegistry
{
    private sealed class Registration
    {
        internal string Owner = "";
        internal string Id = "";
        internal string Name = "";
        internal string[] Careers = Array.Empty<string>();
    }

    private static readonly Dictionary<string, Registration> Groups = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string[]> Exclusions = new(StringComparer.OrdinalIgnoreCase);
    internal static event Action? Changed;

    /// <summary>Atomically replace one owner's declarations. No matching by display name.</summary>
    public static void Register(string ownerModId, IEnumerable<SkinCharacterGroup> groups, IEnumerable<string>? excludedCareerIds = null)
    {
        var owner = (ownerModId ?? "").Trim();
        if (owner.Length == 0) throw new ArgumentException("A group owner is required.", nameof(ownerModId));
        var pending = (groups ?? Array.Empty<SkinCharacterGroup>()).Select(group => new Registration
        {
            Owner = owner,
            Id = owner + ":" + (group.GroupId ?? "").Trim(),
            Name = (group.Name ?? "").Trim(),
            Careers = Normalize(group.CareerIds)
        }).ToArray();
        var excluded = Normalize(excludedCareerIds);
        var remaining = Groups.Values.Where(group => !string.Equals(group.Owner, owner, StringComparison.OrdinalIgnoreCase)).ToArray();
        var occupied = new HashSet<string>(remaining.SelectMany(group => group.Careers), StringComparer.OrdinalIgnoreCase);
        var forbidden = new HashSet<string>(Exclusions.Where(pair => !string.Equals(pair.Key, owner, StringComparison.OrdinalIgnoreCase))
            .SelectMany(pair => pair.Value).Concat(excluded), StringComparer.OrdinalIgnoreCase);
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in pending)
        {
            if (group.Id.EndsWith(":", StringComparison.Ordinal) || group.Careers.Length < 2 || !keys.Add(group.Id))
                throw new ArgumentException("A sharing group needs a unique id and at least two careers.");
            foreach (var career in group.Careers)
                if (forbidden.Contains(career) || !occupied.Add(career))
                    throw new ArgumentException("Conflicting skin group membership: " + career);
        }
        if (excluded.Any(career => occupied.Contains(career)))
            throw new ArgumentException("An excluded career belongs to a sharing group.");
        var old = Groups.Values.Where(group => string.Equals(group.Owner, owner, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (Fingerprint(old) == Fingerprint(pending)
            && Exclusions.TryGetValue(owner, out var oldExcluded) && oldExcluded.SequenceEqual(excluded, StringComparer.OrdinalIgnoreCase)) return;
        foreach (var group in old) Groups.Remove(group.Id);
        foreach (var group in pending) Groups.Add(group.Id, group);
        Exclusions[owner] = excluded;
        Changed?.Invoke();
    }

    public static void Unregister(string ownerModId)
    {
        var owned = Groups.Values.Where(group => string.Equals(group.Owner, ownerModId, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var group in owned) Groups.Remove(group.Id);
        var changed = Exclusions.Remove(ownerModId);
        if (owned.Length > 0 || changed) Changed?.Invoke();
    }

    public static bool IsExcluded(string careerId) => Exclusions.Values.Any(ids => ids.Contains(CareerConfigApi.NormalizeId(careerId), StringComparer.OrdinalIgnoreCase));

    public static IReadOnlyList<string> Members(string careerId)
    {
        var career = CareerConfigApi.NormalizeId(careerId);
        if (career.Length == 0 || IsExcluded(career)) return Array.Empty<string>();
        var group = Groups.Values.FirstOrDefault(value => value.Careers.Contains(career, StringComparer.OrdinalIgnoreCase));
        return group == null ? new[] { career } : group.Careers.ToArray();
    }

    public static IReadOnlyList<string> GroupedCareerIds() => Groups.Values.SelectMany(group => group.Careers)
        .OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToArray();

    public static string GroupName(string careerId) => Groups.Values
        .FirstOrDefault(group => group.Careers.Contains(CareerConfigApi.NormalizeId(careerId), StringComparer.OrdinalIgnoreCase))?.Name ?? "";

    public static bool CanUse(string careerId, SkinDefinition skin) => !IsExcluded(careerId)
        && Members(careerId).Contains(CareerConfigApi.NormalizeId(skin.TargetCareerId), StringComparer.OrdinalIgnoreCase);

    private static string[] Normalize(IEnumerable<string>? values) => (values ?? Array.Empty<string>())
        .Select(CareerConfigApi.NormalizeId).Where(id => !string.IsNullOrWhiteSpace(id))
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToArray();

    private static string Fingerprint(IEnumerable<Registration> values) => string.Join("\n", values.OrderBy(group => group.Id, StringComparer.OrdinalIgnoreCase)
        .Select(group => group.Id + "|" + group.Name + "|" + string.Join(",", group.Careers)));
}
