using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AuraShared.Core;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Cg;
using AuraToolsExp.Dll.Features.Feast;
using AuraToolsExp.Dll.Infrastructure;
using Data.Save;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Witch;
using Witch.Core;
using Witch.Mod;
using Witch.UI;
using Witch.UI.Window;

namespace AuraAdventureArchiveProbe;

public static class Entry
{
    [ModInitialize]
    public static void Initialize(ModConfig config)
    {
        var argument = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("-aura-archive-probe=", StringComparison.Ordinal));
        if (argument == null) return;
        var output = Path.GetFullPath(argument.Substring("-aura-archive-probe=".Length));
        // This mod is only installed in a disposable game copy. Redirect native
        // save writes before any test action; no production save is deleted.
        if (!Path.GetFullPath(Application.dataPath).StartsWith(output + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Archive probe requires an isolated game directory.");
        var profile = Path.Combine(output, "profile");
        CopyProfile(Globals.SavePath, profile);
        typeof(Globals).GetField("resolvedSavePath", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, profile);
        typeof(Globals).GetField("saveDataMigrationChecked", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, true);
        var probe = new GameObject("Aura.ArchiveProbe").AddComponent<Probe>();
        probe.Output = output;
        UnityEngine.Object.DontDestroyOnLoad(probe.gameObject);
    }

    private static void CopyProfile(string source, string target)
    {
        Directory.CreateDirectory(target);
        if (!Directory.Exists(source)) return;
        foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
        foreach (var directory in Directory.GetDirectories(source)) CopyProfile(directory, Path.Combine(target, Path.GetFileName(directory)));
    }
}

public sealed class Probe : MonoBehaviour
{
    internal string Output = "";
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private readonly List<string> checks = new();
    private float started;
    private bool finished;
    private static Type Runtime => typeof(AuraToolsConfigService).Assembly.GetType("AuraToolsExp.Dll.Features.AdventureArchive.AdventureArchiveRuntime", true)!;
    private static object Database => typeof(AuraToolsConfigService).Assembly.GetType("AuraToolsExp.Dll.Features.AdventureArchive.AdventureArchiveStorage", true)!.GetProperty("Database", All)!.GetValue(null)!;
    private static object? Field(object value, string name) => value.GetType().GetProperty(name, All)!.GetValue(value);
    private static object Record(string id) => Field(Database.GetType().GetMethod("Load", All)!.Invoke(Database, new object[] { id })!, "Record")!;
    private static string Active => (string)Runtime.GetProperty("ActiveAdventureId", All)!.GetValue(null)!;
    private static int Count => (int)Runtime.GetProperty("Count", All)!.GetValue(null)!;

    private void Awake() { started = Time.realtimeSinceStartup; Application.runInBackground = true; }
    private void Start() { StartCoroutine(Guard(Run())); }
    private void Update() { if (!finished && Time.realtimeSinceStartup - started > 100) Finish("Runtime probe timed out."); }
    private IEnumerator Guard(IEnumerator routine)
    {
        while (!finished)
        {
            object? current;
            try { if (!routine.MoveNext()) break; current = routine.Current; }
            catch (Exception error) { Finish(error.ToString()); yield break; }
            yield return current;
        }
    }

