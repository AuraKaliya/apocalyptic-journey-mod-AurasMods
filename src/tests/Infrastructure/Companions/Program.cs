using System;
using System.IO;

namespace Aura.Companions.Tests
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
                        break;
                    case "spirit-bag":
                        InitialRosterChecks.Run(root,args[2],args[3],bag:true);
                        break;
                    case "spirit-warehouse":
                        InitialRosterChecks.Run(root,args[2],args[3],warehouse:true);
                        break;
                    case "familiar-house":
                        InitialRosterChecks.RunHouse(root,args[2],args[3]);
                        break;
                    case "initial-roster":
                        InitialRosterChecks.Run(root,args[2],args[3]);
                        break;
                    case "departure": FamiliarDepartureChecks.Run(Path.Combine(root, "departure"));
                        break;
                    case "equipment": ArtifactBattleChecks.Run(Path.Combine(root, "equipment"));
                        break;
                    default: throw new ArgumentException("Unknown scenario: "+args[0]);
                }
                Console.WriteLine("PASS "+args[0]);return 0;
            }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
        }
    }
}
