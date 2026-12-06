using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Aura.Stage01.Tests;

internal static class Program
{
    // Keep BCL-only callback evidence separate from the runtime's own lifecycle logs.
    private static readonly List<string> Callbacks = new();
    internal static void ExpectCallbacks(string action, int generation, IEnumerable<string> expected)
    {
        string prefix = action + "/" + generation.ToString(CultureInfo.InvariantCulture) + "/";
        var actual = Callbacks.Where(c => c.StartsWith(prefix, StringComparison.Ordinal)).Select(c => c.Substring(prefix.Length)).ToArray();
        var required = expected.ToArray();
        if (!actual.OrderBy(c => c, StringComparer.Ordinal).SequenceEqual(required.OrderBy(c => c, StringComparer.Ordinal)))
            throw new InvalidOperationException(prefix + " expected " + string.Join(",", required) + " observed " + string.Join(",", actual));
        Console.WriteLine("Verified " + prefix + actual.Length + " product module callbacks.");
    }

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 2) throw new ArgumentException("Expected a scenario and its private package directory.");
            string scenario = args[0];
            string root = Path.GetFullPath(args[1]);
            AppDomain.CurrentDomain.SetData("Aura.Stage01.Tests.ProductCallbacks", Callbacks);
            bool contract = scenario == "runtime";
            if (contract)
            {
                string folder = Path.Combine(root, "Terrias", "Runtime");
                foreach (var name in new[] { "0Harmony", "Aura.Core.Api", "Aura.Foundation", "Aura.Core" })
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
