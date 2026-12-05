using System;
using System.IO;

namespace Aura.Stage07.Tests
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
                    case "modes": AdventureModeContractChecks.Run(root); break;
                    case "shared": SharedInventoryContractChecks.Run(root); break;
                    default: throw new ArgumentException("Unknown stage 07 scenario: " + args[0]);
                }
                Console.WriteLine("PASS " + args[0]);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
