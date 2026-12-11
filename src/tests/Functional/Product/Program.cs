using System;
using System.IO;
using Aura.Core.Api.Operations;

namespace Aura.Product.Tests;

internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            string root = Directory.CreateDirectory(args[1]).FullName;
            switch (args[0])
            {
                case "workshop": WorkshopChecks.Run(root); break;
                case "legacy-workshop": LegacyWorkshopChecks.Run(root); break;
                case "wallets": WalletChecks.Run(root); break;
                case "diagnostics": DiagnosticChecks.Run(root); break;
                case "records": RecordsReplayChecks.Run(root); break;
                default: throw new ArgumentException("未知的产品场景 " + args[0]);
            }
            Console.WriteLine("PASS " + args[0]);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}

internal static class Checks
{
    internal static T Take<T>(Result<T> result)
    {
        if (!result.IsSuccess)
            throw new InvalidOperationException($"{result.Error.Code} {result.Error.FieldPath} {result.Error.Message}");
        return result.Value;
    }

    internal static void Check(bool condition, string observation)
    {
        if (!condition) throw new InvalidOperationException(observation);
        Console.WriteLine("PASS " + observation);
    }
}
