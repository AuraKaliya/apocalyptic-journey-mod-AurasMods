using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Data.Save;
using Newtonsoft.Json;
using UnityEngine;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;
public static partial class BattleCaptureRuntime
{
    public static BattleCaptureResult CaptureCurrent()
    {
        var ui=UnityEngine.Object.FindObjectsByType<FightUI>(FindObjectsSortMode.None).SingleOrDefault(view=>view.gameObject.activeInHierarchy);
        return ui!=null?Capture():CaptureAdventure();
    }
    public static BattleCaptureResult CaptureAdventure()
    {
        if(mainThread==0||Thread.CurrentThread.ManagedThreadId!=mainThread)throw new InvalidOperationException("Adventure capture requires the initialized main thread.");
        var watch=Stopwatch.StartNew();var runtime=Raw(typeof(Singleton<GameRuntimeData>),"Instance")??throw new InvalidOperationException("No runtime is loaded.");var role=Raw(runtime,"roleTable")??throw new InvalidOperationException("No adventure role is loaded.");var save=Raw(typeof(GameSaveManager),"NowSave")??throw new InvalidOperationException("No ordinary save is loaded.");
        var map=Raw(typeof(MapManager),"Instance")??throw new InvalidOperationException("No map is loaded.");if(Raw(map,"ModeMapManager") is not Witch.NormalMapManager)throw new NotSupportedException("This capture entry requires the ordinary map mode.");
        if(!ReferenceEquals(role,roleIdentity)){roleIdentity=role;identities=new CaptureIdentityTable();runId=Guid.NewGuid().ToString("N");fightIdentity=null;hostBattleSession=0;revision=0;previous="";}
        assemblyHashes??=NativeHashes();var pass=new NativeCapturePass(identities,assemblyHashes);var snapshot=pass.ReadAdventure(role,runtime,save,map,new ExecutionStamp(runId,"outside-battle","manual-adventure-capture",revision));
        if(!ReferenceEquals(Raw(runtime,"roleTable"),role)||!ReferenceEquals(Raw(typeof(GameSaveManager),"NowSave"),save))throw new InvalidOperationException("Adventure ownership changed during capture.");
        var fingerprint=SnapshotCodec.SemanticFingerprint(snapshot);if(fingerprint!=previous){previous=fingerprint;revision++;var state=snapshot.Fork();state.Execution=new ExecutionStamp(runId,"outside-battle","manual-adventure-capture",revision);snapshot=state.Build();}
        var bytes=SnapshotCodec.Encode(snapshot);pass.Document.SnapshotBase64=Convert.ToBase64String(bytes);pass.Document.SnapshotSha256=Hash(bytes);pass.Document.SemanticFingerprint=fingerprint;pass.Document.CapturedUtc=DateTime.UtcNow.ToString("O");pass.Document.AsyncInventory=NativeAsyncInventory.Capture(assemblyHashes["UniTask"],pass.ExistingWorldEntity,pass.SelectionGraphRoots);pass.Document.CaptureMilliseconds=watch.Elapsed.TotalMilliseconds;pass.Document.Provenance["surface"]="ordinary-adventure-read-only";return new BattleCaptureResult(snapshot,pass.Document);
    }
}

