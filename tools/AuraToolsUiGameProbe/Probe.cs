using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AuraToolsExp.Dll.Modules;
using AuraToolsExp.Dll.Modules.Contracts;
using AuraToolsExp.Dll.Features.CustomCards;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Witch.Mod;
using Witch.UI;
using Witch.UI.Window;
using Object = UnityEngine.Object;

namespace AuraToolsUiProbe;

public static class Entry
{
    [ModInitialize]
    public static void Initialize(ModConfig config)
    {
        var arg = Environment.GetCommandLineArgs().FirstOrDefault(a => a.StartsWith("-aura-toolbox-probe=", StringComparison.Ordinal));
        if (arg == null) return;
        var probe = new GameObject("AuraTools.ProductionUiProbe").AddComponent<Probe>();
        probe.Output = Path.GetFullPath(arg.Substring("-aura-toolbox-probe=".Length));
        Aura.Testing.ProbeEnvironment.Initialize(probe.Output);
        Object.DontDestroyOnLoad(probe.gameObject);
    }
}

public sealed partial class Probe : MonoBehaviour
{
    internal string Output = "";
    private readonly List<object> cases = new();
    private readonly List<string> errors = new();
    private readonly List<string> exercised = new();
    private readonly List<string> reopenedPages = new();
    private int expandedRelicGroups;
    private string[] expected = Array.Empty<string>();
    private bool complete;
    private float started;
    private Transform parent = null!;
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private void Awake() { started = Time.realtimeSinceStartup; Application.runInBackground = true; }
    private void Start() { Directory.CreateDirectory(Output); StartCoroutine(Guard(Run())); }
    private void Update() { if (!complete && Time.realtimeSinceStartup - started > 400) Finish("UI probe exceeded its readiness/render budget."); }
    private IEnumerator Guard(IEnumerator first)
    {
        var stack = new Stack<IEnumerator>(); stack.Push(first);
        while (stack.Count > 0 && !complete)
        {
            object? current;
            try
            {
                if (!stack.Peek().MoveNext()) { stack.Pop(); continue; }
                current = stack.Peek().Current;
                if (current is IEnumerator nested) { stack.Push(nested); continue; }
            }
            catch (Exception ex) { Finish(ex.ToString()); yield break; }
            yield return current;
        }
    }

    private IEnumerator Run()
    {
        while (UIManager.Instance == null || UIManager.Instance.canvasTf == null
            || UIManager.Instance.GetUI<MainMenuUI>("MainMenuUI") == null
            || !AuraGameData.Shared.GameApi.AuraGameDataHostApi.IsNativeCatalogReady) yield return null;
        yield return new WaitForSecondsRealtime(2);
        var settings = UIManager.Instance.ShowUI<SettingUI>("SettingUI");
        yield return Settle();
        parent = settings.transform;
        var modules = AuraToolModuleHost.Catalog.VisibleModules.Where(m => m.Descriptor.HasSettingsPage).ToArray();
        expected = modules.Select(m => m.Descriptor.ModuleId).ToArray();
        if (expected.Length == 0) throw new Exception("Production module inventory is empty.");
        foreach (var size in new[] { new Vector2Int(1600, 900), new Vector2Int(1280, 720), new Vector2Int(922, 838), new Vector2Int(1024, 640), new Vector2Int(1920, 1080) })
        {
            Screen.SetResolution(size.x, size.y, false); yield return Settle();
            foreach (var module in modules)
            {
                var page = module.CreateSettingsPage() ?? throw new Exception("Missing production factory: " + module.Descriptor.ModuleId);
                page.Build(new AuraToolSettingsPageContext(parent)); page.Activate();
                yield return Settle();
                var window = TopWindow();
                string id = module.Descriptor.ModuleId;
                CaptureCase(window, id, size);
                if (size.x == 1600)
                {
                    exercised.Add(id);
                    yield return NestedCases(id, window, size);
                }
                if (id == "gameplay.custom-cards") yield return StructuredCardCases(window, size);
                if (id == "presentation.card-visual") yield return StructuredVisualCases(window, size);
                if (size.x == 1600 && (id == "intelligence.auto-battle" || id == "intelligence.strategy-model-lab"))
                    yield return ExpandedSettingsCases(window, id, size);
                if (id == "presentation.pixel-emoji" && size.x == 1600)
                {
                    var controller = window.GetComponents<MonoBehaviour>().First(c => c.GetType().Name == "PixelEmojiWorkshopController");
                    var before = controller.GetType().GetField("frames", All)!.GetValue(controller);
                    Screen.SetResolution(922, 838, false); yield return Settle();
                    if (!ReferenceEquals(before, controller.GetType().GetField("frames", All)!.GetValue(controller))) throw new Exception("Resizing discarded pixel frames.");
                    var parameter = Buttons(window).First(b => Label(b) == "参数"); Click(parameter); yield return Settle();
                    if (!window.GetComponentsInChildren<Transform>().Any(t => t.name == "Tools")) throw new Exception("Narrow pixel inspector did not open.");
                    CaptureCase(window, id + ".drawer", new Vector2Int(922,838));
                    Screen.SetResolution(size.x, size.y, false); yield return Settle();
                }
                var closing = window.parent.gameObject;
                Click(CloseButton(window)); yield return Settle();
                if (closing != null) throw new Exception("Close did not destroy its window: " + id);
                page.Deactivate(); page.Dispose();
                if (size.x == 1600)
                {
                    var reopened = module.CreateSettingsPage()!;
                    reopened.Build(new AuraToolSettingsPageContext(parent)); reopened.Activate(); yield return Settle();
                    var next = TopWindow();
                    if (next == window) throw new Exception("Reopen reused a destroyed hierarchy: " + id);
                    Click(CloseButton(next)); yield return Settle(); reopened.Deactivate(); reopened.Dispose();
                    reopenedPages.Add(id);
                }
            }
        }
        foreach (var id in expected) if (!exercised.Contains(id)) throw new Exception("Uncovered page: " + id);
        Finish(null);
    }

