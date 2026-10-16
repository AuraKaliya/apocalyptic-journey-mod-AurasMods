using AuraShared.Core;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.CustomCards;
using Newtonsoft.Json;

internal static partial class AuraToolsTestSuite
{
    private static void TestCustomCardEditing()
    {
        var doc=new CustomCardDocument {LegacyBackup=new string('a',1024*1024),BlueprintV2Backup=new string('b',1024*1024)};
        var history=new CardBlueprintHistory();var id=doc.Id;var original=CustomCardCompiler.Compile(doc).Scripts["UseScript"];
        history.Record(doc,CardBlueprintEditPart.Attributes);doc.Name="renamed";
        history.Record(doc,CardBlueprintEditPart.Graph);doc.Graph.Nodes[1].Number=12;
        history.Record(doc,CardBlueprintEditPart.Artwork);doc.Artwork.Pixels=Convert.ToBase64String(CardPixelCanvas.Template(64,2));doc.Artwork.UsePixels=true;
        var painted=doc.Artwork.Pixels;doc.Revision=7;doc.Graph.PanX=901;
        Assert(history.Undo(doc)&&Convert.FromBase64String(doc.Artwork.Pixels).All(p=>p==0)&&doc.Graph.Nodes[1].Number==12&&doc.Name=="renamed","artwork undo preserves prior graph and attribute edits");
        Assert(history.Undo(doc)&&CustomCardCompiler.Compile(doc).Scripts["UseScript"]==original&&doc.Name=="renamed","graph undo restores executable behavior without undoing previous attributes");
        Assert(history.Undo(doc)&&doc.Name=="未命名魔法"&&!history.Undo(doc),"ordered history reaches original state");
        Assert(doc.Id==id&&doc.Revision==7&&doc.LegacyBackup.Length==1024*1024&&doc.BlueprintV2Backup.Length==1024*1024&&doc.Graph.PanX==901,"undo preserves persistent identity, revision, recovery originals and browsing viewport");
        Assert(history.Redo(doc)&&history.Redo(doc)&&history.Redo(doc)&&doc.Artwork.Pixels==painted&&doc.Graph.Nodes[1].Number==12,"mixed redo restores the final authored document");
        Assert(history.StoredCharacters<100000,"large recovery originals are not multiplied in undo memory");
        history.Undo(doc);history.Record(doc,CardBlueprintEditPart.Attributes);doc.Cost=5;
        Assert(!history.Redo(doc),"new edit retires redo branch");
        for(int i=0;i<50;i++){history.Record(doc,CardBlueprintEditPart.Attributes);doc.Cost=i;}
        int undos=0;while(history.Undo(doc))undos++;
        Assert(undos==40&&doc.Cost==9,"history retains the last forty transactions");
        history.Clear();Assert(history.UndoCount==0&&history.RedoCount==0,"switching works releases history");

        var large=new CustomCardDocument {LegacyBackup=new string('a',1024*1024),BlueprintV2Backup=new string('b',1024*1024)};
        while(large.Graph.Nodes.Count<1024)large.Graph.Add(CardNodeKind.Note).Label=new string('n',500);
        large.Artwork=new(){UsePixels=true,Size=128,Pixels=Convert.ToBase64String(new byte[128*128])};
        CardBlueprintMigration.CheckEnvelope(large);
        Assert(CustomCardCompiler.Compile(large).Success,"maximum-size draft keeps executable effects and non-executable notes distinct");
        var fullSnapshotCharacters=JsonConvert.SerializeObject(large).Length;
        var drawingHistory=new CardBlueprintHistory();var pixels=new byte[128*128];
        var historyTimer=System.Diagnostics.Stopwatch.StartNew();
        for(int i=0;i<40;i++){drawingHistory.Record(large,CardBlueprintEditPart.Artwork);pixels[i]=(byte)(1+i%31);large.Artwork.Pixels=Convert.ToBase64String(pixels);}
        historyTimer.Stop();
        Assert(drawingHistory.StoredCharacters<fullSnapshotCharacters*4L,"forty strokes share the 1024-node graph and do not duplicate recovery backups");
        while(drawingHistory.Undo(large)){}
        Assert(Convert.FromBase64String(large.Artwork.Pixels).All(p=>p==0)&&large.Graph.Nodes.Count==1024&&large.LegacyBackup.Length==1024*1024,"large draft drawing undo preserves graph and recovery originals");
        var complex=new CustomCardDocument();var tail=complex.Graph.Nodes[1];
        for(int i=0;i<90;i++){var step=complex.Graph.Add(CardNodeKind.Effect);step.Subject=CardObjectKind.Target;complex.Graph.Link(tail,"next",step,"in");tail=step;}
        var compileTimer=System.Diagnostics.Stopwatch.StartNew();var complexResult=CustomCardCompiler.Compile(complex);compileTimer.Stop();
        Assert(complexResult.Success&&complexResult.Program.Single().Blocks.Count==91,"connected near-budget effect chain compiles successfully");
        var folder=new DirectoryInfo(AppContext.BaseDirectory);
        while(folder!=null&&!Directory.Exists(Path.Combine(folder.FullName,"AuraToolsExp-Dev.Tests")))folder=folder.Parent;
        if(folder!=null)
        {
            var output=Path.Combine(folder.FullName,"output","custom-card-review");Directory.CreateDirectory(output);
            File.WriteAllText(Path.Combine(output,"editing-costs.json"),JsonConvert.SerializeObject(new{scope=".NET production history/compiler; not Unity frame timing",draftNodes=1024,strokes=40,
                baselineRetainedCharactersEstimate=fullSnapshotCharacters*40L,partitionHistoryRetainedCharacters=drawingHistory.StoredCharacters,historyMilliseconds=historyTimer.Elapsed.TotalMilliseconds,
                connectedEffects=91,compileMilliseconds=compileTimer.Elapsed.TotalMilliseconds},Formatting.Indented));
        }

        doc=new();var cache=new CardBlueprintCompilationCache();var compiled=cache.Get(doc);
        doc.Graph.Nodes[1].X+=100;doc.Graph.PanX=77;doc.Graph.Zoom=.7f;
        Assert(ReferenceEquals(compiled,cache.Get(doc))&&cache.CompilationCount==1,"layout and viewport changes reuse the same validation result");
        doc.Graph.Nodes[1].Number=23;cache.Invalidate();
        Assert(cache.Get(doc).Scripts["UseScript"]!=compiled.Scripts["UseScript"]&&cache.CompilationCount==2,"content invalidation changes emitted effects");
        doc.Name="";cache.Invalidate();Assert(!cache.Get(doc).Success,"cached success cannot survive an invalid attribute edit");
        doc.Name="valid";cache.Invalidate();Assert(cache.Get(doc).Success,"corrected input can compile again");

        doc=new();doc.Artwork.UsePixels=true;doc.Artwork.TemplateIcon="missing-art";
        var effect=doc.Graph.Nodes[1];effect.Effect=CardEffectKind.AddBuff;effect.ResourceId="missing-state";
        var unused=doc.Graph.Add(CardNodeKind.Effect);unused.Effect=CardEffectKind.AddBuff;unused.ResourceId="unused-state";
        doc.References=new(){new(){Kind=CardBlueprintReferenceKind.State,Id="missing-state",Name="Recorded name",OwnerId="author.mod",OwnerName="Author MOD",ObservedVersion="1.2"},new(){Kind=CardBlueprintReferenceKind.State,Id="forged-extra",OwnerId="unrelated"}};
        CardBlueprintReferenceResolution Missing(CardBlueprintReferenceKind kind,string key)=>new();
        var report=CardBlueprintDependencies.Analyze(doc,Missing);
        Assert(report.BlocksCraft&&report.Items.Single(i=>i.Reference.Id=="missing-state").Required,"missing active state blocks crafting");
        Assert(!report.Items.Single(i=>i.Reference.Id=="unused-state").Required&&!report.Items.Any(i=>i.Reference.Id=="missing-art"),"unused state is advisory and canvas data does not depend on prior artwork sources");
        Assert(report.EmbeddedArtwork&&report.Items.Count==2&&!report.Items.Any(i=>i.Reference.Id=="forged-extra"),"embedded art and actual references override forged dependency metadata");
        Assert(report.Items.First().Reference.Name=="Recorded name"&&report.Items.First().Reference.ObservedVersion=="1.2","missing references retain authoring hints");
        report=CardBlueprintDependencies.Analyze(doc,(kind,key)=>new(){Available=key=="missing-state",Name="Local state",OwnerId=key=="missing-state"?"current.mod":""});
        Assert(!report.BlocksCraft&&report.Items.Single(i=>i.Reference.Id=="missing-state").SourceChanged,"local availability is checked anew and changed provenance is visible");
        doc.Artwork.UsePixels=false;report=CardBlueprintDependencies.Analyze(doc,Missing);
        Assert(report.Items.Single(i=>i.Reference.Kind==CardBlueprintReferenceKind.Artwork).Required,"active missing template is required");
        doc.Graph.Edges.Clear();doc.Artwork.UsePixels=true;
        Assert(!CardBlueprintDependencies.Analyze(doc,Missing).BlocksCraft,"disconnected missing nodes do not become required dependencies");
        var read=doc.Graph.Add(CardNodeKind.Value);read.ValueKind=CardValueKind.Read;read.Field=CardDataField.BuffStacks;read.ResourceId="read-state";
        effect.Effect=CardEffectKind.Shield;doc.Graph.Link(doc.Graph.Nodes[0],"next",effect,"in");doc.Graph.Link(read,"result",effect,"value");
        Assert(CardBlueprintDependencies.Analyze(doc,Missing).Items.Single(i=>i.Reference.Id=="read-state").Required,"dataflow state reads are included in active requirements");
        read.Field=CardDataField.Health;
        Assert(!CardBlueprintDependencies.Analyze(doc,Missing).Items.Any(i=>i.Reference.Id=="read-state"),"hidden state parameters are not dependencies");

        var directory=Path.Combine(Path.GetTempPath(),"aura-card-sharing-"+Guid.NewGuid().ToString("N"));
        var previous=AuraToolsConfigService.DataRootDirectory;AuraToolsConfigService.DataRootDirectory=directory;AuraSharedConfigStore.ResetForTests();
        try
        {
            doc=new();effect=doc.Graph.Nodes[1];effect.Effect=CardEffectKind.AddBuff;effect.ResourceId="missing-state";
            doc.References=new(){new(){Kind=CardBlueprintReferenceKind.State,Id="missing-state",Name="Missing status",OwnerId="author.mod"}};
            var before=JsonConvert.SerializeObject(doc);report=CardBlueprintDependencies.Analyze(doc,Missing);
            var path=CustomCardLibrary.ExportWithReferences(doc,report.Items.Select(i=>i.Reference).ToArray());var imported=CustomCardLibrary.Import(path);
            CustomCardLibrary.Save(imported);var reopened=CustomCardLibrary.List().Single();
            Assert(JsonConvert.SerializeObject(doc)==before&&imported.Id!=doc.Id,"export summary does not mutate the authoring draft; import has independent identity");
            Assert(reopened.References!.Any(r=>r.OwnerId=="author.mod")&&!CustomCardCompiler.Compile(reopened,_=>null).Success,"missing dependency draft survives disk roundtrip while crafting validation fails");
            Assert(CustomCardCompiler.Compile(reopened,_=>"Restored state").Success,"restoring referenced resources enables the same draft");
            var old=JsonConvert.SerializeObject(new CustomCardDocument());
            Assert(CardBlueprintMigration.Read(old).References==null,"works without optional reference metadata remain supported");
            imported.References!.Add(imported.References[0]);bool rejected=false;
            try{CardBlueprintStoragePolicy.Serialize(imported);}catch(InvalidOperationException){rejected=true;}
            Assert(rejected,"duplicate untrusted reference metadata is rejected");
        }
        finally{AuraToolsConfigService.DataRootDirectory=previous;AuraSharedConfigStore.ResetForTests();if(Directory.Exists(directory))Directory.Delete(directory,true);}
    }
}
