using System;
using System.IO;

namespace Aura.Stage06.Tests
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
                    default: throw new ArgumentException("Unknown stage 06 scenario: " + args[0]);
                }
                Console.WriteLine("PASS " + args[0]);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
