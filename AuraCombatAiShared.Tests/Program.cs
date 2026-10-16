using AuraCombatAi.Shared;
using AuraCombatSimulation.Shared;
using AuraDecision.Shared;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Security.Cryptography;
using static CombatAiTestFixtures;

ResetAssertions();
if (args.Length == 3 && args[0] == "--performance-report")
{
    CombatPerformanceStudy.Run(args[1], args[2]);
    return;
}
TrainingDataCatalogTests.Run();
if (args.SequenceEqual(new[] { "--suite", "training-data" }))
{
    Console.WriteLine($"Training data catalog passed: {Assertions} assertions.");
    return;
}
CombatAgentRuntimeBehaviorTests.Run();
CombatLiveDecisionLaneBehaviorTests.Run();
CombatAiDecisionBehaviorTests.Run();
RuntimeDecisionSafetyBehaviorTests.Run();
SemanticCausalityBehaviorTests.Run();
var simulationContext = CombatAiSimulationBehaviorTests.Run();
CombatAiTrainingBehaviorTests.Run(simulationContext);

Console.WriteLine($"AuraCombatAiShared.Tests passed: {Assertions} assertions.");
