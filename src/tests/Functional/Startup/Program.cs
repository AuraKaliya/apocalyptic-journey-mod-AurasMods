using System;
using System.IO;
using System.Reflection;

namespace Aura.Stage01.Tests;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 2) throw new ArgumentException("Expected a scenario and its private package directory.");
            string scenario = args[0];
            string root = Path.GetFullPath(args[1]);
            bool contract = scenario == "runtime";
            if (contract)
            {
                string folder = Path.Combine(root, "Terrias", "Runtime");
                foreach (var name in new[] { "Aura.Core.Api", "Aura.Foundation", "Aura.Core" })
                    Assembly.LoadFrom(Path.Combine(folder, name + ".dll"));
            }

            // The version tests must choose their Core before the CLR resolves any contract fixture.
            string suite = contract ? "RuntimeContractChecks" : "HostCycleChecks";
            var type = typeof(Program).Assembly.GetType("Aura.Stage01.Tests." + suite, throwOnError: true)!;
            var run = type.GetMethod("Run", BindingFlags.Static | BindingFlags.Public)!;
            run.Invoke(null, contract ? new object[] { root } : new object[] { scenario, root });
            Console.WriteLine("PASS " + scenario);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error is TargetInvocationException && error.InnerException != null ? error.InnerException : error);
            return 1;
        }
    }
}
