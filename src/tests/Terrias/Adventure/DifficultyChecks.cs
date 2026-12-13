using System;
using System.Reflection;
using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Content.Tests;

internal static class DifficultyChecks
{
    private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);

    private static void Reject<T>(Result<T> result,CoreErrorCode reason)
    {
        if(result.IsSuccess||result.Error.Code!=reason)throw new InvalidOperationException("Expected "+reason);
    }

    internal static void Run(string root,Assembly terrias)
    {
        var round=new RoundServices("difficulty",1,root,Console.WriteLine);
        var owner=round.Bind("Terrias","Runtime");
        var other=round.Bind("Terrias","Other");
        try
        {
            foreach(string name in new[]{"NativeDifficulties","AbyssalShock"})
            {
                var module=(ICoreModule)Activator.CreateInstance(terrias.GetType("Terrias.Adventure."+name,true)!)!;
                Ok(module.Activate(owner));
                Ok(module.Activate(owner));
            }
            var api=Ok(owner.GetService<IDifficultyApi>());
            var boundary=(IBoundaryDifficultyApi)api;
            DifficultyRule Sunset(int cap)=>new("Sunset","Terrias_terrias_terrias_sunset_expedition",
                DifficultyMoment.PriorBattlesHealthLoss,1,null,cap);
            BoundaryDifficulty Shock(int levels)=>new("AbyssalShock","1","Terrias_terrias_terrias_abyssal_shock",levels,"Fragmented",2,30);
            Reject(api.Register(Sunset(101)),CoreErrorCode.InvalidInput);
            Reject(api.Register(Sunset(49)),CoreErrorCode.Conflict);
            var current=Ok(api.Register(Sunset(50)));
            Reject(Ok(other.GetService<IDifficultyApi>()).Update(Sunset(40),current),CoreErrorCode.StaleRevision);
            var next=Ok(api.Update(Sunset(40),current));
            Reject(api.Withdraw("Sunset",current),CoreErrorCode.StaleRevision);
            Ok(api.Withdraw("Sunset",next));
            Reject(boundary.RegisterBoundary(Shock(0)),CoreErrorCode.InvalidInput);
            Reject(boundary.RegisterBoundary(Shock(5)),CoreErrorCode.Conflict);
            current=Ok(boundary.RegisterBoundary(Shock(6)));
            next=Ok(boundary.UpdateBoundary(Shock(5),current));
            Reject(boundary.WithdrawBoundary("AbyssalShock",current),CoreErrorCode.StaleRevision);
            Ok(boundary.WithdrawBoundary("AbyssalShock",next));
        }
        finally {other.Close();owner.Close();round.Close();}
    }
}
