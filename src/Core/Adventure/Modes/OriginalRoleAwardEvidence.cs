using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    private const string BodyStamp = "Aura.Core.RoleAward.Body.1", AwardResult = "Aura.Core.RoleAward.Result/";
    private sealed class AwardResultProof
    {
        public string Order = "", Actor = "", Attribute = "";
        public int Before, Delta, Actual;
        public SortedDictionary<string,string> Blessings = new(StringComparer.Ordinal);
        internal string Encode() => JsonConvert.SerializeObject(this);
    }
    internal static void OmitAwardProtocol(JObject marks)
    {
        marks.Remove(BodyStamp);
        foreach (var p in marks.Properties().Where(p => p.Name.StartsWith(AwardResult, StringComparison.Ordinal)).ToArray()) p.Remove();
    }
    private static string ActualAwardBody(RoleTable role)
    {
        var body = JObject.FromObject(role);
        if (body["SpecialVarMap"] is JObject marks)
        {
            marks.Remove(BodyStamp);
            foreach (var p in marks.Properties().Where(p => p.Name.StartsWith("Aura.Core.Opening.RoleSync", StringComparison.Ordinal)).ToArray()) p.Remove();
        }
        return OpeningOrder.Hash(OpeningBaseline.Canonical(body));
    }
    private static (long Revision, string Body) ReadAwardStamp(RoleTable role, string save)
    {
        if (!role.SpecialVarMap.TryGetValue(BodyStamp, out string raw)) return (0, "");
        var data = JArray.Parse(raw);
        if (data.Count != 4 || (string?)data[0] != save || (string?)data[1] != role.Id ||
            data[2]?.Type != JTokenType.Integer || (long)data[2]! <= 0 || (string?)data[3] is not string hash || hash.Length != 64)
            throw new InvalidDataException("本源角色版本见证损坏。");
        return ((long)data[2]!, hash);
    }
    private void StampAwardBody(RoleTable role)
    {
        if (!host.HasLocalPlayer || role.Id != host.LocalPlayer.Id || !ReferenceEquals(role, RoleTable.Instance) || CurrentSave.Length == 0 ||
            !role.SpecialVarMap.Keys.Any(k => k.StartsWith(AwardResult, StringComparison.Ordinal))) return;
        var prior = ReadAwardStamp(role, CurrentSave);
        string digest = ActualAwardBody(role);
        if (prior.Body == digest) return;
        role.SpecialVarMap[BodyStamp] = new JArray(CurrentSave, role.Id, checked(prior.Revision + 1), digest).ToString(Formatting.None);
    }
    private static AwardResultProof? ReadAwardOutcome(RoleTable role, RoleAward row)
    {
        if (!role.SpecialVarMap.TryGetValue(AwardResult + row.Id, out string text)) return null;
        var result = JsonConvert.DeserializeObject<AwardResultProof>(text);
        if (result?.Order != (row.Native?.Signature ?? row.Seal) || result.Actor != row.Player || result.Attribute != row.Attribute ||
            result.Delta < 0 || result.Delta > row.Amount || result.Blessings == null)
            throw new InvalidDataException("本源原物收据与权限不符。");
        return result;
    }
    private void RecordAwardOutcome(RoleTable role, RoleAward row)
    {
        if (row.Native is not OpeningOrder order || ReadAwardOutcome(role, row) != null || !OpeningNativeRole.Verify(role, order).IsSuccess) return;
        int slot = Array.IndexOf(OpeningBaseline.Names, row.Attribute);
        var prior = new HashSet<string>(order.Before.Blessings.Select(b => b.Instance), StringComparer.Ordinal);
        var proof = new AwardResultProof { Order = order.Signature, Actor = row.Player, Attribute = row.Attribute,
            Before = order.Before.OriginValues[slot], Delta = order.OriginAdds[slot], Actual = role.VarsMap[row.Attribute] };
        foreach (var item in role.blessingConfigs.Where(b => !prior.Contains(b.InstanceID)))
            proof.Blessings.Add(item.InstanceID, item.data["Id"]);
        role.SpecialVarMap[AwardResult + row.Id] = proof.Encode();
        StampAwardBody(role);
    }
    private static bool HasPhysicalOutcome(RoleTable role, AwardResultProof result) =>
        role.VarsMap.TryGetValue(result.Attribute, out int actual) && actual == result.Actual &&
        result.Blessings.All(kv => role.blessingConfigs.Any(b => b.InstanceID == kv.Key && b.data["Id"] == kv.Value));
    private static bool OnDisk(JToken? role, RoleAward row)
    {
        var marks = role?["SpecialVarMap"];
        if (row.Outcome == null || marks == null || (string?)marks[OpeningNativeRole.Applied + row.Suffix] != row.Seal ||
            (string?)marks[AwardResult + row.Id] != row.Outcome.Encode() || (string?)marks[BodyStamp] != row.TerminalStamp ||
            (int?)role?["VarsMap"]?[row.Attribute] != row.Outcome.Actual || role?["blessingConfigs"] is not JArray held) return false;
        return row.Outcome.Blessings.All(kv => held.Any(b => (string?)b["Vars"]?["InstanceID"] == kv.Key && (string?)b["Vars"]?["Id"] == kv.Value));
    }
    internal static string AwardOwnerKey(string player) => AtomicFileStore.Key(player).Substring(0, 32);
    internal static string AwardAddress(string prefix, string player, long sequence, string id) =>
        prefix + AwardOwnerKey(player) + "/" + sequence.ToString("D12", CultureInfo.InvariantCulture) + "/" + id;
    internal static void BlockDamagedOrder(string key, string prefix, Dictionary<string,long> barriers, HashSet<string> damaged)
    {
        string[] pieces = key.Substring(prefix.Length).Split('/');
        if (pieces.Length != 3 || pieces[0].Length != 32 || !long.TryParse(pieces[1], NumberStyles.None, CultureInfo.InvariantCulture, out long sequence)) return;
        if (!barriers.TryGetValue(pieces[0], out long old) || sequence < old) barriers[pieces[0]] = sequence;
        damaged.Add(pieces[2]);
    }
}
