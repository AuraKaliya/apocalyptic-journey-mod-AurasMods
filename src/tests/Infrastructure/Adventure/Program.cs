using System;
using System.IO;

namespace Aura.Adventure.Tests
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
                    case "nodes": AdventureMapContractChecks.Run(root); break;
                    case "events": AdventureEventContractChecks.Run(root); break;
                    case "menu": MenuPresentationChecks.Run(); break;
                    case "world-journey": WorldJourneyChecks.Run(root,args[2]); break;
                    case "modes": AdventureModeContractChecks.Run(root); break;
                    case "endless-abyss": EndlessAbyssChecks.Run(args[2],args[3],root); break;
                    case "solar-preparation": SolarPreparationChecks.Run(args[2],args[3]); break;
                    case "shared": SharedInventoryContractChecks.Run(root); break;
                    default: throw new ArgumentException("Unknown scenario: " + args[0]);
                }
                Console.WriteLine("PASS " + args[0]);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