internal sealed partial class NativeCapturePass
{
    internal BattleSnapshot ReadAdventure(object role,object runtime,object save,object map,ExecutionStamp stamp)
    {
        adventure[NativeDifficultyPrograms.CultureField]=StateValue.Text(CultureInfo.CurrentCulture.Name);
        CopyScalars(role,adventure,"role/","san","maxSan","IsStarted","isDead","IsMoveOn","MoneyMultiplier","BuyBlessCount","MaxAlCardCount","SpecialCount","CardCount","CardBottomCount","CardTopCount","MainVarUpperBound","SecondaryVarUpperBound","OtherVarUpperBound","InHighTide");
        CopyMap(ReadField(role,"SkillTime"),adventure,"skillTime/");CopyMap(ReadField(role,"VarsMap"),adventure,"role/vars/");CopyMap(ReadField(role,"SpecialVarMap"),adventure,"role/special/");CopyMap(ReadField(runtime,"Gain"),adventure,"account/gain/");PutScalar(adventure,"account/Truth",ReadField(runtime,"Truth"));
        adventure["integerMaps/skillTime"]=StateValue.Reference(ReadField(role,"SkillTime") is Dictionary<string,int> skillMap?CaptureIntegerMap(skillMap):0);adventure["stringMaps/special"]=StateValue.Reference(ReadField(role,"SpecialVarMap") is IDictionary<string,string> specials?CaptureStringMap(specials):0);
        adventure["account/runtime"] = StateValue.Reference(CaptureRuntimeData(runtime));
        CopyScalars(save,adventure,"save/","HardLevel","isCheat","modeType","Level","Seed");CopyMap(ReadField(save,"GameVars"),adventure,"save/gameVars/");
        foreach(var group in new[]{("relicList",EntityKind.Relic,"relics"),("WithoutArmedRelicList",EntityKind.Relic,"unarmedRelics"),("blessingConfigs",EntityKind.Blessing,"blessings")})DataList(role,group.Item1,group.Item2,adventure,group.Item3,1);
        DataList(save,"HardTags",EntityKind.Difficulty,adventure,"hardTags",1);DataList(save,"SlotTags",EntityKind.Difficulty,adventure,"slotTags",1);var career=ReadField(role,"Career");if(career!=null)adventure["career"]=StateValue.Reference(Data(career,EntityKind.StateBlock,1));
        Zone(role,"cardList",CardZoneKind.PermanentDeck,1);Zone(role,"UnCardList",CardZoneKind.Reserve,1);foreach(var zone in new[]{CardZoneKind.Draw,CardZoneKind.Hand,CardZoneKind.Discard,CardZoneKind.Exhausted,CardZoneKind.InPlay,CardZoneKind.PendingCreation})zones.Add(new CardZone(1,zone,Array.Empty<long>()));
        // These describe absent battle objects, rather than defaulting an unavailable live object.
        battle["capture/ordinaryAdventure"]=StateValue.Boolean(true);battle["localPlayer"]=StateValue.Reference(0);battle["fight/present"]=StateValue.Boolean(ReadField(typeof(FightManager),"Instance")!=null);battle["fight/fightType"]=StateValue.Int64(0);battle["ui/present"]=StateValue.Boolean(false);battle["ui/isWin"]=StateValue.Boolean(false);battle["ui/NeedUpdateCardMsg"]=StateValue.Boolean(false);battle["ui/NowAnimation"]=StateValue.Boolean(false);
        battle["network/serverActive"]=StateValue.Boolean(Mirror.NetworkServer.active);battle["network/playerIsServer"]=StateValue.Boolean(PlayerManager.Instance!=null&&PlayerManager.Instance.isServer);battle["network/connectionCount"]=StateValue.Int32(Mirror.NetworkServer.connections.Count);battle["transport/sender"]=StateValue.Text(PlayerManager.Instance?.PlayerId??"");
        foreach(var queue in new[]{"eventList","targetList","processingEventList","processingTargetList"}){battle["pending/"+queue+"/count"]=StateValue.Int32(0);battle["pending/"+queue+"/records"]=StateValue.References(Array.Empty<long>());}battle["pending/dirtyStatusSync/count"]=StateValue.Int32(0);
        foreach(var list in new[]{"statusOrder","roster/enemies","roster/players","skills","blessingRuntimeConfigs"})battle[list]=StateValue.References(Array.Empty<long>());
        foreach(var key in new[]{"script/deckUiSelectBusy","deckUiOpen","ui/InIEn","card/canUse"})interaction[key]=StateValue.Boolean(false);
        PutScalar(interaction,"script/deckUiSelectBusy",ReadField(typeof(ScriptExecutor),"deckUiSelectBusy"));battle["scene/breaks"]=StateValue.Boolean(GameObject.Find("Breaks")!=null);battle["scene/gameEntry"]=StateValue.Boolean(false);battle["ui/topBarPresent"]=StateValue.Boolean(Witch.UI.UIManager.Instance.GetUI<TopBarUI>("TopBarUI")!=null);
        battle["presentation/unityPlayerHash"]=StateValue.Text(Document.NativeAssemblies["UnityPlayer"]);battle["presentation/gameSpeed"]=StateValue.Float32(GameSpeed.Multiplier);battle["runtime/zlinqHash"]=StateValue.Text(Document.NativeAssemblies["ZLinq"]);battle["clock/frame"]=StateValue.Int32(Time.frameCount);battle["clock/scaledTime"]=StateValue.Float32(Time.time);battle["clock/unscaledTime"]=StateValue.Float32(Time.unscaledTime);battle["dice/check"]=StateValue.Reference(0);battle["dice/default"]=StateValue.Reference(0);
        foreach(DataType type in Enum.GetValues(typeof(DataType)))battle["dataType/"+(int)type]=StateValue.Text(type.ToString());
        CaptureAdventure(role,runtime,save,1);CaptureListeners(null,1);CaptureAdventurePanels(role);CaptureAdventureRandom(map);CaptureCompilerStatics();CaptureChatState();
        entities[1]=new StateEntity(1,EntityKind.Adventure,"native:adventure",0,StateLifetime.Adventure,adventure);entities[2]=new StateEntity(2,EntityKind.Battle,"native:no-active-battle",0,StateLifetime.Battle,battle);entities[3]=new StateEntity(3,EntityKind.Interaction,"native:interaction",0,StateLifetime.Continuation,interaction);entities[4]=new StateEntity(4,EntityKind.ControlBudget,"manual:no-controller",0,StateLifetime.Adventure,new Dictionary<string,StateValue>{["controllerPresent"]=StateValue.Boolean(false)});
        var rules=new RuleIdentity(BattleCaptureRuntime.HashText(JsonConvert.SerializeObject(Document.NativeAssemblies)),BattleCaptureRuntime.HashText("AuraToolsExp/native-diagnostic/v22"),BattleCaptureRuntime.HashText("unverified-scenario"));return new BattleSnapshot(rules,stamp,frames.Count>0?DecisionBoundary.Selection:DecisionBoundary.AdventureTransition,entities.Values,zones,streams,aliases,frames);
    }
    private void CaptureAdventureRandom(object map)
    {
        var pool=ReadField(typeof(TempDataManager),"seeds")as float[]??throw new NotSupportedException("The existing random pool is unavailable.");var bytes=new byte[checked(pool.Length*4)];Buffer.BlockCopy(pool,0,bytes,0,bytes.Length);var hash=BattleCaptureRuntime.Hash(bytes);Document.Blobs[hash]=Convert.ToBase64String(bytes);battle["randomPoolFormat"]=StateValue.Symbol("float32-le");battle["randomPoolLength"]=StateValue.Int32(pool.Length);
        foreach(var die in adventureDice)CaptureDice(die.Dice,die.Alias,hash);var mode=ReadField(map,"ModeMapManager")!;var now=ReadField(mode,"NowDice");if(now!=null)CaptureDice(now,"map",hash);CaptureIntegerRandom(UnityEngine.Random.state,"unity","unity-state-raw");var fight=ReadField(typeof(FightManager),"Instance");if(fight!=null){foreach(var name in new[]{"CheckDice","DefaultDice"}){var die=ReadField(fight,name);if(die==null)continue;CaptureDice(die,name=="CheckDice"?"fight/check":"fight/default",hash);battle["dice/"+(name=="CheckDice"?"check":"default")]=StateValue.Reference(CaptureDiceObject(die));}CopyMap(ReadField(fight,"TempVarsMap"),battle,"temporaryAttributes/");}battle["dice/callbackType"]=StateValue.Text(typeof(Action<Dice.State>).FullName!);
    }
}