    private IEnumerator NestedCases(string id, Transform window, Vector2Int size)
    {
        string[] labels = id == "gameplay.starter-deck" ? new[] { "编辑全局", "管理角色" }
            : id == "presentation.skin" ? new[] { "管理待选" }
            : id == "presentation.battle-bgm" || id == "presentation.card-use-audio" ? new[] { "管理角色配置" }
            : id == "system.preset-library" ? new[] { "配置范围" }
            : id == "records.battle-replay" ? new[] { "打开对局资料库" }
            : id == "presentation.pixel-emoji" ? new[] { "作品库" } : Array.Empty<string>();
        foreach (var label in labels)
        {
            var button = Buttons(window).FirstOrDefault(b => Label(b) == label && b.IsInteractable());
            if (button == null) throw new Exception("Expected settings route is unavailable: " + id + "/" + label);
            Click(button); yield return Settle();
            var child = TopWindow();
            if (child == window) throw new Exception("Child route did not open: " + id + "/" + label);
            CaptureCase(child, id + "." + label, size);
            if (id == "gameplay.starter-deck" && label == "编辑全局")
            {
                var relicTab = Buttons(child).First(button => Label(button).StartsWith("遗物 ", StringComparison.Ordinal));
                Click(relicTab); yield return Settle();
                var header = Buttons(child).First(button => button.name.StartsWith("Header-", StringComparison.Ordinal));
                var content = header.transform.parent.Cast<Transform>().Single(node => node.name.StartsWith("Content-", StringComparison.Ordinal));
                if (content.gameObject.activeSelf) throw new Exception("Relic regression requires an initially collapsed group.");
                Click(header); yield return Settle();
                if (!content.gameObject.activeInHierarchy || content.childCount == 0)
                    throw new Exception("Expanding a relic group failed to create visible rows.");
                int rowCount = content.childCount;
                foreach (var relicButton in content.GetComponentsInChildren<Button>())
                {
                    var text = relicButton.GetComponentInChildren<TMP_Text>();
                    if (text != null && (text.font == null || text.fontSharedMaterial == null))
                        throw new Exception("Expanded relic button has no initialized font/material.");
                }
                CaptureCase(child, id + ".遗物展开", size);
                Click(header); yield return Settle(); Click(header); yield return Settle();
                if (content.childCount != rowCount) throw new Exception("Reopening a relic group duplicated its rows.");
                expandedRelicGroups++;
            }
            Click(CloseButton(child)); yield return Settle();
            if (window == null || !window.gameObject.activeInHierarchy) throw new Exception("Child close removed its owner.");
        }
        if (id == "presentation.card-visual")
        {
            var dropdown = Buttons(window).FirstOrDefault(b => b.name == "Dropdown" && b.IsInteractable());
            if (dropdown != null)
            {
                Click(dropdown); yield return Settle();
                var popup = window.GetComponentsInChildren<Transform>().First(t => t.name == "SelectPopup");
                CaptureCase(window, id + ".selector", size);
                var canvas = popup.GetComponentInParent<Canvas>().rootCanvas;
                var camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                var bounds = (RectTransform)popup;
                var inside = RectTransformUtility.WorldToScreenPoint(camera, bounds.TransformPoint(new Vector2(bounds.rect.xMin+3,bounds.rect.yMax-3)));
                ClickAt(inside);
                yield return Settle();
                if (popup == null) throw new Exception("Popup content click escaped to the backdrop.");
                var outer = (RectTransform)window;
                ClickAt(RectTransformUtility.WorldToScreenPoint(camera, outer.TransformPoint(new Vector2(outer.rect.xMax-6,outer.rect.yMin+6))));
                yield return Settle();
                if (popup != null) throw new Exception("Popup backdrop did not close.");
            }
        }
    }

