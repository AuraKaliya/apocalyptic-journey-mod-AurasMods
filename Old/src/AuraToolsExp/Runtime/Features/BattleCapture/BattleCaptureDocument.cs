using System;
using System.Collections.Generic;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using System.Linq;

namespace AuraToolsExp.Dll.Features.BattleCapture;

public sealed class BattleCaptureGap
{
    public string Code { get; set; } = "";
    public string Path { get; set; } = "";
    public string Detail { get; set; } = "";
}

public sealed class CapturedDefinition
{
    public string Hash { get; set; } = "";
    public string DataType { get; set; } = "";
    public string Id { get; set; } = "";
    public SortedDictionary<string, string> Data { get; set; } = new(StringComparer.Ordinal);
}

public sealed class BattleCaptureDocument
{
    public int SchemaVersion { get; set; } = 1;
    public string Purpose { get; set; } = "native-state-diagnostic";
    public bool TrainingEligible { get; set; } // Always false until rule/dependency certification exists.
    public string CapturedUtc { get; set; } = "";
    public double CaptureMilliseconds { get; set; }
    public string SnapshotBase64 { get; set; } = "";
    public string SnapshotSha256 { get; set; } = "";
    public string SemanticFingerprint { get; set; } = "";
    public SortedDictionary<string, string> NativeAssemblies { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, CapturedDefinition> Definitions { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, string> Blobs { get; set; } = new(StringComparer.Ordinal);
    public List<BattleCaptureGap> Gaps { get; set; } = new();
    public NativeAsyncInventory? AsyncInventory { get; set; }
    public SortedDictionary<string, string> Provenance { get; set; } = new(StringComparer.Ordinal);
}

public sealed class BattleCaptureResult
{
    internal BattleCaptureResult(BattleSnapshot snapshot, BattleCaptureDocument document)
    { Snapshot = snapshot; Document = document; }
    public BattleSnapshot Snapshot { get; }
    public BattleCaptureDocument Document { get; }
    public BattleSnapshot CreateRuleWorld(RuleArchiveCandidate rules)
    {
        if (Document.AsyncInventory == null) throw new InvalidOperationException("The capture has no native task inventory.");
        if (rules.NativeAssemblies.Count != Document.NativeAssemblies.Count || rules.NativeAssemblies.Any(p => !Document.NativeAssemblies.TryGetValue(p.Key, out var hash) || hash != p.Value))
            throw new NotSupportedException("The candidate rule package and captured native binaries differ; export them together.");
        return NativeBattleWorldImport.Import(Snapshot, rules, Newtonsoft.Json.Linq.JObject.FromObject(Document.AsyncInventory), Document.Blobs);
    }

    public DeckRetrievalProjection DeckRetrieval()
    {
        var adventure = Snapshot.Entities.Single(x => x.Kind == EntityKind.Adventure);
        var battle = Snapshot.Entities.Single(x => x.Kind == EntityKind.Battle);
        long[] Zone(CardZoneKind kind) => Snapshot.Zones.Single(x => x.Kind == kind).Cards.ToArray();
        return new DeckRetrievalProjection(Zone(CardZoneKind.Draw), Zone(CardZoneKind.Discard), Zone(CardZoneKind.Hand),
            Zone(CardZoneKind.PendingCreation), battle.Fields["handCapacity"].AsInt32(),
            adventure.Fields.TryGetValue("skillTime/careercard_1", out var cd) ? cd.AsInt32() : (int?)null);
    }
}
