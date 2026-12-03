using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraShared.Core;
using AuraSkin.Shared.GameApi;
using AuraSkin.Shared.Infrastructure;

namespace AuraSkin.Shared.Services;

public static class SkinSelectionStore
{
    private const string AuthorityId = "AuraSkin";
    private const string ConfigFileName = "selections.json";

    private sealed class SelectionFile
    {
        public int SchemaVersion { get; set; } = 2;
        public Dictionary<string, string> Selections { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static SelectionFile state = new();
    private static long revision;

    public static IEnumerable<string> CareerIds => state.Selections.Keys;
    public static event Action? Changed;

    public static Dictionary<string,string> Snapshot() => new(state.Selections,StringComparer.OrdinalIgnoreCase);

    /// <summary>Commit one complete selection update; failed writes never become visible.</summary>
    public static void Update(IReadOnlyDictionary<string,string> selections, bool replace = false)
    {
        var next = replace ? new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) : Snapshot();
        foreach(var item in selections)
        {
            var career = CareerConfigApi.NormalizeId(item.Key);
            if(string.IsNullOrWhiteSpace(career) || career.Length>200 || item.Value==null || item.Value.Length>600)
                throw new InvalidDataException("Invalid persistent skin selection.");
            var reference=item.Value.Trim();
            if(reference.Length==0)next.Remove(career);else next[career]=reference;
        }
        if(next.Count==state.Selections.Count && next.All(pair=>state.Selections.TryGetValue(pair.Key,out var value)&&value==pair.Value))return;
        var candidate=new SelectionFile { Selections=next };
        var result=AuraSharedConfigStore.WriteShared(AuthorityId,AuraSharedSystems.Skin,ConfigFileName,candidate,revision,2);
        if(!result.Success)throw new IOException("Failed to save skin selections: "+result.Message);
        state=candidate;revision=result.Revision;
        foreach(var callback in Changed?.GetInvocationList()??Array.Empty<Delegate>())
            try {((Action)callback)();}catch(Exception error){SkinLog.Error("Skin selection observer failed after commit",error);}
    }

    public static void Load()
    {
        try
        {
            var snapshot = AuraSharedConfigStore.ReadShared(
                AuthorityId,
                AuraSharedSystems.Skin,
                ConfigFileName,
                new SelectionFile());
            state = snapshot.Value;
            revision = snapshot.Revision;
            NormalizeSelectionKeys();
        }
        catch (Exception ex)
        {
            state = new SelectionFile();
            SkinLog.Warn("Failed to load skin selections: " + ex.Message);
        }
    }

    public static string Get(string careerId)
    {
        var normalizedCareerId = CareerConfigApi.NormalizeId(careerId);
        return !string.IsNullOrWhiteSpace(normalizedCareerId) && state.Selections.TryGetValue(normalizedCareerId, out var skinId)
            ? skinId
            : "";
    }

    public static void Set(string careerId, string skinId)
    {
        var normalizedCareerId = CareerConfigApi.NormalizeId(careerId);
        if (string.IsNullOrWhiteSpace(normalizedCareerId))
        {
            return;
        }

        Update(new Dictionary<string,string>{{normalizedCareerId,skinId??""}});
    }

    public static bool TryRemapSelection(string careerId, string oldSkinId, string newSkinId)
    {
        var normalizedCareerId = CareerConfigApi.NormalizeId(careerId);
        var oldId = NormalizeSkinId(oldSkinId);
        var newId = NormalizeSkinId(newSkinId);
        if (string.IsNullOrWhiteSpace(normalizedCareerId)
            || string.IsNullOrWhiteSpace(oldId)
            || string.IsNullOrWhiteSpace(newId)
            || string.Equals(oldId, newId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (state.Selections == null)
        {
            state.Selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return false;
        }

        if (!state.Selections.TryGetValue(normalizedCareerId, out var current)
            || !MatchesReference(NormalizeSkinId(current), oldId))
        {
            return false;
        }

        Set(normalizedCareerId,newId);
        return true;
    }

    private static void NormalizeSelectionKeys()
    {
        if (state.Selections == null)
        {
            state.Selections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            return;
        }

        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var item in state.Selections)
        {
            var key = CareerConfigApi.NormalizeId(item.Key);
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(item.Value))
            {
                changed = true;
                continue;
            }

            var value = NormalizeSkinId(item.Value);
            normalized[key] = value;
            changed |= !string.Equals(key, item.Key, StringComparison.OrdinalIgnoreCase);
            changed |= !string.Equals(value, item.Value, StringComparison.Ordinal);
        }

        state.Selections = normalized;
        if (changed)
        {
            Save();
        }
    }

    private static string NormalizeSkinId(string skinId)
    {
        return (skinId ?? "").Trim();
    }

    private static bool MatchesReference(string storedReference, string requestedReference)
    {
        return string.Equals(storedReference, requestedReference, StringComparison.OrdinalIgnoreCase)
               || storedReference.EndsWith(":" + requestedReference, StringComparison.OrdinalIgnoreCase);
    }

    private static bool Save()
    {
        try
        {
            var result = AuraSharedConfigStore.WriteShared(
                AuthorityId,
                AuraSharedSystems.Skin,
                ConfigFileName,
                state,
                revision,
                schemaVersion: 2);
            if (!result.Success)
            {
                SkinLog.Warn("Failed to save skin selections: " + result.Message);
                return false;
            }

            revision = result.Revision;
            return true;
        }
        catch (Exception ex)
        {
            SkinLog.Error("Failed to save skin selections", ex);
            return false;
        }
    }
}
