using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AuraSkin.Shared.Hooks;
using AuraSkin.Shared.GameApi;
using AuraSkin.Shared.Mechanics;
using AuraSkin.Shared.Models;
using AuraSkin.Shared.Services;
using AuraToolsExp.Dll.Features.Settings;
using AuraUi.Shared;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class SkinUiLayoutTests
{
    private TMP_FontAsset font;
    private TMP_FontAsset previousFont;
    private bool previousAutoSize;
    private readonly List<Object> owned = new();
    private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    [OneTimeSetUp] public void Fonts()
    {
        previousFont = TMP_Settings.defaultFontAsset;
        previousAutoSize = TMP_Settings.autoSizeTextContainer;
        font = TMP_FontAsset.CreateFontAsset(Resources.Load<Font>("SkinUiTestFont"));
        Assert.That(font, Is.Not.Null);
        font.name = "Skin UI fixture";
        font.fallbackFontAssetTable = new List<TMP_FontAsset> { previousFont };
        TMP_Settings.defaultFontAsset = font;
        typeof(TMP_Settings).GetField("m_autoSizeTextContainer", Private).SetValue(TMP_Settings.instance, true);
        GameApp.Instance = new GameApp { MainFontAsset = font };
    }

    [OneTimeTearDown] public void RestoreFonts()
    {
        TMP_Settings.defaultFontAsset = previousFont;
        typeof(TMP_Settings).GetField("m_autoSizeTextContainer", Private).SetValue(TMP_Settings.instance, previousAutoSize);
        GameApp.Instance = null;
        Object.DestroyImmediate(font);
    }

    [TearDown] public void Cleanup()
    {
        foreach (var item in owned) if (item != null) Object.DestroyImmediate(item);
        owned.Clear();
        SkinCharacterRegistry.Unregister("LayoutTest");
    }

    [UnityTest] public IEnumerator CollapsedRelicRowsBuildBeforeFontsAreReadyAndMeasureAfterActivation()
    {
        var canvas = CanvasRoot(720, 480);
        var content = AuraUiComponents.CreateLayout("CollapsedRelicGroup", canvas.transform);
        var layout = content.AddComponent<VerticalLayoutGroup>();
        layout.childForceExpandHeight = false;
        content.SetActive(false);
        GameApp.Instance = null;
        TMP_Settings.defaultFontAsset = null;
        typeof(AuraUiNativeBridge).GetField("gameFont", Private).SetValue(null, null);
        typeof(AuraUiNativeBridge).GetField("gameFontLoadAttempted", Private).SetValue(null, true);
        var clicked = 0;
        var buttons = new List<Button>();
        Assert.DoesNotThrow(() => {
            for (var i = 0; i < 12; i++) buttons.Add(ToolboxTextButtonV2.Create(content.transform, i % 2 == 0 ? "添加" : "已选择", () => clicked++, 68, 30));
        });
        GameApp.Instance = new GameApp { MainFontAsset = font };
        TMP_Settings.defaultFontAsset = font;
        Assert.That(AuraUiNativeBridge.ResolveGameFont(), Is.SameAs(font), "an early lookup failure cannot poison the font resolver");
        content.SetActive(true);
        yield return null;
        Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)content.transform);
        foreach (var button in buttons)
        {
            var text = button.GetComponentInChildren<TMP_Text>();
            Assert.That(text.font, Is.Not.Null); Assert.That(text.fontSharedMaterial, Is.Not.Null);
            Assert.That(text.autoSizeTextContainer, Is.False);
            Assert.That(LayoutUtility.GetPreferredWidth((RectTransform)button.transform), Is.InRange(68f, 320f));
        }
        buttons[0].onClick.Invoke(); Assert.That(clicked, Is.EqualTo(1));
        content.SetActive(false); content.SetActive(true); yield return null;
        Assert.That(content.transform.childCount, Is.EqualTo(12));
        LogAssert.NoUnexpectedReceived();
    }

    [UnityTest] public IEnumerator SkinDrawerContainsLongTextAndShowsUntintedPreviewAtTwoSizes()
    {
        var canvas = CanvasRoot(720, 640);
        var entry = canvas.AddComponent<Witch.UI.Window.GameEntryUI>();
        var career = new DataConfig { data = new Dictionary<string,string> { ["Id"]="career_12", ["Name"]="混沌天使 厄米娅", ["CareerImage"]="Preview/layout" } };
        Witch.UI.Window.GameEntryUI.career = career;
        CareerConfigApi.Careers["career_12"] = career;
        SkinCharacterRegistry.Register("LayoutTest", new[] { new SkinCharacterGroup { GroupId="test", CareerIds=new(){"career_12","career_18"} } });
        var skin = new SkinDefinition { NativeAppearance=true, OwnerModId="BaseGame", SkinId="native", TargetCareerId="career_18",
            Name="混沌天使 厄米娅 · 混沌天使与极限突破的长名称外观", Author="游戏原生", Assets=new SkinAssets{CareerImage="Preview/layout"}, PreviewPath="Preview/layout" };
        SkinRegistry.RegisterNative(skin);
        var texture = new Texture2D(320,180); owned.Add(texture);
        texture.SetPixels(Enumerable.Repeat(new Color(.9f,.6f,.2f),320*180).ToArray()); texture.Apply();
        var sprite = Sprite.Create(texture, new Rect(0,0,320,180),new Vector2(.5f,.5f)); owned.Add(sprite);
        ResourceLoader.Assets["Preview/layout"] = sprite;
        SkinRuntime.ConfigurePresentation(true,true); SkinRuntime.Select(career, skin.QualifiedSkinId);
        var root = AuraUiComponents.CreateLayout("SkinPanel", canvas.transform);
        var panel = root.AddComponent<SkinPanelController>(); panel.Initialize(entry);
        root.transform.Find("SkinTrigger").GetComponent<Button>().onClick.Invoke();
        var drawer = (RectTransform)root.transform.Find("SkinDrawer");
        foreach (var size in new[] {new Vector2(720,640),new Vector2(360,480)})
        {
            ((RectTransform)canvas.transform).sizeDelta = size;
            yield return null;
            Canvas.ForceUpdateCanvases(); LayoutRebuilder.ForceRebuildLayoutImmediate(drawer);
            foreach (var text in drawer.GetComponentsInChildren<TMP_Text>())
            {
                text.ForceMeshUpdate();
                Assert.That(text.autoSizeTextContainer, Is.False);
                Assert.That(text.overflowMode, Is.Not.EqualTo(TextOverflowModes.Overflow));
                var corners = new Vector3[4]; text.rectTransform.GetWorldCorners(corners);
                foreach(var corner in corners)
                {
                    var point = drawer.InverseTransformPoint(corner);
                    Assert.That(point.x, Is.InRange(drawer.rect.xMin-1,drawer.rect.xMax+1), text.name);
                    Assert.That(point.y, Is.InRange(drawer.rect.yMin-1,drawer.rect.yMax+1), text.name);
                }
            }
            var preview = drawer.Find("PreviewFrame/Preview").GetComponent<Image>();
            Assert.That(preview.color, Is.EqualTo(Color.white)); Assert.That(preview.preserveAspect, Is.True);
            Assert.That(preview.sprite, Is.SameAs(sprite));
            Assert.That(drawer.Find("SkinName").GetComponent<TMP_Text>().text, Does.Contain("厄米娅"));
            Capture(canvas, size, "skin-drawer-"+(int)size.x);
        }
        drawer.Find("Header/Close").GetComponent<Button>().onClick.Invoke(); Assert.That(drawer.gameObject.activeSelf, Is.False);
        root.transform.Find("SkinTrigger").GetComponent<Button>().onClick.Invoke(); yield return null;
        Assert.That(drawer.gameObject.activeSelf, Is.True);
        LogAssert.NoUnexpectedReceived();
    }

    private GameObject CanvasRoot(int width, int height)
    {
        var root = new GameObject("UiAcceptance", typeof(RectTransform), typeof(Canvas)); owned.Add(root);
        var canvas = root.GetComponent<Canvas>(); canvas.renderMode=RenderMode.WorldSpace;
        ((RectTransform)root.transform).sizeDelta = new Vector2(width,height); return root;
    }
    private void Capture(GameObject canvas, Vector2 size, string name)
    {
        var cameraObject = new GameObject("UI camera",typeof(Camera)); owned.Add(cameraObject);
        var camera=cameraObject.GetComponent<Camera>(); camera.orthographic=true; camera.orthographicSize=size.y/2;
        camera.transform.position=new Vector3(0,0,-100); camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=new Color(.12f,.12f,.15f);
        canvas.GetComponent<Canvas>().worldCamera=camera;
        var target=new RenderTexture((int)size.x,(int)size.y,16); owned.Add(target); camera.targetTexture=target;
        camera.Render(); var previous=RenderTexture.active; RenderTexture.active=target;
        var texture=new Texture2D((int)size.x,(int)size.y,TextureFormat.RGBA32,false); owned.Add(texture);
        texture.ReadPixels(new Rect(0,0,size.x,size.y),0,0); texture.Apply(); RenderTexture.active=previous; camera.targetTexture=null;
        var output=Path.GetFullPath(Path.Combine(Application.dataPath,"../../")); File.WriteAllBytes(Path.Combine(output,name+".png"),texture.EncodeToPNG());
    }
}
