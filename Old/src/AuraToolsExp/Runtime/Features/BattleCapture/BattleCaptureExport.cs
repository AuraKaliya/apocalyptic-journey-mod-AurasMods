using System;
using System.IO;
using System.Linq;
using System.Text;
using AuraShared.Core;
using AuraToolsExp.BattleCore;
using AuraToolsExp.Dll.Infrastructure;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.Dll.Features.BattleCapture;

public static class BattleCaptureExport
{
    public static string DirectoryPath => AuraSharedPaths.OwnerSystemDataDirectory(AuraToolsIds.ModId, "BattleCapture");

    public static string Write(BattleCaptureResult result)
    {
        if (result == null) throw new ArgumentNullException(nameof(result));
        Verify(result.Document);
        var payload = new UTF8Encoding(false, true).GetBytes(JsonConvert.SerializeObject(result.Document, Formatting.Indented));
        if (payload.Length > 64 * 1024 * 1024) throw new InvalidDataException("Diagnostic export exceeds 64 MiB; no partial file was written.");
        var path = Path.Combine(DirectoryPath, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N") + ".aurabattle.json");
        AuraSharedFileStore.WriteAllBytes(AuraToolsIds.ModId, path, payload);
        var saved = File.ReadAllBytes(path);
        if (BattleCaptureRuntime.Hash(saved) != BattleCaptureRuntime.Hash(payload)) throw new IOException("Battle export readback mismatch.");
        return path;
    }

    public static BattleSnapshot Verify(BattleCaptureDocument document)
    {
        if (document.SchemaVersion != 1 || document.TrainingEligible || document.Purpose != "native-state-diagnostic")
            throw new InvalidDataException("Unsupported diagnostic document contract.");
        var bytes = Convert.FromBase64String(document.SnapshotBase64);
        if (BattleCaptureRuntime.Hash(bytes) != document.SnapshotSha256) throw new InvalidDataException("Snapshot content hash mismatch.");
        var snapshot = SnapshotCodec.Decode(bytes, out var protocolVersion);
        if (SnapshotCodec.SemanticFingerprint(snapshot, protocolVersion) != document.SemanticFingerprint) throw new InvalidDataException("Snapshot semantic hash mismatch.");
        if (snapshot.Rules.UniverseHash != BattleCaptureRuntime.HashText(JsonConvert.SerializeObject(document.NativeAssemblies)))
            throw new InvalidDataException("Native assembly identity mismatch.");
        foreach (var blob in document.Blobs)
            if (BattleCaptureRuntime.Hash(Convert.FromBase64String(blob.Value)) != blob.Key) throw new InvalidDataException("External random pool hash mismatch.");
        foreach (var pair in document.Definitions)
        {
            var definition = pair.Value;
            if (definition.Hash != pair.Key || BattleCaptureRuntime.HashText(definition.DataType + "\n" + JsonConvert.SerializeObject(definition.Data)) != pair.Key)
                throw new InvalidDataException("Definition content hash mismatch.");
            if (definition.Id != (definition.Data.TryGetValue("Id", out var id) ? id : "")) throw new InvalidDataException("Definition identifier mismatch.");
        }
        foreach (var entity in snapshot.Entities)
            if (!entity.Definition.StartsWith("native:", StringComparison.Ordinal) && entity.Definition != "manual:no-controller" && !AuraToolsExp.BattleCore.Rules.NativeCaptureSchemas.IsBridgeRecord(entity) && !document.Definitions.ContainsKey(entity.Definition))
                throw new InvalidDataException("A referenced definition is missing: " + entity.Definition + " (entity " + entity.Id + ").");
        foreach (var random in snapshot.RandomStreams.Where(x => x.Algorithm == "native:pooled-f32-v25641160"))
        {
            var state = JObject.Parse(Encoding.UTF8.GetString(random.State.ToArray()));
            var hash = (string?)state["pool"];
            if (hash == null || !document.Blobs.TryGetValue(hash, out var blob)) throw new InvalidDataException("A referenced random pool is missing.");
            var length = Convert.FromBase64String(blob).Length;
            var cursor = (int?)state["cursor"];
            if (length % 4 != 0 || cursor == null || cursor < 0 || cursor >= length / 4) throw new InvalidDataException("Random pool/cursor contract is invalid.");
        }
        return snapshot;
    }
}
