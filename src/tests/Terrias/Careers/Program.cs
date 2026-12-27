using System;
using System.Collections.Generic;
using System.IO;

namespace Aura.Careers.Tests;

internal static class Program
{
    private static int observations;
    internal static void Equal<T>(T expected,T actual,string purpose)
    {
        if(!EqualityComparer<T>.Default.Equals(expected,actual))
            throw new InvalidOperationException($"{purpose}。期望 {expected}，实际 {actual}");
        observations++;
    }

    private static int Main(string[] args)
    {
        try
        {
            if(args.Length!=3)throw new ArgumentException("Expected a case, isolated directory and repository root.");
            switch(args[0])
            {
                case "wuna": Wuna.Run();break;
                case "card-forecasts": CardForecasts.Run(args[1]);break;
                case "olimya": Olimya.Run();break;
                case "masquerade": Masquerade.Run();break;
                case "columbina":
                case "elements":
                    using(var engine=new ReactionEngine(Directory.CreateDirectory(args[1]).FullName,Path.GetFullPath(args[2])))
                    {
                        if(args[0]=="columbina")Columbina.Run(engine);
                        else Elements.Run(engine);
                    }
                    break;
                default:throw new ArgumentException("Unknown career test "+args[0]);
            }
            Console.WriteLine($"{observations} assertions");
            Console.WriteLine("PASS "+args[0]);
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
