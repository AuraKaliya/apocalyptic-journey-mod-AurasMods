using System;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;

namespace Aura.Stage03.Tests;

internal static class GuiContractChecks
{
    private static int count;
    private static void Expect(bool ok,string reason)
    {if(!ok)throw new InvalidOperationException(reason);count++;}
    private static T Ok<T>(Result<T> r)=>r.IsSuccess?r.Value:throw new InvalidOperationException(r.Error.Message);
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
    internal static void Run(string root)
    {
        CheckEnemyPortraitRead();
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
            var home=w.Views.Navigation!;
            Expect(home.Available&&home.Title=="Terrias","Standalone content settings unavailable");
            Ok(home.Settings());
            var homeView=w.Views.Visible(ViewSurface.SettingsPage).Single(v=>v.Id.LocalId=="NativeSettings");
            var model=Ok(w.Views.Mount(homeView,w.Scopes.Root));
            Ok(w.Views.Input(model,"Setting/"+field));
            Expect(Ok(settings.GetEffectiveSetting(field,w.Scopes.Root)).EffectiveJson=="false","Standalone override missing");
            var portal=new GuiEntry("Settings","设置",GuiArea.SettingsHome)
                .WithLocalizedTitle(new GuiText("妙妙工具","妙妙工具","AuraTools","AuraTools"));
            var hidden=Ok(reader.Register(portal,_=>Result<Unit>.Success(Unit.Value),_=>false));
            Expect(Ok(w.Views.Mount(homeView,w.Scopes.Root)).Components.ContainsKey("Setting/"+field),"Hidden provider suppressed settings");
            Ok(reader.Update(hidden,portal,_=>Result<Unit>.Success(Unit.Value)));
            Expect(home.Title=="AuraTools","Dual-provider settings were not unified");
            Expect(home.TitleIn("zh-CN")=="妙妙工具"&&home.TitleIn("en")=="AuraTools","Settings tab must follow the active locale");
            a.Close();
            Expect(home.Title=="Terrias"&&!w.Views.Gui.Has(GuiArea.MapTopBar,"AuraTools")&&w.Views.Gui.Routes(GuiArea.MapTopBar).Count==0,"Unload did not restore standalone settings");
            Console.WriteLine("R3 GUI contracts passed: "+count);
        }
        finally{t.Close();local.Close();a.Close();w.Close();}
    }
}
