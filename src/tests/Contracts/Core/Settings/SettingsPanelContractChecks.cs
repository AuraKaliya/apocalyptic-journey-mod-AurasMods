using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;

namespace Aura.Stage03.Tests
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
            var assembly=Assembly.Load("AuraTools.Runtime");
            var type=assembly.GetType("AuraTools.Presentation.SettingsPanel",true)!;
            var panel=(IDisposable)Activator.CreateInstance(type,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{ui},null)!;
            try
            {
                Ok((Result<Unit>)type.GetMethod("Register",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(panel,null)!);
                var journey=world.Scopes.Open(ScopeKind.Adventure,runtime,OwnerRef.System,"the-adventure");
                var fight=world.Scopes.Open(ScopeKind.Battle,journey,OwnerRef.System,"the-battle");
                ViewHost.Instance At(ViewSurface surface,string name) => Ok(world.Views.Mount(world.Views.Visible(surface).Single(v=>v.Id.LocalId==name),runtime));
                ViewHost.Instance Current()=>At(ViewSurface.Overlay,"SettingsPanel");
                Ok(world.Views.Input(At(ViewSurface.Menu,"OpenMenu"),"Open"));
                var battlePage=Current();
                Require(battlePage.Components.ContainsKey("Edit/Scopes/Battle") && !battlePage.Components.ContainsKey("Edit/Scopes/Adventure") &&
                    battlePage.Components.ContainsKey("Scope/Adventure") && battlePage.Components.ContainsKey("Scope/Runtime"),"Production panel failed to bind current battle or expose its live parent contexts.");
                Ok(world.Views.Input(battlePage,"Edit/Scopes/Battle","5"));
                Require(Ok(live.GetEffectiveSetting("Scopes/Battle",fight)).PlayerJson=="5","The actual battle editor wrote to another scope.");
                Ok(world.Views.Input(Current(),"Scope/Adventure"));
                var adventurePage=Current();
                Require(!adventurePage.Components.ContainsKey("Edit/Scopes/Battle") && adventurePage.Components.ContainsKey("Edit/Scopes/Adventure"),
                    "Switching scope kept stale battle fields on the page.");
                Ok(world.Views.Input(adventurePage,"Edit/Scopes/Adventure","9"));
                Require(Ok(live.GetEffectiveSetting("Scopes/Adventure",journey)).PlayerJson=="9","The actual adventure editor wrote to a battle or runtime scope.");
                Ok(world.Views.Input(Current(),"Scope/Runtime"));
                Require(Current().Components.ContainsKey("Edit/Scopes/Runtime"),"The active runtime settings could not be reached inside a battle.");
                Ok(world.Views.Input(Current(),"Scope/Battle"));
                world.Scopes.Close(fight);
                Require(Current().Components.ContainsKey("Edit/Scopes/Adventure"),"Closing the selected battle did not rebind the panel to the current adventure.");
                world.Scopes.Close(journey);
                Require(Current().Components.ContainsKey("Edit/Scopes/Runtime") && !Current().Components.ContainsKey("Scope/Battle"),
                    "Closed scopes remained selectable after the adventure ended.");
                Ok(world.Views.Input(Current(),"Close"));
                Require(Current().Root.Kind==ComponentKind.Hidden,"Actual settings close did not release its visible model.");
            }
            finally { panel.Dispose();ui.Close();provider.Close();world.Close(); }
        }
    }
}
