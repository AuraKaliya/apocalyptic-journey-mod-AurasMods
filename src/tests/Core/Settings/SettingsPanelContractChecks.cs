using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.Records;

namespace Aura.Content.Tests
{
    internal static class SettingsPanelContractChecks
    {
        private static T Ok<T>(Result<T> result) => result.IsSuccess ? result.Value : throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);
        private static void Require(bool ok,string reason) { if(!ok)throw new InvalidOperationException(reason); }

        private static void SampleBattle(RecordBook book,string battle,string ally,string nickname,bool journal)
        {
            var owner=book.Header.Perspective;
            var run=book.Header.Adventure;
            string stamp=book.Header.UpdatedUtc;
            var party=new[]{owner,ally};
            void Observe(RecordObservationKind kind,string fight,string op,string step,object? entry=null)
            {
                book.PutObservation(RecordJson.Decode<RecordObservation>(RecordJson.Encode(new{
                    Id=RecordJson.Key(owner,fight,op,step,kind.ToString()),AdventureId=run,Player=owner,ObservedUtc=stamp,
                    Kind=kind,BattleId=fight,OperationId=op,StepId=step,AfterSequence=1,Target=ally,Detail=nickname,Journey=entry})));
            }
            for(int i=0;i<=2;i++)
            {
                var fact=RecordJson.Decode<RecordFact>(RecordJson.Encode(new{Sequence=i+1,RecordedUtc=stamp,AdventureId=run,BattleId=battle,
                    Kind=i==0?RecordEventKind.BattleOpened:RecordEventKind.RoundOpened,Party=party,
                    OperationId="step-"+i,StepId="open",RoundId=i==0?null:i.ToString(),HostRoundRevision=i}));
                book.Put(new ArchivedFact{Fact=fact,Audience=party});
            }
            if(!journal)return;
            Observe(RecordObservationKind.BattleMember,battle,"seat","observed");
            for(int i=0;i<7;i++)
                Observe(RecordObservationKind.AdventureJournal,"","shop-"+i,"delivered",
                    new{Session="session",Order=i+1,Event="ShopSettlement",Title="购买附魔",
                        TimeUtc=stamp,Choice="目标 private-card-"+i+"　实付 37",SettlementAmount=37,WalletBefore=100,WalletAfter=63});
        }

        private static RecordBook? Relay(RoundServices world,ScopeRef? run=null,ScopeRef? battle=null,bool personal=false)
        {
            var service=world.Records;
            void Set(string name,object? value)=>service.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(service,value);
            var book=run.HasValue?new RecordBook(new ArchiveHeader{Adventure=run.Value.InstanceId,Perspective=world.Scopes.LocalPlayer.Id,UpdatedUtc=RecordJson.Stamp()}):null;
            if(personal)SampleBattle(book!,battle!.Value.InstanceId,"ally","",false);
            else book?.BeginRelay();
            Set("active",book);Set("adventure",run);Set("battle",battle);Set("battleId",battle?.InstanceId??"");
            Set("relayActive",book!=null&&!personal);Set("captureEnabled",personal);
            return book;
        }
        private static void CheckToolbox(RoundServices world,string root,ICoreSession settingsSession)
        {
            var catalog=world.Views.Gui;
            var scopes=world.Scopes;
            var archive=new RecordStore(root,world.Log);
            for(int i=0;i<6;i++)
            {
                var book=archive.Open(new ArchiveHeader
                {
                    Adventure="toolbox-history-"+i,Name="历史冒险 "+i,Role="角色"+i,Perspective=scopes.LocalPlayer.Id,
                    UpdatedUtc=new DateTime(2026,12,1+i,12,0,0,DateTimeKind.Utc).ToString("o")
                },true);
                SampleBattle(book,"battle-"+i,"account-"+i,i<3?"昵称"+i:"",true);
            }
            archive.Close();
            var lobby=scopes.Open(ScopeKind.Lobby,scopes.Root,OwnerRef.System,"setup-room");
            var session=catalog.Toolbox!.Session;
            session.Dock=(false,.68f);
            var launcher=catalog.Routes(GuiArea.FloatingButton).Single();
            var readers=catalog.Routes(GuiArea.Toolbox).Where(t=>t.Entry is GuiAdventureReader).ToArray();
            Require(launcher.Key==GuiEntry.DefaultToolbar&&readers.Length==2&&
                readers.Select(t=>t.Entry.DetailView).Distinct().Count()==1&&
                !catalog.Routes(GuiArea.Toolbox).Any(t=>t.Entry.Id=="OrdinaryStart"),"Expected one toolbox and two shared readers.");
            var view=world.Views.Visible(ViewSurface.FloatingDetail).Single(v=>v.Id.LocalId==readers[0].Entry.DetailView);
            ViewHost.Instance Reader(ScopeRef scope)=>Ok(world.Views.Mount(view,scope));
            var problems=new System.Collections.Generic.List<string>();
            void Check(bool ok,string label)
            {
                Console.WriteLine((ok?"PASS":"FAIL")+" Toolbox "+label);
                if(!ok)problems.Add(label);
            }
            ViewHost.Instance Press(ScopeRef scope,string key)
            {
                Ok(world.Views.Input(Reader(scope),key));return Reader(scope);
            }
            void CheckHistory()
            {
                Ok(catalog.ToggleButton(launcher));Ok(catalog.ToggleTool(readers.Single(t=>t.Entry.Id=="Dpt")));
                var labels=Reader(lobby).Root.Scene!.Parts.Select(p=>p.Text).Where(t=>t.StartsWith("角色",StringComparison.Ordinal)).ToArray();
                Require(labels.Length==5,"Missing five recorded roles.");
                for(int i=0;i<labels.Length;i++)
                {
                    int index=int.Parse(labels[i].Substring(2));
                    var sheet=Press(lobby,"Run"+i);
                    string expected=index<3?"昵称"+index:"队友 1";
                    Check(sheet.Root.Scene!.Parts.Any(p=>p.Text==expected),"record "+index+" uses its own observed name or first alias");
                    var member=Press(lobby,"Member.account-"+index);
                    Check(member.Root.Scene!.Parts.Any(p=>p.Text==expected),"member details retain participant of record "+index);
                    Press(lobby,"Back");Press(lobby,"Back");
                }
                Ok(catalog.ToggleTool(readers.Single(t=>t.Entry.Id=="Journey")));
                Press(lobby,"Run0");var page=Press(lobby,"Next");
                var item=Press(lobby,page.Components.Keys.First(k=>k.StartsWith("Eventsession.",StringComparison.Ordinal)));
                Check(item.Root.Scene!.Parts.Any(p=>p.Text.Contains("实付 37")&&p.Text.Contains("附魔"))&&
                    !item.Root.Scene.Parts.Any(p=>p.Text.Contains("private-card-")),"scene receipt keeps actual payment without a card identity");
                Press(lobby,"Back");Press(lobby,"Details");
                var full=Press(lobby,"Tab.1");
                Check(full.Components.Values.Any(p=>p.Text.Contains("实付 37")&&p.Text.Contains("附魔"))&&
                    !full.Components.Values.Any(p=>p.Text.Contains("private-card-")),"full timeline preserves payment without internal card IDs");
                Check(Press(lobby,"Summary").Root.Scene!.Parts.Any(p=>p.Text=="第 2 页"),"full timeline returns to summary page two");
                catalog.CollapseFloating();
            }
            void CheckStage(ScopeRef scope,ViewSurface host)
            {
                var active=catalog.Routes(GuiArea.FloatingButton).Single();
                var entries=catalog.Routes(GuiArea.Toolbox).ToArray();
                Require(active.Item==launcher.Item&&active.Host==host&&active.Context.Scope.Equals(scope)&&
                    active.Stage!.Session==session&&session.Dock==(false,.68f)&&entries.All(e=>e.Context.Scope.Equals(scope)),
                    "Changing the native page replaced the toolbox, moved it, or granted another scope.");
                Require(entries.Any(t=>t.Entry.Id=="RoomSync")==(scope.Kind==ScopeKind.Lobby),"Room management escaped preparation.");
                foreach(var tool in readers.Concat(entries.Where(t=>t.Entry.Id=="RoomSync")))
                {
                    var route=entries.Single(t=>t.Item==tool.Item);
                    Ok(catalog.ToggleButton(active));Ok(catalog.ToggleTool(route));
                    var selected=world.Views.Visible(ViewSurface.FloatingDetail).Single(v=>v.Id.LocalId==tool.Entry.DetailView);
                    Require(world.Views.Targets(selected).Single().Equals(scope),"Detail resolved another scope.");
                    var window=Ok(world.Views.Mount(selected,scope));
                    Require(window.Root.Scene!=null&&window.Root.Scene.Width<=600&&window.Components.ContainsKey("Close"),
                        tool.Entry.Id+" is not a small window.");
                    if(tool.Entry.Id=="RoomSync")Require(!window.Components.ContainsKey("Manage")&&
                        window.Root.Scene!.Parts.Any(p=>p.Text.Contains("本机")),"Solo lobby implied agreement.");
                    else if(scope.Kind==ScopeKind.Lobby)
                    {
                        Require(window.Root.Scene!.Parts.Any(p=>p.Text==(tool.Entry.Id=="Dpt"?"历史 DPT":"历史冒险历程")),"Preparation did not open history.");
                        Ok(world.Views.Input(window,"Next"));window=Reader(scope);
                        Ok(world.Views.Input(window,"Run0"));window=Reader(scope);
                        Ok(world.Views.Input(window,"Details"));window=Reader(scope);
                        Require(window.Components.ContainsKey("Summary"),"Full record did not offer a summary.");
                        Ok(world.Views.Input(window,"Back"));window=Reader(scope);
                        Require(window.Root.Scene!.Parts.Any(p=>p.Text=="第 2 页"),"Returning from a record lost the list page.");
                        Ok(world.Views.Input(window,"Previous"));window=Reader(scope);
                        Ok(world.Views.Input(window,"Run0"));window=Reader(scope);
                        Require(window.Root.Scene!=null&&window.Components.ContainsKey("Details"),"The next record skipped the summary.");
                    }
                    else
                    {
                        Require(window.Components.ContainsKey("History")&&window.Components.ContainsKey("StartTemp")==
                            (scope.Kind==ScopeKind.Battle&&tool.Entry.Id=="Dpt"),"Missing-record view changed scope or started capture.");
                        if(scope.Kind==ScopeKind.Adventure)
                        {
                            world.Views.MapInteractive=null;
                            Require(!world.Views.Input(window,"History").IsSuccess,"Missing native map context accepted input.");
                            world.Views.MapInteractive=instance=>instance.Context.Scope.Equals(scope);
                        }
                        Ok(world.Views.Input(window,"History"));window=Reader(scope);
                        Require(window.Components.ContainsKey("Back")&&!window.Components.ContainsKey("StartTemp"),"No manual history/back transition.");
                        var busy=catalog.InputBusy;
                        catalog.InputBusy=()=>true;
                        Require(catalog.HasValidDetail()&&!catalog.CanSubmitDetail()&&!world.Views.Input(window,"Back").IsSuccess,
                            "A forced selection either revoked the reader or allowed a click behind the prompt.");
                        catalog.InputBusy=busy;
                        Require(catalog.CanSubmitDetail()&&Reader(scope)==window,"Selection consumed the previous reader.");
                        Ok(world.Views.Input(window,"Back"));window=Reader(scope);
                        Require(window.Components.ContainsKey("History"),"Did not return to current run.");
                    }
                    Ok(world.Views.Input(window,"Close"));catalog.CollapseFloating();
                    Require(!world.Views.Input(window,"Close").IsSuccess,"A released scene accepted a stale click.");
                }
            }
            CheckHistory();CheckStage(lobby,ViewSurface.Lobby);
            Ok(world.Views.Navigation!.Settings());
            var directory=(IGuiSettingsDirectory)((IGuiSource)Ok(settingsSession.GetService<IViewApi>())).Gui;
            foreach(var (route,initial) in new[]{("RoomComparison","Packages"),("LobbyStatus","ToLobby"),("ModSync","ToSwitches")})
            {
                var tool=directory.SettingsTools().Single(x=>x.Key=="Core/"+route);
                Ok(directory.OpenTool(tool));
                var window=world.Views.Visible(ViewSurface.SettingsDetail).Single(v=>v.Id.LocalId==route);
                ViewHost.Instance CurrentRoom()=>Ok(world.Views.Mount(window,lobby));
                Require(CurrentRoom().Components[initial].Selected,"Wrong initial section for "+route);
                foreach(string section in new[]{"Resources","ToSwitches","ToLobby","Packages"})
                {
                    Ok(world.Views.Input(CurrentRoom(),section));
                    Require(CurrentRoom().Components[section].Selected&&directory.CurrentTool=="Core/"+route,
                        "Switching sections changed the owning settings route.");
                }
                if(route=="RoomComparison")CardStudioChecks.Capture(CurrentRoom().Root,"RoomWorkspace");
                Ok(world.Views.Input(CurrentRoom(),"Close"));
                Require(directory.CurrentTool==null,"Closing room checks kept a stale owner.");
            }
            world.Views.Navigation.HideSettings();
            Ok(catalog.ToggleButton(launcher));Ok(catalog.ToggleTool(readers[0]));
            var old=Reader(lobby);
            void Resume(ScopeRef scope)
            {
                var host=catalog.Routes(GuiArea.FloatingButton).Single();
                Require(catalog.Expanded?.Stage==host.Stage&&catalog.Detail==null&&!world.Views.Input(old,"Close").IsSuccess,
                    "An old binding survived a stage change.");
                catalog.ResumeReader(host,catalog.Routes(GuiArea.Toolbox).ToArray());
                Require(catalog.Detail?.Item==readers[0].Item&&catalog.CanMountDetail(view,scope),"A shared reader did not follow the toolbox.");
                old=Reader(scope);
            }
            var map=scopes.Open(ScopeKind.Adventure,scopes.Root,OwnerRef.System,"reader-run");
            Resume(map);catalog.CollapseFloating();CheckStage(map,ViewSurface.Map);
            var mapBox=catalog.Routes(GuiArea.FloatingButton).Single();
            var mapReader=catalog.Routes(GuiArea.Toolbox).Single(t=>t.Item==readers[0].Item);
            Ok(catalog.ToggleButton(mapBox));Ok(catalog.ToggleTool(mapReader));old=Reader(map);
            var battle=scopes.Open(ScopeKind.Battle,map,OwnerRef.System,"reader-fight");
            Resume(battle);catalog.CollapseFloating();CheckStage(battle,ViewSurface.BattleHud);
            var personal=Relay(world,map,battle,true)!;
            Ok(catalog.ToggleButton(catalog.Routes(GuiArea.FloatingButton).Single()));
            Ok(catalog.ToggleTool(catalog.Routes(GuiArea.Toolbox).Single(t=>t.Entry.Id=="Dpt")));
            // Guest receives the party first. Only the last page makes the local roster observable.
            void Poll()
            {
                const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
                var service=world.Records;
                var watchers=(System.Collections.IEnumerable)service.GetType().GetField("activity",fields)!.GetValue(service)!;
                foreach(var watch in watchers)watch.GetType().GetField("Next",fields)!.SetValue(watch,0L);
                service.GetType().GetMethod("PollActivity",fields)!.Invoke(service,null);
            }
            Poll();
            var beforeRoster=Reader(battle);
            Require(beforeRoster.Root.Scene!.Parts.Any(p=>p.Text=="队友 1"),"Missing initial guest alias.");
            string owner=scopes.LocalPlayer.Id;
            personal.PutObservation(RecordJson.Decode<RecordObservation>(RecordJson.Encode(new{
                Id=RecordJson.Key(owner,battle.InstanceId,"roster","ally",RecordObservationKind.BattleMember.ToString()),
                Player=owner,AdventureId=map.InstanceId,BattleId=battle.InstanceId,ObservedUtc=RecordJson.Stamp(),
                Kind=RecordObservationKind.BattleMember,OperationId="roster",StepId="ally",AfterSequence=personal.Head,
                Target="ally",Detail="迟到的昵称"})));
            Poll();
            Check(Reader(battle).Root.Scene!.Parts.Any(p=>p.Text=="迟到的昵称")&&!world.Views.IsCurrent(beforeRoster),
                "late local roster replaces the guest alias without another damage event");
            Press(battle,"Round");var earlier=Press(battle,"Earlier");
            Require(earlier.Root.Scene!.Parts.Any(p=>p.Text=="第 1 回合   /   2"),"No first round to return to.");
            Press(battle,"History");Press(battle,"Run0");Press(battle,"Back");
            Check(Press(battle,"Back").Root.Scene!.Parts.Any(p=>p.Text=="第 1 回合   /   2"),"return from history restores the selected round");
            catalog.CollapseFloating();
            Relay(world,map,battle);
            Ok(catalog.ToggleButton(catalog.Routes(GuiArea.FloatingButton).Single()));
            Ok(catalog.ToggleTool(catalog.Routes(GuiArea.Toolbox).Single(t=>t.Entry.Id=="Dpt")));
            Ok(world.Views.Input(Reader(battle),"StartTemp"));
            var temporary=Reader(battle);
            Require(temporary.Components.ContainsKey("Fight")&&temporary.Components.ContainsKey("Round")&&
                !temporary.Components.ContainsKey("Run")&&temporary.Components.ContainsKey("StopTemp"),
                "Temporary DPT offered totals from the whole adventure.");
            Ok(world.Views.Input(temporary,"Round"));Ok(world.Views.Input(Reader(battle),"StopTemp"));
            Require(Reader(battle).Components.ContainsKey("StartTemp"),"Temporary capture did not stop from the round tab.");
            catalog.CollapseFloating();Relay(world);
            Require(!catalog.ToggleButton(launcher).IsSuccess,"Old lobby launcher crossed into battle.");
            scopes.Close(battle);
            Require(!catalog.ToggleButton(mapBox).IsSuccess,"A stale control revived on return to the same map.");
            CheckStage(map,ViewSurface.Map);
            scopes.Close(map);
            Require(catalog.Toolbox==null&&!catalog.Routes(GuiArea.FloatingButton).Any(),"An ended run survived on the lobby connection.");
            scopes.Close(lobby);
            var load=scopes.Open(ScopeKind.Adventure,scopes.Root,OwnerRef.System,"reader-load");
            Require(catalog.Toolbox!.Session!=session&&!catalog.Toolbox.Session.Dock.HasValue&&
                catalog.Routes(GuiArea.FloatingButton).Single().Context.Scope.Equals(load),"Mid-run attachment inherited a previous session.");
            scopes.Close(load);world.Views.MapInteractive=null;
            Require(problems.Count==0,string.Join(", ",problems));
        }

