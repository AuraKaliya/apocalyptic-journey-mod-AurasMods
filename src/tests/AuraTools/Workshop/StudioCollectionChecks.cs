using System;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Aura.Content.Tests;

internal static class StudioCollectionChecks
{
    internal static void Run(string root,Assembly runtime)
    {
        var failures=new System.Collections.Generic.List<string>();
        foreach(var id in StudioCollectionExamples.Samples)
        {
            Console.WriteLine("Collection example "+id);
            try
            {
            using var player=new StudioPreviewSession(runtime,Path.GetFullPath(Path.Combine(root,"collection",id)),"CardStudio"+id);
            bool Has(string key)=>player.Current.Components.ContainsKey(key);
            void Click(string key)=>player.Send(key);
            void Check(bool ok){if(!ok)throw new InvalidDataException("Incorrect state "+id+" "+player.Current.Components["StudioMessage"].Text);}
            switch(id)
            {
                case "Home":Check(Has("Continue"));Click("Continue");Check(Has("Name"));break;
                case "Library":case "LibraryCompact":
                    Check(player.Current.Components.Keys.Count(k=>k.StartsWith("LibraryProof/"))==(id=="Library"?10:8));
                    Click("FavoriteCard");Click("Starred");Check(!Has("LibraryProof/1"));break;
                case "Templates":Click("Example/1");Click("ShowGraph");Check(Has("Diagram")&&!player.Current.Components["Diagram"].Enabled);break;
                case "Fragments":Click("InsertPiece");Check(player.Current.Components["Diagram"].Diagram!.Nodes.Count==4&&player.Current.Components["Diagram"].Diagram!.Nodes.Single(n=>n.Folded).Title.Contains("星盾反击"));break;
                case "Info":player.Send("PersonalTitle","作品 · 测试");Click("ConfirmDialog");Check(player.Current.Components["Center/Selected"].Text=="作品 · 测试");break;
                case "Damage":
                    Check(Has("BackupDamage")&&Has("RemoveDamage"));Click("BackupDamage");Check(player.Current.Components["StudioMessage"].Text.Contains("已导出"));
                    Click("RemoveDamage");Click("CancelDialog");Check(Has("RemoveDamage"));Click("RemoveDamage");Click("ConfirmDialog");
                    Check(!Has("Select/sample2")&&Has("Select/sample1"));break;
                case "EditorDamage":Check(!Has("RemoveDamage")&&Has("CopySaved"));Click("CopySaved");Check(Has("GraphTools"));break;
                case "Update":
                    Check(Has("Proof/Mine")&&Has("Proof/PriorFile")&&Has("Proof/Arrival")&&player.Current.Components["Head/Arrival"].Text.Contains("新版"));
                    Click("AcceptFile");Check(Has("GraphTools"));break;
                case "Incomplete":Check(Has("Warn/Check")&&!player.Current.Components["ReleaseSelected"].Enabled);Click("Repair/sample7");Check(Has("Issue.0")&&!Has("Issue.1")&&Has("B/Locate/0")&&!player.Current.Components["Craft"].Enabled);break;
                case "Conflict":
                    Check(Has("ReloadSaved")&&player.Current.Components["WorkTitle"].Text=="卡牌工坊");
                    Click("ConfirmDialog");Check(Has("GraphTools")&&player.Current.Components["WorkTitle"].Text.Contains("副本"));
                    Click("Save");Click("Library");Click("Select/sample0");Click("Open/sample0");
                    Check(!Has("ReloadSaved")&&!player.Current.Components["Save"].Enabled);
                    Click("Card");Check(player.Current.Components["Name"].Text=="护盾后攻击 · 新稿");break;
                case "Export":Click("ExportBatch");Check(player.Current.Components["StudioMessage"].Text.Contains("3 份"));Click("Close");Check(!Has("ExportQueue")&&Has("Works"));break;
                case "Import":Click("AcceptFile");Check(Has("Save")&&player.Current.Components["Save"].Enabled);Click("Save");Click("Library");Click("Import");Check(player.Current.Components.Keys.Any(k=>k.StartsWith("Open/"))&&Has("Head/Existing"));break;
                case "Missing":Check(Has("Repair")&&player.Current.Components["Warn/Repair"].Text.Contains("星蚀")&&player.Current.Components["IncomingText"].Text.Contains("星蚀"));Click("AcceptFile");Check(!player.Current.Components["Craft"].Enabled);break;
                case "Duplicate":Check(player.Current.Components.Keys.Any(k=>k.StartsWith("Open/")));break;
                case "Unreadable":Check(!player.Current.Components["AcceptFile"].Enabled);break;
                case "FirstPublish":case "Publish":case "Pool":Click("ConfirmPublish");Check(Has("Stop"));break;
                case "Restricted":Check(!player.Current.Components["ConfirmPublish"].Enabled);break;
                case "Versions":Check(player.Current.Components["Warn/Room"].Text.Contains("1.0.1"));break;
                case "Historic":Click("RestoreEdition");Check(Has("Save")&&player.Current.Components["Save"].Enabled);break;
                case "Stop":Click("CancelDialog");Check(Has("Stop"));break;
                case "Stopped":Click("Restart");Click("ConfirmDialog");Check(Has("Stop"));break;
                case "Available":Check(!Has("CopyEdition")&&Has("Hint/Locked"));Click("EnlargeRemote");Check(Has("RemoteLarge")&&!Has("CopyEdition"));Click("Close");Check(Has("RemoteProof"));break;
                case "Recreate":Click("CopyEdition");Click("More");Click("ExportWork");Check(player.Current.Components["StudioMessage"].Text.Contains("原作者"));break;
                case "Filters":Click("ConfirmDialog");Check(Has("Works"));break;
            }
            }
            catch(Exception exception){Console.WriteLine(id+" ERROR "+exception);failures.Add(id);}
        }
        if(failures.Count!=0)throw new InvalidDataException("Failed cases "+string.Join(", ",failures));
    }
}
