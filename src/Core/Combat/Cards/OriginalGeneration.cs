using System;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Combat.Cards;

internal sealed partial class CombatCardService
{
    // Bound to a single Generate request. A deferred overflow decision can materialize the card later.
    internal sealed class OriginalGeneration
    {
        private readonly Battle battle;
        private readonly OperationId operation;
        private Func<bool>? live;
        internal Action<string>? Prepare { get; private set; }

        internal OriginalGeneration(Battle battle,OperationId operation,Func<bool> live,Action<string>? prepare)
        {this.battle=battle;this.operation=operation;this.live=live;Prepare=prepare;}

        internal bool CanGenerate()=>live?.Invoke()==true;
        internal HandEntryLine? Line=>battle.Entries.TryGetValue(operation,out var receipt)&&receipt.Lines.Count==1?receipt.Lines[0]:null;
        internal void Close()
        {
            live=null;
            Prepare=null;
            // A deferred line can still be resumed by the native queue. Keep its closed guard
            // until that attempt consumes it or the original battle releases its card ledger.
            if(Line?.Outcome!=HandOutcome.Waiting)battle.OriginalGenerations.Remove(operation);
        }
    }

    internal OriginalGeneration TrackGeneration(ScopeRef scope,OperationId operation,Func<bool> live,Action<string>? prepare)
    {
        var battle=battles[scope];
        var binding=new OriginalGeneration(battle,operation,live,prepare);
        battle.OriginalGenerations.Add(operation,binding);
        return binding;
    }
}
