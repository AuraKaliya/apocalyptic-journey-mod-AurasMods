#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Aura.Core.Registration;
using Aura.Core.State.Transactions;

namespace Aura.Adventure.Tests
{
    public static class AdventureModeContractChecks
    {
        private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new Exception(result.Error.Code+" "+result.Error.Message);
        private static void Check(bool condition,string reason){if(!condition)throw new Exception(reason);}
        public static void Run(string root)
        {
            ModeSnapshotChecks.Run();
            AdventureSaveChecks.Run(Path.Combine(root,"indexed"));
            RoomSaveChecks.Run();
            var s=new ScopeCatalog("mode-test",1,Console.WriteLine);
            var registry=new RegistrationRegistry(s.Contains,AdventureModePoints.All);var ops=new OperationCoordinator(root,Console.WriteLine);
            var a=new SessionAccess(s,"AtlasA","Provider",Console.WriteLine);var b=new SessionAccess(s,"AtlasB","RoomUI",Console.WriteLine);
            var host=new SessionAccess(s,"Core","Modes",Console.WriteLine);var w=new AdventureModeService(s,registry,ops,host,root,Console.WriteLine);
            var saves=w.BindSaves(a,null!);
            var otherSaves=w.BindSaves(new SessionAccess(s,"AtlasA","Other",Console.WriteLine),null!);
            Ok(saves.RegisterSaveType("Standard",AdventureSaveKind.Adventure,1));
            Ok(saves.RegisterSaveType("Standard",AdventureSaveKind.Adventure,1));
            Check(!otherSaves.RegisterSaveType("Standard",AdventureSaveKind.Adventure,1).IsSuccess&&
                !otherSaves.GetSaveSummary("Standard").IsSuccess&&!saves.RegisterSaveType("Standard",AdventureSaveKind.World,2).IsSuccess&&
                !saves.RegisterSaveType("Next",AdventureSaveKind.Adventure,2).IsSuccess,"save declaration conflict or unsupported version");
            s.Authority=()=>false;
            Check(saves.GetSaveStatus("Standard").Error.Code==CoreErrorCode.NotAuthorized,"guest gained the host slot");
            s.Authority=()=>true;
            var api=w.Bind(a);var front=w.Bind(b);w.SaveIdentity=()=>"first-save";string active="Normal";w.CurrentMode=()=>Aura.Core.Adventure.Modes.NativeModes.SaveIdentityResult.FromMode(active);w.IsDefinition=(slot,id)=>id!="missing";
            var room=s.Open(ScopeKind.Lobby,s.Root,OwnerRef.System,"two");var advent=s.Open(ScopeKind.Adventure,s.Root,OwnerRef.System,"run");
            StartEquipmentChecks.Run(room,a);
            var receipts=new AdventureModeService.OrdinaryReceipts();
            receipts.Remember(room,"first-save","me","A","source-A-choice",null);
            receipts.Remember(room,"first-save","me","B","source-B-choice",null);
            Check(receipts.Read(room,"first-save","me","A","source-A-choice")?.IsSuccess==true&&
                receipts.Read(room,"first-save","me","B","source-B-choice")?.IsSuccess==true&&
                receipts.Read(room,"first-save","me","A","different")?.IsSuccess==false&&
                receipts.Read(advent,"first-save","me","A","source-A-choice")==null,"A/B/A replays keep both original receipts scoped to the room");
            receipts.Clear();
            Check(receipts.Read(room,"first-save","me","A","source-A-choice")==null,"leaving the original room retires its receipts");
            active="OtherMod";
            Check(Ok(api.GetModePlan(room)).IsExternal&&w.SnapshotNetwork(room,s.LocalPlayer.Id)["mode"].Contains("OtherMod"),
                "an external native mode must pass through and reach remote peers");
            active="AuraMode.Absent.Unavailable";
            Check(!api.GetModePlan(room).IsSuccess&&w.SnapshotNetwork(room,s.LocalPlayer.Id)["mode"].Contains("Absent"),
                "a managed save missing its provider must remain protected on both sides");
            active="Normal";
            var sections=new[]{new ModeSectionSpec(ModeSection.Opening,ModeBehavior.Modify),new ModeSectionSpec(ModeSection.Shop,ModeBehavior.Replace,"shop"),
                new ModeSectionSpec(ModeSection.Map,ModeBehavior.Inherit),new ModeSectionSpec(ModeSection.Ending,ModeBehavior.Modify,"finish")};
            StartField[] Fields()=>new[]{new StartField(StartSlot.Career,new[]{new StartOption("mage",new[]{"career_1"}),new StartOption("knight",new[]{"career_2"})},defaultOption:"mage"),
                new StartField(StartSlot.Familiar,new[]{new StartOption("owl",new[]{"partner_1"})},false,defaultOption:"owl"),
                new StartField(StartSlot.Deck,new[]{new StartOption("red",new[]{"card_1","card_1"},3),new StartOption("blue",new[]{"card_2"},1)},drawIfUnselected:true),
                new StartField(StartSlot.Relics,new[]{new StartOption("none",Array.Empty<string>())},defaultOption:"none")};
            ModeSpec Spec(string title)=>new ModeSpec("Test",title,"Normal",sections,Fields());
            var handle=Ok(api.RegisterMode(s.Root,Spec("Test mode")));Check(ReferenceEquals(Ok(api.RegisterMode(s.Root,Spec("Test mode"))),handle),"equivalent registration");
            Check(!api.RegisterMode(s.Root,Spec("Changed")).IsSuccess,"silent mode override");Ok(front.RegisterMode(s.Root,Spec("Other mode")));Check(Ok(api.ListModes(room)).Count==2,"provider collision");
            Check(!api.RegisterMode(s.Root,new ModeSpec("Empty","Empty","Normal",sections,new[]{new StartField(StartSlot.Deck,Array.Empty<StartOption>())})).IsSuccess,"empty required pool");
            var plain=Ok(api.ListModes(room)).Single(p=>p.Provider=="AtlasA");
            var presentation=plain.Spec.WithMapControls(new[]{"AtlasA/Snapshot","AtlasA/Snapshot"},"AtlasA/Return");
            Check(plain.Spec.MapFeatures.Count==0&&!api.RegisterMode(s.Root,presentation).IsSuccess,"Map presentation silently replaced an existing declaration.");
            handle=Ok(api.UpdateMode(handle,handle.Revision,presentation));
            var decorated=Ok(api.ListModes(room)).Single(p=>p.Provider=="AtlasA");
            var restored=(ModeSpec)RegistrationData.Thaw(RegistrationData.Freeze(decorated.Spec),typeof(ModeSpec))!;
            Check(plain.Spec.MapFeatures.Count==0&&plain.Spec.EvacuationIcon=="","Updating a mode must preserve the previous snapshot.");
            Check(decorated.Revision.Equals(plain.Revision)&&restored.MapFeatures.SequenceEqual(new[]{"AtlasA/Snapshot"})&&
                restored.EvacuationIcon=="AtlasA/Return","Map controls changed the save revision or failed to round trip.");
            var stamp=AdventureModeService.GameplayFields(Newtonsoft.Json.Linq.JObject.FromObject(restored));
            Check(stamp["MapFeatures"]==null&&stamp["EvacuationIcon"]==null,"Presentation entered the original ending stamp.");
            active=decorated.ModeId;
            Ok(api.RegisterModeHandler(s.Root,"shop","1",d=>Result<ModeDecision>.Success(new ModeDecision(false,"event","event_2"))));
            Ok(api.RegisterModeHandler(s.Root,"finish","1",d=>Result<ModeDecision>.Success(new ModeDecision(false,terminal:true))));
            var plan=Ok(api.GetModePlan(room));Check(w.Decide(plan,ModeSection.Shop,"RpcLoadMap","build","shop").NodeId=="event_2","replaced consumed node");
            Check(w.Decide(plan,ModeSection.Map,"ShowMapSelect").CallBase&&w.Decide(plan,ModeSection.Ending,"WinTheGame").Terminal==true,"inherit and modify");
            var cmds=ops.Bind(b);
            IWriteTransaction Begin()=>Ok(cmds.BeginOperation(new OperationRequest(room,Guid.NewGuid().ToString("N"),s.LocalPlayer,"Prepare"))).Transaction!;
            var old=Ok(front.GetStartOptions(room,s.LocalPlayer));var tx=Begin();Ok(front.SetStartChoice(tx,s.LocalPlayer,old.Revision,StartSlot.Career,"knight"));
            Check(Ok(cmds.Commit(tx)).Status==OperationStatus.Committed,"host selection");
            var denied=Begin();Check(!front.SetStartChoice(denied,s.LocalPlayer,old.Revision,StartSlot.Career,"mage").IsSuccess,"stale selection");
            var now=Ok(front.GetStartOptions(room,s.LocalPlayer));Check(!front.SetStartChoice(denied,s.LocalPlayer,now.Revision,StartSlot.Familiar,"owl").IsSuccess,"foreign mode-owned option");
            var prepared=Ok(w.Prepare(s.LocalPlayer,true));Check(prepared.Fields[StartSlot.Career].Definitions.Single()=="career_2" && prepared.Fields[StartSlot.Deck].Definitions.Count>0,"server-selected physical start assets");
            var other=Ok(w.Prepare(new OwnerRef(OwnerKind.Player,"other"),true));Check(other.Fields[StartSlot.Career].Definitions.Single()=="career_1","separate per-player options");
            var mine=w.SnapshotNetwork(room,s.LocalPlayer.Id);var theirs=w.SnapshotNetwork(room,"other");var visitor=w.SnapshotNetwork(room,"outsider");
            Check(mine.ContainsKey("member."+s.LocalPlayer.Id)&&!mine.ContainsKey("member.other")&&theirs.ContainsKey("member.other")&&!theirs.ContainsKey("member."+s.LocalPlayer.Id)&&visitor.Keys.SequenceEqual(new[]{"mode"}),"private selections reached another connection");
            var revised=Ok(api.UpdateMode(handle,handle.Revision,Spec("Revised")));Check(Ok(api.GetModePlan(advent)).Spec.Title=="Test mode","in-flight mode plan changed");Ok(api.UnregisterMode(revised,revised.Revision));
            Check(Ok(api.GetModePlan(advent)).Spec.Title=="Test mode","in-flight mode disappeared after unregister");
            var receipt=new StartResult(active,s.LocalPlayer,false,"career_2","partner_1",new[]{"card_1"},Array.Empty<string>(),prepared.Identity);
            w.Actual(receipt);w.Actual(receipt);Check(Ok(front.GetStartResult(advent,s.LocalPlayer)).ActionId==prepared.Identity,"idempotent start result");
            active="Normal";w.SaveIdentity=()=>"different";Check(Ok(api.GetModePlan(advent)).Provider=="Game","normal mode did not restore");
            var required=new ModeSpec("Required","Required","Normal",Array.Empty<ModeSectionSpec>(),new[]{new StartField(StartSlot.Deck,new[]{new StartOption("cards",new[]{"card_1"})})});
            Ok(api.RegisterMode(s.Root,required));active="AuraMode.AtlasA.Required";var starter=Begin();Ok(front.SetStartChoice(starter,s.LocalPlayer,new Revision(1),StartSlot.Deck,"cards"));Ok(cmds.Commit(starter));
            Check(!w.AuthorizeStart(new[]{s.LocalPlayer,new OwnerRef(OwnerKind.Player,"not-ready")}).IsSuccess&&!Ok(front.GetStartOptions(room,s.LocalPlayer)).Locked,"invalid second member partly consumed group");
            Ok(w.AuthorizeStart(new[]{s.LocalPlayer}));Check(Ok(front.GetStartOptions(room,s.LocalPlayer)).Locked,"corrected launch did not lock actual fields");
            w.Close();Console.WriteLine("Modes passed independent registration, per-player/start scopes, locked and stale fields, stable weighted pool, mode dispatch, original save and distinct new adventure.");
        }
    }
}
