using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraSkin.Shared.GameApi;
using AuraSkin.Shared.Hooks;
using AuraSkin.Shared.Mechanics;
using AuraSkin.Shared.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Reflection;
using AuraShared.Core;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Skin;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Witch;
using Witch.Core;
using Witch.Mod;
using Witch.UI;
using Witch.UI.Window;

namespace AuraSkinGameProbe;
public static class Entry
{
    [ModInitialize] public static void Initialize(ModConfig config)
    {
        var arg = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("-aura-skin-probe=", StringComparison.Ordinal));
        if (arg == null) return;
        var output = Path.GetFullPath(arg.Substring("-aura-skin-probe=".Length));
        Aura.Testing.ProbeEnvironment.Initialize(output);
        var probe = new GameObject("Aura.SkinAcceptance").AddComponent<Probe>();
        probe.Output = output;
        UnityEngine.Object.DontDestroyOnLoad(probe.gameObject);
    }
}

public sealed class Probe : MonoBehaviour
{
    internal string Output = "";
    private readonly List<string> checks = new();
    private readonly List<object> uiCases = new();
    private bool finished;
    private float started;
    private void Awake() { started = Time.realtimeSinceStartup; Application.runInBackground = true; }
    private void Start() => StartCoroutine(Guard(Run()));
    private void Update() { if (!finished && Time.realtimeSinceStartup - started > 110) Finish("Skin readiness timed out."); }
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
    private DataConfig Career(string id)
    {
        Check(CareerConfigApi.TryCreate(id, out var career) && career != null, "native career loaded: " + id);
        return career!;
    }
    private IEnumerator Run()
    {
        while (UIManager.Instance == null || UIManager.Instance.GetUI<MainMenuUI>("MainMenuUI") == null
            || !AuraGameData.Shared.GameApi.AuraGameDataHostApi.IsNativeCatalogReady) yield return null;
        yield return new WaitForSecondsRealtime(2);
        VerifyProfileAndMigration();
        SkinRuntime.ConfigurePresentation(true, true);
        SkinRuntime.ConfigureCandidates(false, Array.Empty<string>());
        foreach (var group in new[] { new[] { "career_1", "career_17" }, new[] { "career_5", "career_11" },
            new[] { "career_7", "career_10" }, new[] { "career_6", "career_12", "career_18" } })
        {
            foreach (var id in group)
            {
                var target = Career(id);
                foreach (var source in group.Where(value => value != id))
                {
                    var appearance = SkinRuntime.GetSkins(id).Single(s => s.NativeAppearance && s.TargetCareerId == source);
                    SkinRuntime.Select(target, appearance.QualifiedSkinId);
                    Check(SkinRuntime.GetSelectedQualifiedSkinId(id) == appearance.QualifiedSkinId, id + " selects " + source);
                    Check(SkinRuntime.LoadPreview(target) != null, id + " preview decodes: " + source);
                    Check(SkinRuntime.LoadSelectedSprite(target, "Avatar") != null, id + " avatar decodes: " + source);
                }
            }
        }
        var a = Career("career_6"); var b = Career("career_18");
        var selection = SkinRuntime.GetSelectedQualifiedSkinId("career_6");
        SkinRuntime.Select(b, "");
        Check(SkinRuntime.GetSelectedQualifiedSkinId("career_6") == selection, "each form remembers independently");
        SkinRuntime.Reload();
        Check(SkinRuntime.GetSelectedQualifiedSkinId("career_6") == selection, "selection survives runtime reload");
        foreach (var id in new[] { "career_4", "career_13" })
        {
            SkinRuntime.Select(Career(id), selection);
            Check(SkinCharacterRegistry.IsExcluded(id) && SkinRuntime.GetSelectedSkin(id) == null, "battle transform excluded: " + id);
        }
        using (SkinRuntime.PushScopedSelection("probe", "career_6", "peer-a", selection))
        using (SkinRuntime.PushScopedSelection("probe", "career_6", "peer-b", ""))
        {
            Check(SkinRuntime.LoadSelectedSprite(a, "Avatar", "peer-a") != null, "instance A selected appearance");
            Check(SkinRuntime.LoadSelectedSprite(a, "Avatar", "peer-b") == null, "instance B remains native");
        }
        // The production drawer runs on the real game canvas with real font/assets.
        // The inactive entry is only its context; this is not a full lobby/network test.
        var context = new GameObject("InactiveEntryContext", typeof(RectTransform));
        context.SetActive(false);
        var entry = context.AddComponent<GameEntryUI>();
        var panelRoot = new GameObject("SkinDrawerAcceptance", typeof(RectTransform));
        panelRoot.transform.SetParent(UIManager.Instance.canvasTf, false);
        var panelRect = (RectTransform)panelRoot.transform;
        panelRect.anchorMin = Vector2.zero; panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = panelRect.offsetMax = Vector2.zero;
        var panel = panelRoot.AddComponent<SkinPanelController>();
        GameEntryUI.career = a;
        panel.Initialize(entry);
        panelRoot.transform.Find("SkinTrigger").GetComponent<Button>().onClick.Invoke();
        foreach (var size in new[] { new Vector2Int(1600,900), new Vector2Int(1024,640), new Vector2Int(922,838) })
        {
            Screen.SetResolution(size.x, size.y, false);
            yield return new WaitForSecondsRealtime(.4f);
            Canvas.ForceUpdateCanvases();
            var drawer = panelRoot.transform.Find("SkinDrawer");
            var rect = (RectTransform)drawer;
            var preview = drawer.Find("PreviewFrame/Preview").GetComponent<Image>();
            Check(preview.sprite != null && preview.color == Color.white, "untinted real preview " + size);
            foreach (var text in drawer.GetComponentsInChildren<TMP_Text>())
            {
                text.ForceMeshUpdate();
                Check(text.font != null && text.fontSharedMaterial != null, "native font/material " + text.name);
                var corners = new Vector3[4]; text.rectTransform.GetWorldCorners(corners);
                Check(corners.All(c => rect.rect.Contains((Vector2)rect.InverseTransformPoint(c))), "text inside drawer: " + text.name);
            }
            Check(Screen.width == size.x && Screen.height == size.y, "requested skin resolution applied");
            var file = Path.Combine(Output, "skin-" + size.x + ".png");
            Capture(panelRoot.GetComponentInParent<Canvas>().rootCanvas, file);
            uiCases.Add(new { width = Screen.width, height = Screen.height, textCount = drawer.GetComponentsInChildren<TMP_Text>().Length, fontAndBounds = true, previewWhite = preview.color == Color.white, file });
        }
        var defaultButton = panelRoot.GetComponentsInChildren<Button>().Single(button => button.GetComponentInChildren<TMP_Text>()?.text == "恢复默认");
        defaultButton.onClick.Invoke();
        Check(SkinRuntime.GetSelectedQualifiedSkinId("career_6") == "", "drawer restores this form only");
        GameEntryUI.career = Career("career_13"); panel.RefreshState();
        Check(!panelRoot.transform.Find("SkinTrigger").gameObject.activeSelf, "transform drawer is hidden");
        Destroy(panelRoot); Destroy(context);
        AuraToolsSkinEditor.Show(UIManager.Instance.canvasTf);
        for(int frame=0;frame<8;frame++)yield return null;
        var syncLabel=Resources.FindObjectsOfTypeAll<Text>().Single(text=>text.gameObject.name=="SkinSyncStatus"&&text.gameObject.activeInHierarchy);
        Check(!string.IsNullOrWhiteSpace(syncLabel.text),"production skin settings expose synchronization state");
        AuraToolsConfigService.Skin.SyncRemote=false;AuraToolsConfigService.SaveSkin();
        yield return new WaitForSecondsRealtime(.25f);
        Check(syncLabel.text.Contains("关闭")||syncLabel.text.Contains("未启用"),"sync disable updates the visible status without polling");
        var syncToggle=syncLabel.transform.parent.parent.Find("Behavior").GetComponentsInChildren<Toggle>()[0];
        Check(!syncToggle.isOn,"open editor toggle follows externally committed settings");
        Check(syncToggle.graphic.canvasRenderer.GetAlpha()<.05f,"committed toggle also clears its rendered checkmark");
        Capture(syncLabel.GetComponentInParent<Canvas>().rootCanvas,Path.Combine(Output,"skin-settings.png"));
        Destroy(syncLabel.transform.parent.parent.parent.gameObject);
        Finish(null);
    }
    private void Check(bool passed, string name) { if (!passed) throw new Exception(name); checks.Add(name); }
    private void VerifyProfileAndMigration()
    {
        var candidate=SkinRuntime.GetAllSkins("career_1").First(s=>!s.NativeAppearance);
        var scope=new AuraSharedScopeKey{ModuleId="Skin",FeatureId="Skin",ScopeType="Role",ScopeId="career_1"};
        var old=AuraSharedResourceProtocol.ReadUserOverride("AuraToolsExp",scope);
        var payload=old.Override;payload.ResourceOverrides[candidate.QualifiedSkinId]=false;
        payload.Values["resourceOverrides"]=JsonConvert.SerializeObject(new Dictionary<string,bool>{{candidate.QualifiedSkinId,false}});
        payload.Values["probe-unrelated"]="preserve";
        var write=AuraSharedResourceProtocol.WriteUserOverride("AuraToolsExp",scope,payload,old.Revision);
        Check(write.Success,"legacy scoped override prepared");
        var settings=AuraToolsConfigService.Skin;
        settings.OverrideMigrationVersion=0;settings.ResourceOverrides[candidate.QualifiedSkinId]=true;AuraToolsConfigService.SaveSkin();
        var cleaned=AuraSharedResourceProtocol.ReadUserOverride("AuraToolsExp",scope);
        Check(!settings.IsCandidateEnabled(candidate.QualifiedSkinId)&&settings.OverrideMigrationVersion==1,"production migration preserves effective disabled choice");
        Check(!cleaned.Values.ContainsKey("resourceOverrides")&&cleaned.Values["probe-unrelated"]=="preserve","migration cleans owned fields and preserves unrelated fields");
        AuraToolsSkinRuntime.SetCandidateEnabled(candidate.QualifiedSkinId,true);
        AuraToolsSkinRuntime.Select("career_1",candidate.QualifiedSkinId);
        var codecType=typeof(AuraToolsSkinRuntime).Assembly.GetType("AuraToolsExp.Dll.Features.PresetLibrary.AuraSkinConfigCodec")!;
        var codec=Activator.CreateInstance(codecType,true)!;
        var preset=(JObject)codecType.GetMethod("Export")!.Invoke(codec,null)!;
        AuraToolsSkinRuntime.SetCandidateEnabled(candidate.QualifiedSkinId,false);
        Check(SkinRuntime.GetSelectedSkin("career_1")==null,"disabling selected candidate falls back to native");
        codecType.GetMethod("Commit")!.Invoke(codec,new object[]{preset});
        Check(SkinRuntime.GetSelectedQualifiedSkinId("career_1")==candidate.QualifiedSkinId&&AuraToolsConfigService.Skin.IsCandidateEnabled(candidate.QualifiedSkinId),"preset restores actual selection and effective enablement");
        var legacy=(JObject)preset.DeepClone();legacy.Remove("selectedSkins");
        codecType.GetMethod("Commit")!.Invoke(codec,new object[]{legacy});
        Check(SkinSelectionStore.Get("career_1")==candidate.QualifiedSkinId,"old preset preserves actual appearance");
        preset["selectedSkins"]!["MissingMod_role"]="MissingMod:MissingMod_role:appearance";
        codecType.GetMethod("Commit")!.Invoke(codec,new object[]{preset});
        Check(SkinSelectionStore.Get("MissingMod_role").Length>0&&SkinRuntime.GetSelectedSkin("MissingMod_role")==null,"missing resource choice remains persistent while native presentation is used");
    }
    private void Capture(Canvas canvas,string file)
    {
        var mode=canvas.renderMode;var worldCamera=canvas.worldCamera;var plane=canvas.planeDistance;
        var source=worldCamera!=null?worldCamera:Camera.main;
        var go=new GameObject("AuraToolsUiProbe.Camera");var camera=go.AddComponent<Camera>();
        if(source!=null){camera.CopyFrom(source);camera.transform.SetPositionAndRotation(source.transform.position,source.transform.rotation);}
        else{camera.orthographic=true;camera.orthographicSize=Screen.height*.5f;camera.transform.position=new Vector3(0,0,-10);}
        camera.enabled=false;camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.black;camera.rect=new Rect(0,0,1,1);
        foreach(var item in canvas.GetComponentsInChildren<Transform>(true))camera.cullingMask|=1<<item.gameObject.layer;
        var target=new RenderTexture(Screen.width,Screen.height,24);target.Create();var previous=RenderTexture.active;
        Texture2D? image=null;
        try
        {
            canvas.renderMode=RenderMode.ScreenSpaceCamera;canvas.worldCamera=camera;
            canvas.planeDistance=Mathf.Max(camera.nearClipPlane+1,Mathf.Min(plane,camera.farClipPlane-1));Canvas.ForceUpdateCanvases();
            RenderPipeline.SubmitRenderRequest(camera,new UniversalRenderPipeline.SingleCameraRequest{destination=target});
            RenderTexture.active=target;image=new Texture2D(Screen.width,Screen.height,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,Screen.width,Screen.height),0,0);image.Apply();
            var pixels=image.GetPixels32();int visible=0;for(int i=0;i<pixels.Length;i+=4)if(pixels[i].r>90||pixels[i].g>90||pixels[i].b>90)visible++;
            if(visible<200)throw new Exception("Production screenshot contains no rendered UI.");
            File.WriteAllBytes(file,image.EncodeToPNG());
        }
        finally
        {
            canvas.renderMode=mode;canvas.worldCamera=worldCamera;canvas.planeDistance=plane;Canvas.ForceUpdateCanvases();
            RenderTexture.active=previous;if(image!=null)Destroy(image);target.Release();Destroy(target);Destroy(go);
        }
    }

    private void Finish(string? error)
    {
        if (finished) return; finished = true;
        File.WriteAllText(Path.Combine(Output, "report.json"), JsonConvert.SerializeObject(new
        {
            success = error == null, checks, uiCases, error, unity = Application.unityVersion,
            scope = "Real game resource/font and production drawer component integration; full lobby and network are separate manual cases."
        }, Formatting.Indented));
        Application.Quit(error == null ? 0 : 1);
    }
}