    private IEnumerator Run()
    {
        while (UIManager.Instance?.GetUI<MainMenuUI>("MainMenuUI") == null
               || !AuraGameData.Shared.GameApi.AuraGameDataHostApi.IsNativeCatalogReady) yield return null;
        yield return new WaitForSecondsRealtime(2);
        Check(AuraSharedPaths.RootDirectory.StartsWith(Output, StringComparison.OrdinalIgnoreCase), "shared storage is isolated");
        Check(Globals.SavePath == Path.Combine(Output, "profile"), "native saves are isolated");
        Check(AuraToolsResourceBootstrap.LastResult?.Success == true, "full production resource package activates after v4 upgrade");
        foreach (var roleId in new[] { "career_17", "career_18" })
        {
            var candidates = AuraToolsFeastRuntime.BuildCandidateCgsForRole(roleId);
            Check(candidates.Count > 0, roleId + " appears in the production feast catalog");
            Check(candidates[0].DisplayName != candidates[0].CgId, roleId + " displays a player-facing resource name");
            var texture = new Texture2D(2, 2);
            try
            {
                var decode = typeof(ImageConversion).GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) })!;
                Check((bool)decode.Invoke(null, new object[] { texture, File.ReadAllBytes(AuraToolsFeastRuntime.ResolveCandidateImagePath(candidates[0])), false })!
                      && texture.width > 2 && texture.height > 2, roleId + " decodes through Unity image loading");
            }
            finally { Destroy(texture); }
        }
        var settings = UIManager.Instance.ShowUI<SettingUI>("SettingUI");
        AuraToolsRoleCgSettingsPage.Show(settings.transform);
        typeof(AuraToolsRoleCgSettingsPage).GetField("selectedRoleId", All)!.SetValue(null, "career_17");
        typeof(AuraToolsRoleCgSettingsPage).GetField("selectedChannel", All)!.SetValue(null, "feast");
        typeof(AuraToolsRoleCgSettingsPage).GetMethod("Refresh", All)!.Invoke(null, null);
        yield return new WaitForSecondsRealtime(2);
        Capture(settings.GetComponentInParent<Canvas>(), Path.Combine(Output, "feast-career-17.png"));

        AuraToolsConfigService.AdventureArchive.Enabled = true;
        AuraToolsConfigService.SaveAdventureArchive();
        var initialCount = Count;
        var firstSave = NewSave("a");
        GameSaveManager.Select(firstSave);
        var role = new RoleTable { Career = new DataConfig("career_17", DataType.Career), IsStarted = false };
        Singleton<GameRuntimeData>.Instance.roleTable = role;
        GameApp.Instance.CloseHouse();
        role.Listen();
        yield return null;
        Check(Count == initialCount && Active == "", "native preparation Listen does not create an archive");
        role.IsStarted = true;
        role.Listen();
        yield return null;
        yield return null;
        var firstId = Active;
        Check(firstId.Length > 0 && Count == initialCount + 1, "native committed Listen creates one archive");
        role.Listen();
        Check(Active == firstId && Count == initialCount + 1, "duplicate native Listen reuses the archive");
        Time.timeScale = 0;
        yield return new WaitForSecondsRealtime(0.5f);
        GameApp.Instance.ReturnToMenu();
        Time.timeScale = 1;
        yield return new WaitForSecondsRealtime(0.7f);
        var elapsed = (long)Field(Record(firstId), "ElapsedMilliseconds")!;
        Check((string)Field(Record(firstId), "Status")! == "paused" && elapsed >= 450, "native return pauses archive while Time.timeScale zero still counts");
        yield return new WaitForSecondsRealtime(0.5f);
        Check((long)Field(Record(firstId), "ElapsedMilliseconds")! == elapsed, "main-menu time does not grow the archive");
        GameSaveManager.Select(firstSave);
        Singleton<GameRuntimeData>.Instance.roleTable = role;
        GameApp.Instance.CloseHouse();
        role.Listen();
        yield return null;
        Check(Active == firstId && Count == initialCount + 1, "native save selection and Listen resume the same record");

        var secondSave = NewSave("b");
        GameSaveManager.Select(secondSave);
        firstSave.Delete(); // The native replacement path deletes the old instance, not the newly selected save.
        Check((string)Field(Record(firstId), "Result")! == "Abandoned", "SaveInfo.Delete finalizes the old save after another save was selected");
        var secondRole = new RoleTable { Career = new DataConfig("career_18", DataType.Career), IsStarted = true };
        Singleton<GameRuntimeData>.Instance.roleTable = secondRole;
        secondRole.Listen();
        yield return null;
        var secondId = Active;
        Check(secondId.Length > 0 && secondId != firstId && Count == initialCount + 2, "replacement adventure has its own archive");
        GameExitUI.loss = true;
        UIManager.Instance.ShowUI<GameExitUI>("GameExitUI");
        yield return new WaitForSecondsRealtime(1);
        Check((string)Field(Record(secondId), "Result")! == "Loss" && Active == "", "native settlement UI finalizes the actual defeat result");
        secondSave.Delete();
        Check((string)Field(Record(secondId), "Result")! == "Loss", "post-settlement save deletion cannot replace defeat with abandonment");
        Finish(null);
    }

    private SaveInfo NewSave(string suffix)
    {
        var save = new SaveInfo { Name = "AuraProbe-" + suffix, CreatedTime = DateTime.UtcNow.ToString("O"), Seed = suffix, modeType = "Normal" };
        save.Save();
        return save;
    }

    private void Capture(Canvas canvas, string file)
    {
        // Hidden Windows players can return a black backbuffer. Render the live
        // production canvas through URP and require visible pixels as evidence.
        var mode = canvas.renderMode;
        var originalCamera = canvas.worldCamera;
        var plane = canvas.planeDistance;
        var source = originalCamera != null ? originalCamera : Camera.main;
        var host = new GameObject("ArchiveProbe.Camera");
        var camera = host.AddComponent<Camera>();
        if (source != null) { camera.CopyFrom(source); camera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation); }
        else { camera.orthographic = true; camera.orthographicSize = Screen.height * .5f; camera.transform.position = new Vector3(0, 0, -10); }
        camera.enabled = false;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black;
        camera.rect = new Rect(0, 0, 1, 1);
        foreach (var child in canvas.GetComponentsInChildren<Transform>(true)) camera.cullingMask |= 1 << child.gameObject.layer;
        var target = new RenderTexture(Screen.width, Screen.height, 24);
        target.Create();
        var previous = RenderTexture.active;
        Texture2D? image = null;
        try
        {
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = Mathf.Max(camera.nearClipPlane + 1, Mathf.Min(plane, camera.farClipPlane - 1));
            Canvas.ForceUpdateCanvases();
            RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
            RenderTexture.active = target;
            image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
            image.Apply();
            Check(image.GetPixels32().Count(pixel => pixel.r > 90 || pixel.g > 90 || pixel.b > 90) > 1000,
                "production feast page renders visible pixels through URP");
            File.WriteAllBytes(file, image.EncodeToPNG());
        }
        finally
        {
            canvas.renderMode = mode; canvas.worldCamera = originalCamera; canvas.planeDistance = plane;
            Canvas.ForceUpdateCanvases(); RenderTexture.active = previous;
            if (image != null) Destroy(image);
            target.Release(); Destroy(target); Destroy(host);
        }
    }
    private void Check(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        checks.Add(name);
    }
    private void Finish(string? error)
    {
        if (finished) return;
        finished = true;
        Time.timeScale = 1;
        File.WriteAllText(Path.Combine(Output, "report.json"), JsonConvert.SerializeObject(new
        {
            success = error == null, checks, error, unity = Application.unityVersion,
            host = typeof(RoleTable).Assembly.Location, product = typeof(AuraToolsConfigService).Assembly.Location,
            evidence = "Isolated real game; actual native Listen, Select, Delete, ReturnToMenu and settlement callbacks; production CG catalog and UI. No full adventure or multiplayer simulation."
        }, Formatting.Indented));
        Application.Quit(error == null ? 0 : 1);
    }
}
