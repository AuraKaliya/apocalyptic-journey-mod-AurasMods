using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeHandSelectionImport
{
    public const string CapturedProgram="native:hand-selection/v1";
    public static string Mode(ContinuationFrame frame)
    {
        var burn = frame.Locals.TryGetValue("burning", out var value) && value.AsBoolean();
        var throwing = frame.Locals["throwing"].AsBoolean();
        if (burn && !throwing) throw new NotSupportedException("Contradictory native hand-selection mode.");
        return burn ? "Burn" : throwing ? "Throw" : "CardToAction";
    }
    internal static long Prepare(SnapshotBuilder state,ContinuationFrame frame,long destroyToken)
    {
        if(frame.Program!=CapturedProgram||frame.Prompt==null)throw new NotSupportedException("Missing native hand selection frame.");
        var interaction=state.Entities.Values.Single(e=>e.Kind==EntityKind.Interaction);var selectedList=frame.Locals["selectedList"].AsReference();
        if(!NativeCollections.Items(state,selectedList).SequenceEqual(frame.Prompt.Selected))throw new NotSupportedException("Captured selected-card list differs from the native choice.");
        foreach(var view in frame.Prompt.Candidates)if(state.Entities[view].Definition!="native:CardView")throw new NotSupportedException("A native hand candidate has no component identity.");
        var id=CilHeap.Next(state);state.Entities[id]=new StateEntity(id,EntityKind.PendingEffect,NativeHandSelectionPrograms.Definition,frame.OwnerId,StateLifetime.Continuation,new Dictionary<string,StateValue>{["callback"]=frame.Locals["callback"],["throwing"]=frame.Locals["throwing"],["burning"]=StateValue.Boolean(Mode(frame)=="Burn"),["type"]=frame.Locals["type"],["maximum"]=StateValue.Int32(frame.Prompt.Maximum),["minimum"]=StateValue.Int32(frame.Prompt.Minimum),["automatic"]=StateValue.Boolean(false),["flow/destroyToken"]=StateValue.Reference(destroyToken),["imported"]=StateValue.Boolean(true)});
        state.Entities[interaction.Id]=interaction.WithField("selection/viewList",StateValue.Reference(selectedList)).WithField("selection/handContext",StateValue.Reference(id));return id;
    }
}
