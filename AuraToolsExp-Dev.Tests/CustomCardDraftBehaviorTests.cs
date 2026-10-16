using AuraToolsExp.Dll.Features.CustomCards;

internal static partial class AuraToolsTestSuite
{
    private static void TestCustomCardDraftChanges()
    {
        var doc=new CustomCardDocument();var history=new CardBlueprintHistory();history.EnsureDocument(doc);
        Assert(!history.HasChanges,"fresh draft starts clean");
        history.Record(doc,CardBlueprintEditPart.Attributes);doc.Targeted=true;
        Assert(!history.Commit(doc)&&!history.HasChanges&&history.UndoCount==0,"reselecting the active type is not an edit or undo entry");
        history.Record(doc,CardBlueprintEditPart.Attributes);doc.Rarity=1;
        Assert(!history.Commit(doc)&&!history.HasChanges,"reselecting the active tier is not an edit");
        history.Record(doc,CardBlueprintEditPart.Graph);doc.Graph.Nodes[1].Number=6;
        Assert(!history.Commit(doc)&&!history.HasChanges,"same numeric value does not enroll a draft");
        history.Record(doc,CardBlueprintEditPart.Artwork);doc.Artwork.Pixels=Convert.ToBase64String(Convert.FromBase64String(doc.Artwork.Pixels));
        Assert(!history.Commit(doc)&&!history.HasChanges,"same-sized raster rewrite is not an edit");
        history.Record(doc,CardBlueprintEditPart.Graph);doc.Graph.PanX=809;doc.Graph.PanY=-81;doc.Graph.Zoom=.55f;doc.Graph.HasView=true;
        Assert(!history.Commit(doc)&&!history.HasChanges,"browsing state is excluded even if a gesture is recorded");
        history.Record(doc,CardBlueprintEditPart.Graph);
        Assert(!history.HasChanges&&!history.Commit(doc),"beginning an unchanged gesture is not a content change");

        history.Record(doc,CardBlueprintEditPart.Attributes);doc.Name="changed";history.Commit(doc);
        Assert(history.HasChanges&&history.UndoCount==1,"actual property edits become dirty after commit");
        history.Undo(doc);Assert(!history.HasChanges&&history.RedoCount==1,"undo to pristine restores a clean draft");
        history.Record(doc,CardBlueprintEditPart.Attributes);doc.Rarity=1;history.Commit(doc);
        Assert(!history.HasChanges&&history.RedoCount==1&&history.UndoCount==0,"no-op gestures preserve the redo branch");
        history.Redo(doc);Assert(history.HasChanges&&doc.Name=="changed","redo restores the actual modification");
        doc.Revision=1;history.MarkSaved(doc);Assert(!history.HasChanges,"successful persistence resets the baseline");
        history.Undo(doc);Assert(history.HasChanges,"undoing a saved edit differs from persisted content");
        history.Redo(doc);Assert(!history.HasChanges,"redo to saved content does not require another save");
        history.Record(doc,CardBlueprintEditPart.Attributes);doc.Revision=8;
        Assert(!history.Commit(doc)&&!history.HasChanges,"storage revision changes are not authored content");

        history.Record(doc,CardBlueprintEditPart.Graph);doc.Graph.Nodes[1].X+=25;
        Assert(history.Commit(doc)&&history.HasChanges,"interrupted movement retains actual coordinate changes");
        history.Undo(doc);Assert(!history.HasChanges,"moving back by undo restores the saved layout");
        var group=new CardGraphGroup{Name="view"};doc.Graph.Groups.Add(group);history.MarkSaved(doc);
        history.Record(doc,CardBlueprintEditPart.Graph);group.Collapsed=true;history.Commit(doc);
        Assert(!history.HasChanges&&history.UndoCount>0,"folding can be undone without enrolling an otherwise unchanged draft");
        history.Record(doc,CardBlueprintEditPart.Graph);group.Name="renamed";history.Commit(doc);
        Assert(history.HasChanges,"group metadata edits remain authored changes");
        var other=new CustomCardDocument();history.EnsureDocument(other);
        Assert(!history.HasChanges&&history.UndoCount==0&&history.RedoCount==0,"switching to a fresh work resets state and history");
    }
}
