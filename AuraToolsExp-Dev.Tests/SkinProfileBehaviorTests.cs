using AuraShared.Core;
using AuraSkin.Shared.Services;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.PresetLibrary;
using AuraToolsExp.Dll.Features.Skin;
using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.Modules;
using Newtonsoft.Json.Linq;

internal static partial class AuraToolsTestSuite
{
    public static void TestSkinProfiles()
    {
        var receiver=new SkinSyncOrdering();var room=Guid.NewGuid().ToString("N");
        Assert(receiver.Accept(room,"a",2)&&!receiver.Accept(room,"a",2)&&!receiver.Accept(room,"a",1),"skin receiver rejects duplicate and reordered owner snapshots");
        Assert(receiver.Accept(room,"b",1)&&!receiver.Accept(Guid.NewGuid().ToString("N"),"a",3),"owner sequences are independent and foreign room snapshots are rejected");
        receiver.KeepPlayers(new[]{"b"});Assert(!receiver.HasVersionedState("a"),"departed peers release skin receipt state");
        receiver.Reset();Assert(receiver.Accept(Guid.NewGuid().ToString("N"),"a",1),"a new room can bind after lifecycle reset");
        var server=new SkinSyncServerOrdering();var connection=new object();var epoch=Guid.NewGuid().ToString("N");
        Assert(server.Accept("a",connection,epoch,1)&&!server.Accept("a",connection,epoch,1)&&!server.Accept("a",connection,Guid.NewGuid().ToString("N"),2),"server rejects stale client submissions and epoch swaps on a live connection");
        Assert(server.Accept("a",new object(),Guid.NewGuid().ToString("N"),1),"an authenticated reconnect starts a fresh sender stream");
        AuraSharedConfigStore.ResetForTests();AuraToolsConfigService.ResetSkinTestStore();SkinSelectionStore.Load();
        var settings=AuraToolsConfigService.Skin;
        settings.ResourceOverrides["missing:role:skin"]=true;
        Assert(SkinOverrideMigrationPolicy.Merge(settings,new[]{new KeyValuePair<string,Dictionary<string,bool>>("role",new(){{"missing:role:skin",false}})})
            &&!settings.ResourceOverrides["missing:role:skin"]&&settings.LegacyOverrideCleanup.Contains("role"),"migration preserves former effective state and records durable cleanup");
        settings.ResourceOverrides["missing:role:skin"]=true;
        Assert(!SkinOverrideMigrationPolicy.Merge(settings,new[]{new KeyValuePair<string,Dictionary<string,bool>>("role",new(){{"missing:role:skin",false}})})&&settings.ResourceOverrides["missing:role:skin"],"retired scoped override cannot reapply after migration");
        AuraToolsConfigService.SaveSkin();SkinSelectionStore.Set("career_1","Owner:career_1:summer");
        var codec=new AuraSkinConfigCodec();var preset=codec.Export();
        settings.ResourceOverrides["missing:role:skin"]=false;AuraToolsConfigService.SaveSkin();SkinSelectionStore.Set("career_1","");
        codec.Commit(codec.Inspect(preset,5,5).NormalizedPayload);
        Assert(AuraToolsConfigService.Skin.IsCandidateEnabled("missing:role:skin")&&SkinSelectionStore.Get("career_1")=="Owner:career_1:summer","preset restores both candidate enablement and saved selection");
        var old=codec.Export();old.Remove("selectedSkins");old["syncRemote"]=false;
        codec.Commit(codec.Inspect(old,3,1).NormalizedPayload);
        Assert(SkinSelectionStore.Get("career_1")=="Owner:career_1:summer"&&!AuraToolsConfigService.Skin.SyncRemote,"old preset leaves actual selection untouched");
        var incoming=codec.Export();incoming["selectedSkins"]!["AbsentMod_role"]="AbsentMod:AbsentMod_role:skin";
        var rollback=codec.CaptureRollback(incoming);codec.Commit(incoming);codec.Commit(rollback);
        Assert(SkinSelectionStore.Get("AbsentMod_role")=="","outer preset rollback removes choices introduced for absent roles");
        var malformed=codec.Export();malformed["selectedSkins"]=new JObject{{"career_1",12}};
        Assert(!codec.Inspect(malformed,5,5).Compatible,"invalid selection is rejected before writes");
        var desired=codec.Export();desired["enabled"]=false;desired["selectedSkins"]!["career_1"]="different";
        var prior=SkinSelectionStore.Snapshot();
        AuraSharedConfigStore.FailWriteAttempts.Add(AuraSharedConfigStore.WriteAttempts+3);
        bool failed=false;try{codec.Commit(desired);}catch(IOException){failed=true;}
        Assert(failed&&AuraToolsConfigService.Skin.Enabled&&SkinSelectionStore.Get("career_1")==prior["career_1"],"settings failure restores the committed selection and settings");
        // Simulate a process exit after the prepared commit reached disk, before either store changed.
        var journal=AuraSharedConfigStore.ReadOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,"SkinProfileCommit.json",new SkinProfileCommit());
        AuraSharedConfigStore.WriteOwner(AuraToolsIds.ModId,AuraToolsPaths.ConfigSystem,"SkinProfileCommit.json",new SkinProfileCommit
        {Settings=new AuraToolsSkinSettings{Enabled=false,OverrideMigrationVersion=1},Selections=new(){{"career_17","native://BaseGame/career_1"}}},journal.Revision);
        AuraToolsSkinProfile.Recover();SkinSelectionStore.Load();AuraToolsConfigService.ResetSkinTestStore();AuraToolsSkinProfile.Recover();
        Assert(!AuraToolsConfigService.Skin.Enabled&&SkinSelectionStore.Get("career_1")==""&&SkinSelectionStore.Get("career_17")=="native://BaseGame/career_1","interrupted commit drains once and survives reload");
        var snapshot=SkinSelectionStore.Snapshot();snapshot.Clear();
        Assert(SkinSelectionStore.Get("career_17").Length>0,"selection capture is detached from mutable state");
        AuraSharedConfigStore.FailNextWriteForTests=true;
        failed=false;try{SkinSelectionStore.Set("career_17","");}catch(IOException){failed=true;}
        Assert(failed&&SkinSelectionStore.Get("career_17").Length>0,"failed shared write does not publish a fictitious selection");
        AuraSharedConfigStore.ResetForTests();AuraToolsConfigService.ResetSkinTestStore();SkinSelectionStore.Load();
    }
}
