using AuraShared.Core;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.CustomCards;
using AuraToolsExp.Dll.Infrastructure;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static partial class AuraToolsTestSuite
{
    private static void TestCustomCardLibraryRecovery()
    {
        var root=Path.Combine(Path.GetTempPath(),"aura-library-recovery-"+Guid.NewGuid().ToString("N"));
        var previous=AuraToolsConfigService.DataRootDirectory;
        AuraToolsConfigService.DataRootDirectory=root;
        AuraSharedConfigStore.ResetForTests();
        try
        {
            var legacy=new CustomCardDocument {SchemaVersion=2};
            while(legacy.Graph.Nodes.Count<512)legacy.Graph.Add(CardNodeKind.Note).Label=new string('注',500);
            foreach(var node in legacy.Graph.Nodes)node.Version=1;
            for(var i=0;i<128;i++)
            {
                var group=new CardGraphGroup {Name=new string('组',500)};legacy.Graph.Groups.Add(group);
                legacy.Graph.Nodes[i+2].GroupId=group.Id;
            }
            var original=JsonConvert.SerializeObject(legacy);
            var doc=CardBlueprintMigration.Read(original);
            Assert(System.Text.Encoding.UTF8.GetByteCount(JsonConvert.SerializeObject(doc))>2*1024*1024,"migration reproduction exceeds old file limit");
            CustomCardLibrary.Save(doc);
            var reopened=CustomCardLibrary.List().Single();
            Assert(reopened.Id==doc.Id&&reopened.Revision==1&&reopened.BlueprintV2Backup==original,"large migrated library record reopens with identity and original intact");
            var exported=CustomCardLibrary.Export(reopened);
            var imported=CustomCardLibrary.Import(exported);
            Assert(imported.Id!=doc.Id&&imported.Revision==0&&imported.BlueprintV2Backup==original&&CustomCardCompiler.Compile(imported).Success,"portable export/import retains large migrated artwork and program");
            var stale=reopened.Copy();
            reopened.Name="saved update";CustomCardLibrary.Save(reopened);
            bool rejected=false;try{CustomCardLibrary.Save(stale);}catch(InvalidOperationException){rejected=true;}
            Assert(rejected&&CustomCardLibrary.List().Single().Name=="saved update","stale revision cannot overwrite work");
            AuraSharedConfigStore.FailNextWriteForTests=true;
            rejected=false;try{CustomCardLibrary.Save(reopened);}catch(IOException){rejected=true;}
            Assert(rejected&&reopened.Revision==2&&CustomCardLibrary.List().Single().Revision==2,"failed write leaves durable and in-memory revisions unchanged");
            var future=JObject.FromObject(new CustomCardDocument {SchemaVersion=99});
            var malformed=JObject.Parse("{\"Id\":[],\"Name\":\"bad\"}");
            var library=new CustomCardLibraryDocument {Items=new(){JObject.FromObject(reopened),future,malformed,JValue.CreateNull()}};
            AuraSharedConfigStore.SetForTests(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,"CustomCardLibrary.json",library,8,3);
            var entries=CustomCardLibrary.ReadEntries();
            Assert(entries.Count==4&&entries.Count(e=>e.Document!=null)==1,"invalid and future entries do not block healthy works");
            Assert(JToken.DeepEquals(JToken.Parse(File.ReadAllText(CustomCardLibrary.ExportRaw(entries[1]))),future),"unreadable entry exports original data");
            reopened.Name="healthy with quarantined neighbors";CustomCardLibrary.Save(reopened);
            Assert(JToken.DeepEquals(CustomCardLibrary.ReadEntries().First(e=>e.Name==entries[1].Name&&e.Document==null).Raw,future),"saving healthy work preserves future JSON");
            rejected=false;try{CustomCardLibrary.DeleteUnreadable(entries[1]);}catch(InvalidOperationException){rejected=true;}
            Assert(rejected,"stale recovery handle cannot delete another record");
            var current=CustomCardLibrary.ReadEntries();CustomCardLibrary.DeleteUnreadable(current.First(e=>JToken.DeepEquals(e.Raw,malformed)));
            Assert(CustomCardLibrary.ReadEntries().Count==3,"unreadable deletion targets only the selected record");
            var before=CustomCardLibrary.List().Single().Revision;
            reopened.LegacyBackup=new string('x',CardBlueprintStoragePolicy.MaximumBackupBytes+1);
            rejected=false;try{CustomCardLibrary.Save(reopened);}catch(InvalidOperationException){rejected=true;}
            Assert(rejected&&CustomCardLibrary.List().Single().Revision==before,"oversized backup is rejected before modifying the library");
        }
        finally
        {
            AuraSharedConfigStore.ResetForTests();AuraToolsConfigService.DataRootDirectory=previous;
            if(Directory.Exists(root))Directory.Delete(root,true);
        }
    }
}
