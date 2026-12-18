using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal static class StartPresetChecks
{
    private static void Check(bool condition,string reason)
    {if(!condition)throw new InvalidOperationException("Custom start preset: "+reason);}

    private static object Value(object result)=>result.GetType().GetProperty("Value")!.GetValue(result)!;
    private static bool Rejected(object result)=>!(bool)result.GetType().GetProperty("IsSuccess")!.GetValue(result)!;
    private static string Preview(object profile,string name)=>(string)profile.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(profile)!;
    private static IReadOnlyList<SystemFileEntry> Entries(StartFileChecks file)=>
        ((Result<IReadOnlyList<SystemFileEntry>>)file.Call("ListPresets",file.Scope)).Value;

    internal static void Run(Assembly runtime,string root)
    {
        var type=runtime.GetType("AuraTools.Storage.StartProfile",true)!;
        var source=JObject.Parse(@"{
            'perRole':true,
            'global':{'role':'','cardsMode':'replace','cards':['a','missing','a'],'relicsMode':'native','relics':[]},
            'roles':[
                {'role':'r1','cardsMode':'inherit','cards':['old'],'relicsMode':'empty','relics':[]},
                {'role':'r2','cardsMode':'native','cards':[],'relicsMode':'replace','relics':['other']}],
            'labels':[
                {'kind':'Deck','id':'a','name':'卡牌','source':'one','pack':'base'},
                {'kind':'Relics','id':'other','name':'遗物','source':'two','pack':'base'}]}");
        var model=source.ToObject(type)!;
        const string owner="private-owner";
        using(var file=new StartFileChecks(runtime,root,owner))
        {
            Result<Unit> Save(string name,SystemFileEntry? entry=null,string role="")=>
                (Result<Unit>)file.Call("SavePreset",file.Scope,model,name,entry,role);
            _=Save("完整").Value;
            Check(!Save("完整").IsSuccess&&!Save("../误名").IsSuccess,"a duplicate name needs confirmation, path fragments are not names");
            _=Save("角色",role:"r1").Value;
            var full=Entries(file).Single(e=>e.Document=="完整");
            var single=Entries(file).Single(e=>e.Document=="角色");
            Check(!((Result<Unit>)file.Call("RenamePreset",file.Scope,single,"完整")).IsSuccess,"a rename cannot overwrite a sibling");
            _=((Result<Unit>)file.Call("RenamePreset",file.Scope,single,"仅此角色")).Value;
            Check(Rejected(file.Call("ReadPreset",file.Scope,single)),"renamed source is gone");
            single=Entries(file).Single(e=>e.Document=="仅此角色");
            var profile=Value(file.Call("ReadPreset",file.Scope,single));
            Check(Preview(profile,"PresetRole")=="r1"&&Preview(profile,"PresetName")==single.Document,"rename updates the selected metadata");
            var one=JObject.FromObject(profile);
            var load=one["roles"]!.Single();
            Check((string?)load["cardsMode"]=="replace"&&JToken.DeepEquals(load["cards"],source["global"]!["cards"])&&
                (string?)load["relicsMode"]=="empty"&&!one["global"]!["cards"]!.Any()&&one["labels"]!.Count()==1,
                "single-role preset keeps inherited order and explicit empty, without a sibling's labels or a hidden global list");
            var destination=(JObject)source.DeepClone();
            destination["global"]!["cards"]=new JArray("incoming");
            destination["perRole"]=false;
            var draft=destination.ToObject(type)!;
            var merged=JObject.FromObject(Value(file.Call("MergePreset",draft,profile)));
            Check((bool)merged["perRole"]!&&JToken.DeepEquals(destination["global"],merged["global"])&&
                JToken.DeepEquals(destination["roles"]![1],merged["roles"]!.Single(r=>(string?)r["role"]=="r2"))&&
                JToken.DeepEquals(load,merged["roles"]!.Single(r=>(string?)r["role"]=="r1"))&&
                JToken.DeepEquals(destination,JObject.FromObject(draft))&&JToken.DeepEquals(source,JObject.FromObject(model)),
                "single-role load returns an independent draft, preserving the recipient's other work");
            var conflicting=(JObject)source.DeepClone();
            conflicting["labels"]![0]!["source"]="another";
            Check(Rejected(file.Call("MergePreset",conflicting.ToObject(type)!,profile)),"a shared reference cannot silently change providers");
            var all=Value(file.Call("ReadPreset",file.Scope,full));
            Check(JToken.DeepEquals(source,JObject.FromObject(Value(file.Call("MergePreset",draft,all)))),"full load replaces the editing copy");
            _=Save("完整",full).Value;
            Check(!Save("完整",full).IsSuccess&&Rejected(file.Call("ReadPreset",file.Scope,full)),"stale edit and preview are both rejected");
            _=((Result<Unit>)file.Call("DeletePreset",file.Scope,single)).Value;
            _=Save("仅此角色",role:"r1").Value;
            var rebuilt=Entries(file).Single(e=>e.Document=="仅此角色");
            Check(rebuilt.Revision.Value==single.Revision.Value&&rebuilt.Digest!=single.Digest&&!Save("仅此角色",single).IsSuccess&&
                !((Result<Unit>)file.Call("DeletePreset",file.Scope,single)).IsSuccess,"the same name and revision cannot authorize replacing a rebuilt document");

            JObject Export(string name,string role)
            {
                var filename=((Result<string>)file.Call("ExportPreset",file.Scope,model,name,role)).Value;
                Check(Path.GetFileName(filename)==filename&&!filename.Contains(owner),"export should return only a display file name");
                string json=File.ReadAllText(Directory.GetFiles(root,filename,SearchOption.AllDirectories).Single());
                Check(!json.Contains(owner)&&!json.Contains("appliedRevision")&&!json.Contains("enabled"),"portable documents contain no player, activation or revision");
                return JObject.Parse(json);
            }
            var exported=Export("我的配置","");
            var portable=Export("我的角色","r1");
            object Parse(JObject json)=>file.Call("ParsePreset",json.ToString());
            Check(JToken.DeepEquals(source,JObject.FromObject(Value(Parse(exported))))&&JToken.DeepEquals(one,JObject.FromObject(Value(Parse(portable)))),
                "full and single exports roundtrip through the import preview");
            portable["role"]="r2";
            Check(Rejected(Parse(portable)),"a forged single-role target never redirects its payload");
            exported["schemaVersion"]=2;
            Check(Rejected(Parse(exported)),"unrecognized formats never enter the editing area");
            exported["schemaVersion"]=1;
            var invalid=(JObject)exported.DeepClone();
            invalid["profile"]!["global"]!["cards"]=new JArray(Enumerable.Repeat("a",151));
            Check(Rejected(Parse(invalid)),"oversized lists cannot be imported even if the active career overrides them");
            invalid["profile"]!["global"]!["cards"]=new JArray(new string('x',181));
            Check(Rejected(Parse(invalid)),"the import ID budget matches the catalog");
            exported["profile"]!["global"]!["cards"]![0]=42;
            Check(Rejected(Parse(exported)),"numbers cannot be coerced into identifiers");
            Check((long)JObject.FromObject(file.Load())["appliedRevision"]! ==0,"managing presets neither applies nor activates");
        }
        using(var reopened=new StartFileChecks(runtime,root,owner))
            Check(Entries(reopened).Count==2,"named presets survive restart");
        using(var other=new StartFileChecks(runtime,root,"another-player"))
            Check(Entries(other).Count==0,"a different player's preset library remains separate");
        Console.WriteLine("pass personal custom-start presets, generation checks and portable scopes");
    }
}
