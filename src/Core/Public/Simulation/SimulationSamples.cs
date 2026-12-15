using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Simulation
{
    public sealed class SimulationSample
    {
        public string Id { get; }
        public string Name { get; }
        public DateTime CapturedUtc { get; }
        public string Issue { get; }
        internal SimulationSample(string id, string name, DateTime time, string issue = "")
        { Id = id; Name = name; CapturedUtc = time; Issue = issue; }
    }
    /// <summary>Private samples use only the local visible perspective. Opening one supplies the normal isolated simulation.</summary>
    public interface ISimulationSamplesApi
    {
        Result<SimulationSample> CaptureSample(ScopeRef liveBattle, string name);
        Result<IReadOnlyList<SimulationSample>> ListSamples();
        Result<BattleSnapshot> OpenSample(string id);
        Result<string> ExportBattleState(BattleSnapshot snapshot);
        Result<string> ExportAdventureState(ScopeRef adventure);
    }
}
