using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeDiceState
{
    private const string Definition = "aura:native-random-pool/v1";
    public static void ForkCursor(SnapshotBuilder state,string source,string destination,int cursor)
    {
        var stream=state.RandomStreams.Single(s=>s.Id==state.RandomAliases[source]);var descriptor=JObject.Parse(Encoding.UTF8.GetString(stream.State.ToArray()));descriptor["cursor"]=cursor;
        var id=checked(state.RandomStreams.Max(s=>s.Id)+1);state.RandomStreams.Add(new RandomStreamState(id,stream.Algorithm,Encoding.UTF8.GetBytes(descriptor.ToString(Formatting.None))));state.RandomAliases[destination]=id;
    }
    public static void Alias(SnapshotBuilder state,string source,string destination)=>state.RandomAliases[destination]=state.RandomAliases[source];
    public static void CopyCursor(SnapshotBuilder state,string source,string destination)
    {var stream=state.RandomStreams.Single(s=>s.Id==state.RandomAliases[source]);var descriptor=JObject.Parse(Encoding.UTF8.GetString(stream.State.ToArray()));ForkCursor(state,source,destination,(int)descriptor["cursor"]!);}
    public static void Attach(SnapshotBuilder state, IReadOnlyDictionary<string, string> blobs)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        foreach (var stream in state.RandomStreams.Where(s => s.Algorithm == "native:pooled-f32-v25641160"))
        {
            var descriptor = JObject.Parse(Encoding.UTF8.GetString(stream.State.ToArray())); var hash = (string)descriptor["pool"]!;
            if (battle.Fields.ContainsKey("rule/random-pool/" + hash)) continue;
            if (!blobs.TryGetValue(hash, out var encoded)) throw new NotSupportedException("The captured random pool is absent.");
            var bytes = Convert.FromBase64String(encoded); using var sha = SHA256.Create();
            if (bytes.Length == 0 || bytes.Length % 4 != 0 || BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant() != hash)
                throw new ArgumentException("Captured random pool identity differs.");
            var id = CilHeap.Next(state); var fields = new Dictionary<string, StateValue> { ["hash"] = StateValue.Text(hash), ["length"] = StateValue.Int32(bytes.Length / 4) };
            var pages = (bytes.Length + 24575) / 24576; fields["pages"] = StateValue.Int32(pages);
            for (var i = 0; i < pages; i++) fields["page/" + i] = StateValue.Text(Convert.ToBase64String(bytes, i * 24576, Math.Min(24576, bytes.Length - i * 24576)));
            state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, Definition, battle.Id, StateLifetime.Battle, fields);
            battle = state.Entities[battle.Id].WithField("rule/random-pool/" + hash, StateValue.Reference(id)); state.Entities[battle.Id] = battle;
        }
    }
    public static int Roll(SnapshotBuilder state, string alias, int minimum, int maximum, bool clamp = true)
    {
        var physical = state.RandomAliases[alias]; var index = state.RandomStreams.FindIndex(s => s.Id == physical); var stream = state.RandomStreams[index];
        if (stream.Algorithm != "native:pooled-f32-v25641160") throw new NotSupportedException("Unexpected pooled random algorithm.");
        var descriptor = JObject.Parse(Encoding.UTF8.GetString(stream.State.ToArray())); var hash = (string)descriptor["pool"]!;
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var pool = state.Entities[battle.Fields["rule/random-pool/" + hash].AsReference()];
        if (pool.Definition != Definition || pool.Fields["hash"].AsText() != hash) throw new NotSupportedException("Random pool binding changed.");
        var position = (int)descriptor["cursor"]!; var length = pool.Fields["length"].AsInt32();
        if (position < 0 || position >= length || (long)maximum - minimum + 1 < 1 || (long)maximum - minimum + 1 > int.MaxValue) throw new ArgumentException("Invalid native die range or cursor.");
        var page = Convert.FromBase64String(pool.Fields["page/" + (position / 6144)].AsText()); var offset = position % 6144 * 4;
        var bits = page[offset] | page[offset + 1] << 8 | page[offset + 2] << 16 | page[offset + 3] << 24;
        var value = StateValue.Float32Bits(bits).AsFloat32(); if (value < 0 || value > 1 || float.IsNaN(value)) throw new ArgumentException("Invalid pooled sample.");
        var scaled = (double)value * (float)((long)maximum - minimum + 1);
        var result = unchecked((int)scaled + minimum); if (clamp) result = Math.Min(maximum, Math.Max(minimum, result));
        descriptor["cursor"] = (position + 1) % length;
        state.RandomStreams[index] = new RandomStreamState(physical, stream.Algorithm, Encoding.UTF8.GetBytes(descriptor.ToString(Formatting.None)));
        return result;
    }
}
