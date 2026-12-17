using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            // Bounds, available choices, descriptions and group membership come from the isolated view.
#pragma warning disable 649
            [Serializable] sealed class FormData
            {
                public FormField[] Fields=Array.Empty<FormField>();
                public string[] Descriptions=Array.Empty<string>();
                public string EnabledTiming,EmptyEngine,SessionTitle;
            }
            [Serializable] sealed class FormField
            {
                public string Key,Title,Group,Section,LogWarning;
                public int Minimum,Maximum,Selected;
                public string[] Values,Options;
            }
#pragma warning restore 649
            FormData form;
            FormData Forms=>form??=Exists("Settings-form-data")?
                JsonUtility.FromJson<FormData>(File.ReadAllText(Path.Combine(Output,"Settings-form-data.json"))):new FormData();
            readonly Dictionary<string,int> selections=new();
            readonly Dictionary<string,string> textValues=new();

            bool FormMatch(StudioPart row,Func<string,bool> matches)
            {
                if(row.Key is "Row/tool:AuraTools/DiagnosticsAdventure" or "Row/tool:AuraTools/DiagnosticsBattle")
                    return matches(Forms.SessionTitle);
                if(!row.Key.StartsWith("Row/field:Core/",StringComparison.Ordinal))return false;
                var field=Forms.Fields.FirstOrDefault(f=>f.Key==row.Key.Substring("Row/field:".Length));
                return field!=null&&(matches(field.Title)||matches(field.Section)||field.Options.Any(matches)||field.Values.Any(matches));
            }

            string LogEntry()
            {
                if(query.Length==0)return "Settings-logs";
                var hit=Forms.Fields.FirstOrDefault(f=>f.Section.Equals(query,StringComparison.OrdinalIgnoreCase));
                hit??=Forms.Fields.Where(f=>f.Group!="records"&&nodes.TryGetValue("Row/field:"+f.Key,out var row)&&row.gameObject.activeSelf)
                    .OrderByDescending(f=>f.Title.Equals(query,StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
                if(hit!=null)return "Settings-"+hit.Group;
                if(sample.TryGetValue("Details/system/logs",out var body)&&body.Children.Any(c=>
                    c.Key.StartsWith("Row/tool:",StringComparison.Ordinal)&&nodes[c.Key].gameObject.activeSelf))return "Settings-session";
                return "Settings-logs";
            }

            void WireSegments(StudioPart row,bool inDirectory)
            {
                string id=row.Key.Split(':').Last();
                void Set(int index)
                {
                    segments[id]=row.Children[index].Text;
                    for(int i=0;i<row.Children.Length;i++)
                    {
                        var part=row.Children[i];
                        if(nodes[part.Key].TryGetComponent<Button>(out var button)&&(part.Enabled||part.Selected))
                            button.interactable=i!=index;
                        SelectOption(part.Key,i==index);
                    }
                    if(id=="Core/Records.Detail"&&index<Forms.Descriptions.Length)Caption("RecordingScope",Forms.Descriptions[index]);
                    if(inDirectory)RefreshNumbers();
                }
                if(segments.TryGetValue(id,out var label))
                {
                    int index=Array.FindIndex(row.Children,c=>c.Text==label);
                    if(index>=0)Set(index);
                }
                for(int i=0;i<row.Children.Length;i++)
                {
                    int index=i;
                    var option=row.Children[i];
                    if(option.Selected&&!option.Enabled)
                    {
                        // A selected, non-repeatable option still shows its full selected colour.
                        Bind(nodes[option.Key],()=>Set(index)).interactable=false;
                    }
                    else Enable(Bind(nodes[option.Key],()=>Set(index)),option.Enabled);
                }
            }

            void WireFormFields(bool inDirectory)
            {
                if(!inDirectory&&sample.TryGetValue("LogGroupsPanel",out var navigation))
                    foreach(var tab in navigation.Children.Where(c=>c.Role=="Category"))
                    {
                        string file="Settings-"+tab.Key.Substring("LogGroup/".Length);
                        Enable(Bind(nodes[tab.Key],()=>{if(!tab.Selected)Launch(file);}),tab.Enabled&&Exists(file));
                    }
                if(!inDirectory&&sample.ContainsKey("RecordSheet"))
                {
                    bool enabled=switches.TryGetValue("Toggle/Core/Records.Enabled",out bool on)&&on;
                    if(nodes.TryGetValue("DisabledTool",out var status))status.gameObject.SetActive(!enabled);
                    if(enabled&&!string.IsNullOrEmpty(Forms.EnabledTiming))Caption("Timing",Forms.EnabledTiming);
                }
                foreach(var field in Forms.Fields)
                {
                    if(inDirectory&&sample.TryGetValue("Options/field:"+field.Key,out var choices))WireSegments(choices,true);
                    string number="Stepper/"+field.Key;
                    if(sample.TryGetValue(number,out var step))
                    {
                        if(!counts.TryGetValue(number,out int start))start=int.Parse(step.Children[1].Text);
                        WireValue(nodes[number],start,field.Minimum,field.Maximum,null,n=>counts[number]=n,field.Group=="records",
                            string.IsNullOrEmpty(field.LogWarning)?null:field);
                        continue;
                    }
                    string suffix="/"+field.Key+"@";
                    var part=sample.Values.FirstOrDefault(c=>c.Key.IndexOf(suffix,StringComparison.Ordinal)>=0);
                    if(part==null||!part.Enabled)continue;
                    var target=nodes[part.Key];
                    if(part.Role=="CheckBox")
                    {
                        string id=part.Key.Split('@')[0];
                        if(!switches.ContainsKey(id))switches[id]=part.Selected;
                        SelectOption(part.Key,switches[id]);
                        Bind(target,()=>
                        {
                            SelectOption(part.Key,switches[id]=!switches[id]);
                            RefreshEngineHint();
                        });
                    }
                    else if(part.Kind=="ConfirmedInput")
                    {
                        string value=textValues.TryGetValue(field.Key,out var previous)?previous:part.Text;
                        var input=Input(target,value);
                        input.onSubmit.AddListener(next=>textValues[field.Key]=value=next);
                        input.onEndEdit.AddListener(_=>input.SetTextWithoutNotify(value));
                    }
                    else if(field.Options.Length!=0)
                    {
                        if(!selections.ContainsKey(field.Key))selections[field.Key]=field.Selected;
                        void Show(int index)
                        {
                            selections[field.Key]=index;
                            Caption(part.Key,field.Options[index]+"  ›");
                        }
                        if(selections[field.Key]>=0)Show(selections[field.Key]);
                        Bind(target,()=>PickOption(field,Show));
                    }
                }
                RefreshEngineHint();
            }

            void RefreshEngineHint()
            {
                if(!sample.TryGetValue("EngineOptions",out var grid)||string.IsNullOrEmpty(Forms.EmptyEngine))return;
                bool any=grid.Children.Any(c=>switches.TryGetValue(c.Key.Split('@')[0],out bool active)&&active);
                Caption("EngineTypesHint",any?sample["EngineTypesHint"].Text:Forms.EmptyEngine);
            }

            void PickOption(FormField field,Action<int> select)
            {
                if(confirmation)return;
                var window=Object.Instantiate(library.Prefab("ChoiceDialog"),staging,false);
                window.name="ChoiceDialog";
                window.transform.Find("Title").GetComponent<TMP_Text>().text=field.Title;
                var scroll=Object.Instantiate(library.Prefab("Scroll"),window.transform.Find("Body"),false);
                scroll.SetActive(true);
                Anchor((RectTransform)scroll.transform,0,0,1,1);
                var parent=scroll.GetComponent<ScrollRect>().content;
                var targets=new Transform[field.Options.Length+1];
                for(int i=0;i<targets.Length;i++)
                {
                    var button=Object.Instantiate(library.Prefab("Segment"),parent,false);
                    button.SetActive(true);
                    button.name=i<field.Options.Length?"Option"+i:"Cancel";
                    button.transform.Find("Label").GetComponent<TMP_Text>().text=i<field.Options.Length?field.Options[i]:"取消";
                    Theme(library).Bind(button.GetComponent<Image>(),ControlFace.Segment,selections[field.Key]==i);
                    var size=button.GetComponent<LayoutElement>();
                    size.layoutPriority=5;size.minWidth=size.preferredWidth=0;size.flexibleWidth=1;
                    size.minHeight=size.preferredHeight=54;size.flexibleHeight=0;
                    targets[i]=button.transform;
                }
                var end=ShowFormDialog(window,"ChooseSetting");
                cancelPending=()=>end(()=>{});
                var cancel=Bind(targets[^1],cancelPending);
                for(int i=0;i<field.Options.Length;i++)
                {
                    int index=i;
                    Bind(targets[index],()=>end(()=>select(index)));
                }
                if(Application.isPlaying)cancel.Select();
            }
        }
    }
}
