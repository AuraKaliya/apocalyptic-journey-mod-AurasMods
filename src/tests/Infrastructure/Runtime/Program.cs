using System;
using System.IO;

namespace Aura.Runtime.Tests
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                if (args.Length != 2) throw new ArgumentException("Expected scenario and fixture directory.");
                var root = Directory.CreateDirectory(args[1]).FullName;
                switch (args[0])
                {
                    case "state-and-scopes": StateContractChecks.Run(root); break;
                    case "resource-lifetime": ResourceLifetimeChecks.Run(); break;
                    case "scheduler": RuntimeExperienceChecks.Run(root); break;
                    case "random": StateContractChecks.Random(root); break;
                    case "registration": RegistrationContractChecks.Run(root); break;
                    case "transactions":
                        TransactionContractChecks.Run(root);
                        break;
                    case "interrupt": TransactionContractChecks.SeedAndExit(root); break;
                    case "recover": TransactionContractChecks.RecoverAfterExit(root); break;
                    case "provider": ProviderChecks.Run(root, false); break;
                    case "provider-reverse": ProviderChecks.Run(root, true); break;
                    default: throw new ArgumentException("Unknown scenario " + args[0]);
                }
                Console.WriteLine("PASS " + args[0]);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
    }
}
