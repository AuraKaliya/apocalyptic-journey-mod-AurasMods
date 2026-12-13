using System;
using System.IO;
using System.Text;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Companions;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Companions.Tests;

internal static class FamiliarDepartureChecks
{
    private const string Profile="fixture-A", Plan="AtlasA/Training", Partner="AtlasA/Fox";
    private static T Take<T>(Result<T> result)=>result.IsSuccess?result.Value:
        throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);
    private static void Check(bool ok,string label)
    {
        if(!ok)throw new InvalidOperationException(label);
        Console.WriteLine("pass "+label);
    }

    internal static void Run(string root)
    {
        TrainingCatalog Rules(string name)=>new("AtlasA",new FamiliarTrainingPlan("Training","1",new JObject{
            ["schemaVersion"]=3,["ownerModId"]="AtlasA",["speciesProfiles"]=new JArray(),
            ["blessings"]=new JArray(new JObject{["id"]="gift",["name"]=name,["category"]="growth",["tier"]=1})
        }.ToString()));
        var current=Rules("current");var original=Rules("original");
        var body=FamiliarBody.Fresh(Partner,current);body.PendingId="pending";body.Options.Add("gift");body.At=2;
        Check(body.View(current,original).Pending!.Options[0].Name=="original","pending option reads the frozen source");
        var history=new JObject();body.PendingId="";body.Growth.Add("gift");body.Rebirth=2;body.Level=10;
        Check(FamiliarTrainingStore.Lives(history,Partner).Count==0,"missing history never manufactures old cycles");
        FamiliarTrainingStore.Remember(history,body,current);
        var lives=FamiliarTrainingStore.Lives(JObject.Parse(history.ToString()),Partner);
        Check(lives.Count==1&&lives[0].Cycle==3&&lives[0].Blessings[0].Name=="current","rebirth summary survives reload with its original labels");
        bool duplicate=false;
        try{FamiliarTrainingStore.Remember(history,body,current);}catch(InvalidDataException){duplicate=true;}
        Check(duplicate,"duplicate rebirth summary is rejected");
        string directory=Directory.CreateDirectory(Path.Combine(root,"fd")).FullName;
        var owner=new OwnerRef(OwnerKind.Player,"A");
        FamiliarTrainingStore Open(int generation,out SessionAccess access)
        {
            var scopes=new ScopeCatalog("departure",generation,Console.WriteLine){LocalPlayer=owner};
            access=new SessionAccess(scopes,"AtlasA","Training",Console.WriteLine);
            var ops=new OperationCoordinator(directory,Console.WriteLine);
            return new FamiliarTrainingStore(new SystemFileStore(directory,ops).Bind(access),ops.Bind(access));
        }
        var store=Open(1,out var first);
        // Starts like a JSON number but contains hexadecimal letters, exactly as in the Player failure.
        string digest="3"+new string('b',63);
        Take(store.Write(owner,Profile,Plan,"grow",digest,0,doc=>doc["bodies"]![Partner]=new JObject{["level"]=4}));
        string file=Path.Combine(directory,SystemFileStore.Relative("AtlasA",
            new SystemFileId("FamiliarTraining",FamiliarTrainingStore.Key(Plan,Profile),owner)));
        var envelope=JObject.Parse(File.ReadAllText(file));
        var payload=(JObject)envelope["payload"]!;
        Check((string?)payload["actions"]!["grow"]==digest,"the real journal stores a JSON scalar and the private file keeps the unquoted digest");
        payload.Remove("departures");payload.Remove("history");
        void WriteFixture()=>File.WriteAllText(file,envelope.ToString(Formatting.None),new UTF8Encoding(false));
        WriteFixture();
        string source=FamiliarTrainingStore.Key("adventure-A");
        string key=FamiliarTrainingStore.Key("FamiliarDeparture.v1","adventure",source,owner.Id,Profile,Plan);
        Result<JObject> Sample()=>store.SampleDeparture(owner,Profile,Plan,key,"adventure",source);
        var sample=Take(Sample());
        Check((long)sample["revision"]! ==1&&(int)sample["bodies"]![Partner]!["level"]! ==4,
            "a v1 roster without departures freezes its actual revision and original familiar");
        Take(store.SaveDeparture(owner,Profile,Plan,key,sample));
        Take(store.Write(owner,Profile,Plan,"later",new string('a',64),2,doc=>doc["bodies"]![Partner]!["level"]=8));
        first.Close();
        store=Open(2,out var second);
        var restored=Take(Sample());
        Check(JToken.DeepEquals(sample,restored),"a later upgrade and a fresh runtime do not replace the original adventure sample");
        Take(store.SaveDeparture(owner,Profile,Plan,key,restored));
        var conflict=(JObject)restored.DeepClone();conflict["revision"]=3;
        var rejected=store.SaveDeparture(owner,Profile,Plan,key,conflict);
        Check(!rejected.IsSuccess&&rejected.Error.Code==CoreErrorCode.Conflict&&
            Take(store.Read(owner,Profile,Plan,(doc,rev)=>rev==3&&(int)doc["bodies"]![Partner]!["level"]! ==8)),
            "identical departure retries do not advance the revision and changed content conflicts");
        bool mutated=false;
        var invalid=store.Write(owner,Profile,Plan,"invalid","{}",null,_=>mutated=true);
        Check(!invalid.IsSuccess&&invalid.Error.Code==CoreErrorCode.InvalidInput&&!mutated,
            "encoding the operation payload does not admit a non-digest");
        string choice=FamiliarTrainingStore.Key("selection-A");
        Take(store.Write(owner,Profile,Plan,"adventure/"+choice,digest,3,doc=>doc["runs"]![choice]=new JObject
        {
            ["raw"]=Partner,["partner"]=Partner,["signature"]=digest,["departure"]=source,["revision"]=1,
            ["original"]=JObject.FromObject(new FamiliarBody{Partner=Partner,Name="Fox",Level=4})
        }));
        Result<JObject?> ActiveRun()=>store.Read(owner,Profile,Plan,(doc,_)=>FamiliarTrainingStore.ReadRun(doc,choice));
        Check((int)Take(ActiveRun())!["original"]!["Level"]! ==4,"the recorded run still uses the original familiar after a later upgrade");
        string healthy=File.ReadAllText(file);
        envelope=JObject.Parse(healthy);
        payload=(JObject)envelope["payload"]!;
        ((JObject)payload["departures"]!).Remove(key);
        WriteFixture();
        string damaged=File.ReadAllText(file);
        Check(!Sample().IsSuccess&&!store.SaveDeparture(owner,Profile,Plan,key,sample).IsSuccess&&File.ReadAllText(file)==damaged,
            "a surviving action without its departure cannot be acknowledged or replaced with today's body");
        envelope=JObject.Parse(healthy);
        payload=(JObject)envelope["payload"]!;
        ((JObject)payload["actions"]!).Remove("departure/"+key);
        var orphan=(JObject)payload["departures"]![key]!;
        orphan["bodies"]![Partner]!["level"]=9;
        WriteFixture();
        damaged=File.ReadAllText(file);
        Check(!Sample().IsSuccess&&!store.SaveDeparture(owner,Profile,Plan,key,orphan).IsSuccess&&File.ReadAllText(file)==damaged,
            "a modified departure with its signature removed cannot be re-signed by a retry");
        envelope=JObject.Parse(healthy);
        payload=(JObject)envelope["payload"]!;
        ((JObject)payload["actions"]!).Remove("adventure/"+choice);
        WriteFixture();
        damaged=File.ReadAllText(file);
        Check(!ActiveRun().IsSuccess&&!store.Write(owner,Profile,Plan,"adventure/"+choice,digest,null,_=>mutated=true).IsSuccess&&
            !mutated&&File.ReadAllText(file)==damaged,"an active run cannot bypass its missing action on either the read or write path");
        payload["actions"]!["adventure/"+choice]=new string('c',64);
        WriteFixture();
        Check(!ActiveRun().IsSuccess,"an unrelated action digest cannot authorize the active run");
        second.Close();
    }
}
