using System;
using System.Collections;
using System.Collections.Generic;
using AuraSkin.Shared.Models;
using AuraSkin.Shared.Services;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;
using Witch.Core;
using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;

namespace AuraToolsExp.Dll.Features.Skin;

/// <summary>Displays resource frames only. Never binds a combat entity or changes a selection.</summary>
internal sealed class AuraToolsSkinActionPreview : MonoBehaviour
{
    private sealed class Clip
    {
        internal string Name = "";
        internal Sprite[] Frames = Array.Empty<Sprite>();
        internal float Interval = .2f;
        internal bool Loop = true;
    }

    private sealed class ClipSettings
    {
        public float AnimationPerFrame = .2f;
        public bool isLoop = true;
    }

    private readonly List<Clip> clips = new();
    private Image? display;
    private Text? status;
    private Button? playButton;
    private Transform? controls;
    private Toggle? loopToggle;
    private SkinDefinition? skin;
    private bool loaded;
    private bool resumePlaying;
    private int selected;
    private int frame;
    private float elapsed;
    private float speed = 1f;
    private bool playing;
    private bool loop;

    internal static void Show(Transform parent, SkinDefinition skin)
    {
        var window = AuraToolsUi.CreateOverlay("AuraTools.SkinActionPreview", parent,
            TextCatalog.Text("动作预览 · {0}", TextCatalog.Text(skin.Name)));
        window.AddComponent<AuraToolsSkinActionPreview>().Build(skin);
    }

    private void Build(SkinDefinition skin)
    {
        this.skin = skin;
        ToolboxDetailUi.Paragraph(transform, TextCatalog.Text("预览不会改变当前使用的皮肤。"));
        var viewport = AuraToolsUi.CreateLayout("AnimationViewport", transform);
        var size = AuraToolsUi.EnsureLayoutElement(viewport);
        size.minHeight = 160;
        size.flexibleHeight = 1;
        AuraToolsUi.AddImage(viewport, AuraToolsUi.Panel).raycastTarget = false;
        viewport.AddComponent<RectMask2D>();
        var image = AuraToolsUi.CreateRect("Frames", viewport.transform, Vector2.zero, Vector2.one,
            new Vector2(.5f, .5f), new Vector2(-32, -32));
        display = AuraToolsUi.AddImage(image, Color.white);
        display.preserveAspect = true;
        display.raycastTarget = false;
        display.enabled = false;
        status = AuraToolsUi.AddText(transform, TextCatalog.Text("正在读取可用动作…"), 16,
            TextAnchor.MiddleLeft, AuraToolsUi.MutedText, 40, 1);
        controls = ToolboxDetailUi.Actions(transform, "AnimationControls");
        StartCoroutine(Load(skin));
    }

