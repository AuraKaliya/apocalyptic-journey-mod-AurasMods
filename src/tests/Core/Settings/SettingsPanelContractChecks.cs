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
                    cards["ModuleTitle/"+k+"/Title"].Text.Length>0&&cards["ModuleTitle/"+k+"/Hint"].Text.Length>0&&
                    cards["Actions/"+k].Children.Count==3&&cards["Emblem/"+k].Kind==ComponentKind.Image),
                    "A feature was rendered as a loose row or lost an action slot, summary or icon.");
                Require(expected.Select(k=>cards["Emblem/"+k].Resource).Distinct(StringComparer.Ordinal).Count()==expected.Length,
                    "The module list repeated a category icon in place of the tool icon.");
                Require(cards["ModuleTitle/gameplay/meal/Hint"].Text.Contains("64")&&cards["ModuleTitle/gameplay/refresh/Hint"].Text.Contains("1 次")&&
                    cards["ModuleTitle/records/data/Hint"].Text.Contains("详细"),"module summaries lost the live configuration");
                Require(cards["Actions/gameplay/cards"].Children.Count(node=>node.Kind==ComponentKind.Button)==1&&
                    cards["Actions/gameplay/cards"].Children[0].Key=="Open/tool:AuraTools/Workshop"&&
                    !cards.ContainsKey("Fold/gameplay/cards")&&!cards.ContainsKey("Open/page:materials")&&
                    !cards.ContainsKey("Open/tool:AuraTools/PublishedWorks"),"Card creation must have a single workshop entrance.");
                Require(cards["Actions/gameplay/start"].Children[1].ActionRole==GuiActionRole.Switch&&
                    cards["Actions/gameplay/start"].Children[0].Key=="Open/tool:AuraTools/OrdinaryStart"&&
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
                world.Scopes.Close(lobby);
                Ok(world.Views.Input(Current(),"DirectorySearch","自定义开局"));
                Require(Current().Components["SearchResults"].Children.Count(item=>item.Text.TrimEnd(' ','›')=="自定义开局")==1,
                    "Module search returned one identical entry per action.");
                Ok(world.Views.Input(Current(),"DirectorySearch","保险箱"));
                Ok(world.Views.Input(Current(),"Find/field:AuraTools/Tools.SafeBox"));
                Require(Current().Components["PageTitle"].Text=="游戏体验","Search failed to navigate across categories.");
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
                var inspect=world.Choices.Inspectors.Values.Single(i=>i.Label=="查看来源").Open;
                inspect(original.State.Request);
                Require(world.Choices.Active==null,"Source inspector did not suspend the pending choice.");
                Ok(world.Views.Input(At(ViewSurface.Overlay,"SourceInspector"),"Close"));
                Require(world.Choices.Active==original&&Current().Root.Kind!=ComponentKind.Hidden,"Inspector closed its parent editor.");
                Ok(world.Choices.Input(original,"b"));
                Require(Ok(live.GetEffectiveSetting("Scopes/Mode",fight)).EffectiveJson=="\"b\"","Could not commit after inspecting the source.");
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
                inspect(retiring.State.Request);
                world.Views.Navigation.HideSettings();world.Choices.Tick();
                Require(!world.Choices.Pending&&At(ViewSurface.Overlay,"SourceInspector").Root.Kind==ComponentKind.Hidden,
                    "Session closure retained a suspended editor choice or its source inspector.");
                Require(Current().Root.Kind==ComponentKind.Hidden,"Actual settings close did not release its visible model.");
                Ok(world.Views.Navigation.Settings());
                Require(Current().Components["PageTitle"].Text=="全部","New window retained the previous category.");
                PresetPanelChecks.Run(world,ui,root,Current);
                ResourcePanelChecks.Run(world,root,Current);
                Category("extensions");ChooseMode();
                var newJourney=world.Scopes.Open(ScopeKind.Adventure,runtime,OwnerRef.System,"second-adventure");
                world.Choices.Tick();Require(!world.Choices.Pending,"Changing scenes retained the previous scope's pending choice.");
                world.Scopes.Close(newJourney);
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
    }
}
