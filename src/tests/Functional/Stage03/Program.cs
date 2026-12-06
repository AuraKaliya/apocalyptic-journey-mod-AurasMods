using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json.Linq;

namespace Aura.Stage03.Tests
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            try
            {
                string root=Directory.CreateDirectory(args[1]).FullName;
                switch(args[0])
                {
                    case "views-and-input":PresentationContractChecks.Run(root);break;
                    case "settings":SettingsContractChecks.Run(root);break;
                    case "content":ContentContractChecks.Run(root);break;
                    case "packages":Packages(root,false);break;
                    case "packages-reverse":Packages(root,true);break;
                    default:throw new ArgumentException("Unknown case: "+args[0]);
                }
                Console.WriteLine("PASS "+args[0]);return 0;
            }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
        private static void Packages(string root,bool reverse)
        {
            var paths=new[]{"Terrias","AuraTools","AtlasA","AtlasB"}.Select(p=>Path.Combine(root,p)).ToArray();
            if(reverse)Array.Reverse(paths);
            var round=new ModuleRound("publication",1,new ModuleAssemblyStore());
            var log=new System.Collections.Generic.List<string>();
            void Write(string line){Console.WriteLine(line);log.Add(line);}
            round.Start(paths,Write,new ContentContractChecks.FixtureHost(readPublishedTables: true));
            try
            {
                foreach (var package in paths)
                {
                    var provider = Path.GetFileName(package);
                    if (log.Count(line => line == $"event=module.activated provider={provider} module=Runtime") != 1)
                        throw new Exception($"Expected one active Runtime module for {provider}.");
                }
                var session=(ICoreSession)AppDomain.CurrentDomain.GetData("Aura.Stage03.AtlasA.Session")!;
                var scope=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System).Value;
                var manifest=session.GetService<IResourceApi>().Value.GetPublishedManifest(scope).Value;
                foreach(string id in new[]{"Terrias/WunaPortrait","Terrias/WunaSelection","AtlasA/SampleSkin","AtlasB/SampleSkin"})
                    if(!manifest.Entries.Any(e=>e.Identity.Id.ToString()==id))throw new Exception("Missing published resource "+id);
                var settings=session.GetService<ISettingsApi>().Value.GetEffectiveSetting("Terrias/Portrait",scope).Value;
                if(settings.EffectiveJson!="\"Terrias/WunaPortrait\"" || settings.Source!=SettingSource.ProviderDefault)throw new Exception("Incorrect initial effective portrait.");
                CheckPresetModules();
            }
            finally{round.Stop(Write);}
        }
        private static void CheckPresetModules()
        {
            var runtime=AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="AuraTools.Runtime");
            var merge=runtime.GetType("AuraTools.Presentation.PresetFiles",true)!.GetMethod("MergeSettings",BindingFlags.Static|BindingFlags.NonPublic)!;
            var original=JObject.Parse("{'presetId':'sample','other':null,'modules':[{'moduleId':'Elsewhere','payload':{'future':null,'empty':[]}},"
                +"{'moduleId':'AuraTools.Settings','payload':{'extension':{},'settings':[]}}]}");
            var replacement=JObject.Parse("{'modules':[{'moduleId':'AuraTools.Settings','payload':{'settings':[{'key':'Artist/Art','valueJson':null}]}}]}");
            var merged=JObject.Parse((string)merge.Invoke(null,new object[]{original.ToString(),replacement.ToString()})!);
            var updated=merged["modules"]![1]!["payload"]!;
            if(!JToken.DeepEquals(original["modules"]![0],merged["modules"]![0])||!JToken.DeepEquals(original["other"],merged["other"])||
                !JToken.DeepEquals(updated["extension"],new JObject())||!JToken.DeepEquals(updated["settings"],replacement["modules"]![0]!["payload"]!["settings"]))
                throw new Exception("Editing the settings module lost another provider's fields or changed the reset value.");
        }
    }
}
