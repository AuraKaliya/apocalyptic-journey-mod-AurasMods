using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.MatchRecords;
using AuraToolsExp.Dll.Modules;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Witch;
using Witch.UI;
using Witch.UI.Window;

namespace SinglePlayerGameProbe;

public sealed partial class Probe
{
    private IEnumerator Settings()
    {
        var service = Tools("PresetLibrary.AuraPresetLibraryService");
        var checkpoint = Path.Combine(Output, "settings-first.json");
        if (Environment.GetCommandLineArgs().Contains("-aura-probe-launch=1"))
        {
            var previous = JObject.Parse(File.ReadAllText(checkpoint));
            foreach (var name in previous["checks"]!.Values<string>().OfType<string>()) checks.Add(name);
            Check(!AuraToolsConfigService.Logging.Enabled && !AuraToolsConfigService.MatchExperience.CardRefresh.Enabled
                && AuraToolsConfigService.MatchExperience.Feast.MaxBatchCount == 7, "native settings survive a real game process restart");
            var savedPreset = previous["path"]!.Value<string>()!;
            Check(File.Exists(savedPreset) && (bool)Read(Call(service, "Inspect", savedPreset)!, "Compatible")!, "native preset survives a real game process restart");
            details["restartPending"] = false;
            details["restartedProcess"] = true;
            yield break;
        }
        stage = "preset and settings";
        AuraToolsConfigService.Logging.Enabled = false;
        AuraToolsConfigService.MatchExperience.CardRefresh.Enabled = false;
        AuraToolsConfigService.MatchExperience.Feast.MaxBatchCount = 7;
        AuraToolsConfigService.SaveLogging(); AuraToolsConfigService.SaveMatchExperience();
        var path = (string)Call(service, "CreateFromCurrent", "实机单机验收", new[] { AuraToolModuleIds.FileLogging, AuraToolModuleIds.CardRefresh, AuraToolModuleIds.Feast }, true)!;
        Check(File.Exists(path), "native preset creation writes an owned document");
        AuraToolsConfigService.Logging.Enabled = true;
        AuraToolsConfigService.MatchExperience.CardRefresh.Enabled = true;
        AuraToolsConfigService.MatchExperience.Feast.MaxBatchCount = 3;
        AuraToolsConfigService.SaveLogging(); AuraToolsConfigService.SaveMatchExperience();
        var inspection = Call(service, "Inspect", path)!;
        Check((bool)Read(inspection, "Compatible")!, "native preset preflight accepts its own module payloads");
        Call(service, "Apply", inspection);
        Check(!AuraToolsConfigService.Logging.Enabled && !AuraToolsConfigService.MatchExperience.CardRefresh.Enabled
            && AuraToolsConfigService.MatchExperience.Feast.MaxBatchCount == 7, "native preset apply restores three module settings");
        var duplicated = (string)Call(service, "Duplicate", path)!;
        Check(duplicated != path && File.Exists(duplicated), "native preset duplicate creates an independent document");
        var renamed = (string)Call(service, "Rename", duplicated, "单机验收副本")!;
        Check(JObject.Parse(File.ReadAllText(renamed))["displayName"]!.Value<string>() == "单机验收副本", "native preset rename persists its display name");
        var imported = (string)Call(service, "Import", path)!;
        Check(File.Exists(imported) && imported != path, "native preset import creates an independent owned copy");
        var invalid = JObject.Parse(File.ReadAllText(path)); invalid["minimumReaderVersion"] = 999;
        var invalidPath = Path.Combine(Output, "future-format.aurapreset.json"); File.WriteAllText(invalidPath, invalid.ToString());
        Check(!(bool)Read(Call(service, "Inspect", invalidPath)!, "Compatible")!, "native preset preflight rejects an unsupported reader requirement");
        Call(service, "Delete", renamed);
        Check(!File.Exists(renamed) && File.Exists(path), "native preset deletion preserves the original document");
        var root = AuraToolsConfigService.DataRootDirectory;
        Check(Path.GetFullPath(root).StartsWith(Path.GetFullPath(Application.dataPath) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "production settings use the isolated game data root");
        details["preset"] = new { path, imported, root };
        details["restartPending"] = true;
        File.WriteAllText(checkpoint, JsonConvert.SerializeObject(new { path, checks }, Formatting.Indented));
        yield return null;
    }
    private object? LatestRecord()
    {
        var database = Read(Tools("MatchRecords.Storage.MatchRecordStorage"), "Database")!;
        var page = Call(database, "LoadPage", "Auto", 0L, 30)!;
        return ((IEnumerable)Read(page, "Items")!).Cast<object>().FirstOrDefault();
    }
    private RoleTable? recordedRole;
    private string RoleSignature() => JsonConvert.SerializeObject(new
    {
        career = (recordedRole ?? RoleTable.Instance).Career.data["Id"], maxHp = (recordedRole ?? RoleTable.Instance).MaxSan,
        cards = (recordedRole ?? RoleTable.Instance).cardList.Select(card => new { card.InstanceID, id = card.data["Id"] }),
        vars = (recordedRole ?? RoleTable.Instance).SpecialVarMap
    });
    private IEnumerator Replay()
    {
        stage = "enable production recording";
        AuraToolsConfigService.MatchExperience.MatchRecords.Enabled = true;
        AuraToolsConfigService.MatchExperience.MatchRecords.Replay.Enabled = true;
        AuraToolsConfigService.SaveMatchExperience();
        yield return Until(() => AuraToolsMatchRecordsRuntime.StorageReady, "record storage", 30);
        yield return Bootstrap(); yield return Battle();
        var previousLoop = AudioManager.Instance.bgmSource.loop;
        var loopClip = AudioClip.Create("AuraAcceptanceLoop", 12_000, 1, 48_000, false);
        var loopSamples = Enumerable.Range(0, 12_000).Select(index => (float)(.15 * Math.Sin(index * 2 * Math.PI * 440 / 48_000))).ToArray();
        Check(typeof(AudioClip).GetMethod("SetData", new[] { typeof(float[]), typeof(int) })!
            .Invoke(loopClip, new object[] { loopSamples, 0 }) is true, "native loop audio fixture owns measured sound samples");
        AudioManager.Instance.bgmSource.loop = true;
        AudioManager.Instance.PlayBGMList(new List<AudioClip> { loopClip }, "AuraAcceptanceLoop");
        foreach (var enemy in EnemyManager.Instance.enemyList.Where(value => value != null))
        { enemy.Status.MaxHp = 1000; enemy.Status.CurHp = 1000; }
        yield return Play("card_2"); yield return Play("card_1");
        UIManager.Instance.GetUI<FightUI>("FightUI").onChangeTurnBtn();
        yield return Until(() => FightManager.Instance.fightType != FightType.Player, "native enemy turn", 20);
        yield return Until(Ready, "next native player turn", 50);
        yield return Play("card_2");
        yield return Screenshot("recorded-combat");
        yield return ExitBattle();
        AudioManager.Instance.bgmSource.loop = previousLoop;
        UnityEngine.Object.Destroy(loopClip);
        yield return Until(() => LatestRecord() != null, "persisted native recording", 40);
        var record = LatestRecord()!;
        yield return Until(() => Read(LatestRecord()!, "ReplayState")?.ToString() != "Finalizing", "sealed recording", 45);
        record = LatestRecord()!; details["record"] = record;
        yield return ReplayStored(record, true);
    }

    private IEnumerator ReplayLegacy()
    {
        AuraToolsConfigService.MatchExperience.MatchRecords.Enabled = true;
        AuraToolsConfigService.MatchExperience.MatchRecords.Replay.Enabled = true;
        AuraToolsConfigService.SaveMatchExperience();
        yield return Until(() => AuraToolsMatchRecordsRuntime.StorageReady, "historical record storage", 30);
        yield return Bootstrap();
        var database = Read(Tools("MatchRecords.Storage.MatchRecordStorage"), "Database")!;
        var page = Call(database, "LoadPage", "Auto", 0L, 30)!;
        var record = ((IEnumerable)Read(page, "Items")!).Cast<object>()
            .Where(value => Read(value, "ReplayState")?.ToString() == "Ready")
            .OrderByDescending(value => Convert.ToInt32(Read(value, "EventCount"))).First();
        var id = Read(record, "RecordId")!.ToString()!;
        var envelope = Call(database, "LoadV17", id, false)!;
        var before = JsonConvert.SerializeObject(envelope);
        var document = Read(envelope, "Document")!;
        var audioEvents = ((IEnumerable)Read(document, "PresentationEvents")!).Cast<object>()
            .Select(value => Read(value, "Presentation")).Where(value => value != null)
            .Select(value => Read(value!, "Audio")).Where(value => value != null).ToArray();
        Check(audioEvents.Any(cue => Read(cue!, "ResourcePath")?.ToString()?.StartsWith("Clip/", StringComparison.Ordinal) == true),
            "historical fixture contains an unrecoverable clip-name-only audio reference");
        string rejection = "";
        Func<string, string> resolve = sha => (string)Call(database, "ResolveReplayAsset", sha)!;
        try { Call(Tools("MatchRecords.ReplayV17.Playback.ReplayAudioResourcesV17"), "Prepare", document, resolve); }
        catch (System.Reflection.TargetInvocationException error) { rejection = error.InnerException?.Message ?? error.Message; }
        Check(rejection.Contains("重新录制"), "historical incomplete sounds fail preflight with an explicit re-recording requirement");
        Check(JsonConvert.SerializeObject(Call(database, "LoadV17", id, false)) == before,
            "historical audio rejection preserves the original sealed recording bytes");
        details["historicalDisposition"] = new { id, rejection, unchanged = true };
        yield return OfflineReturn();
        yield return Bootstrap(); yield return Battle(); yield return ExitBattle();
        checks.Add("native battle remains usable after historical audio preflight rejection");
    }

    private IEnumerator ReplayStored(object record, bool capturedPcm)
    {
        details["record"] = record;
        Check(Read(record, "ReplayState")?.ToString() == "Ready", "real native battle seals a Ready replay document");
        var id = Read(record, "RecordId")!.ToString()!;
        var database = Read(Tools("MatchRecords.Storage.MatchRecordStorage"), "Database")!;
        var sealedBefore = JsonConvert.SerializeObject(Call(database, "LoadV17", id, false));
        var document = Read(Call(database, "LoadV17", id, false)!, "Document")!;
        var audioCues = ((IEnumerable)Read(document, "PresentationEvents")!).Cast<object>()
            .Select(value => Read(value, "Presentation")).Where(value => value != null)
            .Select(value => Read(value!, "Audio")).Where(value => value != null).ToArray();
        if (capturedPcm)
        {
            Check(audioCues.Length > 0 && audioCues.All(cue => !string.IsNullOrWhiteSpace(Read(cue!, "AssetSha256")?.ToString())),
                "native recording preserves every observed sound as immutable sampled audio");
            var loopCue = audioCues.First(cue => Read(cue!, "ResourcePath")?.ToString() == "AuraAcceptanceLoop");
            Check((long)Read(loopCue!, "DurationSamples")! > 12_000 && (long)Read(loopCue!, "LoopEndSample")! == 12_000,
                "native recorded looping music retains its observed duration beyond the source clip length");
        }
        else Check(audioCues.Any(cue => string.IsNullOrWhiteSpace(Read(cue!, "AssetSha256")?.ToString())),
            "historical fixture exercises resource-only recorded sounds");
        Func<string, string> resolveAudioAsset = sha => (string)Call(database, "ResolveReplayAsset", sha)!;
        var preparedAudio = ((IEnumerable)Call(Tools("MatchRecords.ReplayV17.Playback.ReplayAudioResourcesV17"),
            "Prepare", document, resolveAudioAsset)!).Cast<object>()
            .Select(pair => (float[])Read(Read(pair, "Value")!, "Samples")!).ToArray();
        var nonzeroSourceSamples = preparedAudio.Sum(samples => samples.LongCount(value => value != 0));
        Check(nonzeroSourceSamples > 0, "native recording contains independently readable non-silent source sounds");
        details["audioEvidence"] = new { cueCount = audioCues.Length, sourceNonzeroSampleCount = nonzeroSourceSamples, expectedAudible = true };
        recordedRole = RoleTable.Instance;
        var originalRole = RoleSignature();
        // The real game's single-player adventure also owns a local Mirror
        // session. Playback intentionally starts after the native return route.
        LobbyManager.Instance.QuitLobby();
        GameApp.Instance.ReturnToMenu();
        yield return Until(() => !Mirror.NetworkClient.active && UIManager.Instance.canvasTf != null, "native return to offline menu", 35);
        Check(!Mirror.NetworkClient.active, "native replay launch leaves the live local adventure session");
        AuraToolsMatchRecordsRuntime.OpenLibrary(UIManager.Instance.canvasTf);
        yield return new WaitForSecondsRealtime(1);
        var library = Tools("MatchRecords.MatchRecordLibraryPresenter");
        var returnState = Call(library, "CaptureReturnState", id)!;
        var player = Tools("MatchRecords.Playback.MatchReplayPlayer");
        var launcher = Tools("MatchRecords.Playback.MatchReplayLaunchCoordinator");
        string? failure = null;
        Action<string> rejected = message => { failure = message; details["launchFailure"] = new {stage,message}; };
        Call(launcher, "Start", id, 0L, returnState, rejected);
        yield return Until(() => failure != null || (bool)Read(player, "IsRuntimeReady")!, "native replay activation", 40);
        Check(failure == null, "native replay resource and renderer preflight succeeds: " + failure);
        Check((bool)Read(player, "IsActive")!, "native replay activates its independent render scene");
        Call(player, "TogglePause");
        Check((bool)Read(player, "IsPaused")!, "native replay pause freezes playback");
        var before = (long)Read(player, "LogicalTicks")!;
        yield return new WaitForSecondsRealtime(.5f);
        Check((long)Read(player, "LogicalTicks")! == before, "paused native replay preserves its logical clock");
        Call(player, "CycleSpeed"); Check((float)Read(player, "Speed")! == 2f, "native replay changes speed to two times");
        Call(player, "SeekNormalized", .75f); yield return Until(() => !(bool)Read(player, "IsSeeking")!, "forward seek");
        Check((float)Read(player, "Progress")! > .7f, "native replay seeks forward");
        Call(player, "SeekNormalized", .1f); yield return Until(() => !(bool)Read(player, "IsSeeking")!, "backward seek");
        Check((float)Read(player, "Progress")! < .2f, "native replay seeks backward");
        yield return Screenshot("replay-seek");
        Call(player, "TogglePause");
        var resumedBefore = (long)Read(player, "LogicalTicks")!;
        yield return new WaitForSecondsRealtime(.5f);
        Check((long)Read(player, "LogicalTicks")! > resumedBefore, "native replay resumes its clock");
        Call(player, "Stop");
        var returner = Tools("MatchRecords.Playback.MatchReplayReturnCoordinator");
        var session = Tools("MatchRecords.Playback.MatchReplaySessionState");
        Func<bool> replayIdle = () => Read(session, "Phase")?.ToString() == "Idle"
            && !(bool)Read(player, "IsActive")! && !(bool)Read(returner, "IsReturning")!;
        yield return Until(replayIdle, "replay teardown and library restoration", 30);
        Check(RoleSignature() == originalRole, "replay pause and seek leave gameplay role and deck unchanged");
        Check(JsonConvert.SerializeObject(Call(database, "LoadV17", id, false)) == sealedBefore, "native playback preserves immutable sealed replay bytes");
        returnState = Call(library, "CaptureReturnState", id)!;
        yield return new WaitForEndOfFrame();
        var exporter = Tools("MatchRecords.Media.MatchReplayVideoExporter");
        var arguments = new object?[] { id, returnState, "" };
        Check((bool)Call(exporter, "TryStart", arguments)!, "native video export accepts the recorded battle");
        yield return Until(() => Read(exporter, "Current") != null, "native video job", 40);
        yield return Until(() => new[] { "Ready", "Failed", "Cancelled" }.Contains(Read(Read(exporter, "Current")!, "State")?.ToString()), "native video render and encoding", 180);
        var job = Read(exporter, "Current")!; details["videoJob"] = job;
        Check(Read(job, "State")?.ToString() == "Ready", "native video export commits a verified MP4");
        var video = Read(job, "OutputPath")?.ToString();
        if (string.IsNullOrWhiteSpace(video)) video = Read(job, "TargetPath")?.ToString();
        if(!string.IsNullOrWhiteSpace(video))video=(string)Call(Tools("MatchRecords.Media.MatchReplayMediaStore"),"ResolvePath",video)!;
        Check(!string.IsNullOrWhiteSpace(video) && File.Exists(video), "native video export produces its committed file");
        File.Copy(video!, Path.Combine(Output, "replay.mp4"));
        yield return Until(replayIdle, "export teardown", 30);
        Check(RoleSignature() == originalRole, "video export leaves gameplay role and deck unchanged");
        failure = null; returnState = Call(library, "CaptureReturnState", id)!;
        Call(launcher, "Start", id, 0L, returnState, rejected);
        yield return Until(() => failure != null || (bool)Read(player, "IsRuntimeReady")!, "reopen replay", 40);
        Check(failure == null && (bool)Read(player, "IsActive")!, "recorded replay reopens after export");
        Call(player, "Stop"); yield return Until(replayIdle, "reopened replay teardown", 30);
        checks.Add("native replay and export teardown reach the authoritative idle state");
        yield return Bootstrap(); yield return Battle(); Check(Ready(), "a native battle starts after replay and export teardown");
        yield return ExitBattle();
    }
}
