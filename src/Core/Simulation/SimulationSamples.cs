using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Records;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Simulation
{
    internal sealed partial class SimulationService
    {
        private sealed class SampleScene
        {
            internal FightManager Fight = null!;
            internal object Epoch = null!;
            internal string Level = "";
            internal RoleTable? Role;
            internal IStatusManager? Body;
            internal bool Matches(OwnerRef player)
            {
                var role = RoleTable.Instance; var body = FightPlayer.Instance?.Status;
                if (Fight == null || !ReferenceEquals(Fight, FightManager.Instance) || Fight.IsFake || Witch.UI.Window.FightUI.IsReset ||
                    Fight.fightType is FightType.None or FightType.Win or FightType.Loss or FightType.Escape ||
                    Fight.level != Level || !ReferenceEquals(Epoch, Fight.TempVarsMap) || role?.Id != player.Id ||
                    body == null || body.InstanceId != player.Id || Fight.statuses == null || !Fight.statuses.TryGetValue(player.Id, out var current) ||
                    !ReferenceEquals(current, body)) return false;
                Role ??= role; Body ??= body;
                return ReferenceEquals(role, Role) && ReferenceEquals(body, Body);
            }
        }
        private readonly Dictionary<ScopeRef, SampleScene> sampleScenes = new();
        private void ObserveSampleBattle(ScopeChange change)
        {
            if (change.Scope.Kind != ScopeKind.Battle) return;
            if (change.Kind == ScopeChangeKind.Closed) { sampleScenes.Remove(change.Scope); return; }
            var fight = FightManager.Instance;
            if (change.Kind == ScopeChangeKind.Opened && change.Source == "Fight_Start.Init" && fight != null && !fight.IsFake &&
                !Witch.UI.Window.FightUI.IsReset && fight.TempVarsMap != null)
                sampleScenes[change.Scope] = new SampleScene { Fight = fight, Epoch = fight.TempVarsMap, Level = fight.level };
        }
        private string? sampleRoot;
        private string? exportRoot;
        internal void SetSampleRoot(string dataRoot)
        {
            sampleRoot=AtomicFileStore.Resolve(dataRoot,"Simulation/Samples");
            exportRoot=AtomicFileStore.Resolve(dataRoot,"Exports/States");
        }
        private sealed partial class Api : ISimulationSamplesApi
        {
            private const int MaxSampleBytes = 32 * 1024 * 1024;
            private string SampleFolder => AtomicFileStore.Resolve(service.sampleRoot!, AtomicFileStore.Key(access.LocalPlayer.Id + "\n" + access.Provider.Value).Substring(0, 32));
            private Result<T> WithSamples<T>(Func<Result<T>> operation, bool write = false)
            {
                var health = write ? access.CheckControl() : access.CheckRead(access.Runtime);
                if (!health.IsSuccess) return Result<T>.Failure(health.Error);
                if (!access.HasLocalPlayer || service.sampleRoot == null)
                    return Result<T>.Failure(CoreErrorCode.SourceUnavailable, "请先载入本机玩家档案。");
                try { return operation(); }
                catch (Exception ex) when (SampleError(ex))
                { return Result<T>.Failure(CoreErrorCode.InvalidInput, ex.GetBaseException().Message); }
            }
            private static bool SampleError(Exception ex) => ex is IOException or JsonException or UnauthorizedAccessException or
                ArgumentException or FormatException or OverflowException or InvalidOperationException or InvalidCastException or KeyNotFoundException;
            private static bool SampleId(string id) => id != null && id.Length == 64 && id.All(Uri.IsHexDigit);
            private string SampleHash(string name, JObject data) => AtomicFileStore.Key(new JArray(access.LocalPlayer.Id,
                access.Provider.Value, name, data).ToString(Formatting.None));
            private (SimulationSample Info, JObject State) ReadSample(string id)
            {
                if (!SampleId(id)) throw new InvalidDataException("样本编号无效。");
                string path = AtomicFileStore.Resolve(SampleFolder, id + ".json");
                using var stream = File.OpenRead(path);
                if (stream.Length > MaxSampleBytes) throw new InvalidDataException("样本超出读取容量。");
                using var text = new StreamReader(stream);
                using var parser = new JsonTextReader(text) { MaxDepth = 64, DateParseHandling = DateParseHandling.None };
                var envelope = JObject.Load(parser, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                if (parser.Read() || (int?)envelope["version"] != 1 || (string?)envelope["owner"] != access.LocalPlayer.Id ||
                    (string?)envelope["provider"] != access.Provider.Value || envelope["state"] is not JObject state ||
                    (string?)state["player"] != access.LocalPlayer.Id || (string?)envelope["name"] is not string name || name.Length > 80 ||
                    (string?)envelope["id"] != id || SampleHash(name, state) != id ||
                    !DateTime.TryParseExact((string?)envelope["utc"], "O", CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time))
                    throw new InvalidDataException("样本版本、作者、编号或内容摘要不匹配。");
                return (new SimulationSample(id, name, time.ToUniversalTime()), state);
            }
            public Result<SimulationSample> CaptureSample(ScopeRef liveBattle, string name) => WithSamples(() =>
            {
                name = name?.Trim() ?? "";
                if (name.Length < 1 || name.Length > 80 || name.Any(char.IsControl))
                    return Result<SimulationSample>.Failure(CoreErrorCode.InvalidInput, "样本名称需要 1–80 个可见字符。");
                var player = access.LocalPlayer;
                if (!service.sampleScenes.TryGetValue(liveBattle, out var scene) || !scene.Matches(player))
                    return Result<SimulationSample>.Failure(CoreErrorCode.SourceUnavailable, "当前不是原角色所在的真实战斗现场。");
                var snapshot = CaptureBattle(liveBattle, player);
                if (!snapshot.IsSuccess) return Result<SimulationSample>.Failure(snapshot.Error);
                if (!access.HasLocalPlayer || !access.LocalPlayer.Equals(player) || !service.scopes.IsLive(liveBattle) ||
                    !service.sampleScenes.TryGetValue(liveBattle, out var live) || !ReferenceEquals(live, scene) || !scene.Matches(player))
                    return Result<SimulationSample>.Failure(CoreErrorCode.ScopeClosed, "取样期间原战斗、回合批次或本机身体已改变。");
                var state = RecordedSimulation.Save(snapshot.Value);
                string id = SampleHash(name, state), destination = AtomicFileStore.Resolve(SampleFolder, id + ".json");
                if (!File.Exists(destination))
                {
                    var envelope = new JObject { ["version"] = 1, ["id"] = id, ["name"] = name,
                        ["owner"] = access.LocalPlayer.Id, ["provider"] = access.Provider.Value,
                        ["utc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture), ["state"] = state };
                    byte[] bytes = AtomicFileStore.Utf8(envelope.ToString(Formatting.None));
                    if (bytes.Length > MaxSampleBytes) return Result<SimulationSample>.Failure(CoreErrorCode.InvalidInput, "该现场超过样本容量。");
                    string staging = AtomicFileStore.Resolve(SampleFolder, "." + Guid.NewGuid().ToString("N") + ".sample");
                    try
                    {
                        AtomicFileStore.Write(staging, bytes);
                        try { File.Move(staging, destination); }
                        catch (IOException) when (File.Exists(destination)) { }
                    }
                    finally { if (File.Exists(staging)) File.Delete(staging); }
                }
                return Result<SimulationSample>.Success(ReadSample(id).Info);
            }, true);
            public Result<IReadOnlyList<SimulationSample>> ListSamples() => WithSamples(() =>
            {
                var list = new List<SimulationSample>();
                if (Directory.Exists(SampleFolder))
                    foreach (var path in Directory.EnumerateFiles(SampleFolder, "*.json", SearchOption.TopDirectoryOnly))
                    {
                        string id = Path.GetFileNameWithoutExtension(path);
                        if (!SampleId(id)) continue;
                        try { list.Add(ReadSample(id).Info); }
                        catch (Exception ex) when (SampleError(ex)) { list.Add(new SimulationSample(id, id.Substring(0, 12), DateTime.MinValue, ex.GetBaseException().Message)); }
                    }
                return Result<IReadOnlyList<SimulationSample>>.Success(list.OrderByDescending(s => s.CapturedUtc).ThenBy(s => s.Id, StringComparer.Ordinal).ToArray());
            });
            public Result<BattleSnapshot> OpenSample(string id) => WithSamples(() =>
                Result<BattleSnapshot>.Success(RecordedSimulation.Restore(ReadSample(id).State, access.LocalPlayer.Id, service)));
        }
    }
}
