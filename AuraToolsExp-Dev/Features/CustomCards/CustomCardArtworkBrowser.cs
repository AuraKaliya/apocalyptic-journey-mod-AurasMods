using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraTools.DetailUi;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.CustomCards;

internal sealed class CustomCardArtworkBrowser : MonoBehaviour
{
    private CustomCardDocument document = null!;
    private Func<string, bool> selected = null!;
    private Action<Sprite>? recreate;
    private string selectedKey="";
    private CustomCardArtworkSnapshot snapshot = new();
    private CustomCardArtworkEntry[] filtered = Array.Empty<CustomCardArtworkEntry>();
    private CustomCardArtworkEntry? inspected;
    private ToolboxVirtualGrid grid = null!;
    private Transform body = null!, dock = null!;
    private GameObject backdrop = null!, original = null!;
    private Image image = null!;
    private TMP_Text count = null!, title = null!, metadata = null!, availability = null!, empty = null!;
    private CustomCardPreview preview = null!;
    private ScrollRect previewScroll = null!;
    private Button openPreview = null!, closePreview = null!;
    private Button recreateButton=null!;
    private IDisposable? subscription;
    private readonly Queue<(CustomCardArtworkTile Tile, CustomCardArtworkEntry Entry, int Generation)> loads = new();
    private readonly List<CustomCardArtworkTile> tiles = new();
    private bool loading, drawer, cardMode;
    private volatile bool refreshPending;
    private float previousWidth = -1;
    private string query = "";
    private int sourceIndex;
    private RectTransform? widthReference;
    private float widthInset;
    private float PageWidth => widthReference != null ? Mathf.Max(0,widthReference.rect.width-widthInset) : ((RectTransform)body).rect.width;

