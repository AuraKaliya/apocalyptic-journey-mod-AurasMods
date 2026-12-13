using System;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace Aura.Content.Tests;

internal static class PresetReaderChecks
{
    internal static void Run(Assembly module)
    {
        var read=module.GetType("AuraTools.Storage.PresetReader",true)!
            .GetMethod("Read",BindingFlags.NonPublic|BindingFlags.Static)!;
        void Check(JObject source,bool allowed)
        {
            var result=read.Invoke(null,new object[]{source.ToString()})!;
            if((bool)result.GetType().GetProperty("IsSuccess")!.GetValue(result)! != allowed)
                throw new InvalidOperationException("Unexpected personal preset import decision.");
        }
        var source=JObject.Parse(@"{'format':'AuraTools.Preset','schemaVersion':1,'presetId':'p',
          'modules':[{'moduleId':'AuraTools.Settings','payload':{'settings':[{'key':'AuraTools/Enabled','valueJson':'false'}]}}]}");
        Check(source,true);
        var wrapped=new JObject{["format"]="Aura.SystemFile",["formatVersion"]=1,["schemaVersion"]=1,
            ["provider"]="AuraTools",["kind"]="Preset",["document"]="p",["payload"]=source.DeepClone()};
        Check(wrapped,true);
        wrapped["document"]="another";
        Check(wrapped,false);
        var settings=(JArray)source["modules"]![0]!["payload"]!["settings"]!;
        settings.Add(settings[0].DeepClone());
        Check(source,false);
        settings.RemoveAt(1);
        source["schemaVersion"]=100;
        Check(source,false);
    }
}
