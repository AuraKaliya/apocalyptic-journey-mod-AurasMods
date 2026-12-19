using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.Workshop;
using Newtonsoft.Json;

namespace Aura.Content.Tests;

// Drive real registered view callbacks. Only the final write to the user's game account is substituted.
internal static partial class CardStudioChecks
{
    private sealed class Inventory:IWorkshopWarehouse
    {
        internal readonly Dictionary<string,string> Rows=new();
        public IReadOnlyDictionary<string,string> Variables(string owner)=>Rows;
        internal bool InterruptAfterSave;
        public void Deposit(string author,string nativeId,string receipt,string value)
        {
            Rows.Add(receipt,value);
            if(InterruptAfterSave)throw new IOException("Read-back unavailable after a successful inventory write.");
        }
    }
    private static T Take<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);
    private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}

    internal static void Run(string root,Assembly runtime)
    {
        var world=new RoundServices("card-studio",1,root,_=>{});
        world.Content.AddPackage("AuraTools",new Version(1,0,0),root,new Dictionary<string,PublishedFile>());
        var bag=new Inventory();
        world.Workshop.AttachWarehouse(bag);
        var session=world.Bind("AuraTools","Runtime");
        var module=(ICoreModule)Activator.CreateInstance(runtime.GetType("AuraTools.AuraToolsModule",true)!)!;
        var scope=world.Scopes.Root;
        try
        {
            Take(module.Activate(session));
            var api=Take(session.GetService<IWorkshopApi>());
            ViewHost.Instance Mount(ViewSurface target,string id)=>Take(world.Views.Mount(world.Views.Visible(target).Single(v=>v.Id.LocalId==id),scope));
            ViewHost.Instance Current()=>Mount(ViewSurface.Overlay,"Workshop");
            ViewHost.Instance Settings()=>Mount(ViewSurface.SettingsPage,"SettingsPanel");
            void Enter()=>Take(world.Views.Input(Settings(),"Open/tool:AuraTools/Workshop"));
            void Act(string key,string? value=null)
            {
                var view=Current();
                Check(view.Components.TryGetValue(key,out var c)&&c.Enabled,key+" unavailable "+view.Components.GetValueOrDefault("StudioMessage")?.Text);
                Take(world.Views.Input(view,key,value));
            }
            Take(world.Views.Navigation!.Settings());
            if(Environment.GetEnvironmentVariable("AURA_STUDIO_GALLERY")=="1")
            {
                var home=Settings();
                Capture(home.Root,"SettingsHome");
                var start=home.Components["Actions/gameplay/start"].Children[1];
                Take(world.Views.Input(home,start.Key));
                var personal=Settings();
                Capture(personal.Components["Module/gameplay/start"],"SettingsPersonalCard");
                Take(world.Views.Input(personal,personal.Components["Actions/gameplay/start"].Children[2].Key));
                home=Settings();
                Check(home.Components["Actions/gameplay/start"].Children[1].Selected==start.Selected,"Preview override leaked into the directory.");
                var fields=home.Components.Values.Where(c=>c.Key.StartsWith("Fold/",StringComparison.Ordinal)&&!c.Selected)
                    .Select(c=>c.Key).ToArray();
                foreach(string key in fields)Take(world.Views.Input(Settings(),key));
                Capture(Settings().Root,"SettingsFields");
                foreach(string key in fields)Take(world.Views.Input(Settings(),key));
                Take(world.Views.Input(Settings(),"DirectorySearch","Core/"));
                Capture(Settings().Root,"SettingsSearchFields");
                Take(world.Views.Input(Settings(),"DirectorySearch",""));
                SettingsFormSamples.Capture(world,Settings,Take(session.GetService<Aura.Core.Api.Settings.ISettingsApi>()));
            }
            const string refresh="Fold/gameplay/refresh";
            Take(world.Views.Input(Settings(),"Category/media"));
            var media=Settings();
            var actions=media.Components.Where(c=>c.Key.StartsWith("Actions/media/",StringComparison.Ordinal)).ToArray();
            Check(actions.Length==8&&actions.All(c=>c.Value.Children[0].Resource=="tool.gear"&&
                c.Value.Children[1].ActionRole==GuiActionRole.Switch)&&!media.Components.Keys.Any(k=>k.StartsWith("Fold/media/",StringComparison.Ordinal)),
                "The eight media cards must use their own editors. Unexpected shortcuts: "+
                string.Join(",",media.Components.Keys.Where(k=>k.StartsWith("Fold/media/",StringComparison.Ordinal))));
            Take(world.Views.Input(Settings(),"Open/tool:AuraTools/PixelEmoji"));
            bool share=Current().Components["ShareEmoji"].Selected;
            Act("ShareEmoji");
            Check(Current().Components["ShareEmoji"].Selected!=share,"The pixel library did not change room sharing.");
            Act("ResetEmojiShare");
            Check(Current().Components["ShareEmoji"].Selected==share&&!Current().Components.ContainsKey("ResetEmojiShare"),
                "Reset in the pixel library did not restore the registered default.");
            EmojiScenarios(Current,Act,api);
            Act("Close");
            Take(world.Views.Input(Settings(),"DirectorySearch","在房间中同步像素表情"));
            Check(Settings().Components.ContainsKey("Row/field:Core/Emoji.Share"),"Search lost the original room sharing control.");
            Take(world.Views.Input(Settings(),"Category/gameplay"));
            Take(world.Views.Input(Settings(),refresh));
            var gameplay=Settings();
            Check(gameplay.Components["Category/gameplay"].Selected && gameplay.Components[refresh].Selected &&
                gameplay.Components["Details/gameplay/refresh"].Children.Single().Key=="Row/field:AuraTools/Tools.RefreshLimit" &&
                !gameplay.Components.ContainsKey("Details/gameplay/meal") &&
                gameplay.Components["Actions/gameplay/cards"].Children.Single(c=>c.Kind==ComponentKind.Button).Key=="Open/tool:AuraTools/Workshop",
                "Expected the single-package gameplay view with a single workshop action and only refresh expanded.");
            Capture(gameplay.Root,"ToolCards");
            Enter();
            Check(Current().Components.ContainsKey("Welcome")&&!Current().Components.ContainsKey("WorkId"),"First entry should offer creation, not require a storage name.");
            Capture(Current().Root,"CardStudioWelcome");
            Act("Category/2");Act("Example/3");Act("ShowGraph");
            Check(Current().Components["Diagram"].Diagram!.Links.Count>=4&&Take(api.ListDrafts(WorkKind.Card)).Count==0,
                "Selecting an example edited the library or did not update its graph.");
            Act("UseTemplate");
            Check(Current().Components["Diagram"].Enabled&&Current().Components["WorkTitle"].Text.Contains("生命低于一半强化")
                &&Take(api.ListDrafts(WorkKind.Card)).Count==0,"选中模板没有创建独立的可编辑蓝图。");
            Act("StudioNew");Act("DropThenOpen");
            StudioGraphChecks.Run(world,Current);
            Act("Card");
            Act("Name","微光");Act("Cost","70");Act("Cost","100");
            Check(Current().Components["Cost"].Text=="70"&&!Current().Components.ContainsKey("Rarity/4"),"Invalid card grade or cost accepted.");
            Act("WorkNote","星火");Act("Cost","1"); Act("Less");Act("MoreEnergy");Act("Rarity/2");
            var proof=Current().Components["Proof"].Card!;
            Check(proof.Name=="微光"&&proof.Cost==1&&proof.Note=="星火"&&proof.Description.Contains("6"),"Native card proof lost its automatic description: "+proof.Description);
            StudioFinishingChecks.Run(Current,Act,()=>bag.Rows.Count);
            Act("Art");Act("DrawMode");Act("Size128");
            Check(Current().Components["Paint"].Pixels!.Width==128,"Card resize ignored.");
            Act("Swatches","2"); Act("Paint","0,1,2");
            Check(Current().Components["Paint"].Pixels!.Rgba.Take(12).All(b=>b==255),"Paint lost the chosen swatch.");
            Act("WorkUndo");Act("WorkUndo");
            Check(Current().Components["Paint"].Pixels!.Width==64&&Current().Components["Paint"].Pixels!.Rgba.All(b=>b==0),"Undo failed to restore the original drawing.");
            Act("WorkRedo");Act("WorkRedo");
            var pixels=Current().Components["Paint"].Pixels!;
            Check(pixels.Viewport!=null&&pixels.Width==128,"Art page did not embed the drawing surface.");
            Act("Larger");Act("Grid");
            Check(pixels.Viewport!.Zoom>1&&!pixels.Viewport.ShowGrid,"Art viewport was not retained.");
            Act("Paint",(126*128+126).ToString());
            Act("Size64");
            Check(Current().Components.ContainsKey("ApplyResize"),"Downsizing a painting must first show the comparison.");
            Act("ApplyResize");
            Check(Current().Components["Paint"].Pixels!.Rgba.Last()==255,"Reducing the drawing cropped away its bottom right corner.");
            Act("WorkUndo");
            Check(Current().Components["Paint"].Pixels!.Width==128,"Resize is not one undoable operation.");
            StudioPaintingChecks.Run(world,Current);
            Act("Graph");
            StudioGraphChecks.Preview(world,Current);
            Act("Save");
            Check(Take(api.ListDrafts(WorkKind.Card)).Single().Name=="微光","Library title was replaced by the storage identifier.");
            Act("Craft");
            Check(bag.Rows.Count==0&&Current().Components.ContainsKey("ConfirmCraft"),"A preview must never create an item.");
            bag.InterruptAfterSave=true;
            Act("ConfirmCraft");
            bag.InterruptAfterSave=false;
            Check(bag.Rows.Count==1&&Current().Components.ContainsKey("ConfirmCraft"),"Lost acknowledgement must not finish the editor.");
            Act("CancelCraft");Act("Close");Enter();
            Act("Craft");
            var receipt=bag.Rows.Single();
            bag.Rows[receipt.Key]=receipt.Value.Split('/')[0]+"/"+new string('a',64);
            Act("ConfirmCraft");
            Check(bag.Rows.Count==1&&Current().Components.ContainsKey("ConfirmCraft"),"An unavailable original must retain the pending receipt.");
            bag.Rows[receipt.Key]=receipt.Value;
            Act("ConfirmCraft");
            Check(bag.Rows.Count==1&&!Current().Components.ContainsKey("ConfirmCraft")&&Take(api.ListAvailable(WorkKind.Card)).Count==0,
                "Craft must produce exactly one item and no release: "+Current().Components["StudioMessage"].Text);
            Act("Card"); Act("Name","未保存的微光"); Act("StudioNew");
            Act("Stay");Act("Close");
            Check(Settings().Components["Category/gameplay"].Selected&&Settings().Components[refresh].Selected,
                "Leaving the workshop lost the selected category or expanded tool.");
            Enter();
            Check(Current().Components["Name"].Text=="未保存的微光"&&Take(api.ListDrafts(WorkKind.Card)).Single().Name=="微光",
                "Resume must restore the work session without mutating the saved work.");
            Act("Graph");Act("StudioNew");Act("DropThenOpen");
            Check(Current().Components["Diagram"].Diagram!.Nodes.Count==1,"Fresh graph inherited the previous document.");
            Act("Library");
            Check(Current().Components["LibraryProof/0"].Card?.Name=="微光","Missing thumbnail or draft instead of saved card.");
            Act("Templates");Act("Category/0");Act("Example/2");Act("UseTemplate");Act("DropThenOpen");
            Check(Current().Components["Diagram"].Diagram!.Links.Count==2,"Linked template missing");
            Act("Validate");
            Check(Current().Components["StudioMessage"].Text.Contains("通过"),Current().Components["StudioMessage"].Text);
            Act("B/Nodes"); Act("B/Node/n2");
            Act("D/Fit");
            Capture(Current().Root,"CardStudioTemplate");
            StudioTemplateChecks.Run(world,Current);
            Act("Save");Act("More");Act("DuplicateWork");Act("Save");
            Check(Take(api.ListDrafts(WorkKind.Card)).Count==3,"The duplicate overwrote an existing work.");
            Act("More");Act("DeleteWork");Act("Close");
            Check(Take(api.ListDrafts(WorkKind.Card)).Count==3,"Back should cancel deletion.");
            Act("DeleteWork");Act("ConfirmDelete");
            Check(Take(api.ListDrafts(WorkKind.Card)).Count==2&&bag.Rows.Count==1,"Deleting a copy altered the wrong inventory.");
            Act("Close");
            Act("Close");

            var invalid=Take(api.OpenDraft(WorkKind.Card,"dangling",true));
            invalid.Content.Name="断开的草稿";
            invalid.Content.Edges.Add(new WorkEdge {From="start",To="missing"});
            invalid=Take(api.SaveDraft(invalid));
            Take(((IWorkshopEditHistoryApi)api).OpenEditor(invalid));
            Enter();
            Check(Current().Components.ContainsKey("Works")&&Current().Components["StudioMessage"].Text.Contains("原稿"),
                "A broken recent chain blocked access to the library.");
            Act("Open/dangling");
            Check(Current().Components.ContainsKey("Works"),"An invalid draft should remain repairable outside the editor.");
            Act("StudioNew");
            Check(Current().Components["Diagram"].Diagram!.Nodes.Count==1,"Cannot create a work after a failed recovery.");
            Act("Close");
            StudioFinishingChecks.RestoreChains(api,Enter,Current,Act,()=>bag.Rows.Count);
        }
        finally{module.Deactivate(ModuleStopReason.Reload);session.Close();world.Close();}
        StudioCanvasChecks.Run(root,runtime);
    }

    internal static void Capture(ViewComponent model,string file="CardStudio")
    {
        // Opt-in editor artifact containing only data from this isolated, synthetic author.
        if(Environment.GetEnvironmentVariable("AURA_STUDIO_GALLERY")!="1")return;
        var folder=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../gui"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder,file+".json"),Serialize(model));
    }

    internal static string Serialize(ViewComponent model,bool includeDiagram=true)
    {
        var items=new List<object>();
        void Visit(ViewComponent c)
        {
            items.Add(Item(c));
            foreach(var child in c.Children)Visit(child);
        }
        Visit(model);
        object Item(ViewComponent v)=>new {v.Key,Kind=v.Kind.ToString(),v.Text,v.Resource,v.AccessibleName,
            Role=v.ActionRole.ToString(),v.Selected,v.Enabled,Size=v.ControlSize.ToString(),Diagram=includeDiagram?v.Diagram:null,
            Illustration=v.Artwork?.Definition,Pose=v.Pose?.State,
            Bitmap=v.Bitmap is {} b?new {b.Width,b.Height,Frames=v.Sequence?.Frames.Select(frame=>Convert.ToBase64String(frame.Rgba.ToArray())).ToArray()??new[]{Convert.ToBase64String(b.Rgba.ToArray())},
                Ms=v.Sequence?.Durations,Repeat=v.Sequence?.Loop??false,Hover=v.Sequence?.Hover??false,Limit=v.Sequence?.LimitMs??0}:null,
            Pixels=v.Pixels is {} px?new {px.Width,px.Height,px.Selection,Rgba=Convert.ToBase64String(px.Rgba.ToArray()),px.BrushRgba,Gesture=px.Gesture.ToString()}:null,
            Card=v.Card is {} proof ? new {proof.Name,proof.Cost,proof.Rarity,proof.Description,proof.Burnout,proof.Retain,
                proof.Note,proof.Targeted,Subject=proof.Visual?.Card,Theme=proof.Visual?.Layers.GetValueOrDefault(PresentationSlot.CardFrame,proof.Visual.CurrentFrame),Effect=proof.Visual?.Layers.GetValueOrDefault(PresentationSlot.CardMaterial,proof.Visual.CurrentEffect),Width=proof.Art?.Width??0,Height=proof.Art?.Height??0,
                Rgba=proof.Art is {} art?Convert.ToBase64String(art.Rgba.ToArray()):null}:null,
            Layout=v.DetailLayout?.ToString(),v.DetailBackText,v.GridColumns,v.GridMinimum,v.Fraction,
            ChildKeys=v.Children.Select(c=>c.Key).ToArray()};
        return JsonConvert.SerializeObject(new { Items=items });
    }
}