    internal void Build(CustomCardDocument draft, Func<string, bool> choose, RectTransform? widthSource = null, float inset = 0,Action<Sprite>? recreateCanvas=null,string selection="")
    {
        document = draft; selected = choose;
        recreate=recreateCanvas;selectedKey=selection.Length>0?selection:draft.Artwork.TemplateIcon;
        widthReference = widthSource; widthInset = inset;
        var stack = gameObject.AddComponent<VerticalLayoutGroup>();
        stack.spacing = 12; stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true; stack.childForceExpandHeight = false;
        var toolbar = CustomCardWorkshopController.Row(transform, "ArtworkSearch");
        var search = CustomCardUi.AddTmpInput(toolbar, "", TextCatalog.Text("搜索卡面名称、资源键或卡牌 ID…"), _ => { }, 420);
        search.GetComponent<LayoutElement>().flexibleWidth = 1;
        search.onValueChanged.RemoveAllListeners();
        search.onValueChanged.AddListener(value => { query = value.Trim(); Filter(true); });
        var sources = CustomCardWorkshopController.Select(toolbar, new[] { TextCatalog.Text("全部来源"), TextCatalog.Text("原生目录"), TextCatalog.Text("MOD / 其他内容"), TextCatalog.Text("未被卡牌引用") }, 0,
            index => { sourceIndex = index; Filter(true); }, 176);
        CustomCardWorkshopController.Secondary(CustomCardWorkshopController.Button(toolbar, TextCatalog.Text("刷新目录"), () => Refresh(true), 104, 40));
        openPreview = CustomCardWorkshopController.Secondary(CustomCardWorkshopController.Button(toolbar, TextCatalog.Text("卡面预览"), () => { drawer = true; UpdateDock(true); }, 104, 40));
        count = CustomCardUi.AddTmpText(transform, TextCatalog.Text("正在读取卡面目录…"), 14, TextAnchor.MiddleLeft, CustomCardVisuals.Muted, 24, 1);
        var workspace = CustomCardUi.CreateLayout("ArtworkWorkspace", transform);
        workspace.AddComponent<LayoutElement>().flexibleHeight = 1;
        var split = workspace.AddComponent<ToolboxWorkspaceLayout>(); split.Maximum = 1440;
        body = workspace.transform;
        var results = CustomCardWorkshopController.Column(body, "ArtworkResults");
        results.GetComponent<VerticalLayoutGroup>().padding = new(16, 16, 16, 16);
        CustomCardUi.AddImage(results.gameObject, CustomCardVisuals.Node);
        CustomCardControls.Border(results.gameObject, ToolboxDesignTokens.BorderSubtle);
        empty = CustomCardUi.AddTmpText(results, "", 16, TextAnchor.MiddleCenter, CustomCardVisuals.Muted, 80, 1);
        empty.gameObject.SetActive(false);
        var content = CustomCardUi.CreateScroll(results, "ArtworkResults");
        grid = content.gameObject.AddComponent<ToolboxVirtualGrid>();
        grid.Configure(content.GetComponentInParent<ScrollRect>(), CreateTile, BindTile);

        backdrop = CustomCardUi.CreateRect("ArtworkPreviewBackdrop", body, Vector2.zero, Vector2.one, new(.5f, .5f), Vector2.zero);
        backdrop.AddComponent<LayoutElement>().ignoreLayout = true;
        var hit = CustomCardUi.AddImage(backdrop, new(0, 0, 0, .55f));
        var cancel = backdrop.AddComponent<Button>(); cancel.targetGraphic = hit;
        cancel.onClick.AddListener(() => { drawer = false; UpdateDock(true); });
        backdrop.SetActive(false);

        dock = CustomCardWorkshopController.Column(body, "ArtworkPreviewDock");
        dock.gameObject.AddComponent<LayoutElement>();
        dock.GetComponent<VerticalLayoutGroup>().padding = new(16, 16, 16, 16);
        dock.GetComponent<VerticalLayoutGroup>().spacing = 12;
        CustomCardUi.AddImage(dock.gameObject, CustomCardVisuals.Node);
        CustomCardControls.Border(dock.gameObject, ToolboxDesignTokens.BorderSubtle);
        var heading = CustomCardWorkshopController.CommandRow(dock, "ArtworkPreviewHeading");
        CustomCardUi.AddTmpText(heading, TextCatalog.Text("所选卡面"), 18, TextAnchor.MiddleLeft, CustomCardVisuals.Ink, 40, 1);
        closePreview = CustomCardControls.IconButton(heading, CardIcon.Close, TextCatalog.Text("收起预览"), () => { drawer = false; UpdateDock(true); });
        recreateButton=CustomCardWorkshopController.Button(dock,TextCatalog.Text("再创作"),()=>
        {
            if(inspected==null)return;var sprite=CustomCardArtworkCatalog.Load(inspected);if(sprite!=null)recreate?.Invoke(sprite);
        },120,40);
        CustomCardControls.Style(recreateButton,CardControlKind.Primary);
        CustomCardControls.Segments(dock, new[] { TextCatalog.Text("素材原图"), TextCatalog.Text("画布卡面") }, 0, SetPreview, 120);
        var previewContent = CustomCardUi.CreateScroll(dock, "ArtworkPreview");
        previewScroll = previewContent.GetComponentInParent<ScrollRect>();
        original = CustomCardUi.CreateLayout("OriginalArtwork", previewContent);
        CustomCardUi.SetFixedHeight(original, 260);
        image = CustomCardUi.AddImage(original, Color.white); image.preserveAspect = true; image.raycastTarget = false;
        preview = CustomCardPreview.Create(previewContent, 360);
        preview.gameObject.SetActive(false);
        availability = CustomCardUi.AddTmpText(previewContent, "", 14, TextAnchor.MiddleLeft, CustomCardVisuals.Muted, 48, 1);
        title = CustomCardUi.AddTmpText(previewContent, "", 20, TextAnchor.MiddleLeft, CustomCardVisuals.Ink, 48, 1);
        metadata = CustomCardUi.AddTmpText(previewContent, "", 14, TextAnchor.UpperLeft, CustomCardVisuals.Muted, 132, 1);
        metadata.textWrappingMode = TextWrappingModes.Normal;
        metadata.overflowMode = TextOverflowModes.Overflow;
        Refresh(false);
        subscription = CustomCardArtworkCatalog.Watch(() => refreshPending = true);
    }

    private GameObject CreateTile(Transform parent)
    {
        var root = CustomCardUi.CreateLayout("ArtworkTile", parent);
        var background = CustomCardUi.AddImage(root, CustomCardVisuals.Well);
        var button = root.AddComponent<Button>(); button.targetGraphic = background;
        CustomCardControls.Style(button, CardControlKind.Secondary);
        var picture = CustomCardUi.CreateRect("Thumbnail", root.transform, new(0, 1), new(1, 1), new(.5f, 1), new(0, 124));
        var art = CustomCardUi.AddImage(picture, Color.white); art.preserveAspect = true; art.raycastTarget = false;
        var artRect = (RectTransform)picture.transform; artRect.offsetMin = new(10, -114); artRect.offsetMax = new(-10, -10);
        var label = CustomCardUi.AddTmpText(root.transform, "", 16, TextAnchor.MiddleLeft, CustomCardVisuals.Ink, 30);
        label.rectTransform.anchorMin = new(0, 0); label.rectTransform.anchorMax = new(1, 0);
        label.rectTransform.pivot = new(.5f, 0); label.rectTransform.offsetMin = new(10, 24); label.rectTransform.offsetMax = new(-10, 54);
        label.textWrappingMode = TextWrappingModes.NoWrap;
        var detail = CustomCardUi.AddTmpText(root.transform, "", 12, TextAnchor.MiddleLeft, CustomCardVisuals.Muted, 22);
        detail.rectTransform.anchorMin = new(0, 0); detail.rectTransform.anchorMax = new(1, 0);
        detail.rectTransform.pivot = new(.5f, 0); detail.rectTransform.offsetMin = new(10, 4); detail.rectTransform.offsetMax = new(-10, 26);
        detail.textWrappingMode = TextWrappingModes.NoWrap;
        var tile = root.AddComponent<CustomCardArtworkTile>();
        tile.Picture = art; tile.Caption = label; tile.Detail = detail; tile.Button = button;
        button.onClick.AddListener(() => { if (tile.Entry != null) Select(tile.Entry); });
        tiles.Add(tile);
        return root;
    }

