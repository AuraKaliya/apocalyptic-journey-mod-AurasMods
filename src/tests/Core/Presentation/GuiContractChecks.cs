using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Aura.Foundation.Storage;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Content.Catalog;
using Aura.Core.Presentation.Media;
using Feedback=Aura.Core.Presentation.ControlFeedbackState;
using FeedbackKind=Aura.Core.Presentation.FeedbackKind;
using FeedbackTint=Aura.Core.Presentation.FeedbackTint;
using SettingsLayout=Aura.Core.Presentation.SettingsLayout;

namespace Aura.Content.Tests;

internal static class GuiContractChecks
{
    private static int count;
    private static void Expect(bool ok,string reason)
    {if(!ok)throw new InvalidOperationException(reason);count++;}
    private static T Ok<T>(Result<T> r)=>r.IsSuccess?r.Value:throw new InvalidOperationException(r.Error.Message);
    private static void CheckControlFeedback()
    {
        var media=new Aura.Core.Presentation.MediaActivation();
        Expect(!media.Start(false,()=>true)&&!media.Start(true,null)&&media.Start(true,()=>true)&&!media.Start(true,()=>true),
            "An inactive parent started media, or re-enabling duplicated it.");
        media.Interrupted();
        Expect(!media.Start(true,()=>false)&&media.Start(true,()=>true),"A retired or interrupted media request was not checked.");
        var draft=new Aura.Core.Presentation.DraftInput("A");
        Expect(draft.Changed("B"),"The new preset name was ignored.");
        draft.Accept("B");
        Expect(!draft.Changed("B")&&draft.Changed("A")&&draft.Changed(""),"Restoring the original name left a stale draft.");
        var control=new Feedback{Hovered=true};
        control.Select(false);
        Expect(control.Current(true).Surface==FeedbackTint.Hover&&!control.Current(true).Corners,
            "Pointer entry was not highlighted or acquired navigation corners");
        control.Select(true);
        Expect(control.Current(true).Corners&&!control.Selected,"Keyboard focus changed the committed selection");
        Expect(control.Press(true)&&control.Current(true).Surface==FeedbackTint.Press&&!control.Current(true).Corners
            &&control.Current(false).Surface==FeedbackTint.Disabled
            &&!control.TryActivate(false,0),"Disabled control retained input or press feedback");
        Expect(!control.TryActivate(true,0),"Keyboard submit overtook a held pointer");
        control.Select(true);
        control.Refresh(true,true);
        Expect(control.Selected&&!control.Pressed&&control.Current(true).Selection&&!control.Current(true).Corners&&!control.TryActivate(true,0),
            "Waiting must retain selection and suppress interaction");
        control.Refresh(true,false);
        Expect(control.TryActivate(true,0)&&!control.TryActivate(true,0)&&control.Complete(false)&&!control.Complete(true)
            &&control.Current(true).Surface==FeedbackTint.Failure,"A repeated submit or reply replaced the first result");
        control.ClearResult();
        Expect(control.Current(true).Corners&&control.Selected,"Result feedback lost focus or selection");
        control.Refresh(false,false);
        Expect(!control.TryActivate(true,.04)&&control.TryActivate(true,.12)&&control.Complete(true)
            &&control.Current(true).Surface==FeedbackTint.Success,"Rebinding bypassed the repeat guard or blocked a later action");
        Expect(control.TryActivate(true,.3),"A completed action blocked a new one");
        control.Refresh(true,true);
        Expect(!control.Complete(false),"A late response changed the new binding");
        control.Refresh(true,false);
        Expect(control.TryActivate(true,.5),"Waiting did not release input");
        control.Leave();
        Expect(!control.Complete(true)&&!control.Current(true).Corners&&control.Current(true).Surface==FeedbackTint.Normal&&control.Selected,
            "A hidden control retained transient input or cleared committed selection");
        var input=new Feedback{Kind=FeedbackKind.Input};
        var rest=input.Current(true);
        input.Hovered=true;
        var hover=input.Current(true);
        input.Select(false);
        var edit=input.Current(true);
        Expect(rest.Frame<hover.Frame&&hover.Frame<edit.Frame&&edit.Frame==1&&!edit.Corners&&edit.Surface==FeedbackTint.Plain
            &&!input.Responds(true)&&!input.Press(true)&&!input.TryActivate(true,0),
            "Text editing should brighten the complete frame without button press, tint or sound");
        foreach(var kind in new[]{FeedbackKind.Tab,FeedbackKind.Segment})
        {
            var tab=new Feedback{Kind=kind};
            var frame=tab.Current(true).Frame;
            tab.Hovered=true;
            var over=tab.Current(true);
            tab.Refresh(true,false);
            tab.Hovered=false;tab.Select(true);
            var focused=tab.Current(true);
            tab.Select(false);
            Expect(over.Frame>frame&&over.Surface==FeedbackTint.Plain&&!over.Selection&&!over.Corners&&
                focused.Corners&&focused.Selection&&tab.Current(true).Selection&&!tab.Current(true).Corners,
                "A tab or segment mixed hover, navigation and committed selection");
        }
        foreach(var kind in new[]{FeedbackKind.Checkbox,FeedbackKind.Switch})
        {
            var toggle=new Feedback{Kind=kind,Hovered=true};
            toggle.Refresh(true,false);
            var over=toggle.Current(true);
            Expect(over.Detail==FeedbackTint.Hover&&over.Surface==FeedbackTint.Plain&&!over.Selection&&
                toggle.Press(true)&&toggle.Current(true).Detail==FeedbackTint.Press&&toggle.Selected,
                "A toggle tinted the whole hit area or changed the model before the reply");
            toggle.Pressed=false;
            Expect(toggle.TryActivate(true,1),"Live toggle ignored a click");
            var replacement=new Feedback{Kind=kind};
            replacement.ContinueFrom(toggle);
            Expect(!replacement.Complete(false)&&!replacement.TryActivate(true,1.04)&&!replacement.Selected&&replacement.TryActivate(true,1.12),
                "A revised toggle inherited old input rights or bypassed the repeat guard");
        }
    }
    private static void CheckSettingsLayout()
    {
        Expect(SettingsLayout.SameFieldAction("Toggle/Field@1/2/1","Toggle/Field@1/3/1")&&
            !SettingsLayout.SameFieldAction("Toggle/Field@1/2/1","Toggle/Field@2/2/1")&&
            !SettingsLayout.SameFieldAction("Toggle/Field@1/2","Toggle/Other@2/3")&&
            !SettingsLayout.SameFieldAction("Toggle/Field@1/2","Revert/Field@2/3")&&
            !SettingsLayout.SameFieldAction("Save","Save"),"Focus can only follow the same revised field action.");
        Expect(!SettingsLayout.Stack(270,1)&&SettingsLayout.Stack(419,2)&&!SettingsLayout.Stack(420,2)
            &&SettingsLayout.Stack(500,3)&&!SettingsLayout.Stack(530,3),"Settings rows did not adapt to available width and visible cells");
        Expect(SettingsLayout.Stack(599,3,true)&&!SettingsLayout.Stack(600,3,true)&&!SettingsLayout.Stack(635,3,true),
            "The resource selector must fit the native settings pane and stack below 600 units");
        Expect(SettingsLayout.Stack(479,2,true)&&!SettingsLayout.Stack(480,2,true)&&!SettingsLayout.Stack(300,1,true),
            "A resource selector counted a hidden preview or squeezed the current value");
        // The viewport extends from -50 to 50 and the list can scroll 200 units.
        float Position(float bottom,float top)=>SettingsLayout.Reveal(.5f,300,-50,50,bottom,top);
        Expect(Position(-50,30)==.5f&&Position(-80,80)==.5f,"Visible or oversized controls shifted the list");
        Expect(Position(-75,-45)==.375f&&Position(45,75)==.625f,"Moving focus did not expose the nearest clipped edge");
        Expect(Position(-250,-125)==0&&Position(125,250)==1,"A large navigation step scrolled beyond the list");
        Expect(SettingsLayout.Reveal(.25f,100,-50,50,80,95)==.25f&&SettingsLayout.Reveal(.25f,300,0,0,50,60)==.25f,
            "An unmeasured or non-scrollable viewport changed the saved position");
    }
    private static void CheckEnemyPortraitRead()
    {
        // The packaged Harmony is compiled against Mono mscorlib. Resolve its
        // emit API in the actual test host so the test needs no second IL library.
        const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
        var signals=typeof(Aura.Core.Presentation.Media.NativeMediaSignals);
        var host=signals.GetMethod("EnemyInit",flags)!.Invoke(null,null);
        var harmony=System.Reflection.Assembly.Load("0Harmony").GetType("HarmonyLib.PatchProcessor")!;
        var read=harmony.GetMethods().First(m=>m.Name=="GetOriginalInstructions"&&m.GetParameters().Length==2&&m.GetParameters()[1].IsOut);
        object?[] args={host,null};
        var code=read.Invoke(null,args);
        var isLoad=signals.GetMethod("ReadsPortrait",flags)!;
        Func<object,int> count=body=>((System.Collections.IEnumerable)body).Cast<object>().Count(i=>(bool)isLoad.Invoke(null,new[]{i})!);
        Expect(count(code!)==2,"Enemy portrait load pattern changed in the host");
        var updated=signals.GetMethod("ReusePortraitRead",flags)!.Invoke(null,new[]{code,args[1]});
        Expect(count(updated!)==0,"Enemy portrait reads were not shared");
    }

