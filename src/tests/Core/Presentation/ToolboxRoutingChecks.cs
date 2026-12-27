using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Content.Tests;

internal static class ToolboxRoutingChecks
{
    private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);

    internal static void Run(string root)
    {
        var world=new RoundServices("toolbox-routing",1,root,_=>{});
        var a=world.Bind("Terrias","Alpha");var b=world.Bind("Terrias","Beta");
        var failures=new List<string>();
        void Check(bool ok,string label)
        {
            Console.WriteLine((ok?"PASS":"FAIL")+" Toolbox "+label);
            if(!ok)failures.Add(label);
        }
        try
        {
            var gui=Ok(a.GetService<IGuiApi>());var catalog=world.Views.Gui;
            var va=Ok(a.GetService<IViewApi>());var vb=Ok(b.GetService<IViewApi>());
            var choices=Ok(a.GetService<IChoiceApi>());
            var map=world.Scopes.Open(ScopeKind.Adventure,world.Scopes.Root,OwnerRef.System,"adventure");
            Result<Unit> Done()=>Result<Unit>.Success(Unit.Value);
            foreach(string id in new[]{"QuestionDetail","MapReport"})
                Ok(va.RegisterView(new ViewDefinition(id,"1",ScopeKind.Adventure,new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),
                    _=>GuiControls.Label("Page",id)));
            var button=Ok(gui.Register(new GuiFloatingButtonSpec("MapButton","地图","Book",host:ViewSurface.Map,
                lifetime:ScopeKind.Adventure),_=>Done()));
            Ok(gui.Register(new GuiMapTool("MapOnly","地图操作",1,"Book",toolbar:"Terrias/MapButton"),_=>Done()));
            ScopeRef prompt=default;int actions=0;
            var promptTool=Ok(gui.Register(new GuiMapTool("Question","选择",1,"Book","QuestionDetail",()=>
                prompt=Ok(choices.Request(new ChoiceRequest("required",map,"选择",new[]{new ChoiceOption("ok","确认")}),_=>Done()))),_=>Done()));
            var next=Ok(gui.Register(new GuiMapTool("Next","执行",2,"Book"),_=>{actions++;return Done();}));
            void Expand()
            {
                if(catalog.Expanded==null)Ok(catalog.ToggleButton(catalog.Routes(GuiArea.FloatingButton).Single(r=>r.Key==GuiEntry.DefaultToolbar)));
            }
            Result<Unit> Select(GuiRegistration item)=>catalog.ToggleTool(catalog.Routes(GuiArea.Toolbox).Single(r=>r.Item.Handle==item));
            Expand();Ok(Select(promptTool));
            var result=Select(next);
            Check(choices.HasPendingInput&&!result.IsSuccess&&actions==0&&catalog.Detail==null,"required choice during leave blocks the next action");
            Ok(choices.Confirm(prompt,"ok"));Expand();Ok(Select(next));
            Check(actions==1,"map action executes once after confirmation");

            bool visible=true;
            catalog.ToolbarInteractive=(_,__)=>visible;
            var hide=Ok(gui.Register(new GuiMapTool("LeaveMap","地图阅读",3,"Book","MapReport",()=>visible=false).WithBrowsing(),_=>Done()));
            Expand();Ok(Select(hide));
            Check(!Select(next).IsSuccess&&actions==1&&!visible,"native source lost in leave blocks the next action");
            Check(!((IGuiFloatingApi)gui).SetExpanded(button,map,true).IsSuccess&&catalog.Expanded?.Key==GuiEntry.DefaultToolbar,
                "a covered launcher cannot replace the current toolbar");
            visible=true;
            var lost=Ok(gui.Register(new GuiMapTool("LoseFocus","短暂显示",4,"Book","MapReport",()=>visible=true),
                _=>{visible=false;return Done();}));
            Check(!Select(lost).IsSuccess&&visible&&catalog.Detail==null,"a provider losing its host during open releases the detail");
            Ok(Select(hide));
            var browse=Ok(gui.Register(new GuiMapTool("Browse","浏览",1,"Book","MapReport",()=>{},toolbar:"Terrias/MapButton").WithBrowsing(),_=>Done()));
            catalog.ToolbarInteractive=(_,tool)=>tool==null||tool.Browsing;
            Ok(gui.Unregister(browse));
            Check(!((IGuiFloatingApi)gui).SetExpanded(button,map,true).IsSuccess&&catalog.Detail?.Item.Handle==hide&&visible,
                "withdrawing the last browsing tool cannot replace an existing reader");
            catalog.ToolbarInteractive=null;
            catalog.CollapseFloating();

            int closes=0,opens=0,alpha=0,beta=0;
            ViewDefinition Sheet(string version)=>new("Report",version,ScopeKind.Runtime,new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill));
            var second=Ok(vb.RegisterView(Sheet("1"),_=>GuiControls.Action("Read","乙"),(_,__)=>{beta++;return Done();}));
            Ok(va.RegisterView(Sheet("1"),_=>GuiControls.Action("Read","甲"),(_,__)=>{alpha++;return Done();}));
            var reader=Ok(gui.Register(new GuiAdventureReader("Stats","统计",1,"Book","Report",()=>closes++),_=>{opens++;return Done();}));
            var battle=world.Scopes.Open(ScopeKind.Battle,map,OwnerRef.System,"fight");
            Expand();Ok(Select(reader));
            var report=world.Views.Visible(ViewSurface.FloatingDetail).Single(v=>v.Id.LocalId=="Report");
            var first=Ok(world.Views.Mount(report,battle));Ok(world.Views.Input(first,"Read"));
            var offPage=((IGuiFloatingApi)gui).SetExpanded(button,map,true);
            Check(!offPage.IsSuccess&&catalog.Expanded?.Host==ViewSurface.BattleHud&&closes==0&&
                world.Views.IsCurrent(first),"off-page launcher leaves the active battle reader intact");
            if(offPage.IsSuccess){catalog.CollapseFloating();Expand();Ok(Select(reader));first=Ok(world.Views.Mount(report,battle));}
            int before=closes;
            second=Ok(vb.UpdateView(second,Sheet("2"),_=>GuiControls.Action("Read","乙"),(_,__)=>{beta++;return Done();}));
            var wrong=world.Views.Mount(report,battle);
            Check(!world.Views.Input(first,"Read").IsSuccess&&!wrong.IsSuccess&&catalog.Detail==null&&closes==before+1,
                "binding takeover revokes the detail and stale input exactly once");
            int prior=opens;
            Check(!Select(reader).IsSuccess&&opens==prior&&beta==0,"foreign active binding cannot receive another tool");
            catalog.CloseFloatingDetail();
            Ok(vb.Unregister(second));Expand();Ok(Select(reader));
            var restored=Ok(world.Views.Mount(report,battle));Ok(world.Views.Input(restored,"Read"));
            Check(alpha==2&&beta==0,"withdrawing the new binding restores the original owner only on reopen");
            var replacement=Ok(va.UpdateView(report.Handle,Sheet("3"),_=>GuiControls.Action("Read","新"),
                (_,__)=>{alpha++;return Done();}));
            var updated=Ok(world.Views.Mount(report,battle));
            Check(!world.Views.Input(restored,"Read").IsSuccess&&world.Views.Input(updated,"Read").IsSuccess&&
                alpha==3&&beta==0&&catalog.Detail?.Item.Handle==reader,"same owner update retires only stale controls");
            before=closes;
            replacement=Ok(va.UpdateView(replacement,new ViewDefinition("Report","4",ScopeKind.Lobby,
                new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),_=>GuiControls.Label("Other","大厅")));
            Check(closes==before+1&&catalog.Detail==null&&!world.Views.Input(updated,"Read").IsSuccess&&
                !Select(reader).IsSuccess,"a lifetime change revokes the old reader and prevents a wrong-scope reopen");
            replacement=Ok(va.UpdateView(replacement,Sheet("5"),_=>GuiControls.Action("Read","新"),(_,__)=>Done()));
            Ok(Select(reader));updated=Ok(world.Views.Mount(report,battle));
            before=closes;prior=opens;Ok(va.Unregister(replacement));
            Check(closes==before+1&&catalog.Detail==null&&!world.Views.Input(updated,"Read").IsSuccess&&!Select(reader).IsSuccess&&opens==prior&&
                !catalog.Offers(catalog.Expanded!,catalog.Routes(GuiArea.Toolbox).Single(r=>r.Item.Handle==reader)),
                "last binding removal closes the detail exactly once");
            world.Scopes.Close(battle);catalog.CollapseFloating();
            Ok(((IGuiFloatingApi)gui).SetExpanded(button,map,true));
            Check(catalog.Expanded?.Item.Handle==button,"map launcher works on return");
            if(failures.Count>0)throw new InvalidOperationException(string.Join(", ",failures));
        }
        finally{a.Close();b.Close();world.Close();}
    }
}
