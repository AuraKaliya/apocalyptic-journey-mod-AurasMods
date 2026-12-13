using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Aura.Economy.Tests
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                string dir = Directory.CreateDirectory(args[1]).FullName;
                switch (args[0])
                {
                    case "rewards": Contract("RewardContractChecks", dir); break;
                    case "rewards-interrupt": Contract("RewardContractChecks", dir, "Interrupt"); break;
                    case "rewards-reopen": Contract("RewardContractChecks", dir, "Reopen"); break;
                    case "shop": Contract("ShopContractChecks", dir); break;
                    case "vault-meal": MapMealChecks.Run(); break;
                    case "inventory": InventoryContractChecks.Run(dir); break;
                    case "inventory-interrupt": InventoryContractChecks.Interrupt(dir); break;
                    case "inventory-reopen": InventoryContractChecks.Reopen(dir); break;
                    default: throw new ArgumentException("Unknown case " + args[0]);
                }
                Console.WriteLine("PASS " + args[0]);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex.GetBaseException()); return 1; }
        }

        private static void Contract(string name, string dir, string method = "Run")
        {
            var fixture = typeof(Program).Assembly.GetTypes().Single(t => t.Name == name);
            fixture.GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { dir });
        }
    }
}