    private static void CheckOriginalIcons(string root)
    {
        string folder=Path.Combine(root,"Origin","Gallery");
        var package=new Dictionary<string,PublishedFile>();
        PublishedFile Image(string path,byte value,string role="resource")
        {
            var bytes=new[]{value,(byte)42};
            string file=AtomicFileStore.Resolve(folder,path);
            AtomicFileStore.Write(file,bytes);
            return package[path]=new PublishedFile(file,role,bytes.Length,AtomicFileStore.Digest(bytes));
        }
        Image("Buff/Flame.jpg",1);
        var reference=Image("Buff/Flame.png",2);
        var alias=Image("Buff/Alias.png",2);
        Image("Buff/Walk/Run.jpg",1);
        Image("Buff/Jump/Run.jpeg",1);
        Image("Buff/Hidden.png",3,"entry");
        Image("Buff/Idle/Idle_2.png",4);
        Image("Buff/Idle/Idle_10.png",5);
        Image("Buff/Idle/Sub/Idle_1.png",6);
        var catalog=new ContentCatalog(Path.Combine(root,"Origin","Data"),_=>{});
        catalog.AddPackage("Art",new Version(1,0),folder,package);
        const string source="Mods/Gallery/Buff/";
        Expect(catalog.ManagedFolder("gallery")&&!catalog.ManagedFolder("Unmanaged"),
            "Managed package failure must not fall through to the host mod path.");
        int probes=0,failedFrames=0;
        bool TryFrame(byte[] data)
        {
            if(++probes==1)throw new InvalidDataException("Bad frame");
            return data.Length==2;
        }
        Expect(NativeSpriteFrames.ProbeFrames(Path.Combine(folder,"Buff","Idle"),TryFrame,_=>failedFrames++)&&
            failedFrames==1&&probes==2&&!NativeSpriteFrames.ProbeFrames(Path.Combine(folder,"Buff","Jump"),TryFrame,_=>{})&&probes==2,
            "Capture must skip invalid frames, exclude jpeg and stop at the first usable direct frame.");
        var file=catalog.OriginalSprite(source+"Flame");
        Expect(file!=null&&file.Digest==reference.Digest&&file.Read()[0]==2&&
            catalog.OriginalSprite(source+"Flame.jpg")?.Read()[0]==1,
            "An extensionless icon did not follow the host's png-first lookup.");
        Expect(catalog.OriginalSprite(source+"Idle")==null&&catalog.OriginalSprite(source+"Hidden")==null&&
            catalog.OriginalSprite(source+"../Buff/Flame")==null&&catalog.OriginalSprite(source+"Flame",1)==null&&
            catalog.OriginalSprite("Mods/Art/Buff/Flame")==null,
            "An unlisted path, folder, wrong package or oversized file became a single icon.");
        Expect(catalog.OriginalFrames(source+"Idle").Select(f=>f.Name).OrderBy(n=>n.Length)
            .SequenceEqual(new[]{"Idle_2","Idle_10"})&&!catalog.OriginalFrames(source+"Flame").Any(),
            "A frame directory absorbed a nested object or a single image.");
        Expect(catalog.ResourceStore.PackageFrames(new ProviderId("Art"),source+"Walk")&&
            !catalog.ResourceStore.PackageFrames(new ProviderId("Other"),source+"Walk")&&
            !catalog.ResourceStore.PackageFrames(new ProviderId("Art"),source+"Jump")&&
            catalog.OriginalFrames(source+"Walk").Count()==1&&!catalog.OriginalFrames(source+"Jump").Any(),
            "Host frame extensions or package ownership differ across archive and capture.");
        var twin=catalog.OriginalSprite(source+"Alias")!;
        twin.Verify();
        AtomicFileStore.Write(alias.FullPath,new byte[]{2});
        bool rejected=false;
        try{twin.Verify();}catch(InvalidDataException){rejected=true;}
        Expect(rejected&&twin.Digest==file!.Digest&&file.Read()[0]==2,"A warm duplicate bypassed the source file check.");
        AtomicFileStore.Write(reference.FullPath,new byte[]{7,42});
        bool refused=false;
        try{file!.Read();}catch(InvalidDataException){refused=true;}
        Expect(refused,"A pending icon read accepted a same-size replacement under the old identity.");

        // A revision, a changed renderer sprite and a closed scope all retire the same owning check.
        var read=new TaskCompletionSource<byte[]>();
        int revision=1,reads=0,applied=0;
        CancellationToken token=default;
        using(var old=new OriginalIconReview(()=>revision==1,cancel=>{reads++;token=cancel;return read.Task;},_=>applied++))
        {
            Expect(!old.Step()&&!old.Step()&&reads==1,"A pending file started more than one read.");
            revision++;read.SetResult(new byte[]{1});
            Expect(old.Step()&&token.IsCancellationRequested&&applied==0,"A retired renderer consumed a late original.");
        }
        using(var active=new OriginalIconReview(()=>true,_=>Task.FromResult(new byte[]{2}),bytes=>applied+=bytes![0]))
            Expect(!active.Step()&&active.Step()&&active.Step()&&applied==2,
                "An original was published before the decode slice or consumed twice.");
        using(var closed=new OriginalIconReview(()=>true,null,_=>applied++))
        {
            closed.Dispose();closed.Dispose();
            Expect(closed.Step()&&applied==2,"A closed discovery still mutated the view.");
        }
    }
    internal static void Run(string root)
    {
        CheckWorkspace();
        GuiResourceChecks.Run();
        CheckControlFeedback();
        CheckSettingsLayout();
        CheckEnemyPortraitRead();
        CheckOriginalIcons(root);
        var w=new RoundServices("gui-api",1,root,_=>{});
        var t=w.Bind("Terrias","Archive");var a=w.Bind("AuraTools","Training");var local=w.Bind("Terrias","Second");
        try
        {
            var gui=Ok(t.GetService<IGuiApi>());var reader=Ok(a.GetService<IGuiApi>());var same=Ok(local.GetService<IGuiApi>());
            var version=new Version(1,0);
            GuiComponentSpec Card(ComponentVisibility visibility)=>new("Summary",version,visibility,"book.bundle","Assets/Book.prefab","Name","Level");
            var old=Ok(gui.Publish(Card(ComponentVisibility.Module)));
            Expect(Ok(gui.Publish(Card(ComponentVisibility.Module)))==old,"Same declaration did not reuse its handle");
            Expect(!gui.Publish(Card(ComponentVisibility.Public)).IsSuccess,"Conflicting publication replaced the original");
            Expect(!reader.Resolve("Terrias","Summary",version).IsSuccess&&!same.Resolve("Terrias","Summary",version).IsSuccess,"Private component leaked");
            var second=Ok(gui.Update(old,Card(ComponentVisibility.Provider)));
            Expect(!gui.Unregister(old).IsSuccess&&same.Resolve("Terrias","Summary",version).IsSuccess,"Provider scope or revision invalid");
            Expect(!reader.Resolve("Terrias","Summary",version).IsSuccess&&!reader.Unregister(second).IsSuccess,"Wrong owner");
            var published=Ok(gui.Update(second,Card(ComponentVisibility.Public)));
            var template=Ok(reader.Resolve("Terrias","Summary",version));
            Expect(!reader.Resolve("Terrias","Summary",new Version(2,0)).IsSuccess,"Incompatible major");
            Expect(!gui.Publish(new GuiComponentSpec("Malformed",version,ComponentVisibility.Public,"../file.bundle","Assets/Bad.prefab","X")).IsSuccess,"Escaped bundle");
            var views=Ok(a.GetService<IViewApi>());
            var summary=Ok(views.RegisterView(new ViewDefinition("Summary","1",ScopeKind.Runtime,new MountSpec(ViewSurface.Codex,ViewRect.Fill)),_=>{
                var live=reader.Resolve("Terrias","Summary",version);
                return live.IsSuccess?live.Value.Bind("Card","name / 7","name","7"):GuiControls.Label("Card","unavailable");
            }));
            var page=w.Views.Visible(ViewSurface.Codex).Single(v=>v.Id.LocalId=="Summary");
            var first=Ok(w.Views.Mount(page,w.Scopes.Root));
            Expect(first.Root.Template?.Registration==template.Registration,"Summary not bound");
            Ok(gui.Unregister(published));
            Expect(!w.Views.IsCurrent(first)&&Ok(w.Views.Mount(page,w.Scopes.Root)).Root.Text=="unavailable","Removed component did not fall back");
            var fallback=Ok(w.Views.Mount(page,w.Scopes.Root));
            Ok(gui.Publish(new GuiComponentSpec("Other",version,ComponentVisibility.Public,"book.bundle","Assets/Other.prefab","Title")));
            Expect(w.Views.IsCurrent(fallback),"Unrelated component disrupted a live view");
            var restored=Ok(gui.Publish(Card(ComponentVisibility.Public)));
            Expect(!w.Views.IsCurrent(fallback)&&Ok(w.Views.Mount(page,w.Scopes.Root)).Root.Template?.Registration==restored,
                "Reinstalled component did not replace a visible fallback");
            Ok(views.Unregister(summary));
            string? received=null;
            var inventory=Ok(views.RegisterView(new ViewDefinition("Inventory","1",ScopeKind.Runtime,new MountSpec(ViewSurface.Codex,ViewRect.Fill)),
                _=>new ViewComponent("Inventory",ComponentKind.Column,children:new[]{
                    GuiControls.Action("Relic","遗物").OnSheet(new InventoryCell{Key="Relic",W=60,H=60,AllowInspect=true}),
                    GuiControls.Action("Ordinary","普通操作"),
                    GuiControls.Action("Disabled","不可用",false).OnSheet(new InventoryCell{Key="Disabled",W=60,H=60,AllowInspect=true})}),
                (_,action)=>{received=action.Value;return Result<Unit>.Success(Unit.Value);}));
            var sheet=w.Views.Visible(ViewSurface.Codex).Single(v=>v.Id.LocalId=="Inventory");
            var bound=Ok(w.Views.Mount(sheet,w.Scopes.Root));
            Expect(bound.Components["Relic"].Hover==null&&!w.Views.Input(bound,"Ordinary",InventoryCell.InspectAction).IsSuccess&&
                !w.Views.Input(bound,"Disabled",InventoryCell.InspectAction).IsSuccess&&!w.Views.Input(bound,"Relic","Other").IsSuccess,
                "unauthorized detail command");
            Ok(w.Views.Input(bound,"Relic",InventoryCell.InspectAction));
            Expect(received==InventoryCell.InspectAction,"right click did not reach active view");
            Ok(views.Unregister(inventory));
            Expect(!w.Views.Input(bound,"Relic",InventoryCell.InspectAction).IsSuccess,"old inventory still accepted inspection");
            int clicks=0;
            var item=new GuiEntry("Box","保险箱",GuiArea.MapTopBar,ScopeKind.Adventure);
            var handle=Ok(reader.Register(item,_=>{clicks++;return Result<Unit>.Success(Unit.Value);}));
            Expect(w.Views.Gui.Routes(GuiArea.MapTopBar).Count==0,"Map entry outside adventure");
            var journey=w.Scopes.Open(ScopeKind.Adventure,w.Scopes.Root,OwnerRef.System,"a");
            var route=w.Views.Gui.Routes(GuiArea.MapTopBar).Single();
            Ok(w.Views.Gui.Invoke(route));
            var next=Ok(reader.Update(handle,item,_=>Result<Unit>.Success(Unit.Value),_=>false));
            Expect(!w.Views.Gui.Invoke(route).IsSuccess&&clicks==1&&w.Views.Gui.Routes(GuiArea.MapTopBar).Count==0,"Stale or disabled route");
            Ok(reader.Update(next,item,_=>Result<Unit>.Success(Unit.Value)));
            var stale=w.Views.Gui.Routes(GuiArea.MapTopBar).Single();
            bool enabled=false;
            var mapEntry=new GuiMapEntry("TestMap","入口","Terrias/Icon",1,
                _=>new GuiEntryState("查看本局",2,enabled?"":"角色尚未就绪"));
            Func<GuiContext,Result<Unit>> openMap=_=>{clicks++;return Result<Unit>.Success(Unit.Value);};
            var mapHandle=Ok(gui.Register(mapEntry,openMap));
            Expect(Ok(gui.Register(mapEntry,openMap))==mapHandle&&!gui.Register(mapEntry,_=>Result<Unit>.Success(Unit.Value)).IsSuccess,
                "Map registration lost callback identity");
            var mapRoute=w.Views.Gui.Routes(GuiArea.MapTopBar).Single(r=>r.Item.Handle==mapHandle);
            Expect(w.Views.Gui.State(mapRoute).Count==2&&!w.Views.Gui.Invoke(mapRoute).IsSuccess&&clicks==1,"Disabled map entry accepted input");
            enabled=true;Ok(w.Views.Gui.Invoke(mapRoute));Expect(clicks==2,"Live enabled state was not rechecked");
            Expect(!views.RegisterView(new ViewDefinition("InvalidMap","1",ScopeKind.Runtime,new MountSpec(ViewSurface.Overlay,ViewRect.Fill),
                GuiControls.MapTheme,GuiWindowKind.MapWindow),_=>new ViewComponent("Hide",ComponentKind.Hidden),null).IsSuccess,
                "Runtime map window crossed adventure boundaries");
            var quick=Ok(gui.Register(new GuiMapTool("Quick","本局操作",10,"Terrias/Icon"),openMap));
            var mapBox=w.Views.Gui.Routes(GuiArea.FloatingButton).Single(r=>r.Key==GuiMapTool.DefaultToolbar);
            Ok(w.Views.Gui.ToggleButton(mapBox));
            Ok(w.Views.Gui.ToggleTool(w.Views.Gui.Routes(GuiArea.Toolbox).Single(r=>r.Item.Handle==quick)));
            Expect(clicks==3&&w.Views.Gui.Expanded==null,"Map action failed to release its toolbar");
            bool busy=false;int released=0;
            var transient=Ok(gui.Register(new GuiMapTool("Transient","短暂打开",12,"Terrias/Icon","TransientDetail",()=>released++,
                _=>new GuiEntryState(disabledReason:busy?"暂不可用":"")),_=>{busy=true;return Result<Unit>.Success(Unit.Value);}));
            Ok(w.Views.Gui.ToggleButton(mapBox));
            var tempRoute=w.Views.Gui.Routes(GuiArea.Toolbox).Single(r=>r.Item.Handle==transient);
            Expect(!w.Views.Gui.ToggleTool(tempRoute).IsSuccess&&released==1&&w.Views.Gui.Detail==null,"Lost detail did not release its subscriptions exactly once");
            Ok(gui.Unregister(transient));
            Ok(gui.Unregister(mapHandle));
            w.Scopes.Close(journey);
            Expect(!w.Views.Gui.Invoke(mapRoute).IsSuccess&&!w.Views.Gui.ToggleButton(mapBox).IsSuccess,"Retired map controls remained actionable");
            Expect(!w.Views.Gui.Invoke(stale).IsSuccess,"Closed adventure accepted a click");
            var room=w.Scopes.Open(ScopeKind.Lobby,w.Scopes.Root,OwnerRef.System,"room");
            int opened=0,closed=0;
            var bar=new GuiFloatingButtonSpec("Rail","工具栏","toolbox",GuiDockEdge.Left);
            var launch=Ok(gui.Register(bar,_=>Result<Unit>.Success(Unit.Value)));
            var detail=new GuiEntry("Read","记录",20,"damage-statistics","Report",()=>closed++,"Terrias/Rail");
            var read=Ok(reader.Register(detail,_=>{opened++;return Result<Unit>.Success(Unit.Value);}));
            var wide=detail.WithWideDetail();
            Expect(!detail.WideDetail&&wide.WideDetail&&wide.Toolbar==detail.Toolbar&&
                !reader.Register(wide,_=>Result<Unit>.Success(Unit.Value)).IsSuccess,
                "Changing a registered detail size must require an explicit update.");
            Expect(new GuiMapTool("Stats","统计",0,"Terrias/Icon","StatsDetail",()=>{}).WithWideDetail() is GuiMapTool,
                "A wide map detail lost the adventure route.");
            var floating=(IGuiFloatingApi)gui;
            Expect(!((IGuiFloatingApi)reader).SetExpanded(launch,room,true).IsSuccess,"Another provider expanded a foreign launcher");
            Ok(floating.SetExpanded(launch,room,true));Ok(floating.SetExpanded(launch,room,true));
            Expect(opened==0&&w.Views.Gui.Detail==null,"Expanding immediately opened a detail");
            var tool=w.Views.Gui.Routes(GuiArea.Toolbox).Single(r=>r.Item.Handle==read);
            Ok(w.Views.Gui.ToggleTool(tool));Expect(opened==1&&w.Views.Gui.Detail?.Item==tool.Item,"Cross-provider detail missing");
            Ok(reader.Unregister(read));Expect(closed==1&&w.Views.Gui.Detail==null&&!w.Views.Gui.ToggleTool(tool).IsSuccess,"Removed tool still accepts input");
            var otherLauncher=Ok(gui.Register(new GuiFloatingButtonSpec("Second","其他工具","toolbox"),_=>Result<Unit>.Success(Unit.Value)));
            Ok(reader.Register(new GuiEntry("Other","其他",1,"toolbox","OtherView",()=>{},"Terrias/Second"),_=>Result<Unit>.Success(Unit.Value)));
            var reentrant=Ok(reader.Register(new GuiEntry("Switch","切换",1,"toolbox","Report",()=>Ok(gui.Unregister(otherLauncher)),"Terrias/Rail"),_=>Result<Unit>.Success(Unit.Value)));
            Ok(w.Views.Gui.ToggleTool(w.Views.Gui.Routes(GuiArea.Toolbox).Single(r=>r.Item.Handle==reentrant)));
            Expect(!floating.SetExpanded(otherLauncher,room,true).IsSuccess&&w.Views.Gui.Expanded==null,"Closing a detail resurrected an unregistered launcher");
            Ok(reader.Unregister(reentrant));
            GuiRegistration? renewed=null;
            var renew=Ok(reader.Register(new GuiEntry("Read","记录",20,"toolbox","Report",()=>renewed=Ok(reader.Register(detail,_=>Result<Unit>.Success(Unit.Value))),"Terrias/Rail"),_=>Result<Unit>.Success(Unit.Value)));
            Ok(floating.SetExpanded(launch,room,true));
            Ok(w.Views.Gui.ToggleTool(w.Views.Gui.Routes(GuiArea.Toolbox).Single(r=>r.Item.Handle==renew)));
            Ok(reader.Unregister(renew));
            Expect(renewed!=null&&w.Views.Gui.Routes(GuiArea.Toolbox).Any(r=>r.Item.Handle==renewed),"Unregister discarded the replacement installed by a closing provider");
            w.Scopes.Close(room);
            Expect(!floating.SetExpanded(launch,room,true).IsSuccess&&w.Views.Gui.Expanded==null,"Closed room retained a toolbar");
            var settings=Ok(t.GetService<ISettingsApi>());
            var field=Ok(settings.RegisterSetting(new SettingSpec("Intro","开场",SettingValueKind.Boolean,"true")));
            const string address="Terrias/Example",relative="Resources/Voice.wav";
            var folder=Path.Combine(root,"Standalone");
            var bytes=AtomicFileStore.Utf8("voice");
            string path=Path.Combine(folder,relative),sha=AtomicFileStore.Digest(bytes);
            AtomicFileStore.Write(path,bytes);
            w.Content.AddPackage("Terrias",new Version(1,0,0),folder,
                new Dictionary<string,PublishedFile>{{relative,new PublishedFile(path,"resource",bytes.Length,sha)}});
            var publishedAudio=Ok(t.GetService<IResourceApi>());
            Ok(publishedAudio.RegisterResource(new ResourceDescriptor("Example",ResourceKind.Audio,new Version(1,0,0),
                relative,sha,ResourceSyncPolicy.SyncFromHost).WithDisplayName("序幕").WithUsage(ResourceUse.Voice,"Example")));
            Ok(publishedAudio.RegisterResource(new ResourceDescriptor("OtherVoice",ResourceKind.Audio,new Version(1,0,0),
                relative,sha,ResourceSyncPolicy.SyncFromHost).WithDisplayName("旁白").WithUsage(ResourceUse.Voice,"Other")));
            Ok(publishedAudio.RegisterResource(new ResourceDescriptor("Background",ResourceKind.Audio,new Version(1,0,0),
                relative,sha,ResourceSyncPolicy.SyncFromHost).WithDisplayName("配乐").WithUsage(ResourceUse.BattleMusic)));
            string voice=Ok(settings.RegisterSetting(new SettingSpec("Voice","试听示例",SettingValueKind.Resource,
                Newtonsoft.Json.JsonConvert.SerializeObject(address),resourceKinds:new[]{ResourceKind.Audio},resourceTarget:new ResourceTarget(ResourceUse.Voice,"Example"))));
            var home=w.Views.Navigation!;
            Expect(!home.Available&&!home.Settings().IsSuccess&&w.Views.Visible(ViewSurface.SettingsPage).Count()==0,
                "A content provider must not create a fallback settings tab.");
            Expect(Ok(settings.GetEffectiveSetting(voice,w.Scopes.Root)).EffectiveJson!.Contains(address)&&
                Ok(settings.GetEffectiveSetting(field,w.Scopes.Root)).EffectiveJson=="true","Standalone content defaults must remain available.");
            var portal=new GuiEntry("Settings","设置",GuiArea.SettingsHome,_=>{},settingsView:"TestHome")
                .WithLocalizedTitle(new GuiText("妙妙工具","妙妙工具","AuraTools","AuraTools"));
            var hidden=Ok(reader.Register(portal,_=>Result<Unit>.Success(Unit.Value),_=>false));
            Expect(!home.Available,"An unavailable manager must not own the settings tab.");
            Ok(reader.Update(hidden,portal,_=>Result<Unit>.Success(Unit.Value)));
            Expect(home.Available&&home.Title=="设置","The active manager owns the tab.");
            Expect(home.TitleIn("zh-CN")=="妙妙工具"&&home.TitleIn("en")=="AuraTools","Settings tab must follow the active locale");
            a.Close();
            Expect(!home.Available&&!w.Views.Gui.Has(GuiArea.MapTopBar,"AuraTools")&&w.Views.Gui.Routes(GuiArea.MapTopBar).Count==0,"Unload did not remove the manager");
            Console.WriteLine("R3 GUI contracts passed: "+count);
        }
        finally{t.Close();local.Close();a.Close();w.Close();}
    }
    private static void CheckWorkspace()
    {
        var cells=new[]{GuiControls.Label("Party","成员"),GuiControls.Label("Average","每回合伤害")};
        var header=GuiControls.TableRow("Columns",cells);
        cells[0]=GuiControls.Label("Replaced","其他");
        var action=GuiControls.Choice("Player","爱丽丝",true);
        var row=GuiControls.TableRow("Member",action,GuiControls.Progress("Damage","35%",.35));
        var body=GuiControls.List("Results",new[]{row});
        var footer=GuiControls.Action("Back","返回");
        var panel=GuiControls.Workspace("History",header,body,footer);
        Expect(panel.Kind==ComponentKind.Column&&panel.Children.SequenceEqual(new[]{header,body,footer})&&
            panel.Children[1].Kind==ComponentKind.Scroll,"The scrolling region displaced the fixed actions.");
        Expect(header.Children[0].Key=="Party"&&row.Children.Count==header.Children.Count&&row.Children[0]==action&&
            row.Children[0].Selected&&row.Children[1].Fraction==.35,"Table cells lost identity, selection or values.");
        bool refused=false;
        try{GuiControls.TableRow("Empty");}catch(ArgumentException){refused=true;}
        Expect(refused,"An empty table row cannot reserve columns.");
        var portrait=new SelectionArtwork(ContentKind.Career,"Career_1");
        var option=new ChoiceOption("OptionA","魔女",portrait,current:true);
        var illustrated=action.WithArtwork(portrait).WithAction(GuiActionRole.Choice,true);
        Expect(action.Artwork==null&&illustrated.Artwork==option.Artwork&&illustrated.Selected&&option.Current&&
            option.Id=="OptionA"&&illustrated.Key==action.Key,"Artwork replaced an action or changed a submitted choice.");
        refused=false;
        try{new SelectionArtwork(ContentKind.Text,"Description");}catch(ArgumentException){refused=true;}
        Expect(refused,"Selection accepted a non-visual content type.");
    }
}
