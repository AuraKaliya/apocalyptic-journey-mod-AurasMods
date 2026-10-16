using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AuraCombatAi.Shared;
using Newtonsoft.Json;
using static CombatAiTestFixtures;

internal static class CombatPerformanceStudy
{
    internal static void Run(string repository, string output)
    {
        var root = Path.GetFullPath(repository);
        var packagePath = Directory.EnumerateFiles(Path.Combine(root, "AuraToolsExp", "ModResource", "Model"),
            "foundation-model-package-v5.json", SearchOption.AllDirectories).Single();
        var package = JsonConvert.DeserializeObject<CombatFoundationModelPackage>(File.ReadAllText(packagePath))!;
        if (!CombatPolicyValueArtifactProtocol.TryLoad(Path.GetDirectoryName(packagePath)!, package.ModelArtifact,
                out var runtime, out var reason)) throw new InvalidOperationException(reason);
        var state = BuildHandTransformFixture(true);
        var decision = new CombatDecisionEngine().Choose(state, new CombatDecisionProfile { SearchTimeBudgetMilliseconds = 50 });
        var basis = CombatPolicyValueEncoding.BuildInput(state, decision.Candidates);
        if (basis.Candidates.Count == 0) throw new InvalidOperationException("Probe has no legal candidate features.");
        var rows = new List<object>();
        foreach (var count in new[] { 4, 16, 64, 128 })
        foreach (var varying in new[] { false, true })
        {
            var model = new ManagedCombatPolicyValueModel(runtime);
            var input = new CombatPolicyValueInput { StateFeatures = new(basis.StateFeatures) };
            for (var i = 0; i < count; i++)
            {
                var source = basis.Candidates[i % basis.Candidates.Count];
                input.Candidates.Add(new() { CandidateId = "probe-" + i, SourceId = source.SourceId,
                    Features = new(source.Features) });
            }
            for (var i = 0; i < 32; i++) model.Evaluate(input);
            var samples = new List<double>(200);
            var beforeAllocation = GC.GetAllocatedBytesForCurrentThread();
            var process = Process.GetCurrentProcess();
            var beforeCpu = process.TotalProcessorTime.TotalMilliseconds;
            var beforeHits = model.ActionTowerCacheHits;
            var beforeMisses = model.ActionTowerCacheMisses;
            for (var i = 0; i < 200; i++)
            {
                if (varying)
                    for (var j = 0; j < input.Candidates.Count; j++) input.Candidates[j].Features["damage"] = 1d + i + j;
                var start = Stopwatch.GetTimestamp();
                var prediction = model.Evaluate(input);
                if (!double.IsFinite(prediction.ExpectedReturn)) throw new InvalidOperationException("Non-finite prediction.");
                samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - beforeAllocation;
            rows.Add(new { kind = "inference", candidates = count, input = varying ? "varying-actions" : "cached-actions",
                samples = samples.Count, medianMs = Quantile(samples, .5), p95Ms = Quantile(samples, .95),
                allocatedBytesPerDecision = allocated / samples.Count,
                processCpuMs = process.TotalProcessorTime.TotalMilliseconds - beforeCpu,
                cacheHits = model.ActionTowerCacheHits - beforeHits, cacheMisses = model.ActionTowerCacheMisses - beforeMisses });
        }
        foreach (var budget in new[] { 50, 150, 250 })
        {
            var samples = new List<double>();
            var actions = new Dictionary<string, int>();
            var engine = new CombatDecisionEngine();
            var profile = new CombatDecisionProfile { SearchTimeBudgetMilliseconds = budget, SearchQuality = "balanced" };
            engine.Choose(BuildHandTransformFixture(true), profile);
            engine.Choose(BuildHandTransformFixture(false), profile);
            for (var i = 0; i < 48; i++)
            {
                var scene = BuildHandTransformFixture(i % 2 == 0);
                var start = Stopwatch.GetTimestamp();
                var result = engine.Choose(scene, profile);
                samples.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                var selected = result.Action?.CandidateId ?? "none";
                actions[selected] = actions.GetValueOrDefault(selected) + 1;
            }
            rows.Add(new { kind = "baseline-search-fixture", budgetMs = budget, samples = samples.Count,
                medianMs = Quantile(samples, .5), p95Ms = Quantile(samples, .95), actions });
        }
        var report = new
        {
            createdUtc = DateTime.UtcNow,
            evidence = "Offline .NET production inference kernel, shipped weights, synthetic decision fixtures. Not Unity frame timing, game win-rate, or model qualification.",
            runtime = RuntimeInformation.FrameworkDescription, logicalProcessors = Environment.ProcessorCount,
            tieredCompilation = Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") ?? "default",
            packageHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(packagePath))),
            package.DeploymentTier, package.CapabilityStatus, runtime.StateDimensions, runtime.ActionDimensions, runtime.HiddenDimensions,
            weightBytes = package.ModelArtifact!.WeightsByteLength, rows
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
        File.WriteAllText(output, JsonConvert.SerializeObject(report, Formatting.Indented));
        Console.WriteLine(JsonConvert.SerializeObject(report, Formatting.Indented));
    }

    private static double Quantile(List<double> values, double quantile)
    {
        var sorted = values.Order().ToArray();
        return sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(quantile * sorted.Length) - 1)];
    }
}
