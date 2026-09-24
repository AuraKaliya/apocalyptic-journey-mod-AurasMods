using System;
using System.Collections.Generic;
using AuraShared.Core;
using AuraSkin.Native;
using AuraSkin.Shared.GameApi;
using AuraSkin.Shared.Hooks;
using AuraSkin.Shared.Mechanics;
using AuraSkin.Shared.Models;
using AuraSkin.Shared.Services;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class SkinPresentationTests
{
    private readonly List<Object> owned = new();
    private Sprite red, blue, green;

    [SetUp] public void Setup()
    {
        SkinRuntime.ClearRemoteSelections();
        AuraSharedConfigStore.Reset();
        SkinCharacterRegistry.Register("Fixture", new[] {
            new SkinCharacterGroup { GroupId = "amelia", CareerIds = new() { "career_1", "career_17" } },
            new SkinCharacterGroup { GroupId = "emiya", CareerIds = new() { "career_6", "career_12", "career_18" } }
        }, new[] { "career_4", "career_13" });
        red = Sprite(Color.red); blue = Sprite(Color.blue); green = Sprite(Color.green);
        foreach (var id in new[] { "career_1", "career_17", "career_6", "career_12", "career_18", "career_13" })
        {
            var sprite = id == "career_17" ? blue : id == "career_13" ? green : red;
            CareerConfigApi.Careers[id] = new DataConfig { data = new Dictionary<string,string> {
                ["Id"] = id, ["Name"] = id, ["Animation"] = "Native/" + id, ["CareerImage"] = "Image/" + id
            } };
            ResourceLoader.Frames["Native/" + id + "/Idle"] = new[] { sprite };
            ResourceLoader.Assets["Image/" + id] = sprite;
            var config = new TextAsset("{\"Direction\":\"Right\",\"AnimationPerFrame\":0.15}"); owned.Add(config);
            ResourceLoader.Assets["Native/" + id + "/Idle/config"] = config;
        }
        PlayerManager.Instance = new PlayerManager();
        SkinRuntime.Initialize(); SkinRuntime.ConfigurePresentation(true, true);
        SkinNativeBackend.Install(Debug.Log);
    }

    [TearDown] public void Cleanup()
    {
        foreach (var item in owned) if (item != null) Object.DestroyImmediate(item);
        owned.Clear();
        ResourceLoader.Frames.Clear(); ResourceLoader.Assets.Clear();
        SkinCharacterRegistry.Unregister("Fixture");
    }

    [Test] public void SameCareerPlayersRenderDifferentSkinsWithoutChangingGameplayData()
    {
        SkinRuntime.Select(CareerConfigApi.Careers["career_1"], "native://BaseGame/career_17");
        SkinRuntime.ApplyRemoteSelection(new SkinSelectionSnapshot { PlayerId = "remote", CareerId = "career_1" });
        var local = Actor<FightPlayer>("career_1", "local");
        var remote = Actor<OtherPlayer>("career_1", "remote");
        Assert.That(local.Status.InitAnimator(), Is.SameAs(blue));
        Assert.That(remote.Status.InitAnimator(), Is.SameAs(red));
        Assert.That(CareerConfigApi.Careers["career_1"].data["Animation"], Is.EqualTo("Native/career_1"));
        Assert.That(local.Id, Is.EqualTo("career_1"));
        Assert.That(Render(local), Is.EqualTo(Color.blue).Using(ColorComparer));
        Assert.That(Render(remote), Is.EqualTo(Color.red).Using(ColorComparer));
    }

    [Test] public void TransformationUsesNativeAppearanceAndReturnRestoresSavedChoice()
    {
        SkinRuntime.Select(CareerConfigApi.Careers["career_12"], "native://BaseGame/career_6");
        var actor = Actor<FightPlayer>("career_12", "local");
        Assert.That(actor.Status.InitAnimator(), Is.SameAs(red));
        actor.Id = "career_13";
        Assert.That(actor.Status.InitAnimator(), Is.SameAs(green));
        Assert.That(actor.AnimationLocation, Is.EqualTo("Native/career_13"));
        actor.Id = "career_12";
        Assert.That(actor.Status.InitAnimator(), Is.SameAs(red));
        Assert.That(SkinSelectionStore.Get("career_12"), Is.EqualTo("native://BaseGame/career_6"));
    }

    [Test] public void LobbyMapAndSceneViewsRefreshAndReleasePerInstance()
    {
        var lobby = View<AnimatorRole>(); var map = View<Witch.MapRole>(); var scene = View<Witch.SceneRole>();
        var career = CareerConfigApi.Careers["career_1"];
        lobby.Init(career, "local"); map.Init(0, career, "local"); scene.Init(1, career, "local");
        SkinRuntime.Select(career, "native://BaseGame/career_17"); SkinRuntime.ApplyAllKnownSelections();
        foreach (var view in new AnimatorRole[] { lobby, map, scene }) Assert.That(view.GetComponent<SpriteRenderer>().sprite, Is.SameAs(blue));
        SkinRuntime.ConfigurePresentation(false, false); SkinRuntime.ApplyAllKnownSelections();
        foreach (var view in new AnimatorRole[] { lobby, map, scene })
        {
            Assert.That(view.GetComponent<SpriteRenderer>().sprite, Is.SameAs(red));
            Assert.That(view.dataConfig, Is.SameAs(career));
        }
    }

    [Test] public void InactiveViewRebindsTheCurrentChoiceWhenShownAgain()
    {
        var view = View<AnimatorRole>(); var career = CareerConfigApi.Careers["career_1"];
        view.Init(career, "local"); view.gameObject.SetActive(false);
        SkinRuntime.Select(career, "native://BaseGame/career_17"); SkinRuntime.ApplyAllKnownSelections();
        view.gameObject.SetActive(true);
        Assert.That(view.GetComponent<SpriteRenderer>().sprite, Is.SameAs(blue));
        view.gameObject.SetActive(false); SkinRuntime.ConfigurePresentation(false, false); SkinRuntime.ApplyAllKnownSelections();
        view.gameObject.SetActive(true);
        Assert.That(view.GetComponent<SpriteRenderer>().sprite, Is.SameAs(red));
        Assert.That(view.dataConfig, Is.SameAs(career));
    }

    [Test] public void MissingActionFramesAndConfigResolveToTheSameNativeState()
    {
        SkinRuntime.Select(CareerConfigApi.Careers["career_1"], "native://BaseGame/career_17");
        var actor = Actor<FightPlayer>("career_1", "local"); actor.Status.InitAnimator();
        var path = actor.AnimationLocation + "/Special";
        Assert.That(actor.AnimatedStateSprites[IStatusManager.AnimatedState.Special][0], Is.SameAs(blue));
        Assert.That(ResourceLoader.Load<TextAsset>(path + "/config").text, Does.Contain("Right"));
        Assert.That(SkinAppearanceResources.ResolveAnimationPath(path), Is.EqualTo("Native/career_17/Idle"));
    }

    [Test] public void BoundFrameProvenanceSurvivesPendingSelectionsAndCatalogReload()
    {
        var career = CareerConfigApi.Careers["career_1"];
        SkinRuntime.Select(career, "native://BaseGame/career_17");
        var actor = Actor<FightPlayer>("career_1", "local"); actor.Status.InitAnimator();
        var frames = actor.AnimatedStateSprites[IStatusManager.AnimatedState.Idle];
        SkinRuntime.Select(career, "");
        SkinRuntime.Reload();
        var source = SkinAppearanceResources.DescribeFrames(frames);
        Assert.That(source.ResourcePath, Is.EqualTo("Native/career_17/Idle"));
        Assert.That(source.QualifiedSkinId, Is.EqualTo("native://BaseGame/career_17"));
        Assert.That(source.ConfigurationJson, Does.Contain("0.15"));
        Assert.That(frames[0], Is.SameAs(blue));
    }

    [Test] public void ImageBindingRestoresOriginalSpriteAndLayoutOnDisable()
    {
        var go = new GameObject("image", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)); owned.Add(go);
        var image = go.GetComponent<Image>(); image.sprite = red; image.rectTransform.sizeDelta = new Vector2(70, 90);
        var career = CareerConfigApi.Careers["career_1"];
        SkinRuntime.Select(career, "native://BaseGame/career_17");
        SkinImageBinding.Bind(image, career, "CareerImage", "local", true);
        Assert.That(image.sprite, Is.SameAs(blue));
        go.SetActive(false);
        Assert.That(image.sprite, Is.SameAs(red));
        Assert.That(image.rectTransform.sizeDelta, Is.EqualTo(new Vector2(70, 90)));
        go.SetActive(true);
        Assert.That(image.sprite, Is.SameAs(blue));
    }

    [Test] public void BorrowedAppearanceDoesNotBecomeAnotherFormsRestoreBaseline()
    {
        var go = new GameObject("reused-image", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)); owned.Add(go);
        var image = go.GetComponent<Image>(); image.sprite = red;
        SkinRuntime.Select(CareerConfigApi.Careers["career_1"], "native://BaseGame/career_17");
        SkinImageBinding.Bind(image, CareerConfigApi.Careers["career_1"], "CareerImage", "local", true);
        Assert.That(image.sprite, Is.SameAs(blue));
        // Native writes the identical sprite when opening form 17, whose saved choice is default.
        image.sprite = blue; image.rectTransform.sizeDelta = new Vector2(80, 60);
        SkinImageBinding.Bind(image, CareerConfigApi.Careers["career_17"], "CareerImage", "local", true, true);
        Assert.That(image.sprite, Is.SameAs(blue));
        Assert.That(image.rectTransform.sizeDelta, Is.EqualTo(new Vector2(80, 60)));
        // A new native assignment for the same form also replaces the old baseline.
        SkinRuntime.Select(CareerConfigApi.Careers["career_17"], "native://BaseGame/career_1");
        SkinImageBinding.Bind(image, CareerConfigApi.Careers["career_17"], "CareerImage", "local", true);
        image.sprite = blue; image.rectTransform.sizeDelta = new Vector2(42, 24);
        SkinImageBinding.Bind(image, CareerConfigApi.Careers["career_17"], "CareerImage", "local", true, true);
        SkinRuntime.Select(CareerConfigApi.Careers["career_17"], ""); SkinImageBinding.RefreshAll();
        Assert.That(image.sprite, Is.SameAs(blue));
        Assert.That(image.rectTransform.sizeDelta, Is.EqualTo(new Vector2(42, 24)));
    }

    [Test] public void FailedInitializationLeavesSharedDataUntouchedAndViewCanBeReused()
    {
        var view = View<AnimatorRole>(); var career = CareerConfigApi.Careers["career_1"];
        SkinRuntime.Select(career, "native://BaseGame/career_17"); career.data["Throw"] = "true";
        Assert.Throws<InvalidOperationException>(() => view.Init(career, "local"));
        Assert.That(career.data["Animation"], Is.EqualTo("Native/career_1")); career.data.Remove("Throw");
        SkinRuntime.Select(career, ""); view.Init(career, "local");
        Assert.That(view.GetComponent<SpriteRenderer>().sprite, Is.SameAs(red));
    }

    private T View<T>() where T : AnimatorRole
    {
        var go = new GameObject(typeof(T).Name, typeof(SpriteRenderer)); owned.Add(go); return go.AddComponent<T>();
    }
    private T Actor<T>(string career, string instance) where T : FightObject
    {
        var go = new GameObject(instance); owned.Add(go);
        var body = new GameObject("body", typeof(SpriteRenderer)); body.transform.SetParent(go.transform);
        var actor = go.AddComponent<T>(); actor.Id = career; actor.InstanceId = instance;
        var status = go.AddComponent<StatusManager>(); status.fatherObject = actor; actor.Status = status;
        return actor;
    }
    private Sprite Sprite(Color color)
    {
        var texture = new Texture2D(16, 16); var pixels = new Color[256]; Array.Fill(pixels, color);
        texture.SetPixels(pixels); texture.Apply(); owned.Add(texture);
        var sprite = UnityEngine.Sprite.Create(texture, new Rect(0, 0, 16, 16), new Vector2(.5f, .5f), 16); owned.Add(sprite); return sprite;
    }
    private Color Render(FightObject actor)
    {
        foreach (var renderer in Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None)) renderer.enabled = false;
        actor.transform.Find("body").GetComponent<SpriteRenderer>().enabled = true;
        var cameraObject = new GameObject("camera", typeof(Camera)); owned.Add(cameraObject);
        var camera = cameraObject.GetComponent<Camera>(); camera.orthographic = true; camera.orthographicSize = 1;
        camera.transform.position = new Vector3(0,0,-10); camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = Color.black;
        var target = new RenderTexture(32,32,16); owned.Add(target); camera.targetTexture = target; camera.Render();
        var previous = RenderTexture.active; RenderTexture.active = target;
        var readback = new Texture2D(32,32); owned.Add(readback); readback.ReadPixels(new Rect(0,0,32,32),0,0); readback.Apply();
        var pixel = readback.GetPixel(16,16); RenderTexture.active = previous; camera.targetTexture = null; return pixel;
    }
    private static readonly IEqualityComparer<Color> ColorComparer = new PixelComparer();
    private sealed class PixelComparer : IEqualityComparer<Color>
    {
        public bool Equals(Color a, Color b) => Mathf.Abs(a.r-b.r)+Mathf.Abs(a.g-b.g)+Mathf.Abs(a.b-b.b) < .05f;
        public int GetHashCode(Color color) => 0;
    }
}
