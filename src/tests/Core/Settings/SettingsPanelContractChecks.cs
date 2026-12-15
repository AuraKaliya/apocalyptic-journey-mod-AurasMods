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
                Require(cards["Fold/gameplay/meal"].Text.Contains("64")&&cards["Fold/gameplay/refresh"].Text.Contains("1 次")&&
                    cards["Fold/records/data"].Text.Contains("详细"),"module summaries lost the live configuration");
                Require(cards.ContainsKey("Open/tool:Core/ModSync")&&cards.ContainsKey("Open/tool:AuraTools/PixelEmoji")&&
                    cards.ContainsKey("Open/tool:AuraTools/OrdinaryStart")&&cards.Keys.Count(k=>k.StartsWith("Category/",StringComparison.Ordinal))==7,
                    "Settings omitted a disabled module entry, an on-demand sync action or a category.");
                Category("gameplay");
                var wonder=Current();
                Require(wonder.Components["Open/tool:AuraTools/OrdinaryStart"].Enabled&&wonder.Components.ContainsKey("Module/gameplay/start")&&wonder.Components.ContainsKey("Module/gameplay/random"),"The pre-departure setup is missing from Wonder Tools");
                var lobby=world.Scopes.Open(ScopeKind.Lobby,runtime,OwnerRef.System,"setup-room");
                var toolbar=world.Views.Gui.Routes(Aura.Core.Api.GUI.GuiArea.Toolbox).Select(r=>r.Entry.Id).ToArray();
                Require(toolbar.Contains("LobbyDpt")&&toolbar.Contains("LobbyJourney")&&!toolbar.Contains("OrdinaryStart"),"The lobby did not expose the two record readers independently of pre-departure setup");
                world.Scopes.Close(lobby);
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
