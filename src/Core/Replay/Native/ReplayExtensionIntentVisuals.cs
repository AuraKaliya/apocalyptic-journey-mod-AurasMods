using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Replay.Native;

/// <summary>Require the exact resources resolved during the recorded action.</summary>
internal sealed class ReplayExtensionIntentVisuals
{
    internal const string ResolvedContract = "native-intent-resolved.v1";
    private readonly Dictionary<string, ReplayExtensionIntentVisual> visuals = new(StringComparer.Ordinal);

    private readonly Func<string,bool> exists;
    internal ReplayExtensionIntentVisuals(Func<string,bool> exists){this.exists=exists;}

    internal static ReplayExtensionIntentVisual ResolvePayload(int schema, string json, Func<string, bool> exists)
    {
        if (schema != 1) throw new InvalidOperationException("Unsupported native extension intent schema: " + schema);
        var payload = JObject.Parse(json);
        var contract = payload.Value<string>("visualResourceContract") ?? "";
        if (contract != ResolvedContract)
            throw new InvalidOperationException("Unsupported native intent resource contract: " + contract);
        var wait = payload.Value<bool?>("isWait") == true;
        return new ReplayExtensionIntentVisual(
            wait,
            wait ? "" : Resolve(payload.Value<string>("iconResourcePath") ?? "", exists),
            wait ? "" : Resolve(payload.Value<string>("backIconResourcePath") ?? "", exists),
            payload.Value<string>("displayValue") ?? "");
    }

    internal ReplayExtensionIntentVisual Get(string payloadJson)
    {
        if(!visuals.TryGetValue(payloadJson,out var visual))visuals.Add(payloadJson,visual=ResolvePayload(1,payloadJson,exists));
        return visual;
    }

    private static string Resolve(string path, Func<string, bool> exists)
    {
        path = path.Trim();
        if (path.Length == 0 || !exists(path))
            throw new InvalidOperationException("Replay extension intent resource unavailable: " + path);
        return path;
    }
}

internal sealed class ReplayExtensionIntentVisual
{
    internal ReplayExtensionIntentVisual(bool isWait, string icon, string background, string displayValue)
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