    private IEnumerator Load(SkinDefinition skin)
    {
        // Use the actual selected asset root, not the runtime's Idle fallback aliases.
        var sourceRoot = SkinAppearanceResources.AssetPath(skin, "Animation").Replace('\\', '/').TrimEnd('/');
        var root = SkinAppearanceResources.AnimationRoot(skin);
        if (root.Length > 0)
        {
            foreach (var action in Enum.GetNames(typeof(IStatusManager.AnimatedState)))
            {
                yield return null;
                var path = root + "/" + action;
                if (!string.Equals(SkinAppearanceResources.ResolveAnimationPath(path).Replace('\\', '/'),
                        sourceRoot + "/" + action, StringComparison.OrdinalIgnoreCase)) continue;
                var frames = SkinAppearanceResources.LoadAnimationFrames(path);
                if (frames.Length == 0) continue;
                var settings = new ClipSettings();
                var config = SkinAppearanceResources.DescribeFrames(frames)?.ConfigurationJson;
                if (!string.IsNullOrWhiteSpace(config))
                {
                    try { settings = JsonConvert.DeserializeObject<ClipSettings>(config!) ?? settings; }
                    catch (JsonException error) { AuraToolsLog.Warn("[SkinPreview] Invalid animation config: " + error.Message); }
                }
                clips.Add(new Clip
                {
                    Name = ActionName(action), Frames = frames,
                    Interval = float.IsNaN(settings.AnimationPerFrame) || float.IsInfinity(settings.AnimationPerFrame)
                        ? .2f : Mathf.Clamp(settings.AnimationPerFrame, .01f, 10f),
                    Loop = settings.isLoop
                });
            }
        }
        if (clips.Count == 0)
        {
            status!.text = TextCatalog.Text("这套皮肤没有可预览的逐帧动作。可返回查看静态外观。");
            yield break;
        }
        var labels = clips.ConvertAll(clip => clip.Name).ToArray();
        AuraToolsUi.AddSelectButton(controls!, labels, 0, Select, 160, 40);
        playButton = AuraToolsUi.AddButton(controls!, TextCatalog.Text("暂停"), () =>
        {
            if (!playing && frame == clips[selected].Frames.Length - 1) frame = 0;
            playing = !playing;
            Refresh();
        }, 88, 40);
        AuraToolsUi.AddButton(controls!, TextCatalog.Text("重播"), () => Select(selected), 88, 40);
        AuraToolsUi.AddSelectButton(controls!, new[] { "0.5×", "1×", "2×" }, 1,
            value => speed = new[] { .5f, 1f, 2f }[value], 112, 40);
        var options = ToolboxDetailUi.Actions(transform, "AnimationOptions");
        loopToggle = AuraToolsUi.AddToggle(options, true, value => { loop = value; Refresh(); });
        AuraToolsUi.AddText(options, TextCatalog.Text("循环播放"), 16, TextAnchor.MiddleLeft, AuraToolsUi.Text, 40);
        AuraToolsUi.AddSelectButton(options,
            new[] { TextCatalog.Text("缩小"), TextCatalog.Text("适应窗口"), TextCatalog.Text("放大") }, 1,
            value => { if (display != null) display.rectTransform.localScale = Vector3.one * new[] { .75f, 1f, 1.5f }[value]; }, 144, 40);
        loaded = true;
        Select(0);
    }

    private void Select(int index)
    {
        if (index < 0 || index >= clips.Count) return;
        selected = index;
        frame = 0;
        elapsed = 0;
        loop = clips[index].Loop;
        loopToggle?.GetComponentInParent<ToolboxCheckboxV2>().SetValueWithoutNotify(loop);
        playing = true;
        Refresh();
    }

    private void Update()
    {
        if (!playing || clips.Count == 0) return;
        var clip = clips[selected];
        elapsed += Time.unscaledDeltaTime * speed;
        if (elapsed < clip.Interval) return;
        var advance = (int)(elapsed / clip.Interval);
        elapsed %= clip.Interval;
        if (loop) frame = (frame + advance) % clip.Frames.Length;
        else
        {
            frame = Math.Min(clip.Frames.Length - 1, frame + advance);
            if (frame == clip.Frames.Length - 1) playing = false;
        }
        Refresh();
    }

    private void Refresh()
    {
        var clip = clips[selected];
        if (display != null) { display.sprite = clip.Frames[frame]; display.enabled = true; }
        if (status != null) status.text = TextCatalog.Text("{0} · 第 {1}/{2} 帧 · {3}", clip.Name,
            frame + 1, clip.Frames.Length, loop ? TextCatalog.Text("循环播放") : TextCatalog.Text("播放一次"));
        AuraToolsUi.SetButtonLabel(playButton, playing ? TextCatalog.Text("暂停") : TextCatalog.Text("播放"));
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        resumePlaying = playing;
        playing = false;
    }

    private void OnEnable()
    {
        if (skin == null) return;
        if (!loaded) { clips.Clear(); StartCoroutine(Load(skin)); }
        else playing = resumePlaying;
    }

    private void OnDestroy()
    {
        if (display != null) display.sprite = null;
        clips.Clear(); // Shared resource cache owns the sprites.
    }

    private static string ActionName(string state) => TextCatalog.Text(state switch
    {
        "Idle" => "待机", "Attack" => "攻击", "Hit" => "受击", "Defend" => "防御",
        "Skill" => "技能", "Buff" => "增益", "Debuff" => "减益", "Special" => "特殊动作",
        "Special1" => "特殊动作 1", "Special2" => "特殊动作 2", "Death" => "倒下", _ => state
    });
}