        private static void CheckSimulationBoard(Assembly tools,ScopeRef battle,OwnerRef player)
        {
            var type=tools.GetType("AuraTools.Presentation.SimulationBoard",true)!;
            var board=Activator.CreateInstance(type,true)!;
            var draw=type.GetMethod("Draw",BindingFlags.Instance|BindingFlags.NonPublic)!;
            // The content suite intentionally does not have friend access to the sealed simulation observations.
            static T Create<T>(params object?[] args)=>(T)Activator.CreateInstance(typeof(T),BindingFlags.Instance|BindingFlags.NonPublic,null,args,null)!;
            var hand=new[]{Create<VisibleHandCard>("a","strike","打击",1,1,true,SimulationTarget.Selected,null,null),
                Create<VisibleHandCard>("b","strike","打击",1,0,true,SimulationTarget.Selected,null,null),
                Create<VisibleHandCard>("c","guard","防御",3,3,false,SimulationTarget.Self,"魔能不足",null)};
            var units=new[]{Create<VisibleUnit>("first","天眷者",VisibleSide.Enemy,7,20,2,true,null,null),
                Create<VisibleUnit>("last","天眷者",VisibleSide.Enemy,17,20,0,true,null,null)};
            var state=Create<BattleSnapshot>(battle,player,new Revision(1),"actor",true,1,4,2,hand,units,new object());
            var options=new[]{Create<SimulationAction>("a","first",1,board),Create<SimulationAction>("b","first",1,board),
                Create<SimulationAction>("b","last",1,board)};
            var commands=new Dictionary<string,Action>();
            SimulationAction? chosen=null;
            bool queued=false;
            ViewComponent[] Draw()
            {
                commands.Clear();
                return ((IEnumerable<ViewComponent>)draw.Invoke(board,new object[]{state,options,
                    (Action<string,Action>)commands.Add,(Action<SimulationAction,string>)((play,_)=>chosen=play),
                    0,(Func<IEnumerable<ViewComponent>>)(()=>{queued=true;return Array.Empty<ViewComponent>();})})!).ToArray();
            }
            Draw();
            Require(!commands.ContainsKey("Calculate")&&!commands.ContainsKey("Hand/2")&&!queued,"Unselected, unavailable or collapsed actions were active.");
            commands["Hand/1"]();Draw();
            Require(!commands.ContainsKey("Calculate")&&commands.ContainsKey("Target/1"),"Multiple legal targets did not require a choice.");
            commands["Target/1"]();var content=Draw();
            CardStudioChecks.Capture(GuiControls.Detail("BoardFixture",GuiDetailLayout.Editor,GuiControls.Heading("Heading","战斗试算"),
                GuiControls.DetailSplit("Fixture",GuiControls.List("Left",new[]{GuiControls.Section("Units","场上单位"),
                    GuiControls.Label("UnitA","天眷者   ·   生命 7 / 20   ·   护盾 2"),GuiControls.Label("UnitB","天眷者   ·   生命 17 / 20   ·   护盾 0")}),
                    GuiControls.List("Right",content))),"SimulationHand");
            var decision=content.Single(v=>v.Key=="NextAction").Children.First().Text;
            Require(decision.Contains("手牌 2")&&decision.Contains("实扣 0")&&decision.Contains("目标 2"),"Submission did not disambiguate the same-name card and target.");
            commands["Calculate"]();Require(chosen==options[2],"Same-name cards or targets resolved by display name.");
            commands["Hand/0"]();Draw();commands["Calculate"]();Require(chosen==options[0],"Changing cards reused an unrelated target.");
            commands["Assumptions"]();Draw();Require(queued,"Assumptions were unreachable.");
            type.GetMethod("Reset",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(board,null);Draw();
            Require(!commands.ContainsKey("Calculate"),"A new session inherited a submit action.");
        }

        private static void PickerChecks()
        {
            var built=0;
            ViewComponent[] Contents(){built++;return new[]{GuiControls.Label("Deep","Test")};}
            var folded=GuiControls.Fold("Options","参数",false,Contents);
            Require(built==0&&folded.Key=="Options"&&GuiControls.Fold("Options","参数",true,Contents).Children.Count==2&&built==1,"Fold must defer hidden bindings.");
            var checks=new[]{GuiControls.CheckBox("A","晨曦",true),GuiControls.CheckBox("B","月光",false)};
            var list=GuiControls.MultiSelect("Set","月光",checks);
            Require(list.Children[1].Text.Contains("1 / 2")&&list.Children[2].Children.Single().Key=="B"&&checks[0].Selected,"Filter changed an offscreen checkbox.");
            var menu=new GuiPicker();
            ViewComponent Commands()=>menu.Menu("Actions","管理",()=>new[]{GuiControls.Danger("Delete","删除",false)});
            Commands();Require(menu.Handle("Actions"),"Menu did not open.");menu.BeginFrame();
            var destructive=Commands().Children.Last().Children.Single();
            Require(!destructive.Enabled&&destructive.ActionRole==GuiActionRole.Danger,"Menu lost a command restriction.");
            var picker=new GuiPicker();
            int reads=0;
            ViewComponent Draw(bool enabled=true)
            {
                picker.BeginFrame();
                return picker.Field("Mode","第 1 项",()=>{reads++;return Enumerable.Range(1,60)
                    .Select(i=>GuiControls.Choice("Choice/"+i,"第 "+i+" 项",i==1));},enabled);
            }
            Require(Draw().Children.Count==1&&reads==0&&picker.Handle("Mode"),"Collapsed menus must not enumerate their library.");
            var row=Draw();
            Require(row.Children.Count==2&&row.Children[1].Children.Count==26&&picker.Handle("Picker/Mode/Next/0"),"Selector page overflow.");
            var next=Draw().Children[1].Children;
            Require(next[0].Kind==ComponentKind.Search&&next.Any(c=>c.Key=="Choice/25")&&next.Last().Key=="Picker/Mode/Next/1",
                "A new option batch retained focus on the last navigation row.");
            Require(picker.Handle("Picker/Mode/Query","第 ６０ 项")&&Draw().Children[1].Children.Last().Key=="Choice/60","Full-width option query.");
            Require(picker.Handle("Picker/Mode/Query","none")&&Draw().Children[1].Children.Last().Key=="Picker/Mode/Empty","Empty menu retained an option.");
            Require(Draw(false).Children.Count==1&&picker.Trigger==null,"A disabled menu kept its open session.");
            Draw();Require(picker.Handle("Mode"),"Selector did not reopen.");
            Draw();Require(picker.EndFrame()=="Mode","Valid selector was lost.");
            picker.BeginFrame();
            Require(picker.EndFrame()==null&&Draw().Children.Count==1,"A removed trigger stole Esc or reopened after returning.");
            Require(GuiDirectory.Filter(new[]{"大日","日照","日"},"日",s=>s).SequenceEqual(new[]{"日","日照","大日"}),"Result ordering.");
        }

        internal static void Run(string root)
        {
            PickerChecks();
            var world=new RoundServices("production-settings-panel",1,root,_=>{});
            var ui=world.Bind("AuraTools","Runtime");
            var provider=world.Bind("Scopes","Settings");
            var runtime=world.Scopes.Root;
            var live=Ok(provider.GetService<ISettingsApi>());
            foreach(var kind in new[]{ScopeKind.Runtime,ScopeKind.Adventure,ScopeKind.Battle})
                Ok(live.RegisterSetting(new SettingSpec(kind.ToString(),kind.ToString(),SettingValueKind.Integer,"0",
                    writer:SettingWriter.Host,requiredScope:kind)));
            Ok(live.RegisterSetting(new SettingSpec("Mode","选择类型",SettingValueKind.Text,"\"a\"",choices:new[]{"a","b","c"})));
            Ok(live.RegisterSetting(new SettingSpec("Tone","色调",SettingValueKind.Text,"\"暖色\"",choices:new[]{"暖色","冷色"})));
            var type = AppDomain.CurrentDomain.GetAssemblies().Single(a=>a.GetName().Name=="AuraTools.Runtime")
                .GetType("AuraTools.AuraToolsModule",true)!;
            var module = (ICoreModule)Activator.CreateInstance(type)!;
            try
            {
                Ok(module.Activate(ui));
                AdventurePanelChecks.Run(module,world.Scopes.LocalPlayer);
                CheckToolbox(world,root,ui);
                var journey=world.Scopes.Open(ScopeKind.Adventure,runtime,OwnerRef.System,"the-adventure");
                var fight=world.Scopes.Open(ScopeKind.Battle,journey,OwnerRef.System,"the-battle");
                CheckSimulationBoard(type.Assembly,fight,world.Scopes.LocalPlayer);
                ViewHost.Instance At(ViewSurface surface,string name) => Ok(world.Views.Mount(world.Views.Visible(surface).Single(v=>v.Id.LocalId==name),runtime));
                ViewHost.Instance Current()=>At(ViewSurface.SettingsPage,"SettingsPanel");
                string Editor(ViewHost.Instance page,string id)=>page.Components.Keys.Single(k=>k.StartsWith("Edit/Scopes/"+id+"@",StringComparison.Ordinal));
                void Scope(string kind)
                {
                    Ok(world.Views.Input(Current(),"ShowScopes"));
                    var choices=Current().Components["Picker/ShowScopes/List"].Children;
                    Require(!world.Views.Input(Current(),"Category/system").IsSuccess,"Open scope selector let a click through to another category.");
                    Require(choices.Count(c=>c.Selected)==1&&choices.All(c=>c.ActionRole==GuiActionRole.Category)&&Current().Components["Header"].Children.Count==2,"Scope popup changed header layout or lost selection.");
                    Ok(world.Views.Input(Current(),"Scope/"+kind));
                }
                void Category(string id)
                {
                    Ok(world.Views.Input(Current(),"Category/"+id));
                    if(id=="extensions"||id=="records")
                        foreach(var k in Current().Components.Keys.Where(k=>k.StartsWith("Fold/"+id+"/",StringComparison.Ordinal)).ToArray())
                            if(!Current().Components[k].Selected)Ok(world.Views.Input(Current(),k));
                }
                Require(!world.Views.Visible(ViewSurface.Menu).Any(v=>v.Id.Provider.Value=="AuraTools"),"Unexpected main-menu launcher.");
                Ok(world.Views.Navigation!.Settings());
                Require(Current().Components["PageTitle"].Text=="全部","The fifth tab did not open its default directory.");
                var cards=Current().Components;
                var expected=new[]{"gameplay/advisor","gameplay/knowledge","gameplay/start","gameplay/random","gameplay/cards","gameplay/refresh","gameplay/meal","gameplay/vault",
                    "media/skin","media/visual","media/scenery","media/music","media/sfx","media/scenes","media/tactics","media/emoji","media/voice","media/rolecg","media/cardcg",
                    "records/data","records/dpt","records/history","records/replays","records/export",
                    "online/sync","online/lobby","online/version","system/logs","system/presets","system/health"};
                var missing=expected.Where(key=>!cards.ContainsKey("Module/"+key)).ToArray();
                Require(missing.Length==0&&cards.Keys.Count(k=>k.StartsWith("Module/",StringComparison.Ordinal)&&
                    !k.StartsWith("Module/extensions/",StringComparison.Ordinal))==expected.Length,"Unexpected fixed tool cards: "+string.Join(",",missing));
                Require(!cards.Keys.Any(k=>k.Contains("AuraTools/Layout.")),"Raw scene layout appeared on the settings page.");
                Require(expected.All(k=>cards["Module/"+k].Resource=="tool.card"&&
                    cards["Module/"+k].Children.First()==cards["Header/"+k]&&
                    cards["ModuleTitle/"+k+"/Title"].Text.Length>0&&
                    (cards["Actions/"+k].Children[0].Resource=="tool.launch"?cards["Actions/"+k].Children[0]:
                        cards[cards.ContainsKey("Fold/"+k)?"Fold/"+k:"ModuleTitle/"+k+"/Title"]).Hover?.Rows.Count>0&&
                    cards["Actions/"+k].Children.Count==3&&cards["Emblem/"+k].Kind==ComponentKind.Image),
                    "A feature was rendered as a loose row or lost an action slot, explanation or icon.");
                var icons=expected.Select(k=>cards["Emblem/"+k].Resource).ToArray();
                var categories=cards.Values.Where(n=>n.Key.StartsWith("Category/",StringComparison.Ordinal))
                    .Select(n=>n.Resource.Substring("settings.category/".Length));
                Require(icons.Distinct(StringComparer.Ordinal).Count()==expected.Length&&!icons.Intersect(categories,StringComparer.Ordinal).Any(),
                    "The module list repeated a category icon in place of the tool icon.");
                Require(cards["ModuleTitle/gameplay/random/Title"].Hover!.Rows.SelectMany(r=>r).Any(text=>text.Contains("？"))&&
                    expected.Where(k=>cards.ContainsKey("ModuleTitle/"+k+"/Hint")).All(k=>
                        k is "gameplay/refresh" or "gameplay/meal" or "records/data" or "system/logs" or "media/scenery"||
                        !cards["Actions/"+k].Children.First().Enabled&&cards["ModuleTitle/"+k+"/Hint"].Text.Length>0)&&cards["ModuleTitle/media/scenery/Hint"].Text.Contains("场地背景")&&
                    cards["ModuleTitle/gameplay/refresh/Hint"].Text.Contains("已设为"),"A static description took space or a disabled feature appeared active.");
                Require(cards["ModuleTitle/gameplay/meal/Hint"].Text.Contains("64")&&cards["ModuleTitle/gameplay/refresh/Hint"].Text.Contains("1 次")&&
                    cards["ModuleTitle/records/data/Hint"].Text.Contains("详细"),"module summaries lost the live configuration");
                Require(cards["Actions/gameplay/cards"].Children.Count(node=>node.Kind==ComponentKind.Button)==1&&
                    cards["Actions/gameplay/cards"].Children[0].Key=="Open/tool:AuraTools/Workshop"&&
                    cards["Actions/gameplay/cards"].Children[0].Resource=="tool.launch"&&
                    !cards.ContainsKey("Fold/gameplay/cards")&&!cards.ContainsKey("Open/page:materials")&&
                    !cards.ContainsKey("Open/tool:AuraTools/PublishedWorks"),"Card creation must have a single workshop entrance.");
                Require(cards["Actions/gameplay/start"].Children[1].ActionRole==GuiActionRole.Switch&&
                    cards["Actions/gameplay/start"].Children[0].Key=="Open/tool:AuraTools/OrdinaryStart"&&
                    cards["Actions/gameplay/start"].Children[0].Resource=="tool.gear"&&
                    cards["Actions/gameplay/random"].Children[1].ActionRole==GuiActionRole.Switch&&
                    cards["Actions/gameplay/random"].Children[0].Kind==ComponentKind.Hidden&&
                    !cards.ContainsKey("Fold/gameplay/start")&&!cards.ContainsKey("Fold/gameplay/random")&&!cards.ContainsKey("Fold/gameplay/vault"),
                    "Single-switch and configurable tools lost their separate main actions.");
                Require(cards.ContainsKey("Open/tool:Core/ModSync")&&cards.ContainsKey("Open/tool:AuraTools/PixelEmoji")&&
                    cards.ContainsKey("Open/tool:AuraTools/OrdinaryStart")&&cards.Keys.Count(k=>k.StartsWith("Category/",StringComparison.Ordinal))==7,
                    "Settings omitted a disabled module entry, an on-demand sync action or a category.");
                var tacticsApi=Ok(ui.GetService<ITacticalApi>());
                const string projectionKey="Open/tool:AuraTools/ProjectionStrategy";
                Category("extensions");
                Require(!Current().Components.ContainsKey(projectionKey)&&!tacticsApi.ProjectionAvailable,"Phantom projection without Terrias.");
                var terrias=world.Bind("Terrias","Runtime");
                var collections=Ok(terrias.GetService<ICompanionCollectionApi>());
                var source=Ok(collections.RegisterCollection(new CompanionCollectionDefinition("Spirits",32,6)));
                var knowledge=Ok(terrias.GetService<ITacticalKnowledgeApi>());
                Ok(knowledge.RegisterProjection(source));
                foreach(string id in new[]{"Rules","Wiki"})
                    Ok(((IKnowledgePublisher)knowledge).RegisterLibrary(new KnowledgeLibrary
                    {
                        Id=id,Title=id=="Rules"?"魔女战斗手册":"魔女百科",Author="Terrias",Version="1.0.1",
                        Summary=id=="Rules"?"职业资源、卡牌与状态的结算条件。":"查阅职业协作和技能使用的补充说明。",
                        Entries=new(){new KnowledgeArticle{Id="Study",Title="结算",Chapter="角色",Body="依次结算。"}}
                    }));
                Require(tacticsApi.ProjectionAvailable&&Current().Components.ContainsKey(projectionKey),"Missing projection extension.");
                CardStudioChecks.Capture(Current().Root,"TacticalExtensions");
                Ok(world.Views.Input(Current(),projectionKey));
                ViewHost.Instance Seat()=>At(ViewSurface.Overlay,"ProjectionStrategy");
                void PressSeat(string key)=>Ok(world.Views.Input(Seat(),key));
                Require(Seat().Components.ContainsKey("Projection")&&!Seat().Components.ContainsKey("Advisor")&&
                    !Seat().Components.ContainsKey("TabAdvice")&&!Seat().Components.Values.Any(x=>x.Text.Contains("顾问")),"Projection opened advisor settings.");
                PressSeat("Projection");PressSeat("SelectStyle");PressSeat("StyleOption1");
                PressSeat("ApplyTactics");
                CardStudioChecks.Capture(Seat().Root,"TacticalProjection");
                PressSeat("SelectStyle");PressSeat("StyleOption0");PressSeat("TabPlans");
                CardStudioChecks.Capture(Seat().Root,"TacticalPlans");
                PressSeat("Rule0");CardStudioChecks.Capture(Seat().Root,"TacticalRule");
                PressSeat("SelectC");PressSeat("COption1");PressSeat("PlusC");PressSeat("SelectC");PressSeat("COption3");PressSeat("TacticBack");
                Require(Seat().Components.ContainsKey("MinusC_1"),"Switching an automation rule silently removed a clause.");
                PressSeat("TabModels");PressSeat("ToggleLimits");
                Require(Seat().Components.ContainsKey("InputAutoSeconds")&&!Seat().Components.ContainsKey("InputManual"),"Shared model quotas.");
                PressSeat("TacticBack");PressSeat("ConfirmTactic");
                var beforeAdvice=Ok(tacticsApi.LoadProjection());
                Require(beforeAdvice.Projection&&beforeAdvice.AutoPlan==1&&!Ok(tacticsApi.Load()).Advisor&&Ok(tacticsApi.Load()).AdvicePlan==0,
                    "Applying projection preferences changed advisor settings.");
                Category("gameplay");
                Require(!Current().Components.ContainsKey(projectionKey),"Projection leaked into gameplay.");
                Ok(world.Views.Input(Current(),"Open/tool:AuraTools/TacticalAdvisor"));
                ViewHost.Instance Tactics()=>At(ViewSurface.Overlay,"TacticalAdvisor");
                void PressTactic(string key)
                {
                    var window=Tactics();
                    Require(window.Components.TryGetValue(key,out var control)&&control.Enabled,"Inactive "+key+" · "+
                        string.Join(" | ",window.Components.Values.Reverse().Select(c=>c.Text).Take(6)));
                    Ok(world.Views.Input(window,key));
                }
                Require(Tactics().Components.ContainsKey("Advisor")&&!Tactics().Components.ContainsKey("Projection")&&
                    !Tactics().Components.ContainsKey("Rule0")&&!Tactics().Components.ContainsKey("InputPlan")&&
                    !Tactics().Components.Values.Any(x=>x.Text.Contains("投影")),"Advisor home mixed setup with other jobs.");
                CardStudioChecks.Capture(Tactics().Root,"TacticalHome");
                long originalRevision=Ok(tacticsApi.Load()).Revision;
                PressTactic("ApplyTactics");
                Require(Ok(tacticsApi.Load()).Revision==originalRevision,"Opening the advisor and applying without edits reset the active revision.");
                Require(!Tactics().Components.ContainsKey("TabPlans")&&!Tactics().Components.ContainsKey("SelectGuide")&&
                    !Tactics().Components.ContainsKey("Chatter2")&&Tactics().Components["Chatter0"].Text=="被动回复"&&
                    Tactics().Components["Chatter1"].Text=="主动回复","Advisor exposed obsolete settings.");
                PressTactic("Chatter0");PressTactic("SelectStyle");
                CardStudioChecks.Capture(Tactics().Root,"TacticalStyleOpen");
                Require(Tactics().Components["Field/SelectStyle"].Children.Last().Resource=="detail.dropdown"&&
                    Tactics().Components["Field/SelectStyle"].Children.First().Key=="SelectStyle","Popup was added as a form row.");
                PressTactic("StyleOption2");
                PressTactic("TabModels");
                Require(!Tactics().Components.ContainsKey("InputLimit")&&Tactics().Components.ContainsKey("Guidance1"),"Advanced controls open by default or wrong model timing.");
                PressTactic("ToggleLimits");
                Require(!Tactics().Components.ContainsKey("SelectMode")&&!Tactics().Components.ContainsKey("InputAutoSeconds")&&
                    Tactics().Components.ContainsKey("TestConnection")&&Tactics().Components["InputTokens"].Text=="65536"&&
                    Tactics().Components["InputContext"].Text=="196608"&&Tactics().Components["InputLimit"].Text=="131072"&&
                    Tactics().Components["InputTools"].Text=="16","Expected a direct form with explicit large budgets.");
                CardStudioChecks.Capture(Tactics().Root,"TacticalModels");
                PressTactic("SelectProvider");
                Require(Enumerable.Range(0,5).All(n=>Tactics().Components.ContainsKey("ProviderOption"+n))&&
                    Tactics().Components.ContainsKey("InputEndpoint")&&!Tactics().Components["TestConnection"].Enabled&&
                    Tactics().Components.Values.Any(n=>n.Text.Contains("可能计费")),"Provider selection obscured an active paid test.");
                CardStudioChecks.Capture(Tactics().Root,"TacticalServices");
                PressTactic("ProviderOption2");
                Require(Tactics().Components["InputEndpoint"].Text.Contains("googleapis.com")&&
                    Tactics().Components["InputCredential"].Text=="GEMINI_API_KEY","Provider template did not set the expected environment name.");
                Ok(world.Views.Input(Tactics(),"InputEndpoint","http://127.0.0.1:7431/v1"));
                Require(Tactics().Components["InputCredential"].Text=="","Credentials carried over to a different endpoint.");
                Ok(world.Views.Input(Tactics(),"InputProfile","  不调用模型  "));
                Ok(world.Views.Input(Tactics(),"InputModel","local"));
                Ok(world.Views.Input(Tactics(),"InputSeconds","abc"));PressTactic("ApplyTactics");
                Require(Tactics().Components.Values.Any(n=>n.Text.Contains("请输入有效整数")),"Bad timing was silently ignored.");
                Ok(world.Views.Input(Tactics(),"InputSeconds","35"));
                PressTactic("SelectAdviceBinding");
                Require(Tactics().Components["AdviceBindingOption0"].Text=="不调用模型"&&
                    Tactics().Components["AdviceBindingOption1"].Text=="模型 · 不调用模型","A provider could impersonate the local option.");
                PressTactic("AdviceBindingOption1");PressTactic("TabKnowledge");
                const string notes="先保留一次防御。\n队友需要治疗时，先看看我能提供什么帮助。";
                Ok(world.Views.Input(Tactics(),"InputNotes",notes));PressTactic("Library2");
                PressTactic("ManageKnowledge");
                PressTactic("NewBook");CardStudioChecks.Capture(Tactics().Root,"TacticalWorkshop");
                PressTactic("EditArticle0");
                Ok(world.Views.Input(Tactics(),"InputEntryTitle","联机时保留防御"));
                Ok(world.Views.Input(Tactics(),"InputArticle","留意队友的状态。\n优先考虑全队护盾。"));
                CardStudioChecks.Capture(Tactics().Root,"TacticalEntry");
                PressTactic("FinishArticle");PressTactic("SaveBook");PressTactic("EditBook0");
                PressTactic("ShareBook");PressTactic("ConfirmTactic");
                Require(Ok(((IKnowledgeWorkshop)tacticsApi).ExchangeFiles(true)).Length==1,"Workshop export not found.");
                PressTactic("FinishBooks");
                Require(Tactics().Components["Library3"].Text.Contains("战斗笔记")&&Tactics().Components["InputNotes"].Text==notes,
                    "Returning from the workshop discarded a draft.");
                PressTactic("Library3");
                Require(!Tactics().Components.ContainsKey("PromptPreview"),"A collapsed prompt should not be generated.");
                PressTactic("TogglePrompt");
                Require(Tactics().Components["InputNotes"].Resource=="detail.multiline"&&Tactics().Components["PromptPreview"].Text.Contains(notes)&&
                    !Tactics().Components["PromptPreview"].Text.Contains("其他模组")&&Tactics().Components["PromptPreview"].Text.Contains("团队支援"),
                    "Prompt preview did not track the selected sources, style or multiline draft.");
                PressTactic("ApplyTactics");
                var changedAdvisor=Ok(tacticsApi.Load());
                Require(changedAdvisor.Models[0].Seconds==35&&changedAdvisor.AdviceModel==0&&changedAdvisor.AdvicePlan==2&&
                    changedAdvisor.Notes==notes&&changedAdvisor.Chatter==TacticalChatter.Passive&&
                    changedAdvisor.Libraries.Count==2&&changedAdvisor.Libraries.All(c=>c.Enabled),"Settings did not survive apply.");
                PressTactic("Library2");
                Require(Tactics().Components["Library0"].Hover!=null&&!Tactics().Components["Library2"].Selected&&Tactics().Components["Library3"].Selected,"Card hover or independent selection missing.");
                CardStudioChecks.Capture(Tactics().Root,"TacticalKnowledge");
                PressTactic("Library2");
                PressTactic("TabModels");PressTactic("SelectService");PressTactic("ServiceOption1");PressTactic("ApplyTactics");
                Require(Ok(tacticsApi.Load()).Models.Count==2&&Ok(tacticsApi.Load()).Models[1].Provider==TacticalProvider.DeepSeek,
                    "Explicitly adding the default service did not save the template.");
                Ok(world.Views.Input(Tactics(),"InputLimit","abc"));PressTactic("RemoveModel");PressTactic("ConfirmTactic");
                Require(Tactics().Components["InputLimit"].Text=="131072","Removing a service retained its invalid input in another service.");
                PressTactic("RemoveModel");PressTactic("ConfirmTactic");PressTactic("ApplyTactics");
                PressTactic("TabHome");PressTactic("SelectStyle");PressTactic("StyleOption0");PressTactic("Chatter1");
                PressTactic("ApplyTactics");PressTactic("TacticBack");
                Require(Tactics().Root.Kind==ComponentKind.Hidden&&Ok(tacticsApi.Load()).Models.Count==0,"Returning from parameters left a model bound.");
                Ok(world.Views.Input(Current(),"Open/tool:AuraTools/KnowledgeWorkshop"));
                Require(Tactics().Components.ContainsKey("BooksMine")&&!Tactics().Components.ContainsKey("TabKnowledge"),"Workshop must open independently.");
                PressTactic("EditBook0");
                PressTactic("EditArticle0");
                Ok(world.Views.Input(Tactics(),"InputArticle","刚刚删除的私人内容不应再次导出。"));
                Require(!Tactics().Components["ShareArticle"].Enabled,"Unsaved edits left export enabled.");
                PressTactic("FinishArticle");PressTactic("TacticBack");PressTactic("ConfirmTactic");
                PressTactic("BooksBrowse");
                Require(Tactics().Components.ContainsKey("SelectChapter")&&Tactics().Components.ContainsKey("ReadBook11")&&
                    Tactics().Components["ReadBook0"].Resource=="detail.selection/Catalog","Catalog lacks filters or compact results.");
                CardStudioChecks.Capture(Tactics().Root,"TacticalCatalog");
                Ok(world.Views.Input(Tactics(),"GoBookPage","3"));
                Require(Tactics().Components["GoBookPage"].Text=="3","Typed knowledge page jump failed.");
                Ok(world.Views.Input(Tactics(),"GoBookPage","1"));
                PressTactic("BooksNext");PressTactic("SelectChapter");PressTactic("TacticBack");
                Require(Tactics().Components["BooksPrev"].Enabled,"Closing a filter lost the page.");
                Ok(world.Views.Input(Tactics(),"BookSearch","不存在的手册条目xzzz"));
                PressTactic("ResetSearch");PressTactic("SelectSource");
                PressTactic(Tactics().Components.Values.Single(x=>x.Key.StartsWith("SourceOption",StringComparison.Ordinal)&&x.Text.Contains("魔女战斗手册")).Key);
                PressTactic("StudyVolume");
                Require(Tactics().Components["InputBookTitle"].Text.Contains("魔女战斗手册")&&Tactics().Components.ContainsKey("EditArticle0"),"Module-wide draft not populated.");
                CardStudioChecks.Capture(Tactics().Root,"TacticalStudy");
                PressTactic("TacticBack");PressTactic("ConfirmTactic");
                PressTactic("SelectSource");
                PressTactic(Tactics().Components.Values.Single(x=>x.Key.StartsWith("SourceOption",StringComparison.Ordinal)&&x.Text.StartsWith("游戏本体")).Key);
                PressTactic("StudyVolume");
                Ok(world.Views.Input(Tactics(),"FindArticle","血刃术"));
                Require(Tactics().Components["EditArticle0"].Text.StartsWith("血刃术"),"Draft lookup missed exact title.");
                PressTactic("TacticBack");PressTactic("ConfirmTactic");PressTactic("BooksBrowse");
                Ok(world.Views.Input(Tactics(),"BookSearch","血刃术"));
                Require(Tactics().Components["ReadBook0"].Text.StartsWith("血刃术"),"Search buried exact title.");
                CardStudioChecks.Capture(Tactics().Root,"TacticalSearch");
                PressTactic("ReadBook0");PressTactic("StudyArticle");PressTactic("SaveBook");
                Require(Tactics().Components.ContainsKey("EditBook1"),"Missing studied article.");
                PressTactic("EditBook1");PressTactic("RemoveBook");PressTactic("ConfirmTactic");
                Require(!Tactics().Components.ContainsKey("EditBook1"),"Removed book still visible.");
                PressTactic("FinishBooks");
                world.Simulation.AttachNative(new StudioBattleExample{TacticalCards=true});
                Ok(world.Views.Input(Current(),"Open/tool:AuraTools/TacticalAdvisor"));
                PressTactic("Advisor");
                Require(Tactics().Components.ContainsKey("EnableTrace")&&Tactics().Components.ContainsKey("OpenTraces")&&
                    !Tactics().Components.ContainsKey("PilotScope0"),"Personal controls missing or active by default.");
                PressTactic("EnablePilot");PressTactic("EnableTrace");PressTactic("TraceMode1");
                Require(Tactics().Components.ContainsKey("TracePrivacy")&&Tactics().Components.ContainsKey("PilotEndTurn"),"No content warning or turn gate.");
                CardStudioChecks.Capture(Tactics().Root,"TacticalDaily");
                PressTactic("EnableTrace");
                PressTactic("ApplyTactics");
                PressTactic("TacticBack");
                ViewHost.Instance AdviceHud()=>Ok(world.Views.Mount(world.Views.Visible(ViewSurface.BattleHud).Single(v=>v.Id.LocalId=="TacticalHint"),fight));
                Require(AdviceHud().Components.ContainsKey("Consult"),"Enabled tactical hint was hidden.");
                Ok(world.Views.Input(AdviceHud(),"Consult"));
                void Chat(string key,string? value=null)=>Ok(world.Views.Input(AdviceHud(),key,value));
                Aura.Core.Api.GUI.ConversationSheet Talk()=>AdviceHud().Root.Conversation??throw new InvalidOperationException("Missing conversation.");
                Require(Talk().Open&&Tactics().Root.Kind==ComponentKind.Hidden,"A private consultation opened a modal window.");
                Require(Talk().Title=="战术顾问"&&Talk().Lines.Count==1&&!Talk().Lines[0].Own&&
                    !Talk().Lines[0].Text.Contains("想讨论")&&Talk().Lines[0].Text.Length>0,"The launcher no longer opens directly on the battle hint.");
                var demo=Ok(tacticsApi.Load());
                demo.Models.Add(new TacticalModel{Name="示例模型",Endpoint="http://127.0.0.1:1",Model="local"});
                demo.AdviceModel=0;Ok(tacticsApi.Apply(demo));
                Chat("Consult");Chat("Consult");
                Require(Talk().Status.Contains("本地速览")&&Talk().Actions[0].Key=="Plan"&&Talk().Actions[1].Text=="为什么"&&
                    Talk().Actions.All(x=>x.Key!="AskAdvice")&&
                    !Ok(tacticsApi.Inspect(fight)).Pending,"Binding a service misattributed or sent the opening hint.");
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalBoundHint");
                void WaitForTurnPlan()=>Require(System.Threading.SpinWait.SpinUntil(()=>
                {
                    world.Tactics.Tick();
                    return Ok(tacticsApi.Inspect(fight)).Route.Length>=2;
                },3000),"The local turn plan never advanced beyond a single card.");
                WaitForTurnPlan();
                Chat("Plan");
                Require(Talk().Title=="回合计划"&&Talk().Lines.Any(l=>l.ObjectKey!=""&&l.Text.Contains("防御"))&&
                    Talk().Actions.Any(l=>l.Key=="Compare"),"A plan lost its live card or comparison.");
                Require(Talk().Actions.Count==5&&Talk().Actions.Any(x=>x.Key=="StartPilot"),"No explicit pilot control.");
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalPlan");
                Chat("StartPilot");
                Require(!Ok(tacticsApi.Inspect(fight)).Piloting,"A non-native battle unexpectedly authorized the pilot.");
                Chat("Feedback");Chat("Issue2");Chat("Draft","测试反馈");
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalFeedback");
                Chat("Send","测试反馈");
                Require(Talk().Title=="回合计划"&&Talk().Status.Contains("保存"),"Local feedback did not return to plan.");
                Chat("Compare");
                Require(Talk().Title=="如果先打这张"&&Talk().Lines.Any(x=>x.Key=="Alternative0"),"Missing legal alternative.");
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalAlternatives");
                Chat("Alternative0");
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalComparing");
                Require(System.Threading.SpinWait.SpinUntil(()=>
                {
                    world.Tactics.Tick();
                    return Ok(tacticsApi.Inspect(fight)).Comparison!=null;
                },3000),"The local alternative never returned.");
                Require(Talk().Title=="路线对照"&&Talk().Lines.Any(x=>x.Text.Contains("当前计划"))&&
                    Talk().Actions.Any(x=>x.Key=="Prefer"),"Comparison lost a route or the explicit selection.");
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalComparison");
                Chat("CompareDetails");
                Require(Talk().Lines.Any(x=>x.Key=="CompareDetails"&&x.Detail.Contains("备选计划")),"Missing line-by-line comparison.");
                Chat("Prefer");
                Require(Talk().Title=="回合计划"&&Ok(tacticsApi.Inspect(fight)).RouteOrigin=="本人选择"&&
                    !Ok(tacticsApi.Inspect(fight)).Pending,"A comparison switched the wrong plan or sent a model request.");
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalPreferred");
                Chat("Log");Require(Talk().Lines.Count>0&&Talk().Title=="战斗记录","Missing battle observations.");
                Chat("Return");
                Chat("More");Chat("Adjust");
                Require(Talk().Draft.Contains("打法")&&!Ok(tacticsApi.Inspect(fight)).Pending,"Preset must only compose.");
                Chat("Draft","未提交的提问");Chat("More");Chat("Synergy");
                Require(Talk().Lines.Any(l=>l.Text.Contains("草稿")),"The shortcut ignored the existing draft.");
                Chat("Return");
                Require(Talk().Draft=="未提交的提问"&&Ok(tacticsApi.Inspect(fight)).Conversation.Length==0,"The shortcut submitted or lost an existing draft.");
                demo=Ok(tacticsApi.Load());demo.AdviceModel=-1;demo.Models.Clear();Ok(tacticsApi.Apply(demo));
                Chat("Draft","想先防守");Chat("Consult");Require(!Talk().Open,"Could not collapse the conversation.");
                Chat("Consult");Require(Talk().Draft=="想先防守","Collapse lost the current draft.");
                Chat("Refs");Chat("Ref0");
                Require(Talk().Lines.Any(l=>l.Key=="List")&&Talk().Actions.Any(l=>l.Key=="PickRef")&&
                    Talk().Actions.Count<=4,"Reselecting a reference crowded the action bar.");
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalReference");
                Chat("List");Chat("Ref0");Chat("PickRef");
                Require(Talk().Lines.Any(x=>x.Text.Contains("准备引用")),"Card reference was not shown.");
                Chat("Send","这张牌怎么用？");
                Require(Talk().Draft==""&&Talk().Lines.Any(x=>x.Own&&x.Text.Contains("手牌")&&x.Text.Contains("这张牌怎么用"))&&Talk().Lines.Any(x=>x.ObjectKey.Length>0),"A local reference requested a model.");
                // Rebinding the service above invalidated the previous turn plan. Verify the whole new route.
                WaitForTurnPlan();Chat("Suggest");Chat("Forecast");
                Require(Talk().Lines.Any(x=>x.Text.Contains("试算"))&&Talk().Lines.Any(x=>x.Text.Contains("建议")),"Previous turns lost.");
                var advice=Talk().Lines.Where(x=>!x.Own).ToArray();
                Require(advice[0].Text.StartsWith("可以对示例敌人打出【打击】")&&advice[0].Text.Contains("4 点护盾和 1 点生命"),"A card question got only a raw rule entry.");
                Require(advice[1].Text=="先打出【防御】。\n消耗 1 点魔能，获得 6 点护盾。"&&advice[1].ObjectKey!=""&&
                    advice.All(x=>!x.Text.Contains("自己魔能")&&!x.Text.Contains("最后一步")),"Advice exposed a candidate or lost its real card.");
                var forecast=advice.Last();
                Require(forecast.Text.Contains("【防御】")&&forecast.Text.Contains("【打击】")&&forecast.Text.Contains("4 点护盾和 1 点生命")&&
                    forecast.Readings.Any(x=>x.Label=="魔能"&&x.Before==3&&x.After==1)&&forecast.Readings.Any(x=>x.Label=="护盾"&&x.Before==3&&x.After==9),
                    "The chat displayed a last-step result as the whole route. "+forecast.Text+" / "+string.Join(", ",forecast.Readings.Select(row=>row.Label+" "+row.Before+" → "+row.After)));
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalConversation");
                Chat(forecast.Key);
                Require(Talk().Lines.Last().Detail.Contains("剩余 2 点魔能")&&Talk().Lines.Last().Detail.Contains("剩余 1 点魔能")&&
                    Talk().Lines.Last().Readings.Count==2&&Talk().Lines.Last().Subject=="自身","The complete step-by-step forecast could not be inspected.");
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalConversationSteps");
                Chat(forecast.Key);
                Require(Talk().Lines.Last().Detail==""&&Talk().Lines.Last().Text==forecast.Text,"Detail did not collapse.");
                Chat("More");Require(!Talk().Editable&&!AdviceHud().Components.ContainsKey("Draft")&&!AdviceHud().Components.ContainsKey("Send")&&
                    Talk().Actions.Single().Key=="Return","Options could edit the private composer or had duplicate returns.");
                Require(Talk().Lines.Select(l=>l.Key).SequenceEqual(new[]{"Goal","Mute","Deep","Outbound","Settings","Clear"})&&
                    Talk().Lines.All(l=>!l.Text.Contains("移交")&&!l.Text.Contains("当前顾问")),
                    "Unexpected role selector or missing battle action in More.");
                CardStudioChecks.Capture(AdviceHud().Root,"TacticalConversationOptions");
                Chat("Outbound");
                Require(Talk().Lines.All(l=>!l.Text.Contains("移交")&&!l.Text.Contains("人格")&&!l.Text.Contains("顾问 · ")),
                    "Stale role data in the outgoing preview.");
                Chat("Return");Chat("More");
                Chat("Goal");Chat("Send","这一局先保全队伍");
                Require(Ok(tacticsApi.Inspect(fight)).Objective=="这一局先保全队伍","Missing adventure goal.");
                Chat("More");Chat("Mute");Require(Ok(tacticsApi.Inspect(fight)).Muted,"Silence was ignored.");
                Chat("Clear");Chat("Return");Require(Talk().Lines.Any(l=>l.Own),"Cancelling a clear lost private history.");
                void LeaveDraft()
                {
                    Chat("Draft","保留这张卡吗");Chat("Refs");Chat("Ref0");Chat("PickRef");
                    Require(Talk().Draft=="保留这张卡吗"&&Talk().Lines.Any(l=>l.Key=="Unquote"),"A draft or reference was lost while navigating.");
                }
                void CheckCleared()
                {
                    var clean=Ok(tacticsApi.Inspect(fight));
                    var visible=Talk();
                    Require(clean.Conversation.Length==0&&clean.Muted&&clean.Objective=="这一局先保全队伍",
                        "Clearing left the old history or erased the mute setting or objective.");
                    Require(visible.Open&&visible.Draft==""&&visible.Lines.Count==1&&!visible.Lines[0].Own&&
                        visible.Lines[0].Text.Length>0&&visible.Lines[0].Key!="Unquote",
                        "The cleared composer still contains a draft or extra lines. Count "+visible.Lines.Count);
                    // Clearing can launch a new local forecast. A completed result reaches
                    // the mounted window on the next regular notification.
                    if(visible.Lines[0].Text!=clean.Hint)
                    {
                        world.Views.RefreshSurface(ViewSurface.BattleHud);
                        visible=Talk();
                    }
                    Require(visible.Lines.Count==1&&visible.Lines[0].Text==clean.Hint,
                        "The cleared view did not present the current hint: "+visible.Lines.FirstOrDefault()?.Text+" / "+clean.Hint);
                }
                LeaveDraft();Chat("More");Chat("Clear");Chat("Return");
                Require(Talk().Draft=="保留这张卡吗"&&Talk().Lines.Any(l=>l.Key=="Unquote"),"Cancelled clear discarded the draft.");
                Chat("More");Chat("Clear");Chat("Erase");CheckCleared();
                Chat("Suggest");LeaveDraft();Chat("More");Chat("Settings");
                PressTactic("TabAdvice");PressTactic("Depth");
                Require(Tactics().Components.ContainsKey("Forecast")&&Tactics().Components.ContainsKey("Alternatives"),"Analysis disclosures are unavailable.");
                CardStudioChecks.Capture(Tactics().Root,"TacticalAdvice");
                PressTactic("Alternatives");PressTactic("Forecast");PressTactic("Preview");
                Require(!Tactics().Components.ContainsKey("Ask")&&Tactics().Components.ContainsKey("OpenServices")&&Tactics().Components.Values.Any(n=>n.Text.Contains("防御")),
                    "Offline advice required a model or lacked hand data.");
                Require(Tactics().Components.Values.Any(n=>n.Text.Contains("本次问答使用本地建议，不发送给模型"))&&
                    !Tactics().Components.Values.Any(n=>n.Text.Contains("还会发送")),"Offline preview implied a model request.");
                PressTactic("ShowHistory");PressTactic("ExtractNote");
                Require(Tactics().Components["InputArticle"].Text.Length>0,"Chat excerpt was not populated.");
                PressTactic("CloseWorkshop");PressTactic("ConfirmTactic");
                PressTactic("CancelAsk");PressTactic("ConfirmTactic");
                Require(!Tactics().Components.ContainsKey("ShowHistory"),"Cleared history remained in settings.");
                PressTactic("TacticBack");CheckCleared();
                Chat("More");Chat("Settings");PressTactic("TabKnowledge");
                Require(Tactics().Components["InputNotes"].Text==notes,"Personal notes disappeared after reopening.");
                PressTactic("TabHome");PressTactic("Advisor");PressTactic("ApplyTactics");PressTactic("TacticBack");
                Require(Ok(tacticsApi.LoadProjection()).Revision==beforeAdvice.Revision&&Ok(tacticsApi.LoadProjection()).AutoPlan==1,
                    "Changes in advisor settings modified the projection revision.");
                Ok(collections.WithdrawCollection(source));
                Require(!tacticsApi.ProjectionAvailable&&!tacticsApi.ApplyProjection(beforeAdvice).IsSuccess,"Withdrawn collection retained edit access.");
                var renewed=Ok(collections.RegisterCollection(new CompanionCollectionDefinition("Spirits",32,6)));
                Require(!tacticsApi.ProjectionAvailable,"A new collection silently reused an old capability.");
                Ok(knowledge.RegisterProjection(renewed));
                Require(!tacticsApi.ApplyProjection(beforeAdvice).IsSuccess,"A previous module's stale projection draft was accepted.");
                Ok(collections.WithdrawCollection(renewed));
                Require(AdviceHud().Root.Kind==ComponentKind.Hidden,"Disabled tactical hint remained mounted.");
                const string random="Actions/gameplay/random";
                var toggle=Current().Components[random].Children[1];
                Ok(world.Views.Input(Current(),toggle.Key));
                var updated=Current().Components[random].Children;
                Require(updated[1].ActionRole==GuiActionRole.Switch&&updated[1].Selected!=toggle.Selected&&
                    updated[2].Resource=="tool.restore"&&updated[2].Key.StartsWith("Reset/",StringComparison.Ordinal)&&
                    !Current().Components.ContainsKey("Fold/gameplay/random"),"A single switch grew a false disclosure or lost reset.");
                Ok(world.Views.Input(Current(),updated[2].Key));
                Require(Current().Components[random].Children[1].Selected==toggle.Selected&&
                    Current().Components[random].Children[2].Kind!=ComponentKind.Button,"Restore did not restore the original setting and layout.");
                const string disclosure="Fold/gameplay/refresh";
                const string field="Row/field:AuraTools/Tools.RefreshLimit";
                Require(!Current().Components.ContainsKey(field)&&Current().Components[disclosure].ActionRole!=GuiActionRole.Category,
                    "A collapsed tool leaked fields or reused the category action.");
                Ok(world.Views.Input(Current(),disclosure));
                var openCard=Current().Components;
                Require(openCard[disclosure].Selected&&openCard["Module/gameplay/refresh"].Children.Last().Children.Contains(openCard[field])&&
                    !openCard["CategoryItems/gameplay"].Children.Contains(openCard[field])&&
                    !openCard["Actions/gameplay/refresh"].Children[1].Selected,"Disclosure changed a switch or created a sibling row.");
                Ok(world.Views.Input(Current(),disclosure));
                Require(!Current().Components.ContainsKey(field),"Collapse left a hidden field active.");
                var wonder=Current();
                Require(wonder.Components["Open/tool:AuraTools/OrdinaryStart"].Enabled&&wonder.Components.ContainsKey("Module/gameplay/start")&&wonder.Components.ContainsKey("Module/gameplay/random"),"The pre-departure setup is missing from Wonder Tools");
                Ok(world.Views.Input(Current(),"DirectorySearch","自定义开局"));
                Require(Current().Components["SearchResults"].Children.Count(item=>item.Key=="Module/gameplay/start")==1&&
                    Current().Components["Open/tool:AuraTools/OrdinaryStart"].Enabled,
                    "Module search returned one identical entry per action.");
                Ok(world.Views.Input(Current(),"Open/tool:AuraTools/OrdinaryStart"));
                ViewHost.Instance Opening()=>At(ViewSurface.SettingsDetail,"CustomStart");
                void StartClick(string key)=>Ok(world.Views.Input(Opening(),key));
                // This isolated host has no game tables. Never infer an empty catalog or allow erasing a list.
                Require(Opening().Root.DetailLayout==GuiDetailLayout.Editor&&Opening().Components.ContainsKey("NotReady")&&
                    !Opening().Components.ContainsKey("Enable")&&!Opening().Components.ContainsKey("Apply"),
                    "Directory not available must not imply an empty opening or a second enabled switch.");
                StartClick("Refresh");
                Require(Opening().Components.ContainsKey("NotReady")&&!Opening().Components.ContainsKey("Clean"),
                    "A catalog failure cannot authorize cleanup.");
                StartClick("Close");
                Require(Current().Components.ContainsKey("Open/tool:AuraTools/OrdinaryStart"),"Return to opening entry.");
                const string refresh="AuraTools/Tools.RefreshLimit";
                string Number(string command)=>Current().Components.Keys.Single(k=>k.StartsWith(command+"/"+refresh+"@",StringComparison.Ordinal));
                void PressCard(string key,string? value=null)=>Ok(world.Views.Input(Current(),key,value));
                const string fieldRoute="Open/tool:AuraTools/Media.Scenery";
                foreach(var query in new[]{"减少动态效果","场地BUFF","场地光效强度","灼热天幕"})
                {
                    PressCard("DirectorySearch",query);
                    Require(Current().Components.ContainsKey(fieldRoute)&&!Current().Components.ContainsKey("Details/media/scenery"),
                        "Missing dedicated field card or repeated controls for "+query);
                }
                PressCard(fieldRoute);
                void FieldInput(string key,string? value=null)=>Ok(world.Views.Input(At(ViewSurface.SettingsDetail,"MediaSettings"),key,value));
                FieldInput("Field/Background");
                FieldInput("Field/Intensity","0");
                FieldInput("Close");
                Require(Current().Components["DirectorySearch"].Text=="灼热天幕"&&
                    Current().Components["SearchResults"].Resource==fieldRoute&&
                    Current().Components["ModuleTitle/media/scenery/Hint"].Text=="仅显示场地徽章","Field return focus or zero light summary");
                PressCard(fieldRoute);FieldInput("Field/Background");FieldInput("Field/Restore");FieldInput("Close");
                PressCard("DirectorySearch","刷新次数");
                Require(Current().Components[disclosure].Selected&&Current().Components["Stepper/"+refresh].Children.Count==4&&
                    !Current().Components[Number("Decrease")].Enabled,"Search failed to reveal the original bounded controls.");
                var initial=Number("Increase");
                PressCard(initial);
                Require(Current().Components[Number("Edit")].Text=="2"&&!Current().Components.ContainsKey("Notice")&&
                    !Current().Components["Actions/gameplay/refresh"].Children[1].Selected&&
                    !world.Views.Input(Current(),initial).IsSuccess,"Editing while switched off changed a switch or retained stale bindings.");
                PressCard(Number("Unlimited"));
                Require(Current().Components[Number("Unlimited")].Selected&&Current().Components[Number("Edit")].Text=="0",
                    "Unlimited refresh did not select the declared zero value.");
                PressCard(Number("Edit"),"999");
                Require(!Current().Components[Number("Increase")].Enabled&&!world.Views.Input(Current(),Number("Edit"),"1000").IsSuccess&&
                    Current().Components[Number("Edit")].Text=="999","The stepper ignored the actual upper limit.");
                PressCard(Number("Reset"));
                Require(Current().Components[Number("Edit")].Text=="1","Reset did not restore the declared default.");
                PressCard("DirectorySearch","每批食物上限");
                const string meal="Stepper/AuraTools/Tools.FeastLimit";
                var serving=Current().Components[meal].Children;
                Require(serving.Count==3&&serving[1].Text=="64","Meal limits inherited the unlimited refresh option.");
                PressCard(serving[1].Key,"1");
                Require(!Current().Components[meal].Children[0].Enabled,"The meal stepper allowed a zero serving.");
                PressCard(Current().Components[meal].Children[1].Key,"128");
                Require(!Current().Components[meal].Children[2].Enabled,"The meal stepper ignored the provider limit.");
                PressCard(Current().Components.Keys.Single(k=>k.StartsWith("Reset/AuraTools/Tools.FeastLimit@",StringComparison.Ordinal)));
                PressCard("DirectorySearch","数据记录");PressCard("Open/page:records");
                Require(Current().Root.DetailLayout==GuiDetailLayout.Form&&Current().Root.DetailBackKey=="Back"&&!Current().Components.ContainsKey("Rail")&&
                    Current().Components["Options/field:Core/Records.Detail"].Children.Count==3&&Current().Components.ContainsKey("Stepper/Core/Records.MaxReplays"),
                    "Recording options did not open independently.");
                const string detail="Options/field:Core/Records.Detail";
                var recording=Current().Components;
                Require(recording["Detail/page:records"].Kind==ComponentKind.Scroll&&
                    recording["Detail/page:records"].Children.Single().Resource=="detail.sheet"&&
                    recording["FormTitle"].Children.Last()==recording["DisabledTool"]&&
                    recording["DisabledTool"].Resource=="detail.status"&&recording["DisabledTool"].Text=="已关闭"&&
                    recording["Row/field:Core/Records.Detail"].Children.Last()==recording["Timing"]&&
                    recording["Timing"].Resource=="detail.aside"&&recording["Timing"].Text.Contains("下一场战斗")&&
                    recording["RecordingScope"].Resource=="detail.hint"&&recording["RecordingScope"].Text.Contains("检查点")&&
                    !recording["RecordingScope"].Text.Contains("声音")&&recording[detail].Children[1].Selected&&
                    recording["AdventureUnit"].Text=="条"&&recording["ReplayUnit"].Text=="场"&&
                    recording["RecordSheet"].Children.Last()==recording["RetentionWarning"]&&recording["RetentionWarning"].Resource=="detail.warning",
                    "Recording controls lost their status, timing, scope, units or retention warning.");
                PressCard(Current().Components[detail].Children[2].Key);
                Require(Current().Components[detail].Children[2].Selected&&Current().Components.ContainsKey("DisabledTool")&&
                    Current().Components["RecordingScope"].Text.Contains("声音")&&
                    !world.Views.Input(Current(),recording[detail].Children[0].Key).IsSuccess,
                    "Changing recording detail enabled the recorder or selected the wrong level.");
                const string replayCount="Core/Records.MaxReplays",journeyCount="Core/Records.MaxAdventures";
                string FieldAction(string command,string fieldKey)=>Current().Components.Keys.Single(k=>
                    k.StartsWith(command+"/"+fieldKey+"@",StringComparison.Ordinal));
                SettingSnapshot Snapshot(string name)=>Ok(live.GetEffectiveSetting(name,fight));
                void LimitChange(string fieldKey,string command,string? newValue,string? response)
                {
                    var before=Snapshot(fieldKey);
                    Require(Current().Components["RetentionWarning"].Text.Contains("即使关闭数据记录"),"The retention control omitted its cleanup warning.");
                    PressCard(FieldAction(command,fieldKey),newValue);
                    var pending=world.Choices.Active!;
                    Require(pending!=null&&pending.Definition.Destructive&&pending.Definition.DialogMessage!.Contains("无法恢复")&&
                        pending.Definition.Options.Select(o=>o.Id).SequenceEqual(new[]{"cancel","apply"})&&
                        Snapshot(fieldKey).Revision.Equals(before.Revision),"A lower retention limit took effect without a safe confirmation.");
                    Ok(world.Choices.Input(pending!,response));
                    if(response!="apply")Require(Snapshot(fieldKey).Revision.Equals(before.Revision)&&
                        Current().Components[FieldAction("Edit",fieldKey)].Text==before.EffectiveJson,
                        "Cancelling a retention change wrote a value or kept a draft.");
                }
                LimitChange(replayCount,"Decrease",null,"cancel");
                LimitChange(journeyCount,"Edit","100",null);
                PressCard(FieldAction("Increase",replayCount));
                Require(!world.Choices.Pending&&Snapshot(replayCount).EffectiveJson=="21","Raising the replay limit was blocked.");
                LimitChange(replayCount,"Reset",null,"cancel");
                LimitChange(replayCount,"Reset",null,"apply");
                Require(Snapshot(replayCount).PlayerJson==null&&Snapshot(replayCount).EffectiveJson=="20","Confirmed reset kept the replay override.");
                PressCard(Current().Components[detail].Children[0].Key);
                Require(!Current().Components["RecordingScope"].Text.Contains("检查点")&&
                    Current().Components["RecordingScope"].Text.Contains("归属")&&Snapshot("Core/Records.Enabled").EffectiveJson=="false",
                    "Basic capture promised checkpoints or enabled recording.");
                PressCard("Back");
                Require(Current().Components["DirectorySearch"].Text=="数据记录","Returning from a tool lost the search.");
                PressCard(FieldAction("Toggle","Core/Records.Enabled"));
                PressCard("Open/page:records");
                Require(!Current().Components.ContainsKey("DisabledTool")&&Current().Components["Timing"].Text=="从下一场战斗生效",
                    "Enabled recording retained the off state or lost its next-battle timing.");
                PressCard("Back");
                PressCard(FieldAction("Reset","Core/Records.Enabled"));
                PressCard("DirectorySearch","保留完整战斗回放数");
                LimitChange(replayCount,"Edit","17","cancel");
                LimitChange(replayCount,"Decrease",null,"apply");
                Require(Snapshot(replayCount).EffectiveJson=="19"&&Snapshot("Core/Records.Enabled").EffectiveJson=="false",
                    "Confirming a search result changed the recording switch or saved the wrong retention limit.");
                LimitChange(replayCount,"Reset",null,"apply");
                world.Views.Language="en";PressCard("DirectorySearch","Detailed");
                Require(Current().Components[detail].Children[0].Selected&&Current().Components[detail].Children[1].Text=="Detailed",
                    "Search ignored an unselected translated option.");
                PressCard(FieldAction("Reset","Core/Records.Detail"));
                PressCard("DirectorySearch","Creative assets");
                Require(Current().Components["Fold/system/health"].Selected&&Current().Components.ContainsKey("Open/page:sources"),
                    "The translated creative browser alias did not reveal the source entry.");
                world.Views.Language="zh-CN";PressCard("DirectorySearch","创作素材");PressCard("Open/page:sources");
                Require(Current().Components.ContainsKey("BrowseMaterials"),"A creative search led to a page without the browser.");
                PressCard("SourceOwner");PressCard("SourceOwner/0");PressCard("Search","no-such-source-231");
                Require(Current().Components.ContainsKey("FindCard")&&Current().Components["FoundSources"].Text.StartsWith("0 / ")&&
                    Current().Root.DetailBackKey=="Search","No-match state retained the previous source.");
                PressCard("Search","");
                PressCard("Back");
                PressCard("DirectorySearch","仅错误");
                Require(Current().Components["Fold/system/logs"].Selected&&Current().Components[FieldAction("Select","Core/Diagnostics.Stack")].Text.Contains("仅错误"),
                    "Localized log choices were not searchable.");
                PressCard("DirectorySearch","ErrorsOnly");
                Require(Current().Components.ContainsKey("Row/field:Core/Diagnostics.Stack"),"Searching by the original option key regressed.");
                PressCard("DirectorySearch","文件日志");PressCard("Open/page:logs");
                CheckLogGroups(world,Current,live,fight);
                PressCard("Back");
                Require(Current().Components["DirectorySearch"].Text=="文件日志"&&Current().Components["SearchResults"].Resource=="Open/page:logs",
                    "Returning from scene diagnostics lost the logging card.");
                PressCard("DirectorySearch","保留本人日志文件数");
                Require(Current().Components["Fold/system/logs"].Selected&&Current().Components.ContainsKey("Stepper/Core/Diagnostics.Retained")&&
                    !Current().Components.ContainsKey("Stepper/Core/Diagnostics.Capacity"),"Searching a subsetting opened the entire logging page.");
                CheckLogPruning(world,Current,live,fight,true);
                PressCard("Open/page:logs");
                Require(Current().Components["LogGroup/storage"].Selected&&
                    Current().Components["LogContents/storage"].Resource=="Row/field:Core/Diagnostics.Retained"&&
                    Current().Components.ContainsKey("Stepper/Core/Diagnostics.Retained"),"A log field search opened the wrong section.");
                PressCard("Back");
                Require(Current().Components["DirectorySearch"].Text=="保留本人日志文件数"&&Current().Components["Fold/system/logs"].Selected,
                    "A trip to the log form discarded the search or its temporary disclosure.");
                PressCard("DirectorySearch","文件日志队列容量");
                Require(!Current().Components.ContainsKey("LogRetentionWarning")&&Current().Components.ContainsKey("Stepper/Core/Diagnostics.Capacity"),
                    "The in-memory queue was presented as a file deletion policy.");
                PressCard("DirectorySearch","一般消息");
                Require(Current().Components[FieldAction("Toggle","Core/Diagnostics.UnityLog")].ActionRole==GuiActionRole.CheckBox,
                    "Searching for an engine message type changed it into an independent switch.");
                PressCard(FieldAction("Toggle","Core/Diagnostics.Enabled"));
                PressCard("Open/page:logs");
                Require(Current().Components["LogGroup/engine"].Selected&&Current().Components["DisabledTool"].Text=="已关闭"&&
                    Current().Components["LogContents/engine"].Resource==FieldAction("Toggle","Core/Diagnostics.UnityLog")&&
                    Current().Components[FieldAction("Toggle","Core/Diagnostics.UnityLog")].Enabled,
                    "Searching while logging was off lost the selected message type or disabled advance editing.");
                PressCard("Back");PressCard(FieldAction("Reset","Core/Diagnostics.Enabled"));
                world.Views.Language="en";
                PressCard("DirectorySearch","Trace filters");PressCard("Open/page:logs");
                Require(Current().Components["LogGroup/trace"].Selected&&Current().Components["Group/trace"].Text=="Trace filters",
                    "A translated log group was not discoverable.");
                PressCard("Back");world.Views.Language="zh-CN";
                Ok(world.Views.Input(Current(),"DirectorySearch","保险箱"));
                Require(Current().Components.ContainsKey("Module/gameplay/vault")&&!Current().Components.Keys.Any(k=>k.StartsWith("Find/",StringComparison.Ordinal)),
                    "Search produced a jump list instead of original cards.");
                PressCard("DirectorySearch","");
                Require(Current().Components["PageTitle"].Text=="游戏体验"&&!Current().Components[disclosure].Selected,
                    "Clearing search lost the original category or kept a temporary disclosure.");
                world.Views.Navigation.LeaveSettings(false);Ok(world.Views.Navigation.Settings());
                Require(Current().Components["PageTitle"].Text=="游戏体验","Switching native tabs lost the category.");
                Category("extensions");
                var tones=Current().Components["Options/field:Scopes/Tone"].Children;
                Require(tones.Count==2&&tones[0].Selected&&tones.All(c=>c.ActionRole==GuiActionRole.Segment),"Named pair did not use independent segments.");
                Ok(world.Views.Input(Current(),tones[1].Key));
                Require(Ok(live.GetEffectiveSetting("Scopes/Tone",fight)).PlayerJson=="\"冷色\""&&
                    !world.Views.Input(Current(),tones[0].Key).IsSuccess,"Segment change used the wrong value or accepted an old binding.");
                void ChooseMode()
                {
                    var current=Current();
                    Ok(world.Views.Input(current,current.Components.Keys.Single(k=>k.StartsWith("Select/Scopes/Mode@",StringComparison.Ordinal))));
                }
                ChooseMode();var original=Current();
                Require(!world.Choices.Pending&&original.Components.Values.Single(c=>c.Resource=="detail.dropdown").Children.Count(c=>c.Selected)==1&&
                    !world.Views.Input(original,"Category/system").IsSuccess,"Option layer leaked input or opened the global chooser.");
                Ok(world.Views.Input(original,original.Components.Values.Single(c=>c.Key.StartsWith("Option",StringComparison.Ordinal)&&c.Text=="b").Key));
                Require(Ok(live.GetEffectiveSetting("Scopes/Mode",fight)).EffectiveJson=="\"b\"","Could not commit the setting choice.");
                var battlePage=Current();
                Require(!battlePage.Components.Keys.Any(k=>k.StartsWith("Edit/Scopes/Adventure@"))&&battlePage.Components.ContainsKey("ShowScopes"),"Incorrect active context.");
                Ok(world.Views.Input(battlePage,Editor(battlePage,"Battle"),"5"));
                Require(Ok(live.GetEffectiveSetting("Scopes/Battle",fight)).PlayerJson=="5","The actual battle editor wrote to another scope.");
                Scope("Adventure");
                var adventurePage=Current();
                Require(!adventurePage.Components.Keys.Any(k=>k.StartsWith("Edit/Scopes/Battle@")),
                    "Switching scope kept stale battle fields on the page.");
                Ok(world.Views.Input(adventurePage,Editor(adventurePage,"Adventure"),"9"));
                Require(Ok(live.GetEffectiveSetting("Scopes/Adventure",journey)).PlayerJson=="9","The actual adventure editor wrote to a battle or runtime scope.");
                Scope("Runtime");Editor(Current(),"Runtime");Scope("Battle");Category("records");
                void Launch(string id)
                {
                    string key="Open/tool:AuraTools/"+id;
                    Require(Current().Components.TryGetValue(key,out var action)&&action.Enabled,"Missing launch "+id+" "+action?.Text+" / "+string.Join(",",Current().Components.Keys.Where(k=>k.StartsWith("Open/")||k.StartsWith("Fold/"))));
                    Ok(world.Views.Input(Current(),key));
                }
                Launch("SimulationSamples");
                var library=At(ViewSurface.Overlay,"SimulationSamples");
                Ok(world.Views.Input(library,"SampleQuery","no-sample-231"));
                library=At(ViewSurface.Overlay,"SimulationSamples");
                Require(library.Root.DetailBackKey=="SampleQuery"&&library.Components.ContainsKey("Empty")&&
                    !library.Components.Keys.Any(k=>k.StartsWith("Open/")||k.StartsWith("Export/")),"An invisible sample can be opened.");
                Ok(world.Views.Input(library,"CloseLibrary"));
                Launch("CaptureSample");
                var sample=At(ViewSurface.Overlay,"SimulationSamples");
                Require(sample.Components.ContainsKey("SaveSample"),"No manual capture in the current battle.");
                Relay(world,journey,fight);
                Launch("BattleStatistics");
                var records=At(ViewSurface.Overlay,"AdventureRecords");
                Require(records.Root.Kind!=ComponentKind.Hidden,"Current battle statistics did not open.");
                Ok(world.Views.Input(records,"StartTemp"));records=At(ViewSurface.Overlay,"AdventureRecords");
                Require(records.Components.ContainsKey("StopTemp")&&records.Components.ContainsKey("StatsTeam")&&
                    !new[]{"Timeline","Journal","Growth","Scope","ScopeRound","Seal","OpenReplay"}.Any(records.Components.ContainsKey),
                    "Temporary settings opened adventure history, replay or an unsupported scope.");
                Ok(world.Views.Input(records,"StopTemp"));records=At(ViewSurface.Overlay,"AdventureRecords");
                Require(records.Components.ContainsKey("StartTemp"),"Settings failed to stop the active capture.");
                Relay(world);
                world.Scopes.Close(fight);
                Require(!world.Views.IsCurrent(sample)&&!world.Views.IsCurrent(records)&&
                    At(ViewSurface.Overlay,"SimulationSamples").Root.Kind==ComponentKind.Hidden&&
                    At(ViewSurface.Overlay,"AdventureRecords").Root.Kind==ComponentKind.Hidden,
                    "Battle closure left an input-capturing window behind.");
                Require(!world.Views.Input(sample,"SaveSample").IsSuccess,"A closed battle accepted a sample request.");
                Category("extensions");Editor(Current(),"Adventure");
                world.Scopes.Close(journey);
                Require(Editor(Current(),"Runtime").Length!=0 && !Current().Components.ContainsKey("ShowScopes"),
                    "Closed scopes remained selectable after the adventure ended.");
                ChooseMode();var retiring=Current();
                world.Views.Navigation.HideSettings();world.Choices.Tick();
                Require(!world.Choices.Pending&&!world.Views.IsCurrent(retiring),"Settings closure retained a pending editor choice.");
                Require(Current().Root.Kind==ComponentKind.Hidden,"Actual settings close did not release its visible model.");
                Ok(world.Views.Navigation.Settings());
                Require(Current().Components["PageTitle"].Text=="全部","New window retained the previous category.");
                PresetPanelChecks.Run(world,ui,root,Current);
                ResourcePanelChecks.Run(world,root,Current);
                Category("extensions");ChooseMode();
                var newJourney=world.Scopes.Open(ScopeKind.Adventure,runtime,OwnerRef.System,"second-adventure");
                world.Choices.Tick();Require(!world.Choices.Pending&&!Current().Components.Values.Any(c=>c.Resource=="detail.dropdown"),"Changing scenes retained the previous scope's pending choice.");
                world.Scopes.Close(newJourney);
                // An extension can publish a read-only model without providing a Back button.
                var ext=Ok(provider.GetService<IViewApi>());
                bool returned=false;
                Ok(ext.RegisterView(new ViewDefinition("Info","1",ScopeKind.Runtime,
                    new MountSpec(ViewSurface.SettingsDetail,ViewRect.Fill),GuiControls.SettingsTheme,GuiWindowKind.Native,"Back"),
                    _=>GuiControls.Label("Back","Read-only information")));
                Ok(((IGuiSource)ext).Gui.Register(new GuiEntry("Info","Information",GuiArea.Settings,
                    end=>returned=!end,inlineDetail:true,settingsView:"Info"),_=>Result<Unit>.Success(Unit.Value)));
                Category("extensions");
                Ok(world.Views.Input(Current(),"Open/tool:Scopes/Info"));
                var readOnly=At(ViewSurface.SettingsDetail,"Info");
                var escape=readOnly.Root.DetailBackKey;
                Require(readOnly.Root.DetailLayout==GuiDetailLayout.Form&&escape!=null&&
                    readOnly.Components[escape].Kind==ComponentKind.Button,"Read-only extension blocked the directory.");
                Ok(world.Views.Input(readOnly,escape!));
                Require(returned&&!world.Views.Input(readOnly,escape!).IsSuccess,"Host exit did not retire the old extension.");
                var example=new ViewDefinition("Actions","1",ScopeKind.Runtime,new MountSpec(ViewSurface.SettingsDetail,ViewRect.Fill),
                    GuiControls.SettingsTheme,GuiWindowKind.Native,"Back");
                bool provideClose=false;
                var actions=Ok(ext.RegisterView(example,_=>provideClose?
                    GuiControls.Row("Content",GuiControls.Label("Back","Text"),GuiControls.Action("Close","Exit")):
                    GuiControls.Label("Back","Text"),(_,action)=>
                    {
                        Require(action.Key=="Close","Wrong handler for the directory exit.");
                        ((IGuiSettingsDirectory)((IGuiSource)ext).Gui).ReturnFromTool();
                        return Result<Unit>.Success(Unit.Value);
                    }));
                Ok(((IGuiSource)ext).Gui.Register(new GuiEntry("Actions","Actions",GuiArea.Settings,
                    end=>returned=!end,inlineDetail:true,settingsView:"Actions"),_=>Result<Unit>.Success(Unit.Value)));
                foreach(bool hasClose in new[]{false,true})
                {
                    provideClose=hasClose;returned=false;
                    Ok(ext.Refresh(actions));
                    Ok(world.Views.Input(Current(),"Open/tool:Scopes/Actions"));
                    var window=At(ViewSurface.SettingsDetail,"Actions");
                    var button=ViewHost.BackControl(window.Root,example.BackKey,window.Components);
                    Require(button?.Kind==ComponentKind.Button&&(button.Key=="Close")==hasClose,
                        "A text key masked a valid exit or the provider action was replaced.");
                    Ok(world.Views.Input(window,button!.Key));
                    Require(returned,"Returning from the extension kept a stale tool.");
                }
                Category("records");Launch("SimulationSamples");
                Launch("History");
                Require(At(ViewSurface.Overlay,"SimulationSamples").Root.Kind==ComponentKind.Hidden&&
                    At(ViewSurface.Overlay,"AdventureRecords").Root.Kind!=ComponentKind.Hidden,"Tool handoff left two libraries open.");
                world.Scopes.CloseOwner(world.Scopes.LocalPlayer);
                Require(At(ViewSurface.Overlay,"SimulationSamples").Root.Kind==ComponentKind.Hidden&&
                    At(ViewSurface.Overlay,"AdventureRecords").Root.Kind==ComponentKind.Hidden,
                    "Profile exit left personal data visible.");
            }
            finally { module.Deactivate(ModuleStopReason.Reload);ui.Close();provider.Close();world.Close(); }
        }

        private static void CheckLogGroups(RoundServices world,Func<ViewHost.Instance> current,ISettingsApi settings,ScopeRef battle)
        {
            ViewComponent Node(string key)=>current().Components[key];
            string Key(string command,string name)=>current().Components.Keys.Single(k=>
                k.StartsWith(command+"/Core/Diagnostics."+name+"@",StringComparison.Ordinal));
            SettingSnapshot Field(string name)=>Ok(settings.GetEffectiveSetting("Core/Diagnostics."+name,battle));
            void Press(string key)=>Ok(world.Views.Input(current(),key));
            void Group(string group)
            {
                Press("LogGroup/"+group);
                Require(Node("LogGroup/"+group).Selected&&Node("LogSheet/"+group).Children.First().Text==Node("LogGroup/"+group).Text&&
                    current().Components.Values.Count(n=>n.Resource=="detail.preferences")==1&&
                    current().Components.Values.Count(n=>n.ActionRole==GuiActionRole.Category&&n.Selected)==1,
                    "Logging group selection diverged from the single visible sheet: "+group);
            }
            var body=Node("Detail/page:logs");
            var navigation=body.Children.First().Children.Single();
            Require(current().Root.DetailLayout==GuiDetailLayout.Form&&current().Root.DetailBackKey=="Back"&&
                !current().Components.ContainsKey("Rail")&&body.Resource=="gui.detail-split"&&
                body.Children.All(c=>c.Kind==ComponentKind.Scroll)&&navigation.Resource=="detail.preference-nav"&&
                navigation.Children.First().Text=="设置分组"&&navigation.Children.Skip(1).All(c=>c.ActionRole==GuiActionRole.Category)&&
                navigation.Children.Skip(1).Select(c=>c.Text).SequenceEqual(new[]{"写入内容","引擎日志","游戏指令","文件与容量","追踪范围","当前场景诊断"})&&
                Node("LogGroup/logs").Selected&&Node("LogSheet/logs").Children.Count(c=>c.Resource=="settings.row")==5&&
                Node("MetricsTiming").Text.Contains("下一场战斗")&&!current().Components.ContainsKey("Stepper/Core/Diagnostics.Retained"),
                "Log configuration lost its six groups, write timing, independent scroll owners or focused first sheet.");
            var previous=current();
            string metrics=Key("Toggle","Metrics");
            Press(Key("Option1","Mode"));
            Require(Node(Key("Option1","Mode")).Selected&&Field("Mode").EffectiveJson=="\"诊断\""&&!Node(metrics).Selected,
                "Changing log mode made performance collection mandatory.");
            Press(Key("Reset","Mode"));
            Group("engine");
            Require(!world.Views.Input(previous,metrics).IsSuccess&&!world.Views.Input(current(),metrics).IsSuccess&&
                !current().Components.ContainsKey("Options/field:Core/Diagnostics.Mode")&&!Node(Key("Toggle","Unity")).Selected&&
                Node("EngineTypes").Resource=="detail.subgroup"&&Node("EngineOptions").GridColumns==3&&
                Node("EngineOptions").Children.All(c=>c.ActionRole==GuiActionRole.CheckBox&&c.Enabled)&&
                Node("EngineOptions").Children.Select(c=>c.Text).SequenceEqual(new[]{"断言","错误","异常","一般消息","警告"})&&
                Node("EngineOptions").Children.Select(c=>c.Selected).SequenceEqual(new[]{true,true,true,false,true}),
                "Hidden controls remained live or the engine types no longer reflected their actual defaults.");
            string message=Key("Toggle","UnityLog");
            Press(message);
            Require(!world.Views.Input(current(),message).IsSuccess&&Node(Key("Toggle","UnityLog")).Selected&&
                Node("Row/field:Core/Diagnostics.UnityLog").Resource=="detail.check"&&
                Node("LogContents/engine").Resource==Key("Toggle","UnityLog")&&
                Field("UnityLog").EffectiveJson=="true"&&Field("Unity").EffectiveJson=="false",
                "Preconfiguring an engine message turned on its parent or kept an expired binding.");
            Press(Key("Toggle","Unity"));
            Require(Node(Key("Toggle","UnityLog")).Selected&&Node(Key("Toggle","Unity")).Selected,
                "Enabling engine logging discarded a configured message type.");
            Press(Key("Reset","UnityLog"));
            foreach(string type in new[]{"UnityAssert","UnityError","UnityException","UnityWarning"})Press(Key("Toggle",type));
            Require(Node("EngineTypesHint").Text.Contains("未选择")&&Node(Key("Toggle","Unity")).Selected,
                "An empty filter suggested the engine was recording messages.");
            foreach(string type in new[]{"UnityAssert","UnityError","UnityException","UnityWarning","Unity"})Press(Key("Reset",type));
            Press(Key("Select","GameMinimum"));
            var choice=current().Components.Values.Single(c=>c.Resource=="detail.dropdown");
            Require(!world.Choices.Pending&&!world.Views.Input(current(),"LogGroup/storage").IsSuccess,
                "Switching groups bypassed a pending value choice.");
            Press(choice.Children.Single(c=>c.Text=="错误").Key);
            Require(Node(Key("Select","GameMinimum")).Text.Contains("错误")&&Node("LogGroup/engine").Selected,
                "The selected game severity did not return to its original sheet.");
            Press(Key("Reset","GameMinimum"));
            Group("commands");
            Press("Tags/IncludeCommands");
            string include=Key("Edit","IncludeCommands");
            Require(Node(include).Enabled&&current().Components.ContainsKey("Tags/ExcludeCommands")&&!Node(Key("Toggle","Commands")).Selected,
                "Command filters could not be configured while capture was off.");
            Group("storage");
            Require(current().Root.DetailLayout==GuiDetailLayout.Form&&current().Components.ContainsKey("Stepper/Core/Diagnostics.Retained")&&
                !current().Components.ContainsKey("Rail")&&!world.Views.Input(current(),include,"late").IsSuccess,
                "Log storage shared the category rail or accepted a late edit from a hidden group.");
            CheckLogPruning(world,current,settings,battle,false);
            Group("trace");
            Press("Tags/Categories");
            Press(Key("Tag0","Categories"));
            CardStudioChecks.Capture(current().Root,"LogCategories");
            Ok(world.Views.Input(current(),"Tags/Categories/List/Query","不存在"));
            Require(current().Components.ContainsKey("Tags/Categories/List/Empty")&&Field("Categories").PlayerJson!=null,"Filtering dropped selected categories.");
            Ok(world.Views.Input(current(),"Tags/Categories/List/Query",""));
            Require(Field("Categories").PlayerJson!=null,"Choosing a category did not update the real filter.");
            Press(Key("Reset","Categories"));
            Press("Tags/Providers");Press("Tags/Providers/Manual");
            string overflow=string.Join(",",Enumerable.Range(0,65).Select(i=>"Provider"+i));
            Require(!world.Views.Input(current(),Key("Edit","Providers"),overflow).IsSuccess&&Field("Providers").PlayerJson==null,
                "Trace filter displayed more items than Core accepts.");
            Require(Node(Key("Edit","Providers")).Enabled&&Node(Key("Select","Window")).Enabled,
                "Trace filters lost the provider list or active time window.");
            Group("commands");
            Require(!world.Views.Input(current(),include,"late").IsSuccess&&Field("IncludeCommands").PlayerJson==null,
                "Returning to a group revived an obsolete input.");
            Group("session");
            const string open="Open/tool:AuraTools/DiagnosticsBattle";
            Require(Node(open).Enabled&&Node("Open/tool:AuraTools/DiagnosticsAdventure").Enabled,
                "Current-scene diagnostics were unreachable in battle.");
            world.Diagnostics.Module("AuraTools","工具设置",ModuleHealth.Available);
            world.Diagnostics.Module("Terrias","角色机制",ModuleHealth.Available);
            world.Diagnostics.Module("Terrias","角色资源",ModuleHealth.Degraded,"部分资源尚未就绪，使用备用外观。");
            Press(open);
            var panel=Ok(world.Views.Mount(world.Views.Visible(ViewSurface.SettingsDetail).Single(v=>v.Id.LocalId=="DiagnosticsBattle"),battle));
            Require(panel.Components["SelectedTitle"].Text=="角色资源"&&panel.Components["HealthResult/Title"].Text.Contains("需要检查"),
                "Diagnostics did not open with the item that needs attention.");
            CardStudioChecks.Capture(panel.Root,"DiagnosticSummary");
            Ok(world.Views.Input(panel,"close"));
            Require(Node("LogGroup/session").Selected&&Node("LogContents/session").Resource==open,
                "Closing battle diagnostics failed to restore its originating log action.");
        }

        private static void CheckLogPruning(RoundServices world,Func<ViewHost.Instance> current,ISettingsApi settings,ScopeRef context,bool search)
        {
            const string prefix="Core/Diagnostics.";
            SettingSnapshot Field(string name)=>Ok(settings.GetEffectiveSetting(prefix+name,context));
            string ActionKey(string command,string name)=>current().Components.Keys.Single(k=>
                k.StartsWith(command+"/"+prefix+name+"@",StringComparison.Ordinal));
            void Change(string command,string name,string? value=null)=>Ok(world.Views.Input(current(),ActionKey(command,name),value));
            Require(current().Components["LogRetentionWarning"].Text.Contains("历史日志")&&
                !current().Components.ContainsKey("RetentionWarning"),"Log limits used the recording warning or omitted the retention risk.");
            foreach(var (name,loss) in new[]{("Retained","以往运行日志"),("StorageMiB","性能日志"),("TraceMiB","详细追踪日志")})
            {
                if(search&&name!="Retained")continue;
                var original=Field(name);
                string minimum=original.Minimum!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                void Confirm(string command,string? value,string? answer)
                {
                    var before=Field(name);
                    Change(command,name,value);
                    var prompt=world.Choices.Active;
                    Require(prompt!=null&&prompt.Definition.Id=="AuraTools.LogRetention"&&prompt.Definition.Destructive&&
                        prompt.Definition.CanCancel&&prompt.Definition.Options.Select(o=>o.Id).SequenceEqual(new[]{"cancel","apply"})&&
                        prompt.Definition.DialogMessage is {} message&&message.Contains(loss)&&message.Contains("无法恢复")&&
                        message.Contains(before.EffectiveJson+" → ")&&!message.Contains("战斗回放")&&
                        Field(name).Revision.Equals(before.Revision),"Unsafe log retention change: "+name+" "+command);
                    Ok(world.Choices.Input(prompt!,answer));
                    if(answer!="apply")Require(Field(name).Revision.Equals(before.Revision)&&
                        current().Components[ActionKey("Edit",name)].Text==before.EffectiveJson,
                        "A cancelled limit change committed or left the draft in the input.");
                }
                Confirm("Decrease",null,"cancel");
                Confirm("Edit",minimum,null);
                Change("Increase",name);
                Require(!world.Choices.Pending&&Field(name).EffectiveJson!=original.EffectiveJson,"Raising a log limit asked to delete files.");
                Change("Edit",name,Field(name).EffectiveJson);
                Require(!world.Choices.Pending,"Confirming the current log limit requested file deletion.");
                Confirm("Reset",null,"cancel");
                Confirm("Reset",null,"apply");
                Require(Field(name).PlayerJson==null&&Field(name).EffectiveJson==original.EffectiveJson,"Restoring a log limit retained an override.");
                Confirm("Edit",minimum,"apply");
                Require(Field(name).EffectiveJson==minimum,"A confirmed log limit was not saved.");
                Confirm("Reset",null,"apply");
            }
            if(search)return;
            Change("Decrease","Capacity");
            Require(!world.Choices.Pending&&Field("Capacity").PlayerJson=="1023","Queue capacity triggered a file deletion confirmation.");
            Change("Reset","Capacity");
            Require(!world.Choices.Pending&&Field("Capacity").PlayerJson==null,"Queue reset used the log retention policy.");
        }
    }
}
