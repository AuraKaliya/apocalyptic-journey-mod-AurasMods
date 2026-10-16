using AuraShared.Core;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.CustomCards;
using AuraToolsExp.Dll.Infrastructure;
using Newtonsoft.Json;

internal static partial class AuraToolsTestSuite
{
    private static void TestCustomCardEditorSession()
    {
        var previous=AuraToolsConfigService.DataRootDirectory;
        AuraToolsConfigService.DataRootDirectory=Path.Combine(Path.GetTempPath(),"aura-editor-"+Guid.NewGuid().ToString("N"));
        AuraSharedConfigStore.ResetForTests();
        try
        {
            var state=CustomCardEditorStore.Read(out var version);
            Assert(state.Document==null&&version==0&&CustomCardLibrary.List().Count==0,"first launch has no implicit draft or library work");
            var doc=new CustomCardDocument();var history=new CardBlueprintHistory();history.EnsureDocument(doc);
            CustomCardLibrary.Save(doc);history.MarkSaved(doc);long savedRevision=doc.Revision;
            history.Record(doc,CardBlueprintEditPart.Graph);doc.Graph.Nodes[1].Number=8;history.Commit(doc);
            doc.Graph.HasView=true;doc.Graph.PanX=312;doc.Graph.PanY=-90;doc.Graph.Zoom=.7f;
            state=new(){Document=CardBlueprintStoragePolicy.Serialize(doc),History=history.Export(doc),Page=1,EditorPage=1,
                Selection=new[]{doc.Graph.Nodes[1].Id},Inputs=new(){{"card.cost","1e"}},PixelView=new(){Zoom=2,Tool=2,Color=7,PanX=.2f,PanY=-.1f}};
            version=CustomCardEditorStore.Write(state,version);
            var recovered=CustomCardEditorStore.Read(out var restoredVersion);var active=recovered.Validate()!;var restoredHistory=new CardBlueprintHistory();restoredHistory.Import(active,recovered.History);
            var stored=CustomCardLibrary.List().Single();
            Assert(active.Id==doc.Id&&active.Revision==savedRevision&&active.Graph.Nodes[1].Number==8&&restoredHistory.HasChanges,"reopen restores same identity with unsaved content");
            Assert(stored.Graph.Nodes[1].Number==6&&stored.Revision==savedRevision,"checkpoint leaves saved work at its last explicit save");
            Assert(active.Graph.PanX==312&&active.Graph.PanY==-90&&active.Graph.Zoom==.7f&&recovered.Page==1&&recovered.Inputs["card.cost"]=="1e"&&recovered.PixelView.Tool==2,"checkpoint preserves view, active page, raw input and painting tools");
            Assert(restoredHistory.Undo(active)&&active.Graph.Nodes[1].Number==6&&!restoredHistory.HasChanges,"restored undo reaches the saved baseline");
            Assert(restoredHistory.Redo(active)&&active.Graph.Nodes[1].Number==8&&restoredHistory.HasChanges,"restored redo keeps unsaved branch");
            CustomCardLibrary.Save(active);restoredHistory.MarkSaved(active);
            Assert(CustomCardLibrary.List().Count==1&&CustomCardLibrary.List().Single().Graph.Nodes[1].Number==8&&active.Revision==savedRevision+1,"explicit save updates original work exactly once");
            var newDoc=new CustomCardDocument();var newHistory=new CardBlueprintHistory();newHistory.EnsureDocument(newDoc);
            var next=new CardBlueprintEditorState{Document=CardBlueprintStoragePolicy.Serialize(newDoc),History=newHistory.Export(newDoc)};
            var libraryBefore=JsonConvert.SerializeObject(CustomCardLibrary.List());
            AuraSharedConfigStore.FailNextWriteForTests=true;bool rejected=false;
            try{CustomCardEditorStore.Write(next,version);}catch(IOException){rejected=true;}
            Assert(rejected&&CustomCardEditorStore.Read(out _).Document==state.Document&&JsonConvert.SerializeObject(CustomCardLibrary.List())==libraryBefore,"failed checkpoint preserves both former editor state and library");
            version=CustomCardEditorStore.Write(next,version);
            Assert(CustomCardEditorStore.Read(out _).Validate()!.Id==newDoc.Id&&CustomCardLibrary.List().Count==1,"explicit new work becomes the recovery draft without adding a library row");
            rejected=false;try{CustomCardEditorStore.Write(state,restoredVersion);}catch(IOException){rejected=true;}
            Assert(rejected&&CustomCardEditorStore.Read(out _).Validate()!.Id==newDoc.Id,"stale editor cannot overwrite newer recovery state");
            next.SchemaVersion=99;rejected=false;try{CustomCardEditorStore.Write(next,version);}catch(InvalidOperationException){rejected=true;}
            Assert(rejected,"unknown recovery schema is not written");
            next.SchemaVersion=1;next.History="bad data";rejected=false;try{CustomCardEditorStore.Write(next,version);}catch(FormatException){rejected=true;}
            Assert(rejected&&CustomCardEditorStore.Read(out _).Validate()!.Id==newDoc.Id,"malformed history does not replace valid recovery data");
            CustomCardEditorStore.Write(new(),version);
            Assert(CustomCardEditorStore.Read(out _).Document==null&&JsonConvert.SerializeObject(CustomCardLibrary.List())==libraryBefore,"clearing active editor does not delete saved works");
        }
        finally{AuraToolsConfigService.DataRootDirectory=previous;AuraSharedConfigStore.ResetForTests();}
    }
}
