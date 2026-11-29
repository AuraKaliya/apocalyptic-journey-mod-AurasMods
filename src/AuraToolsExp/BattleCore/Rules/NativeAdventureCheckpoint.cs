using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AuraToolsExp.BattleCore.Rules;
/// <summary>A complete saved world, including owned continuations and external-input receipts. Restore never reapplies start-of-run effects.</summary>
public static class NativeAdventureCheckpoint
{
    public static byte[] Encode(BattleSnapshot snapshot)
    {
        var role=snapshot.Entities.Single(e=>e.Kind==EntityKind.Adventure);if(!role.Fields.TryGetValue(NativeAdventureContract.Admitted,out var admitted)||!admitted.AsBoolean())throw new NotSupportedException("Only an admitted adventure can be checkpointed.");
        var payload=SnapshotCodec.Encode(snapshot);using var sha=SHA256.Create();using var output=new MemoryStream();using var writer=new BinaryWriter(output,Encoding.UTF8,true);writer.Write(new byte[]{65,85,65,68});writer.Write((ushort)1);writer.Write(payload.Length);writer.Write(sha.ComputeHash(payload));writer.Write(payload);writer.Flush();return output.ToArray();
    }
    public static BattleSnapshot Decode(byte[] bytes,RuleArchiveCandidate rules)
    {
        if(bytes==null||bytes.Length<42||bytes.Length>SnapshotCodec.MaximumBytes+42)throw new InvalidDataException("Invalid adventure checkpoint length.");using var input=new MemoryStream(bytes,false);using var reader=new BinaryReader(input);if(!reader.ReadBytes(4).SequenceEqual(new byte[]{65,85,65,68})||reader.ReadUInt16()!=1)throw new InvalidDataException("Unknown adventure checkpoint.");var length=reader.ReadInt32();var hash=reader.ReadBytes(32);if(length!=bytes.Length-42)throw new InvalidDataException("Checkpoint frame length differs.");var payload=reader.ReadBytes(length);using var sha=SHA256.Create();if(!hash.SequenceEqual(sha.ComputeHash(payload)))throw new InvalidDataException("Adventure checkpoint checksum differs.");var snapshot=SnapshotCodec.Decode(payload);if(snapshot.Rules.UniverseHash!=rules.UniverseHash||snapshot.Rules.ScenarioHash!=rules.ScenarioHash)throw new NotSupportedException("Checkpoint and frozen campaign differ.");NativeAdventureManifest.Read(rules);return snapshot;
    }
    internal static void RebindBattleEpoch(SnapshotBuilder state)
    {
        var battle=state.Entities.Values.Single(e=>e.Kind==EntityKind.Battle);if(!battle.Fields.TryGetValue("entry/epochPending",out var pending)||!pending.AsBoolean())return;
        var role=state.Entities.Values.Single(e=>e.Kind==EntityKind.Adventure);var next=state.Execution.RunId+"/battle/"+role.Fields["adventure/battleOrdinal"].AsInt32();
        foreach(var entity in state.Entities.Values.Where(e=>e.Definition==NativeCoroutineState.Definition||e.Definition==NativeFrameSchedule.Definition).ToArray())
        {if(entity.Fields["run"].AsText()!=state.Execution.RunId||entity.Fields["battle"].AsText()!=state.Execution.BattleId||entity.Fields["control"].AsText()!=state.Execution.ControlSessionId)throw new InvalidOperationException("Foreign task cannot cross this adventure epoch.");state.Entities[entity.Id]=entity.WithField("battle",StateValue.Text(next));}
        state.Execution=new ExecutionStamp(state.Execution.RunId,next,state.Execution.ControlSessionId,state.Execution.Revision);state.Entities[battle.Id]=state.Entities[battle.Id].WithField("entry/epochPending",StateValue.Boolean(false));
    }
    public static bool TryTerminalLabel(BattleSnapshot snapshot,out float label)
    {
        label=0;if(snapshot.Boundary!=DecisionBoundary.AdventureTerminal)return false;var role=snapshot.Entities.Single(e=>e.Kind==EntityKind.Adventure);if(!role.Fields.TryGetValue("adventure/terminal",out var reference))return false;var proof=snapshot.Entities.Single(e=>e.Id==reference.AsReference());if(!proof.Fields.TryGetValue("nativeRules",out var rules)||rules.AsText()!=snapshot.Rules.UniverseHash)return false;var outcome=proof.Fields["outcome"].AsText();if(outcome==OutcomeKind.AdventureCleared.ToString()){label=1;return true;}return outcome==OutcomeKind.AdventureDefeated.ToString();
    }
}
