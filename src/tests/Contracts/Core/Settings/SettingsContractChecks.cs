using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Settings;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.Settings;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Newtonsoft.Json.Linq;

namespace Aura.Stage03.Tests
{
    public static class SettingsContractChecks
    {
        private static T Ok<T>(Result<T> result) => result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Code+": "+result.Error.Message);
        private static void Fail<T>(Result<T> result,CoreErrorCode code)
        { if(result.IsSuccess||result.Error.Code!=code)throw new InvalidOperationException("Expected "+code+", got "+(result.IsSuccess?"success":result.Error.Code+": "+result.Error.Message)); }
        private static void Assert(bool success,string message){if(!success)throw new InvalidOperationException(message);}
        private sealed class World : IDisposable
        {
            internal readonly ScopeCatalog Scopes;
            internal readonly OperationCoordinator Coordinator;
            internal readonly SystemFileStore Files;
            internal readonly SettingsService Service;
            internal readonly SessionAccess Creator,Player;
            internal readonly ISettingsApi Settings,UI;
            internal readonly IOperationApi Operations;
            internal readonly HashSet<string> Resources=new HashSet<string>(new[]{"Art/Blue","Art/Gold","Game/Original"},StringComparer.Ordinal);
            internal long CatalogRevision=1;
            internal bool Authority=true;
            internal World(string root,string player="A")
            {
                Directory.CreateDirectory(root);
                Scopes=new ScopeCatalog("settings-test",15,_=>{}){LocalPlayer=new OwnerRef(OwnerKind.Player,player),Authority=()=>Authority};
                Coordinator=new OperationCoordinator(root,_=>{});Files=new SystemFileStore(root,Coordinator);
                Service=new SettingsService(Scopes,Coordinator,Files,(_,id,__)=>Resources.Contains(id),_=>{},()=>CatalogRevision);
                Creator=new SessionAccess(Scopes,"Artist","Primary",_=>{}); Player=new SessionAccess(Scopes,"Tools","Menu",_=>{});
                Settings=Service.Bind(Creator);UI=Service.Bind(Player);Operations=Coordinator.Bind(Player);
            }
            internal IWriteTransaction Begin(string intent,ScopeRef? scope=null) =>
                Ok(Operations.BeginOperation(new OperationRequest(scope??Scopes.Root,intent,Player.LocalPlayer,"SettingsChange"))).Transaction!;
            internal void ContentChanged(){CatalogRevision++;Service.ResourcesChanged();}
            public void Dispose(){Player.Close();Creator.Close();Service.Close();Scopes.Close(Scopes.Root);}
        }
        private static SettingSpec Skin() => new SettingSpec("Skin","Skin",SettingValueKind.Resource,"\"Art/Blue\"",nativeResource:"Game/Original");
        private static SettingSpec Volume() => new SettingSpec("Volume","Volume",SettingValueKind.Integer,"6",minimum:0,maximum:10);
        public static void Run(string root)
        {
            var profile=Path.Combine(root,"profile");
            using(var f=new World(profile))
            {
                string skin=Ok(f.Settings.RegisterSetting(Skin())),volume=Ok(f.Settings.RegisterSetting(Volume()));
                Ok(f.Settings.RegisterSetting(new SettingSpec("Internal","Internal",SettingValueKind.Boolean,"true",manageable:false)));
                string hidden=Ok(f.Settings.RegisterSetting(new SettingSpec("Hidden","Hidden",SettingValueKind.Text,"\"private\"",visibleToOtherProviders:false)));
                Ok(f.Settings.RegisterSetting(new SettingSpec("Native","Native",SettingValueKind.Resource,"null",nativeResource:"Game/Original")));
                var scope=f.Scopes.Root;
                Assert(Ok(f.UI.GetEffectiveSetting("Artist/Native",scope)).Source==SettingSource.Native,"Missing provider default failed to resolve native content.");
                var first=Ok(f.UI.GetEffectiveSetting(skin,scope));
                Assert(first.Source==SettingSource.ProviderDefault && first.EffectiveJson=="\"Art/Blue\"" && first.PlayerJson==null,"Incorrect provider default.");
                Assert(Ok(f.UI.GetEffectiveSetting(volume,scope)).Maximum==10,"Control limits were not exposed.");
                Fail(f.UI.GetEffectiveSetting(hidden,scope),CoreErrorCode.NotAuthorized);
                Assert(!Ok(f.UI.ListSettings(scope)).Any(s=>s.Key==hidden)&&Ok(f.Settings.GetEffectiveSetting(hidden,scope)).EffectiveJson=="\"private\"",
                    "Private provider data was disclosed in the settings list.");
                int signals=0; SettingSnapshot? observed=null; CoreErrorCode? restricted=null;
                using var watch=Ok(f.UI.ObserveSettings(scope,rows=>{
                    signals++;observed=rows.Single(r=>r.Key==skin);
                    var nested=f.Operations.BeginOperation(new OperationRequest(scope,"forbidden-listener",f.Player.LocalPlayer,"leak"));
                    if(!nested.IsSuccess)restricted=nested.Error.Code;
                }));
                Assert(signals==1 && restricted==CoreErrorCode.NotAuthorized,"Observation did not open with a protected baseline.");
                var edit=f.Begin("two personal settings");
                var firstStep=Ok(f.UI.SetPlayerOverride(edit,skin,new Revision(0),"\"Art/Gold\""));
                var nextStep=Ok(f.UI.SetPlayerOverride(edit,volume,new Revision(0),"9"));
                Ok(f.UI.SetPlayerOverride(edit,volume,new Revision(1),"8"));
                Ok(f.UI.SetPlayerOverride(edit,volume,new Revision(0),"9"));
                Assert(firstStep.Equals(nextStep) && Ok(f.UI.GetEffectiveSetting(skin,scope,edit)).PlayerJson=="\"Art/Gold\"" &&
                    Ok(f.UI.GetEffectiveSetting(volume,scope)).PlayerJson==null && signals==1,"Staging leaked to readers or lost the overlay.");
                var receipt=Ok(f.Operations.Commit(edit));
                Assert(receipt.Status==OperationStatus.Committed && receipt.Steps.Count==1 && signals==2 &&
                    observed!.EffectiveJson=="\"Art/Gold\"" && Ok(f.UI.GetEffectiveSetting(volume,scope)).PlayerJson=="9","One-file transaction or committed observer failed.");
                Assert(Ok(f.UI.GetEffectiveSetting(volume,scope)).Revision.Value==1,"Editing one field repeatedly created multiple committed revisions.");
                CheckExpectedRevision(f,volume);
                var originalVolume=Ok(f.UI.GetEffectiveSetting(volume,scope));
                var extended=new SettingSpec("Volume","Volume",SettingValueKind.Integer,"6",minimum:0,maximum:12);
                Fail(f.UI.UpdateSetting(volume,originalVolume.DeclarationRevision,extended),CoreErrorCode.NotAuthorized);
                Ok(f.Settings.UpdateSetting(volume,originalVolume.DeclarationRevision,extended));
                Fail(f.Settings.UpdateSetting(volume,originalVolume.DeclarationRevision,Volume()),CoreErrorCode.StaleRevision);
                var updated=Ok(f.UI.GetEffectiveSetting(volume,scope));
                Assert(updated.Maximum==12 && updated.PlayerJson=="9"&&updated.DeclarationRevision.Value>originalVolume.DeclarationRevision.Value,"Explicit declaration update reset the player's data.");
                Ok(f.Settings.UpdateSetting(volume,updated.DeclarationRevision,Volume()));
                var bad=f.Begin("bad inputs");
                Fail(f.UI.SetPlayerOverride(bad,volume,new Revision(1),"11"),CoreErrorCode.InvalidInput);
                Fail(f.UI.SetPlayerOverride(bad,"Artist/Internal",new Revision(0),"false"),CoreErrorCode.NotAuthorized);
                Fail(f.UI.SetPlayerOverride(bad,skin,new Revision(0),"\"Art/Gold\""),CoreErrorCode.StaleRevision);
                Ok(f.Operations.Cancel(bad,CancelReason.Requested));
                using(var reader=new World(profile))
                {
                    Ok(reader.Settings.RegisterSetting(Volume()));
                    var readOnly=Ok(reader.UI.GetEffectiveSetting(volume,reader.Scopes.Root));
                    Assert(readOnly.PlayerJson=="9" && !readOnly.CanWrite,"A concurrent reader became a second preference writer.");
                }
                f.Resources.Remove("Art/Gold");f.ContentChanged();
                Assert(observed!.PlayerJson=="\"Art/Gold\"" && !observed.SelectedSourceAvailable && observed.Source==SettingSource.ProviderDefault,
                    "Missing media destroyed the user's choice instead of falling back.");
                f.Resources.Remove("Art/Blue");f.ContentChanged();
                Assert(observed!.Source==SettingSource.Native && observed.EffectiveJson=="\"Game/Original\"","Native fallback was not applied.");
                f.Resources.Add("Art/Gold");f.ContentChanged();
                Assert(observed!.Source==SettingSource.PlayerOverride,"Reinstalled resource did not resume its saved choice.");
                var page=f.Scopes.Open(ScopeKind.Interaction,scope,f.Player.LocalPlayer,"preview");
                var slow=Ok(f.UI.BeginPreview("portrait",skin,"Art/Gold",page,new Revision(1)));
                var fresh=Ok(f.UI.BeginPreview("portrait",skin,"Game/Original",page,new Revision(1)));
                Fail(f.UI.CompletePreview(slow),CoreErrorCode.ScopeClosed);Assert(Ok(f.UI.CompletePreview(fresh))=="Game/Original","Late result replaced a rebound view.");
                var versioned=Ok(f.UI.BeginPreview("portrait",skin,"Art/Gold",page,new Revision(1)));f.ContentChanged();
                Fail(f.UI.CompletePreview(versioned),CoreErrorCode.StaleRevision);
                var closing=Ok(f.UI.BeginPreview("portrait",skin,"Art/Gold",page,new Revision(1)));
                int seen=0;var pageWatch=Ok(f.UI.ObserveSettings(page,_=>seen++));
                f.Scopes.Close(page);f.ContentChanged();Fail(f.UI.CompletePreview(closing),CoreErrorCode.ScopeClosed);
                Assert(seen==1,"Closed view retained its setting subscription.");pageWatch.Dispose();
                watch.Dispose();int before=signals;f.ContentChanged();Assert(signals==before,"Disposed observer still received refreshes.");
                using var holder=new AccessLease(new SessionAccess(f.Scopes,"Artist","Secondary",_=>{}));
                var second=f.Service.Bind(holder.Access);
                Assert(Ok(second.RegisterSetting(Skin()))==skin,"Equivalent provider holder did not share its setting.");
                Fail(second.RegisterSetting(new SettingSpec("Skin","Other",SettingValueKind.Text,"\"x\"")),CoreErrorCode.Conflict);
                f.Creator.Close();
                Assert(Ok(f.UI.GetEffectiveSetting(skin,scope)).DeclarationAvailable,"First module shutdown removed a co-owned setting.");
            }
            using(var f=new World(profile))
            {
                var scope=f.Scopes.Root;
                var orphan=Ok(f.UI.GetEffectiveSetting("Artist/Skin",scope));
                Assert(!orphan.DeclarationAvailable && orphan.PlayerJson=="\"Art/Gold\"" && orphan.Revision.Value==1,"Restart lost the missing-provider preference.");
                Ok(f.Settings.RegisterSetting(Skin()));Ok(f.Settings.RegisterSetting(Volume()));
                Assert(Ok(f.UI.GetEffectiveSetting("Artist/Volume",scope)).PlayerJson=="9","Second staged field was absent after reopening the real file.");
                var restored=Ok(f.UI.GetEffectiveSetting("Artist/Skin",scope));
                Assert(restored.Source==SettingSource.PlayerOverride,"Reinstall did not restore the player's previous selection.");
                var stale=Ok(f.UI.BeginPreview("skin","Artist/Skin","Art/Gold",scope,restored.Revision));
                var reset=f.Begin("reset skin");Ok(f.UI.ClearPlayerOverride(reset,"Artist/Skin",restored.Revision));Ok(f.Operations.Commit(reset));
                Fail(f.UI.CompletePreview(stale),CoreErrorCode.StaleRevision);
                Assert(Ok(f.UI.GetEffectiveSetting("Artist/Skin",scope)).Source==SettingSource.ProviderDefault,"Restore default did not remove the saved override.");
                CheckPlans(f);
                CheckRetainedHost(f);
                CheckLegacy(f);
                CheckProfileSwitch(f);
            }
            using(var f=new World(profile))
            {
                Ok(f.Settings.RegisterSetting(Skin()));
                Assert(Ok(f.UI.GetEffectiveSetting("Artist/Skin",f.Scopes.Root)).PlayerJson==null,"Cleared preference reappeared after restarting.");
            }
            SettingsPanelContractChecks.Run(Path.Combine(root,"production-panel"));
            Console.WriteLine("Settings verified durable local overrides, fallback, preview binding, mixed presets, old source ownership and lifecycle.");
        }
        private sealed class AccessLease : IDisposable
        {
            internal readonly SessionAccess Access;internal AccessLease(SessionAccess access){Access=access;}
            public void Dispose()=>Access.Close();
        }
        private static void CheckExpectedRevision(World f,string key)
        {
            var scope=f.Scopes.Root;var current=Ok(f.UI.GetEffectiveSetting(key,scope));
            var request=new OperationRequest(scope,"stale setting target",f.Player.LocalPlayer,"Settings",
                expectedRevisions:new Dictionary<string,long>{{current.TargetId,0}});
            var tx=Ok(f.Operations.BeginOperation(request)).Transaction!;
            Ok(f.UI.SetPlayerOverride(tx,key,current.Revision,"3"));
            var stale=f.Operations.Commit(tx);
            Fail(stale,CoreErrorCode.StaleRevision);
            Assert(stale.Error.CurrentRevision==current.Revision.Value&&stale.Error.RelatedIds.Contains(current.TargetId)&&
                Ok(f.UI.GetEffectiveSetting(key,scope)).PlayerJson==current.PlayerJson,"Unmatched operation revision wrote the setting or hid the actual revision.");
        }
        private static void CheckPlans(World f)
        {
            string host=Ok(f.Settings.RegisterSetting(new SettingSpec("TeamLimit","Team limit",SettingValueKind.Integer,"4",SettingWriter.Host,minimum:1,maximum:8)));
            var data=new PresetData(new[]{new PresetChange("Artist/Volume","7"),new PresetChange(host,"6"),new PresetChange("Missing/Flag","true")});
            var scope=f.Scopes.Root;f.Authority=false;
            using var guest=Ok(f.UI.PlanPresetImport(data,scope));
            var rows=guest.Rows.ToDictionary(r=>r.Key,StringComparer.Ordinal);
            Assert(rows["Artist/Volume"].Blocked==null && rows[host].Writer==SettingWriter.Host && rows[host].Blocked?.Code==CoreErrorCode.NotAuthorized &&
                rows["Missing/Flag"].Blocked?.Code==CoreErrorCode.SourceUnavailable,"Preset did not expose per-field source and writer boundaries.");
            var own=f.Begin("guest personal");
            Ok(f.UI.ApplyPreset(own,guest.Ref,new PresetGroupSelection(SettingWriter.Personal,new[]{"Artist/Volume"})));
            Ok(f.Operations.Commit(own));
            var deny=f.Begin("guest host");Fail(f.UI.ApplyPreset(deny,guest.Ref,new PresetGroupSelection(SettingWriter.Host,new[]{host})),CoreErrorCode.NotAuthorized);
            Ok(f.Operations.Cancel(deny,CancelReason.Requested));
            Assert(Ok(f.UI.GetEffectiveSetting("Artist/Volume",scope)).PlayerJson=="7" && Ok(f.UI.GetEffectiveSetting(host,scope)).PlayerJson==null,
                "Guest's private preset depended on shared authority.");
            f.Authority=true;
            using var plan=Ok(f.UI.PlanPresetImport(data,scope));
            var other=f.Begin("other host change");Ok(f.UI.SetPlayerOverride(other,host,new Revision(0),"5"));Ok(f.Operations.Commit(other));
            var outOfDate=f.Begin("stale host");Fail(f.UI.ApplyPreset(outOfDate,plan.Ref,new PresetGroupSelection(SettingWriter.Host,new[]{host})),CoreErrorCode.StaleRevision);
            Ok(f.Operations.Cancel(outOfDate,CancelReason.Requested));
            using var retry=Ok(f.UI.PlanPresetImport(data,scope));var good=f.Begin("re-preview");
            Ok(f.UI.ApplyPreset(good,retry.Ref,new PresetGroupSelection(SettingWriter.Host,new[]{host})));Ok(f.Operations.Commit(good));
            Assert(Ok(f.UI.GetEffectiveSetting(host,scope)).EffectiveJson=="6","Host re-preview failed to apply the current group.");
            var lost=f.Begin("authority changed");Ok(f.UI.SetPlayerOverride(lost,host,new Revision(2),"7"));f.Authority=false;
            Fail(f.Operations.Commit(lost),CoreErrorCode.NotAuthorized);f.Authority=true;
            var closed=f.Scopes.Open(ScopeKind.Interaction,scope,f.Player.LocalPlayer,"plan");
            using var sub=Ok(f.UI.PlanPresetImport(data,closed));f.Scopes.Close(closed);
            var invalid=f.Begin("old plan");Fail(f.UI.ApplyPreset(invalid,sub.Ref,new PresetGroupSelection(SettingWriter.Personal,new[]{"Artist/Volume"})),CoreErrorCode.ScopeClosed);
            Ok(f.Operations.Cancel(invalid,CancelReason.Requested));
        }
        private static void CheckLegacy(World f)
        {
            var api=f.Files.Bind(f.Creator);Ok(api.RegisterSystemFile(new SystemFileSchema(new LegacyOwnerStorage("OldArtist"),
                "OldPalette",2,new[]{new SystemFileField("enabled",FileValueKind.Boolean)},legacyVersionField:"schemaVersion",legacyMarkers:new[]{"enabled"})));
            string key=Ok(f.Settings.RegisterSetting(new SettingSpec("OldFlag","Old flag",SettingValueKind.Boolean,"true",legacy:new LegacySettingBinding("OldPalette","/enabled"))));
            byte[] file=System.Text.Encoding.UTF8.GetBytes("{\"schemaVersion\":1,\"revision\":4,\"updatedBy\":\"OldArtist\",\"authorityId\":\"OldArtist\",\"updatedUtc\":\"2026-11-01T01:00:00.0000000Z\",\"data\":{\"schemaVersion\":2,\"enabled\":false}}");
            byte[] original=(byte[])file.Clone();var scope=f.Scopes.Root;
            Fail(f.Settings.PlanLegacyImport(new SystemFileId("OldPalette","imports",new OwnerRef(OwnerKind.Player,"B")),file,scope),CoreErrorCode.NotAuthorized);
            using var plan=Ok(f.Settings.PlanLegacyImport(new SystemFileId("OldPalette","imports",f.Creator.LocalPlayer),file,scope));
            Assert(plan.Rows.Single().ProposedJson=="false" && Ok(f.Settings.GetEffectiveSetting(key,scope)).PlayerJson==null,"Previewing a former machine-owned config changed the current account.");
            var operations=f.Coordinator.Bind(f.Creator);var tx=Ok(operations.BeginOperation(new OperationRequest(scope,"confirm legacy",f.Creator.LocalPlayer,"LegacySettings"))).Transaction!;
            Ok(f.Settings.ApplyPreset(tx,plan.Ref,new PresetGroupSelection(SettingWriter.Personal,new[]{key})));Ok(operations.Commit(tx));
            Assert(Ok(f.UI.GetEffectiveSetting(key,scope)).PlayerJson=="false" && file.SequenceEqual(original),"Explicit own-profile legacy import failed or altered its source.");
        }
        private static void CheckRetainedHost(World f)
        {
            var adventure=f.Scopes.Open(ScopeKind.Adventure,f.Scopes.Root,OwnerRef.System,"journey");
            var battle=f.Scopes.Open(ScopeKind.Battle,adventure,OwnerRef.System,"arena");
            var source=new SettingSpec("BattleCap","Battle cap",SettingValueKind.Integer,"4",SettingWriter.Host,requiredScope:ScopeKind.Battle);
            var id=Ok(f.Settings.RegisterSetting(source));
            var tx=f.Begin("host cap",battle);Ok(f.UI.SetPlayerOverride(tx,id,new Revision(0),"8"));Ok(f.Operations.Commit(tx));
            Ok(f.Settings.UnregisterSetting(id));
            f.Authority=false;
            var orphan=Ok(f.UI.ListSettings(battle)).Single(s=>s.Key==id);
            Assert(orphan.Writer==SettingWriter.Host && orphan.PlayerJson=="8" && !orphan.CanWrite && !orphan.DeclarationAvailable,"Orphaned host state lost its origin or permissions.");
            Assert(!Ok(f.UI.ListSettings(adventure)).Any(s=>s.Key==id),"Battle-only retained values leaked to another scope.");
            var refused=f.Begin("guest clear",battle);Fail(f.UI.ClearPlayerOverride(refused,id,orphan.Revision),CoreErrorCode.NotAuthorized);Ok(f.Operations.Cancel(refused,CancelReason.Requested));
            Fail(f.Settings.RegisterSetting(new SettingSpec("BattleCap","Fake personal",SettingValueKind.Integer,"4")),CoreErrorCode.Conflict);
            f.Authority=true;Ok(f.Settings.RegisterSetting(source));
            Assert(Ok(f.UI.GetEffectiveSetting(id,battle)).EffectiveJson=="8","Returning host provider lost its existing shared value.");
            Ok(f.Settings.UnregisterSetting(id));var reset=f.Begin("host clears orphan",battle);
            Ok(f.UI.ClearPlayerOverride(reset,id,orphan.Revision));Ok(f.Operations.Commit(reset));
            Assert(!Ok(f.UI.ListSettings(battle)).Any(s=>s.Key==id),"Authorized host could not clear orphaned state.");
            f.Scopes.Close(adventure);
        }
        private static void CheckProfileSwitch(World f)
        {
            var scope=f.Scopes.Root;var original=f.Scopes.LocalPlayer;
            var previous=Ok(f.UI.BeginPreview("preview","Artist/Skin","Art/Gold",scope,new Revision(2)));
            f.Scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"B");
            f.Service.RefreshProfile();
            Assert(Ok(f.UI.GetEffectiveSetting("Artist/Volume",scope)).PlayerJson==null,"Profile B saw A's private setting.");
            f.Scopes.LocalPlayer=original;f.Service.RefreshProfile();
            Fail(f.UI.CompletePreview(previous),CoreErrorCode.ScopeClosed);
            Assert(Ok(f.UI.GetEffectiveSetting("Artist/Volume",scope)).PlayerJson=="7","Returning to A lost its preference.");
        }
    }
}
