using Aura.Core.Replay.LegacyV17.Contract;
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Replay.LegacyV17.Native;

/// <summary>
/// Resolves every native extension intent before activation. The original schema-1
/// payload carried configured paths (including native fallback requests). New
/// writers explicitly declare resolved paths, which must exist without fallback.
/// This is a read-only materialization under the already verified game build;
/// sealed events, checkpoints and hashes are never rewritten.
/// </summary>
internal sealed class ReplayExtensionIntentVisualsV17
{
    internal const string ResolvedContract = "native-intent-resolved.v1";
    private readonly Dictionary<string, ReplayExtensionIntentVisualV17> visuals = new(StringComparer.Ordinal);

    private readonly Func<string,bool> exists;
    internal ReplayExtensionIntentVisualsV17(Func<string,bool> exists){this.exists=exists;}

    internal static ReplayExtensionIntentVisualV17 ResolvePayload(int schema, string json, Func<string, bool> exists)
    {
        if (schema != 1) throw new InvalidOperationException("Unsupported native extension intent schema: " + schema);
        var payload = JObject.Parse(json);
        var contract = payload.Value<string>("visualResourceContract") ?? "";
        if (contract.Length > 0 && contract != ResolvedContract)
            throw new InvalidOperationException("Unsupported native intent resource contract: " + contract);
        var wait = payload.Value<bool?>("isWait") == true;
        return new ReplayExtensionIntentVisualV17(
            wait,
            wait ? "" : Resolve(payload.Value<string>("iconResourcePath") ?? "",
                ReplayIntentVisualContractV17.DefaultIconResourcePath, contract.Length == 0, exists),
            wait ? "" : Resolve(payload.Value<string>("backIconResourcePath") ?? "",
                ReplayIntentVisualContractV17.DefaultBackIconResourcePath, contract.Length == 0, exists),
            payload.Value<string>("displayValue") ?? "");
    }

    internal ReplayExtensionIntentVisualV17 Get(string payloadJson)
    {
        if(!visuals.TryGetValue(payloadJson,out var visual))visuals.Add(payloadJson,visual=ResolvePayload(1,payloadJson,exists));
        return visual;
    }

    private static string Resolve(string path, string fallback, bool legacyRequest, Func<string, bool> exists)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("Replay extension intent resource path is missing.");
        if (ReplayIntentVisualContractV17.TryResolve(path, legacyRequest ? fallback : "", exists,
                out var result, out var error)) return result.ResolvedPath;
        throw new InvalidOperationException("Replay extension intent resource preflight failed: " + error);
    }
}

internal sealed class ReplayExtensionIntentVisualV17
{
    internal ReplayExtensionIntentVisualV17(bool isWait, string icon, string background, string displayValue)
    {
        IsWait = isWait;
        IconResourcePath = icon;
        BackgroundResourcePath = background;
        DisplayValue = displayValue;
    }

    internal bool IsWait { get; }
    internal string IconResourcePath { get; }
    internal string BackgroundResourcePath { get; }
    internal string DisplayValue { get; }
}
