using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Newtonsoft.Json;

namespace Aura.Content.Tests;

// Only the isolated gallery profile is sampled. The editor never opens a player profile.
internal static class SettingsFormSamples
{
    internal static void Capture(RoundServices world,Func<ViewHost.Instance> current,ISettingsApi settings)
    {
        if(Environment.GetEnvironmentVariable("AURA_STUDIO_GALLERY")!="1")return;
        static T Read<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);
        void Press(string key)=>Read(world.Views.Input(current(),key));
        void Change(string action,string setting)=>Press(current().Components.Keys.Single(k=>
            k.StartsWith(action+"/Core/"+setting+"@",StringComparison.Ordinal)));
        var fields=new List<object>();
        var declarations=Read(settings.ListSettings(world.Scopes.Root))
            .Where(s=>s.Key.StartsWith("Core/Records.",StringComparison.Ordinal)||s.Key.StartsWith("Core/Diagnostics.",StringComparison.Ordinal)).ToArray();
        void Sheet(string group)
        {
            var view=current();
            CardStudioChecks.Capture(view.Root,"Settings-"+group);
            string section=group=="records"?"":view.Components["LogGroup/"+group].Text;
            foreach(var field in declarations)
            {
                string suffix="/"+field.Key+"@";
                var control=view.Components.Keys.FirstOrDefault(key=>key.IndexOf(suffix,StringComparison.Ordinal)>=0);
                if(control==null)continue;
                string[] labels=Array.Empty<string>();
                if(control.StartsWith("Select/",StringComparison.Ordinal))
                {
                    Press(control);
                    var choice=world.Choices.Active??throw new InvalidOperationException("Missing selector for "+field.Key);
                    labels=choice.Definition.Options.Select(o=>o.Label).ToArray();
                    Read(world.Choices.Input(choice,null));
                }
                fields.Add(new {field.Key,field.Title,Group=group,Section=section,
                    Minimum=(int)(field.Minimum??0),Maximum=(int)(field.Maximum??0),Options=labels,Values=field.Choices,
                    LogWarning=field.Key is "Core/Diagnostics.Retained" or "Core/Diagnostics.StorageMiB" or "Core/Diagnostics.TraceMiB"?
                        view.Components["LogRetentionWarning"].Text:"",
                    Selected=field.Choices.ToList().FindIndex(value=>value==field.EffectiveJson?.Trim('"'))});
            }
        }

        Press("Open/page:records");
        Sheet("records");
        const string options="Options/field:Core/Records.Detail";
        var descriptions=new List<string>();
        for(int i=0;i<current().Components[options].Children.Count;i++)
        {
            var option=current().Components[options].Children[i];
            if(!option.Selected)Press(option.Key);
            descriptions.Add(current().Components["RecordingScope"].Text);
        }
        Change("Reset","Records.Detail");
        Press("Back");
        Change("Toggle","Records.Enabled");
        Press("Open/page:records");
        string enabledTiming=current().Components["Timing"].Text;
        Press("Back");
        Change("Reset","Records.Enabled");

        Press("Open/page:logs");
        string emptyEngine="";
        string sessionTitle=current().Components["LogGroup/session"].Text;
        foreach(var group in current().Components["LogGroupsPanel"].Children.Skip(1))
        {
            if(!group.Selected)Press(group.Key);
            Sheet(group.Key.Substring("LogGroup/".Length));
            if(current().Components.TryGetValue("EngineOptions",out var types))
            {
                var selected=types.Children.Where(c=>c.Selected).Select(c=>c.Key.Split('@')[0].Substring("Toggle/Core/".Length)).ToArray();
                foreach(var key in selected)Change("Toggle",key);
                emptyEngine=current().Components["EngineTypesHint"].Text;
                foreach(var key in selected)Change("Reset",key);
            }
        }
        Press("Back");
        Change("Toggle","Diagnostics.Enabled");
        Press("Open/page:logs");
        CardStudioChecks.Capture(current().Components["DetailHeader"],"Settings-logs-disabled");
        Press("Back");
        Change("Reset","Diagnostics.Enabled");
        string folder=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../gui"));
        File.WriteAllText(Path.Combine(folder,"Settings-form-data.json"),JsonConvert.SerializeObject(
            new {Fields=fields,Descriptions=descriptions,EnabledTiming=enabledTiming,EmptyEngine=emptyEngine,SessionTitle=sessionTitle}));
    }
}