    private static IEnumerator Settle()
    {
        for (int frame=0; frame<8; frame++) yield return null;
        Canvas.ForceUpdateCanvases(); yield return new WaitForEndOfFrame();
    }
    private Transform TopWindow()
    {
        var hosts = parent.GetComponentInParent<Canvas>().rootCanvas.GetComponentsInChildren<MonoBehaviour>()
            .Where(c => c.GetType().Name == "AuraToolsWindowHost").OrderBy(c => c.GetComponent<Canvas>().sortingOrder).ToArray();
        if (hosts.Length == 0) throw new Exception("Production page created no owned window.");
        return hosts[hosts.Length - 1].transform.Find("Window");
    }
    private static IEnumerable<Button> Buttons(Transform window) => window.GetComponentsInChildren<Button>();
    private static string Label(Button button) => button.GetComponentInChildren<TMP_Text>()?.text ?? button.GetComponentInChildren<Text>()?.text ?? "";
    private static Button CloseButton(Transform window) => window.Find("Header").GetComponentsInChildren<Button>()
        .First(b => b.name == "ToolboxIconButton-action.clear" || b.name == "CardAction.关闭");
    private static void Click(Button button)
    {
        var canvas=button.GetComponentInParent<Canvas>().rootCanvas;
        var camera=canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera;
        var rect=(RectTransform)button.transform;
        var point=RectTransformUtility.WorldToScreenPoint(camera,rect.TransformPoint(rect.rect.center));
        var hits=new List<RaycastResult>();var data=new PointerEventData(EventSystem.current){position=point,button=PointerEventData.InputButton.Left};
        EventSystem.current.RaycastAll(data,hits);
        if(hits.Count==0||!hits[0].gameObject.transform.IsChildOf(button.transform))throw new Exception("Covered production control: "+button.name);
        data.pointerPressRaycast=hits[0];
        ExecuteEvents.Execute(button.gameObject,data,ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(button.gameObject,data,ExecuteEvents.pointerUpHandler);
        ExecuteEvents.Execute(button.gameObject,data,ExecuteEvents.pointerClickHandler);
    }
    private static void ClickAt(Vector2 point)
    {
        var data = new PointerEventData(EventSystem.current) { position=point,button=PointerEventData.InputButton.Left };
        var hits = new List<RaycastResult>();EventSystem.current.RaycastAll(data,hits);
        if(hits.Count==0)throw new Exception("No pointer surface at test coordinate.");
        ExecuteEvents.ExecuteHierarchy(hits[0].gameObject,data,ExecuteEvents.pointerClickHandler);
    }

    private void CaptureCase(Transform window,string id,Vector2Int requested)
    {
        if (Screen.width != requested.x || Screen.height != requested.y) throw new Exception("Requested resolution was not applied: " + requested);
        ValidateStructuredLayout(window,id);
        var rect=(RectTransform)window;
        var canvas=window.GetComponentInParent<Canvas>().rootCanvas;
        float scale=canvas.scaleFactor*window.lossyScale.x/canvas.transform.lossyScale.x;
        float physicalWidth=rect.rect.width*scale,physicalHeight=rect.rect.height*scale;
        if(Mathf.Abs(physicalWidth-(Screen.width-24))>3||Mathf.Abs(physicalHeight-(Screen.height-24))>3)
            throw new Exception("Workspace lost full-window bounds: "+id+" "+physicalWidth+"x"+physicalHeight);
        var styles=window.GetComponentsInChildren<MonoBehaviour>().Where(c=>c.GetType().Name=="ToolboxControlStyle").ToArray();
        if(styles.Length==0)throw new Exception("Page bypasses the shared control renderer: "+id);
        var outlines=window.GetComponentsInChildren<Graphic>().Where(g=>g.GetType().Name=="ToolboxOutline"||g.GetType().Name=="CustomCardControlBorder").ToArray();
        if(outlines.Length==0||outlines.Any(g=>g.raycastTarget))throw new Exception("Missing or interactive decoration: "+id);
        var clipping=new List<string>();
        foreach(var label in window.GetComponentsInChildren<MonoBehaviour>().Where(c=>c.GetType().Name=="ToolboxToggleLabel"))
        {
            if(label.transform.parent.GetComponent<HorizontalLayoutGroup>()==null)continue;
            var toggle=(Toggle?)label.GetType().GetField("Target",All)!.GetValue(label);
            if(toggle==null)continue;
            var textRect=(RectTransform)label.transform;var toggleRect=(RectTransform)toggle.transform;
            float separation=Mathf.Abs(textRect.TransformPoint(textRect.rect.center).y-toggleRect.TransformPoint(toggleRect.rect.center).y)*canvas.scaleFactor/canvas.transform.lossyScale.y;
            if(separation>8)throw new Exception("Checkbox label detached from its control: "+id+" / "+label.GetComponent<Text>().text);
        }
        foreach(var text in window.GetComponentsInChildren<Text>())
        {
            if(string.IsNullOrEmpty(text.text)||text.GetComponentInParent<InputField>()!=null)continue;
            if(text.preferredHeight>text.rectTransform.rect.height+4&&!text.resizeTextForBestFit)
                clipping.Add(text.transform.parent.name+": "+text.text);
        }
        float canvasRegion=0,canvasPixels=0;
        if(id.StartsWith("presentation.pixel-emoji",StringComparison.Ordinal)&&!id.Contains("作品库"))
        {
            var column=window.GetComponentsInChildren<RectTransform>().First(r=>r.name=="CanvasColumn");
            var drawing=window.GetComponentsInChildren<RectTransform>().First(r=>r.name=="PixelCanvas");
            var workspace=window.GetComponentsInChildren<RectTransform>().First(r=>r.name=="PixelWorkspace");
            canvasRegion=column.rect.width/workspace.rect.width;canvasPixels=drawing.rect.width*scale;
            if(Screen.width>=1600&&(canvasRegion<.68f||canvasPixels<480))throw new Exception("Canvas is not the primary workspace: "+canvasRegion+" / "+canvasPixels);
            if(Mathf.Abs(drawing.rect.width-drawing.rect.height)>1)throw new Exception("Pixel drawing was stretched.");
        }
        var file=Path.Combine(Output,id.Replace('/','-')+"-"+requested.x+"x"+requested.y+".png");
        Capture(canvas,file);
        if(clipping.Count>0)throw new Exception("Production text clipping in "+id+": "+string.Join(" | ",clipping));
        cases.Add(new{id,width=Screen.width,height=Screen.height,file,sharedControls=styles.Length,outlines=outlines.Length,
            canvasRegion,canvasPixels,textClipping=clipping,source="production module factory",font=window.GetComponentsInChildren<TMP_Text>().FirstOrDefault()?.font?.name});
        File.WriteAllText(Path.Combine(Output,"progress.json"),JsonConvert.SerializeObject(new { cases = cases.Count, last = id, size = requested.ToString() }));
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
        if(complete)return;complete=true;if(error!=null)errors.Add(error);
        File.WriteAllText(Path.Combine(Output,"report.json"),JsonConvert.SerializeObject(new{success=errors.Count==0,expected,exercised,cases,errors,reopenedPages,expandedRelicGroups,
            unity=Application.unityVersion,entry=typeof(CustomCardWorkshop).Assembly.Location,renderedPixels=true,
            evidence="Real game; live production factories; native fonts; read-only page browsing; text clipping is a failure."},Formatting.Indented));
        Application.Quit(errors.Count==0?0:1);
    }
}
