using System;
using System.IO;

namespace Aura.Combat.Tests
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                string root = Directory.CreateDirectory(args[1]).FullName;
                switch (args[0])
                {
                    case "cards": CombatCardContractChecks.Run(root); break;
                    case "effects": CombatEffectsContractChecks.Run(root); break;
                    case "simulation": SimulationContractChecks.Run(root); break;
                    case "tactics": TacticalChecks.Run(root); break;
                    case "battle-rules": BattleRuleChecks.Run(root); break;
                    case "tactical-agent": TacticalChecks.Bridge(root,args[2],args[3]); break;
                    default: throw new ArgumentException("Unknown scenario: " + args[0]);
                }
                Console.WriteLine("PASS " + args[0]);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