    private void BindTile(GameObject root, int index)
    {
        var tile = root.GetComponent<CustomCardArtworkTile>();
        var entry = filtered[index]; tile.Entry = entry; tile.Generation++;
        tile.Picture.sprite = null; tile.Picture.enabled = false;
        tile.Caption.text = entry.Name; tile.Detail.text = TextCatalog.Text("加载中…");
        CustomCardControls.Style(tile.Button, entry.Key == selectedKey ? CardControlKind.Selected : CardControlKind.Secondary);
        loads.Enqueue((tile, entry, tile.Generation));
        if (!loading && isActiveAndEnabled) StartCoroutine(LoadVisible());
    }

    private IEnumerator LoadVisible()
    {
        loading = true;
        yield return null;
        while (loads.Count > 0)
        {
            int budget = 2;
            while (loads.Count > 0 && budget > 0)
            {
                var request = loads.Dequeue();
                if (request.Tile == null || !request.Tile.isActiveAndEnabled || request.Tile.Generation != request.Generation) continue;
                var sprite = request.Entry.Availability == CardArtworkAvailability.Unavailable ? null : CustomCardArtworkCatalog.Load(request.Entry);
                if (request.Tile == null || request.Tile.Generation != request.Generation) continue;
                request.Tile.Picture.sprite = sprite; request.Tile.Picture.enabled = sprite != null;
                request.Tile.Detail.text = sprite != null ? request.Entry.SourceLabel : TextCatalog.Text("资源不可用");
                budget--;
            }
            yield return null;
        }
        loading = false;
    }

    private void Refresh(bool explicitRefresh)
    {
        if (explicitRefresh || refreshPending) CustomCardArtworkCatalog.RefreshImages();
        snapshot = CustomCardArtworkCatalog.Capture(selectedKey);
        Filter(false);
        inspected = snapshot.Entries.FirstOrDefault(e => e.Key == selectedKey);
        ShowInspected();
        UpdateDock(true);
    }

    private void Filter(bool reset)
    {
        filtered = snapshot.Entries.Where(e => e.Matches(query) && (sourceIndex == 0
            || sourceIndex == 1 && e.NativeIndexed
            || sourceIndex == 2 && (!e.NativeIndexed || e.ReferencingSources.Count > 0)
            || sourceIndex == 3 && e.CardIds.Count == 0)).ToArray();
        count.text = snapshot.Ready ? TextCatalog.Text("{0} 个卡面 · 原生目录 {1} · 已合并当前游戏内容", filtered.Length, snapshot.NativeKeys)
            : TextCatalog.Text("游戏内容加载中；目录就绪后将自动更新。");
        empty.gameObject.SetActive(filtered.Length == 0);
        empty.text = snapshot.Ready ? TextCatalog.Text("未找到匹配卡面，请调整搜索或来源筛选。") : TextCatalog.Text("正在等待游戏资源目录…");
        loads.Clear();
        grid.SetCount(filtered.Length, reset);
    }

    private void Select(CustomCardArtworkEntry entry)
    {
        inspected = entry;
        var sprite = CustomCardArtworkCatalog.Load(entry);
        if (sprite != null && selected(entry.Key))
        {
            selectedKey=entry.Key;
            foreach (var tile in tiles)
                if (tile != null && tile.Entry != null)
                    CustomCardControls.Style(tile.Button, tile.Entry.Key == selectedKey ? CardControlKind.Selected : CardControlKind.Secondary);
        }
        ShowInspected();
        if (PageWidth < 960) { drawer = true; UpdateDock(true); }
    }

