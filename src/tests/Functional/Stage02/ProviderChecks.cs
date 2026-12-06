using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Hosting;
using Aura.Core.Hosting.Modules;

namespace Aura.Stage02.Tests
{
    internal static class ProviderChecks
    {
        private static void RequireRuntime(List<string> logs, params string[] providers)
        {
            foreach (var provider in providers)
                StateContractChecks.Require(logs.Count(line => line == $"event=module.activated provider={provider} module=Runtime") == 1,
                    $"Expected one active Runtime module for {provider}");
        }

        internal static void Legacy(string root)
        {
            var logs = new List<string>();
            var round = new ModuleRound("previous-sdk",1,new ModuleAssemblyStore());
            void Log(string line) { logs.Add(line); Console.WriteLine(line); }
            round.Start(new[]{Path.Combine(root,"Terrias"), Path.Combine(root,"AuraTools")},Log);
            try
            {
                var product = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "Terrias.Runtime");
                var reference = product.GetReferencedAssemblies().Single(a => a.Name == "Aura.Core.Api");
                StateContractChecks.Require(reference.Version == new Version(0,1,0,0) &&
                    typeof(ICoreModule).Assembly.GetName().Version! > reference.Version, "Original SDK binary was not exercised");
                RequireRuntime(logs, "Terrias", "AuraTools");
            }
            finally { round.Stop(Log); }
        }

        internal static void Run(string root, bool reverse)
        {
            var logs = new List<string>();
            var packages = new[] { "Terrias", "AuraTools", "StudyLedger", "StudyObserver" }
                .Select(name => Path.Combine(root, name)).ToArray();
            if (reverse) Array.Reverse(packages);
            var round = new ModuleRound("sdk-integration", 1, new ModuleAssemblyStore());
            void Log(string line) { logs.Add(line); Console.WriteLine(line); }
            round.Start(packages, Log);
            try
            {
                RequireRuntime(logs, "Terrias", "AuraTools", "StudyLedger", "StudyObserver");
                var world = (RoundServices)typeof(ModuleRound).GetField("services", BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(round)!;
                var adventure = world.Scopes.Open(ScopeKind.Adventure, world.Scopes.Root, OwnerRef.System, "study", "RoleTable.Listen");
                foreach (var level in new[]{"level_10044","level_10045"})
                {
                    var tags = world.BattleTags(adventure,level);
                    StateContractChecks.Require(tags.Length >= 1, "Reference provider did not transform the battle descriptor");
                    var battle = world.Scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,level,"Fight_Start.Init",tags);
                    world.Scopes.Close(battle);
                }
                world.Scopes.Close(adventure);
                var evidence = (string[]?)AppDomain.CurrentDomain.GetData("Aura.Stage02.Reference.Evidence.v1") ?? Array.Empty<string>();
                foreach (var item in evidence) Console.WriteLine(item);
                bool Has(params string[] fields) => evidence.Any(item => fields.All(item.Contains));
                StateContractChecks.Require(Has("event=battle.read","battleValue=5","completedBattles=0") &&
                    Has("event=battle.read","battleValue=5","completedBattles=1") && Has("event=subscription.detached","saved=1") &&
                    Has("event=subscription.resumed","kind=Rebased","revision=2") &&
                    Has("level=level_10044","nested=NotAuthorized") && Has("level=level_10045","nested=NotAuthorized"), "Incomplete provider evidence");
                StateContractChecks.Require(!logs.Any(l => l.Contains("append-rejected") || l.Contains("observer-failed") || l.Contains("annotation-rejected")), "Reference provider reported failure");
            }
            finally { round.Stop(Log); }
        }
    }
}
