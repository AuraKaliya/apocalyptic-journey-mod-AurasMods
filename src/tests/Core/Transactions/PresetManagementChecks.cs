using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Runtime.Tests;

public static partial class TransactionContractChecks
{
    private static void CheckPresetManagement(string root)
    {
        using var f=new Fixture(root,provider:"AuraTools");
        Ok(f.Files.RegisterSystemFile(new SystemFileSchema("Preset",1,new[]{
            new SystemFileField("presetId",FileValueKind.String),
            new SystemFileField("modules",FileValueKind.Array)
        },documentField:"presetId")));
        var manager=(ISystemFileManagementApi)f.Files;
        var owner=f.Access.LocalPlayer;
        var scope=f.Access.Runtime;
        SystemFileId Id(string name)=>new SystemFileId("Preset",name,owner);
        SystemFileEntry Listed(string name)=>Ok(manager.ListSystemFiles(scope,"Preset",owner)).Single(entry=>entry.Document==name);
        JObject Payload(string id,string marker)=>new JObject
        {
            ["format"]="AuraTools.Preset",["schemaVersion"]=1,["presetId"]=id,
            ["modules"]=new JArray(new JObject{["moduleId"]="unloaded-provider",["payload"]=new JObject{["marker"]=marker}})
        };
        string Disk(SystemFileId id)=>File.ReadAllText(f.PathFor(id));
        void Seed(SystemFileId id,JObject body)
        {
            var path=f.PathFor(id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path,body.ToString(Formatting.None));
        }
        void Create(string name,string marker)
        {
            var file=Ok(f.Files.CreateSystemFile(Id(name),Payload(name,marker).ToString()));
            var tx=f.Start("new preset "+Guid.NewGuid().ToString("N"));f.Save(tx,file);
            Ok(f.Operations.Commit(tx));Ok(f.Files.CloseSystemFile(file,DirtyFilePolicy.RequireClean));
        }
        JObject Read(string name)
        {
            var file=Ok(f.Files.OpenSystemFile(Id(name),true));
            try{return JObject.Parse(Ok(f.Files.ReadSystemFile(file)).Json);}
            finally{Ok(f.Files.CloseSystemFile(file,DirtyFilePolicy.Discard));}
        }

        Create("A","unchanged");
        var raw=File.ReadAllBytes(f.PathFor(Id("A")));
        var original=Listed("A");
        Check(original.IsReadable&&original.Revision.Value==1&&original.Digest==AtomicFileStore.Digest(raw)&&
            raw.SequenceEqual(File.ReadAllBytes(f.PathFor(Id("A")))),"Listing a preset must preserve its content and report the exact revision and digest.");
        Ok(Copy(Id("A"),original,"B"));
        var a=Read("A");var b=Read("B");
        Check((string?)a["presetId"]=="A"&&(string?)b["presetId"]=="B"&&JToken.DeepEquals(a["modules"],b["modules"]),
            "A copied preset must retain foreign modules and take its own document identity.");
        string beforeA=Disk(Id("A")),beforeB=Disk(Id("B"));
        Error(Copy(Id("A"),original,"B"),CoreErrorCode.Conflict);
        Error(Rename(Id("A"),original,"B"),CoreErrorCode.Conflict);
        Check(Disk(Id("A"))==beforeA&&Disk(Id("B"))==beforeB,"An independent equal-payload copy must not be mistaken for a pending rename.");

        var draft=Ok(f.Files.OpenSystemFile(Id("A")));
        try
        {
            Ok(f.Files.ReplaceDraft(draft,Payload("A","unsaved").ToString()));
            var displayed=Listed("A");
            Check(!Delete(Id("A"),displayed).IsSuccess&&!Rename(Id("A"),displayed,"in-use").IsSuccess,
                "An open writer must retain ownership of its original file.");
            var unsaved=Ok(f.Files.ReadSystemFile(draft));
            Check(unsaved.IsDirty&&(string?)JObject.Parse(unsaved.Json)["modules"]![0]!["payload"]!["marker"]=="unsaved"&&
                Disk(Id("A"))==beforeA&&!File.Exists(f.PathFor(Id("in-use"))),"Management touched the editor's draft or the original files.");
        }
        finally{Ok(f.Files.CloseSystemFile(draft,DirtyFilePolicy.Discard));}

        Ok(Rename(Id("B"),Listed("B"),"C"));
        var renamed=Read("C");
        Check(!File.Exists(f.PathFor(Id("B")))&&(string?)renamed["presetId"]=="C"&&JToken.DeepEquals(b["modules"],renamed["modules"]),
            "A successful rename must move the chosen original and preserve all of its module data.");

        Create("确认目标","same");var oldConfirmation=Listed("确认目标");
        Ok(Delete(Id("确认目标"),oldConfirmation));Create("确认目标","same");
        var recreated=Listed("确认目标");
        var single=Ok(manager.InspectSystemFile(scope,Id("确认目标")));
        Check(single.IsReadable&&single.Digest==recreated.Digest&&single.Digest!=oldConfirmation.Digest&&
            single.Revision.Equals(recreated.Revision),"A single-file check lost its generation or differed from the directory.");
        Error(manager.InspectSystemFile(scope,Id("missing")),CoreErrorCode.SourceUnavailable);
        Check(recreated.Revision.Value==oldConfirmation.Revision.Value,"The ABA fixture must reuse the initial revision.");
        var fail=Delete(Id("确认目标"),oldConfirmation);
        Check(!fail.IsSuccess&&(fail.Error.Code==CoreErrorCode.StaleRevision||fail.Error.Code==CoreErrorCode.Conflict)&&
            (string?)Read("确认目标")["modules"]![0]!["payload"]!["marker"]=="same","An old confirmation deleted the recreated preset.");
        Check(!Copy(Id("确认目标"),oldConfirmation,"迟到复制").IsSuccess&&!Rename(Id("确认目标"),oldConfirmation,"迟到改名").IsSuccess&&
            !File.Exists(f.PathFor(Id("迟到复制")))&&!File.Exists(f.PathFor(Id("迟到改名")))&&File.Exists(f.PathFor(Id("确认目标"))),
            "A stale list entry cannot copy or rename a different original.");

        var other=new OwnerRef(OwnerKind.Player,"B");var otherId=new SystemFileId("Preset","A",other);
        Seed(otherId,Payload("A","other-player"));
        string theirFile=Disk(otherId);
        Error(manager.ListSystemFiles(scope,"Preset",other),CoreErrorCode.NotAuthorized);
        Error(manager.InspectSystemFile(scope,otherId),CoreErrorCode.NotAuthorized);
        Error(Copy(otherId,original,"B"),CoreErrorCode.NotAuthorized);
        Error(Rename(otherId,original,"B"),CoreErrorCode.NotAuthorized);
        Error(Delete(otherId,original),CoreErrorCode.NotAuthorized);
        Check(Disk(otherId)==theirFile&&Disk(Id("A"))==beforeA,"Cross-owner operations changed a player's files.");

        Result<Revision> Copy(SystemFileId source,SystemFileEntry shown,string target)=>
            manager.DuplicateSystemFile(scope,source,shown.Revision,shown.Digest,target);
        Result<Revision> Rename(SystemFileId source,SystemFileEntry shown,string target)=>
            manager.RenameSystemFile(scope,source,shown.Revision,shown.Digest,target);
        Result<Unit> Delete(SystemFileId source,SystemFileEntry shown)=>manager.DeleteSystemFile(scope,source,shown.Revision,shown.Digest);
    }
}