    private void ShowInspected()
    {
        image.sprite = null; image.enabled = false;
        if (inspected == null) { title.text = TextCatalog.Text("尚未选择卡面"); availability.text = TextCatalog.Text("从左侧目录选择图像。"); metadata.text = ""; preview.gameObject.SetActive(false);recreateButton.interactable=false; return; }
        var sprite = CustomCardArtworkCatalog.Load(inspected);
        image.sprite = sprite; image.enabled = sprite != null;
        title.text = inspected.Name;
        bool current = inspected.Key == selectedKey;
        recreateButton.interactable=sprite!=null&&current&&recreate!=null;
        availability.text = sprite == null ? inspected.Failure : TextCatalog.Text("点击“再创作”可等比转换到画布；当前选择仅用于预览。");
        availability.color = sprite == null ? CustomCardVisuals.Error : CustomCardVisuals.Muted;
        metadata.text = TextCatalog.Text("来源：{0}\n{1} 张卡牌引用{2}\n{3}", inspected.SourceLabel, inspected.CardIds.Count, (inspected.ReferencingSources.Count > 0 ? TextCatalog.Text("\n引用来源：{0}", string.Join("、", inspected.ReferencingSources)) : ""), inspected.Key);
        preview.gameObject.SetActive(cardMode);
        if (preview.gameObject.activeSelf) preview.Bind(document, CustomCardCompiler.Compile(document, CustomCardNative.BuffName));
    }

    private void SetPreview(int mode)
    {
        cardMode = mode == 1; original.SetActive(!cardMode);
        var segments = dock.Find("Segments");
        if (segments != null)
            foreach (var button in segments.GetComponentsInChildren<Button>())
                CustomCardControls.Style(button, button.transform.GetSiblingIndex() == mode + 1 ? CardControlKind.Segment : CardControlKind.Menu);
        ShowInspected();
    }

    private void UpdateDock(bool force = false)
    {
        if (body == null) return;
        float width = PageWidth;
        if (!force && Mathf.Abs(width - previousWidth) < .5f) return;
        previousWidth = width;
        bool narrow = width < 960;
        var previewParent = narrow ? transform : body;
        if (dock.parent != previewParent) dock.SetParent(previewParent, false);
        if (backdrop.transform.parent != previewParent) backdrop.transform.SetParent(previewParent, false);
        body.GetComponent<ToolboxWorkspaceLayout>().PreviewWidth = width >= 1200 ? 320 : 280;
        openPreview.gameObject.SetActive(narrow);
        closePreview.gameObject.SetActive(narrow);
        dock.GetComponent<LayoutElement>().ignoreLayout = narrow;
        backdrop.SetActive(narrow && drawer);
        dock.gameObject.SetActive(!narrow || drawer);
        if (narrow && drawer)
        {
            backdrop.transform.SetAsLastSibling(); dock.SetAsLastSibling();
            var rect = (RectTransform)dock; rect.anchorMin = new(1, 0); rect.anchorMax = new(1, 1); rect.pivot = new(1, .5f);
            rect.sizeDelta = new(Mathf.Min(340, width - 12), 0); rect.anchoredPosition = Vector2.zero;
        }
        LayoutRebuilder.MarkLayoutForRebuild((RectTransform)body);
    }
    private void Update() { if (refreshPending) { Refresh(false); refreshPending = false; } }
    private void LateUpdate()
    {
        UpdateDock();
        if (previewScroll == null || !dock.gameObject.activeInHierarchy) return;
        float available = Mathf.Max(64,previewScroll.viewport.rect.height-8);
        var rawSize = original.GetComponent<LayoutElement>();
        float rawHeight = Mathf.Min(260,available);
        if (Mathf.Abs(rawSize.preferredHeight-rawHeight)>.5f) rawSize.minHeight=rawSize.preferredHeight=rawHeight;
        var cardSize = preview.GetComponent<LayoutElement>();
        float cardHeight = Mathf.Min(360,available);
        if (Mathf.Abs(cardSize.preferredHeight-cardHeight)>.5f) cardSize.minHeight=cardSize.preferredHeight=cardHeight;
    }
    private void OnEnable()
    {
        if (document == null || grid == null) return;
        subscription ??= CustomCardArtworkCatalog.Watch(() => refreshPending = true);
        refreshPending = true;
    }
    private void OnDisable()
    {
        subscription?.Dispose(); subscription = null;
        loads.Clear(); StopAllCoroutines(); loading = false;
    }
    private void OnDestroy()
    {
        subscription?.Dispose(); subscription = null;
        loads.Clear(); tiles.Clear();
        if (image != null) image.sprite = null;
    }
}

internal sealed class CustomCardArtworkTile : MonoBehaviour
{
    internal CustomCardArtworkEntry? Entry;
    internal int Generation;
    internal Image Picture = null!;
    internal TMP_Text Caption = null!, Detail = null!;
    internal Button Button = null!;
    private void OnDisable() { Generation++; if (Picture != null) { Picture.sprite = null; Picture.enabled = false; } }
}
