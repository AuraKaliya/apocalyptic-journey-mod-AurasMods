using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
namespace AuraToolsExp.Dll.Features.PresetLibrary;

internal sealed class AuraToolConfigCodecAudit
{
    internal string ModuleId { get; set; } = "";
    internal string DisplayName { get; set; } = "";
    internal string Risk { get; set; } = "low";
    internal string ExportedSurface { get; set; } = "settings";
    internal string ExcludedSurface { get; set; } = "runtime state";
    internal string[] Dependencies { get; set; } = Array.Empty<string>();
}

internal sealed class AuraToolConfigCodecInspection
{
    internal bool Compatible { get; set; }
    internal JObject NormalizedPayload { get; set; } = new();
    internal List<string> Warnings { get; set; } = new();
    internal string Error { get; set; } = "";
}

internal interface IAuraToolConfigCodec
{
    string ModuleId { get; }
    int SchemaVersion { get; }
    int MinimumReaderVersion { get; }
    AuraToolConfigCodecAudit Audit { get; }
    JObject Export();
    AuraToolConfigCodecInspection Inspect(JObject payload, int schemaVersion, int minimumReaderVersion);
    void Commit(JObject normalizedPayload);
}

