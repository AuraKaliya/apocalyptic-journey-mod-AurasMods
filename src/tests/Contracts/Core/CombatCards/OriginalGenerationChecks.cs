using System;
using System.IO;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;

namespace Aura.Stage06.Tests;

public static partial class CombatCardContractChecks
{
    private static void OriginalGenerationChecks(string root)
    {
        var f=new Fixture(Path.Combine(root,"original-generation"));
        var req=new HandEntryRequest(HandEntryKind.Generate,nativeId:"sample");
        bool live=true;
        string? marked=null;
        (OperationId Operation,CombatCardService.OriginalGeneration Binding) Submit(OverflowPolicy policy)
        {
            var preview=Take(f.Api.PreviewHandEntry(f.Battle,f.Player,req,policy));
            var tx=Take(f.Ops.BeginOperation(new OperationRequest(f.Battle,Guid.NewGuid().ToString("N"),f.Player,"GenerateOriginal"))).Transaction!;
            Take(f.Api.RequestHandEntry(tx,f.Player,preview.Zones.Revision,req,policy));
            var bound=f.World.TrackGeneration(f.Battle,tx.Operation,()=>live,id=>
            {
                Assert(f.Game.Board.Find(id)?.Zone==CardZone.Generated,"physical tag was applied after native hand routing");
                marked=id;
            });
            Take(f.Ops.Commit(tx));return (tx.Operation,bound);
        }
        f.Game.Board.Capacity=0;
        var full=Submit(new OverflowPolicy());
        Assert(full.Binding.Line is {Outcome:HandOutcome.Routed,Destination:CardZone.DrawPile}&&marked!=null&&full.Binding.Line.InstanceId==marked,
            "the tagged full-hand generated original did not remain in the owner's draw pile");
        full.Binding.Close();
        var discard=Submit(new OverflowPolicy(OverflowKind.RouteTo,CardZone.Discard));
        Assert(discard.Binding.Line is {Outcome:HandOutcome.Routed,Destination:CardZone.Discard}&&
            f.Game.Board.Find(discard.Binding.Line.InstanceId)?.Zone==CardZone.Discard,"registered overflow policy lost the actual generated physical");
        discard.Binding.Close();

        f.Game.Board.Capacity=1;marked=null;
        var queued=Submit(new OverflowPolicy());
        var line=queued.Binding.Line!;
        Assert(line.Outcome==HandOutcome.Queued&&line.InstanceId==marked&&!f.World.HandEntryReturned(f.Battle,queued.Operation),
            "queued generation was lost or completed before native creation");
        string physical=line.InstanceId!;
        f.Game.Board.Find(physical)!.Zone=CardZone.Hand;
        var arrival=f.World.RegisteredHand(physical,"sample")!;
        Assert(queued.Binding.Line!.Outcome==HandOutcome.Entered&&!f.World.HandEntryReturned(f.Battle,queued.Operation),
            "generated hand entry completed during the original's creation script");
        f.World.Entered(physical,"sample",arrival);
        Assert(f.World.HandEntryReturned(f.Battle,queued.Operation),"completed generated hand entry was not returned");
        queued.Binding.Close();

        marked=null;
        var deferred=Submit(new OverflowPolicy(OverflowKind.Defer,fallback:new OverflowPolicy()));
        Assert(deferred.Binding.Line!.Outcome==HandOutcome.Waiting,"expected a pending generated original");
        live=false;
        deferred.Binding.Close();
        f.Game.Board.Capacity=2;
        f.World.Pump();f.World.Pump();
        Assert(marked==null&&f.Game.Generated==3&&deferred.Binding.Line!.Outcome==HandOutcome.NeedsReconciliation,
            "a retired issuer generated a card after a slot reopened");
    }
}
