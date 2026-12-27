using System;
using System.IO;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Data.Save;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Adventure.Tests;

internal static class AdventureSaveChecks
{
    static void Assert(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Reject(Action action)
    {
        try{action();}catch(IOException){return;}catch(InvalidDataException){return;}
        throw new Exception("Unexpected save mutation");
    }
    internal static void Run(string root)
    {
        string native=Path.Combine(root,"Original");
        Directory.CreateDirectory(native);
        const string mode="AuraMode.AtlasA.Deep",player="a";
        var plan=new ModePlan(mode,"AtlasA",new ModeSpec("Deep","Deep","Normal",Array.Empty<ModeSectionSpec>()),new Revision(1));
        var files=new AdventureRunStore(root,native,plan,player);
        var index=new AdventureSaveIndex(root,"AtlasA",player,"Deep",AdventureSaveKind.Adventure,1);
        string Primary(string suffix)=>Path.Combine(native,mode+suffix+".sav");
        string Body(string suffix,bool ready,int level=0)=>new JObject {
            ["Name"]=mode+suffix,["modeType"]=mode,["CreatedTime"]="2026-12-27,10:00",["Level"]=level,
            ["GameVars"]=new JObject{[AdventureModeService.Marker]=mode},
            ["ItemOpers"]=new JObject{["PlayerId"]=player},["mapTree"]=new JObject(),
            ["roleTable"]=ready?new JObject{[player]=new JObject{["Id"]=player,["cardList"]=new JArray(),["UnCardList"]=new JArray()}}:new JObject()
        }.ToString(Formatting.None);
        SaveInfo Save(string body)=>JsonConvert.DeserializeObject<SaveInfo>(body)!;
        var empty=files.Inspect().Summary;
        Assert(empty.Status==AdventureSaveStatus.Empty&&!Directory.Exists(index.Home),"inspection created a slot");
        NativeAdventureSave.Store(Primary("7"),mode+"7",Body("7",false));
        var broken=files.Inspect().Summary;
        Assert(broken.Status==AdventureSaveStatus.Incomplete,"empty role table did not offer a new game");
        string id=Guid.NewGuid().ToString("N"),start=Body("81",true);
        Reject(()=>files.Write(Save(Body("81",false)),Body("81",false),id,broken.Stamp,true));
        Reject(()=>files.Write(Save(start),start,id,empty.Stamp,true));
        var mismatch=Save(start);mismatch.roleTable[player].Id="guest";
        Reject(()=>files.Write(mismatch,start,id,broken.Stamp,true));
        Assert(!File.Exists(index.IndexPath),"unverified save claimed the index");
        var initialStamp=files.Write(Save(start),start,id,broken.Stamp,true);
        var loaded=files.Inspect();
        var wrong=JObject.Parse(start);wrong["roleTable"]![player]!["Id"]="other";
        Reject(()=>files.Write(Save(start),wrong.ToString(),id,initialStamp));
        Assert(files.Inspect().Summary.Stamp==initialStamp,"an unusable serialization rotated the active files");
        Assert(loaded.Summary.CanContinue&&loaded.Summary.SaveId==id&&loaded.Save!.Name==mode+"81"&&
            SaveFileStorage.ReadJson(Primary("7"))==Body("7",false)&&!File.Exists(Primary("81")),"failed original lost or native directory polluted");
        var other=new AdventureRunStore(root,native,plan,"b");
        Assert(!other.Inspect().Summary.CanContinue,"foreign account resumed the save");
        var pending=Guid.NewGuid().ToString("N");
        string staged=index.Payload(pending);
        Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
        NativeAdventureSave.Store(staged,mode+"93",Body("93",true));
        File.WriteAllText(index.IndexPath,"{");
        Assert(files.Inspect(true).Summary.SaveId==id&&!index.Current(out bool repair)!.Ended&&!repair,"rebuild activated an orphan");
        var complete=JObject.Parse(Body("81",true,2));
        complete["roleTable"]![player]!["money"]=100;
        string next=complete.ToString();
        files.Write(Save(Body("81",true,2)),next,id,initialStamp);
        Reject(()=>files.Write(Save(start),start,id,initialStamp));
        Reject(()=>files.End(Save(start),id,initialStamp));
        Reject(()=>files.Continue(loaded.Summary));
        Assert(files.Inspect().Save?.Level==2,"progress did not persist");
        string path=index.Payload(id);
        File.WriteAllText(path,"damaged");
        var backup=files.Inspect().Summary;
        Assert(backup.Status==AdventureSaveStatus.Backup&&File.ReadAllText(path)=="damaged","inspection wrote over damaged bytes");
        var restored=files.Continue(backup);
        Assert(restored.Save?.Level==0&&SaveFileStorage.ReadJson(path)==start&&Directory.GetFiles(index.Home,"*.damaged").Length>=2,
            "backup recovery did not preserve old file");
        File.WriteAllText(path,"bad");File.WriteAllText(path+".bak","bad2");
        var both=files.Inspect().Summary;
        Assert(both.Status==AdventureSaveStatus.Unreadable,"two damaged files considered resumable");
        string fresh=Body("91",true),freshId=Guid.NewGuid().ToString("N");
        Reject(()=>files.Write(Save(fresh),"{",freshId,both.Stamp,true));
        Assert(index.Current(out _)?.Id==id,"failed first write moved the current pointer");
        var freshStamp=files.Write(Save(fresh),fresh,freshId,both.Stamp,true);
        Assert(files.Inspect().Summary.SaveId==freshId&&File.ReadAllText(path)=="bad"&&File.ReadAllText(path+".bak")=="bad2","new game overwrote broken history");
        Reject(()=>files.Write(Save(Body("81",true,2)),next,id,initialStamp));
        Reject(()=>files.End(Save(start),id,initialStamp));
        files.End(Save(fresh),freshId,freshStamp);
        File.WriteAllText(index.Record,"bad record");
        files.Inspect(true);
        File.WriteAllText(index.IndexPath,"?");
        Assert(files.Inspect(true).Summary.Status==AdventureSaveStatus.Empty&&File.Exists(index.Payload(freshId)),
            "ended run revived after index recovery");
        File.Move(index.IndexPath,index.IndexPath+".removed");
        File.Move(index.Record,index.Record+".removed");
        Assert(files.Inspect().Summary.Status==AdventureSaveStatus.Unreadable,"lost metadata reimported original");
        File.WriteAllText(index.IndexPath,"bad index");
        File.WriteAllText(index.Record,"bad record");
        var unreadable=files.Inspect().Summary;
        Assert(unreadable.Status==AdventureSaveStatus.Unreadable,"broken metadata silently fell back to old save");
        var recoveryId=Guid.NewGuid().ToString("N");
        files.Write(Save(start),start,recoveryId,unreadable.Stamp,true);
        Assert(files.Inspect().Summary.SaveId==recoveryId&&File.Exists(index.Payload(freshId)),"could not start after metadata loss");

        string importedRoot=Path.Combine(root,"import");
        NativeAdventureSave.Store(Primary("7"),mode+"7",Body("7",true));
        var legacy=new AdventureRunStore(importedRoot,native,plan,player);
        var source=legacy.Inspect().Summary;
        Assert(source.CanContinue&&source.SaveId=="","legacy scan changed files");
        NativeAdventureSave.Store(Primary("10"),mode+"10",Body("10",true));
        Reject(()=>legacy.Continue(source));
        Assert(legacy.Inspect().Summary.Status==AdventureSaveStatus.Conflict,"ambiguous import silently chosen");
        string otherDir=Path.Combine(root,"backup-only");
        Directory.CreateDirectory(otherDir);
        string old=Path.Combine(otherDir,mode+"7.sav");
        File.Copy(Primary("7"),old+".bak");
        legacy=new AdventureRunStore(importedRoot,otherDir,plan,player);
        var recovered=legacy.Continue(legacy.Inspect().Summary);
        Assert(recovered.Summary.SaveId!=""&&recovered.Save?.Name==mode+"7"&&!File.Exists(old)&&
            SaveFileStorage.ReadJson(old+".bak")==Body("7",true),"legacy backup import altered original or identity");
        string wrapperDir=Path.Combine(root,"wrapper");
        Directory.CreateDirectory(wrapperDir);
        string wrapper=Path.Combine(wrapperDir,"Normal18.sav");
        var wrapped=JObject.Parse(Body("18",true));
        wrapped["Name"]="Normal18";wrapped["modeType"]="Normal";
        NativeAdventureSave.Store(wrapper,"Normal18",wrapped.ToString());
        var wrappedStore=new AdventureRunStore(Path.Combine(root,"wrapper-import"),wrapperDir,plan,player);
        Assert(wrappedStore.Continue(wrappedStore.Inspect().Summary).Save?.Name=="Normal18"&&
            SaveFileStorage.ReadJson(wrapper)==wrapped.ToString(),"native wrapper import lost identity or rewrote original");
    }
}
