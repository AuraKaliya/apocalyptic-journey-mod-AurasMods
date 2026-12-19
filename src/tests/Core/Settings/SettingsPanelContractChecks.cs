using System;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;

namespace Aura.Content.Tests
{
    internal static class SettingsPanelContractChecks
    {
        private static T Ok<T>(Result<T> result) => result.IsSuccess ? result.Value : throw new InvalidOperationException(result.Error.Code+" "+result.Error.Message);
        private static void Require(bool ok,string reason) { if(!ok)throw new InvalidOperationException(reason); }

        internal static void Run(string root)
        {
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
                var journey=world.Scopes.Open(ScopeKind.Adventure,runtime,OwnerRef.System,"the-adventure");
                var fight=world.Scopes.Open(ScopeKind.Battle,journey,OwnerRef.System,"the-battle");
                ViewHost.Instance At(ViewSurface surface,string name) => Ok(world.Views.Mount(world.Views.Visible(surface).Single(v=>v.Id.LocalId==name),runtime));
                ViewHost.Instance Current()=>At(ViewSurface.SettingsPage,"SettingsPanel");
                string Editor(ViewHost.Instance page,string id)=>page.Components.Keys.Single(k=>k.StartsWith("Edit/Scopes/"+id+"@",StringComparison.Ordinal));
                void Scope(string kind)
                {
                    Ok(world.Views.Input(Current(),"ShowScopes"));
                    var choices=Current().Components["ScopeOptions"].Children;
                    Require(choices.Count(c=>c.Selected)==1&&choices.All(c=>c.ActionRole==GuiActionRole.Segment),"Scope selector lost its active segment.");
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
                var expected=new[]{"gameplay/start","gameplay/random","gameplay/cards","gameplay/refresh","gameplay/meal","gameplay/vault",
                    "media/skin","media/visual","media/music","media/sfx","media/emoji","media/voice","media/rolecg","media/cardcg",
                    "records/data","records/dpt","records/history","records/replays","records/export",
                    "online/sync","online/lobby","online/version","system/logs","system/presets","system/health"};
                var missing=expected.Where(key=>!cards.ContainsKey("Module/"+key)).ToArray();
                Require(missing.Length==0&&cards.Keys.Count(k=>k.StartsWith("Module/",StringComparison.Ordinal)&&
                    !k.StartsWith("Module/extensions/",StringComparison.Ordinal))==25,"Unexpected fixed tool cards: "+string.Join(",",missing));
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
                    expected.Count(k=>cards.ContainsKey("ModuleTitle/"+k+"/Hint"))==4&&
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
                Category("gameplay");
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
                var lobby=world.Scopes.Open(ScopeKind.Lobby,runtime,OwnerRef.System,"setup-room");
                var toolbar=world.Views.Gui.Routes(Aura.Core.Api.GUI.GuiArea.Toolbox).Select(r=>r.Entry.Id).ToArray();
                Require(toolbar.Contains("LobbyDpt")&&toolbar.Contains("LobbyJourney")&&!toolbar.Contains("OrdinaryStart"),"The lobby did not expose the two record readers independently of pre-departure setup");
                var catalog=world.Views.Gui;
                var hosts=catalog.Routes(GuiArea.FloatingButton);
                Require(hosts.Any(x=>x.Entry.Id=="BattleToolbox")&&hosts.Any(x=>x.Entry.Id=="Toolbox")&&hosts.Any(x=>x.Entry.Id=="MapToolbox"),
                    "Missing scene-specific launcher.");
                foreach(var check in new[]{("Toolbox","LobbyDpt",lobby),("Toolbox","LobbyJourney",lobby),("Toolbox","RoomSync",lobby),
                    ("MapToolbox","MapDpt",journey),("MapToolbox","MapJourney",journey),
                    ("BattleToolbox","BattleDpt",fight),("BattleToolbox","BattleJourney",fight)})
                {
                    var launch=hosts.Single(x=>x.Entry.Id==check.Item1);
                    var entry=catalog.Routes(GuiArea.Toolbox).Single(x=>x.Entry.Id==check.Item2);
                    Ok(catalog.ToggleButton(launch));Ok(catalog.ToggleTool(entry));
                    var view=world.Views.Visible(ViewSurface.FloatingDetail).Single(v=>v.Id.LocalId==entry.Entry.DetailView);
                    var window=Ok(world.Views.Mount(view,check.Item3));
                    Require(window.Root.Scene!=null&&window.Root.Scene.Width<=600&&window.Components.ContainsKey("Close"),check.Item2+" is not a small window.");
                    if(check.Item2=="RoomSync")Require(!window.Components.ContainsKey("Manage")&&window.Root.Scene!.Parts.Any(p=>p.Text.Contains("本机")),"Solo lobby implied agreement.");
                    if(check.Item2.StartsWith("Map"))
                    {
                        Require(!world.Views.Input(window,"History").IsSuccess,"Missing native map context accepted input.");
                        world.Views.MapInteractive=instance=>instance.Context.Scope.Equals(journey);
                    }
                    if(check.Item2.StartsWith("Battle")||check.Item2.StartsWith("Map"))
                    {
                        Require(window.Components.ContainsKey("History")&&window.Components.ContainsKey("StartTemp")==(check.Item2=="BattleDpt"),
                            "Missing-record view changed scope or started capture.");
                        Ok(world.Views.Input(window,"History"));
                        window=Ok(world.Views.Mount(view,check.Item3));
                        Require(window.Components.ContainsKey("Back")&&!window.Components.ContainsKey("StartTemp"),"No manual history/back transition.");
                        Ok(world.Views.Input(window,"Back"));
                        window=Ok(world.Views.Mount(view,check.Item3));
                        Require(window.Components.ContainsKey("History"),"Did not return to current run.");
                    }
                    Ok(world.Views.Input(window,"Close"));catalog.CollapseFloating();
                    world.Views.MapInteractive=null;
                    Require(!world.Views.Input(window,"Close").IsSuccess,"A released scene accepted a stale click.");
                }
                world.Scopes.Close(lobby);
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
                ChooseMode();var original=world.Choices.Active!;
                Require(!world.Choices.Inspectors.Values.Any(i=>i.Label=="查看来源")&&world.Choices.Active==original&&
                    Current().Root.Kind!=ComponentKind.Hidden,"Ordinary choices must not inject or open the global source inspector.");
                Ok(world.Choices.Input(original,"b"));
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
                Launch("CaptureSample");
                var sample=At(ViewSurface.Overlay,"SimulationSamples");
                Require(sample.Components.ContainsKey("SaveSample"),"No manual capture in the current battle.");
                Launch("BattleStatistics");
                var records=At(ViewSurface.Overlay,"AdventureRecords");
                Require(records.Root.Kind!=ComponentKind.Hidden,"Current battle statistics did not open.");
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
                ChooseMode();var retiring=world.Choices.Active!;
                world.Views.Navigation.HideSettings();world.Choices.Tick();
                Require(!world.Choices.Pending&&world.Choices.Active!=retiring,"Settings closure retained a pending editor choice.");
                Require(Current().Root.Kind==ComponentKind.Hidden,"Actual settings close did not release its visible model.");
                Ok(world.Views.Navigation.Settings());
                Require(Current().Components["PageTitle"].Text=="全部","New window retained the previous category.");
                PresetPanelChecks.Run(world,ui,root,Current);
                ResourcePanelChecks.Run(world,root,Current);
                Category("extensions");ChooseMode();
                var newJourney=world.Scopes.Open(ScopeKind.Adventure,runtime,OwnerRef.System,"second-adventure");
                world.Choices.Tick();Require(!world.Choices.Pending,"Changing scenes retained the previous scope's pending choice.");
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
                    current().Components.Values.Count(n=>n.Resource=="detail.sheet")==1&&
                    current().Components.Values.Count(n=>n.ActionRole==GuiActionRole.Category&&n.Selected)==1,
                    "Logging group selection diverged from the single visible sheet: "+group);
            }
            var body=Node("Detail/page:logs");
            var navigation=body.Children.First().Children.Single();
            Require(current().Root.DetailLayout==GuiDetailLayout.Form&&current().Root.DetailBackKey=="Back"&&
                !current().Components.ContainsKey("Rail")&&body.Resource=="gui.detail-split"&&
                body.Children.All(c=>c.Kind==ComponentKind.Scroll)&&navigation.Resource=="detail.navigation"&&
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
            var choice=world.Choices.Active!;
            Require(choice!=null&&!world.Views.Input(current(),"LogGroup/storage").IsSuccess,
                "Switching groups bypassed a pending value choice.");
            Ok(world.Choices.Input(choice!,"Error"));
            Require(Node(Key("Select","GameMinimum")).Text.Contains("错误")&&Node("LogGroup/engine").Selected,
                "The selected game severity did not return to its original sheet.");
            Press(Key("Reset","GameMinimum"));
            Group("commands");
            string include=Key("Edit","IncludeCommands");
            Require(Node(include).Enabled&&Node(Key("Edit","ExcludeCommands")).Enabled&&!Node(Key("Toggle","Commands")).Selected,
                "Command filters could not be configured while capture was off.");
            Group("storage");
            Require(current().Root.DetailLayout==GuiDetailLayout.Form&&current().Components.ContainsKey("Stepper/Core/Diagnostics.Retained")&&
                !current().Components.ContainsKey("Rail")&&!world.Views.Input(current(),include,"late").IsSuccess,
                "Log storage shared the category rail or accepted a late edit from a hidden group.");
            CheckLogPruning(world,current,settings,battle,false);
            Group("trace");
            Require(Node(Key("Edit","Providers")).Enabled&&Node(Key("Select","Window")).Enabled,
                "Trace filters lost the provider list or active time window.");
            Group("commands");
            Require(!world.Views.Input(current(),include,"late").IsSuccess&&Field("IncludeCommands").PlayerJson==null,
                "Returning to a group revived an obsolete input.");
            Group("session");
            const string open="Open/tool:AuraTools/DiagnosticsBattle";
            Require(Node(open).Enabled&&Node("Open/tool:AuraTools/DiagnosticsAdventure").Enabled,
                "Current-scene diagnostics were unreachable in battle.");
            Press(open);
            var panel=Ok(world.Views.Mount(world.Views.Visible(ViewSurface.SettingsDetail).Single(v=>v.Id.LocalId=="DiagnosticsBattle"),battle));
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
