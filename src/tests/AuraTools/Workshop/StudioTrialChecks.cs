using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Aura.Content.Tests;

internal static class StudioTrialChecks
{
    internal static readonly string[] Samples={"Trace","Multi","Scene","Step","Random","Empty","Choice","Partial","Combo","References","Capacity","Compact","Snapshot","Statuses","Replacement"};
    internal static void Select(StudioPreviewSession session,string sample)
    {
        void Click(string key)=>session.Send(key);
        if(sample is "CardStudioReferences" or "CardStudioCapacity")
        {
            Click("B/Nodes");Click(sample=="CardStudioReferences"?"N/Refs":"N/Limits");return;
        }
        if(sample is "CardStudioStatuses" or "CardStudioReplacement")
        {
            Click("B/States");session.Send("B/StateSearch","灼烧");Click("B/State/0");
            if(sample=="CardStudioReplacement")Click("S/Compare");
            return;
        }
        Click("Practice");
        if(sample=="CardStudioSnapshot"){Click("LoadTargets");Click("PreviewBattle");return;}
        if(sample is "CardStudioScene" or "CardStudioRandom" or "CardStudioEmpty" or "CardStudioChoice" or "CardStudioCombo")
        {
            Click("T/Scene");
            Click("T/Preset/"+(sample=="CardStudioEmpty"?4:sample is "CardStudioChoice" or "CardStudioCombo"?5:2));
            if(sample=="CardStudioScene"){Click("T/Actor/3");return;}
            Click("T/Apply");
        }
        else if(sample=="CardStudioStep")Click("T/StepMode");
        else if(sample!="CardStudioPartial")Click("SampleEnemy");
        Click("PreviewExample");
        if(sample=="CardStudioChoice")Click("T/Choice/0");
        if(sample=="CardStudioCombo")
        {
            Click("T/Choice/1");Click("T/Accept");Click("T/Continue");
            Click(session.Current.Components.First(p=>p.Key.StartsWith("T/Play/",StringComparison.Ordinal)&&p.Value.Text.Contains("破晓斩")).Key);
        }
        if(sample is "CardStudioTrace" or "CardStudioCompact" or "CardStudioMulti" or "CardStudioEmpty")
        {
            Click("T/Trace");
            if(sample=="CardStudioTrace")Click("T/Row/2");
            if(sample=="CardStudioCompact")Click("B/Extra/ZoomIn");
        }
    }
    internal static void Run(string root,Assembly runtime)
    {
        var failures=new System.Collections.Generic.List<string>();
        foreach(var id in Samples)
        {
            try
            {
                using var s=new StudioPreviewSession(runtime,Path.GetFullPath(Path.Combine(root,"trials",id)),"CardStudio"+id);
                bool Has(string key)=>s.Current.Components.ContainsKey(key);
                void Check(bool ok){if(!ok)throw new InvalidDataException(id+" / "+s.Current.Components["StudioMessage"].Text+" / "+string.Join(" ",s.Current.Components.Keys.TakeLast(35)));}
                void Click(string key)=>s.Send(key);
                CardStudioChecks.Capture(s.Current.Root,"CardStudio"+id);
                switch(id)
                {
                    case "Trace":case "Multi":case "Compact":case "Empty":
                        Check(Has("T/Row/2")&&Has("T/Continue"));Click("T/Prev");Click("T/Next");break;
                    case "Step":
                        Check(Has("T/Run"));Click("T/Next");Click("T/Run");Check(Has("T/Continue"));break;
                    case "Random":case "Choice":
                        Check(Has("T/Choice/1"));if(id=="Random")Click("T/Choice/1");Click("T/Accept");Check(Has("T/Continue"));break;
                    case "Partial":
                        Check(Has("Warn/TrialReason")&&Has("T/Problem")&&!Has("T/Continue"));
                        Click("T/Prev");Check(s.Current.Components["Head/TraceTitle"].Text.Contains("护盾"));
                        Click("T/Next");Check(s.Current.Components["Head/TraceTitle"].Text.Contains("停止"));break;
                    case "Combo":
                        Check(Has("T/PreviousCard"));if(!Has("T/Row/1"))Click("T/Trace");Click("T/Row/1");Click("D/Fit");Click("T/PreviousCard");
                        Check(Has("T/Continue")&&!Has("T/PreviousCard")&&s.Current.Components["Diagram"].Diagram!.Nodes.Any(n=>n.Selected&&n.Id=="branch"));break;
                    case "Capacity":Check(Has("Limit/Nodes")&&Has("Limit/Count"));Click("I/Browse/0");Check(Has("N/Search"));break;
                    case "References":Check(Has("N/Up"));Click("N/Clear");s.Send("N/Search","生命");Check(Has("B/Node/read"));break;
                    case "Statuses":Check(Has("S/Compare"));Click("S/Compare");Click("S/Reselect");Check(Has("B/StateSearch"));break;
                    case "Replacement":
                        Check(Has("S/Apply")&&s.Current.Components["StudioBack"].Text.Contains("返回选择"));
                        Click("Close");Check(Has("S/Compare"));Click("S/Compare");Click("S/Apply");Check(Has("Valid"));Click("WorkUndo");Click("Validate");Check(Has("Issue.0"));break;
                    case "Snapshot":
                        Check(Has("Warn/Stale")&&s.Current.Components["StudioMessage"].Text.Contains("19 → 17"));
                        Click("LoadTargets");Click("PreviewBattle");Check(s.Current.Components["StudioMessage"].Text.Contains("12 → 10"));break;
                    case "Scene":
                        s.Send("T/PresetName","受伤的木偶");Click("T/Save");Check(Has("T/Personal/0"));Click("T/Delete");Click("T/Back");Check(Has("T/Personal/0"));break;
                }
            }
            catch(Exception ex){Console.WriteLine("Trial failure "+id+" "+ex);failures.Add(id);}
        }
        if(failures.Count!=0)throw new InvalidDataException("Trial failures "+string.Join(", ",failures));
    }
}
