using Newtonsoft.Json;

namespace AuraToolsExp.Dll.Config;

public sealed class AuraToolsRandomRoleSettings
{
    [JsonProperty("schemaVersion")] public int SchemaVersion { get; set; } = 1;
    [JsonProperty("enabled")] public bool Enabled { get; set; } = true;
}
