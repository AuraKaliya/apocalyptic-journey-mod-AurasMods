using System;
using System.IO;

namespace Aura.Stage08.Tests
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                string root=Directory.CreateDirectory(args[1]).FullName;
                switch(args[0])
                {
                    case "projection": CompanionProjectionChecks.Run(root);break;
                    case "collection":
                        CaptureCollectionChecks.Run(root);
                        FamiliarDepartureChecks.Run(Path.Combine(root, "departure"));
                        ArtifactBattleChecks.Run(Path.Combine(root, "equipment"));
                        break;
                    default: throw new ArgumentException("Unknown stage 08 scenario: "+args[0]);
                }
                Console.WriteLine("PASS "+args[0]);return 0;
            }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
    }
}
