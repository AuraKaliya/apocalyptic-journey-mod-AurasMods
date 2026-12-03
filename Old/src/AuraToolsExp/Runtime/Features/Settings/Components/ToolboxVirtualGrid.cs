using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AuraTools.DetailUi;

/// <summary>Only visible rows plus one buffer row own views and media bindings.</summary>
internal sealed class ToolboxVirtualGrid : MonoBehaviour
{
    private RectTransform content = null!, viewport = null!;
    private ScrollRect scroll = null!;
    private Func<Transform, GameObject> create = null!;
    private Action<GameObject, int> bind = null!;
    private readonly List<GameObject> views = new();
    private readonly List<int> bindings = new();
    private int count, columns, revision;
    private float previousWidth = -1, previousHeight = -1, previousTop = -1;
    internal float TileHeight = 184, MinimumTileWidth = 156, Gap = 12;
    internal int MaximumColumns = 5;

    internal void Configure(ScrollRect owner, Func<Transform, GameObject> factory, Action<GameObject, int> binder)
    {
        scroll = owner; content = owner.content; viewport = owner.viewport; create = factory; bind = binder;
        var layout = content.GetComponent<LayoutGroup>();
        if (layout != null) { layout.enabled = false; Destroy(layout); }
        var fitter = content.GetComponent<ContentSizeFitter>();
        if (fitter != null) { fitter.enabled = false; Destroy(fitter); }
        scroll.onValueChanged.AddListener(OnScroll);
    }
    internal void SetCount(int value, bool resetScroll = false)
    {
        count = Mathf.Max(0, value); revision++;
        for (int i = 0; i < bindings.Count; i++) bindings[i] = -1;
        if (resetScroll) { scroll.StopMovement(); content.anchoredPosition = Vector2.zero; }
        Refresh(true);
    }
    internal int ViewCount => views.Count;
    private void OnScroll(Vector2 _) => Refresh(false);
    private void LateUpdate()
    {
        if (viewport == null) return;
        if (Mathf.Abs(previousWidth - viewport.rect.width) > .1f || Mathf.Abs(previousHeight - viewport.rect.height) > .1f)
            Refresh(true);
    }
    private void Refresh(bool force)
    {
        if (viewport == null || create == null) return;
        float width = Mathf.Max(1, viewport.rect.width), height = Mathf.Max(1, viewport.rect.height);
        int nextColumns = Mathf.Clamp(Mathf.FloorToInt((width + Gap) / (MinimumTileWidth + Gap)), 1, MaximumColumns);
        float top = Mathf.Max(0, content.anchoredPosition.y);
        if (!force && nextColumns == columns && Mathf.Abs(top - previousTop) < .1f) return;
        columns = nextColumns; previousWidth = width; previousHeight = height; previousTop = top;
        int rows = Mathf.CeilToInt(count / (float)columns);
        float total = Mathf.Max(height, rows * (TileHeight + Gap) - (rows > 0 ? Gap : 0));
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, total);
        float clampedTop = Mathf.Clamp(top, 0, Mathf.Max(0, total - height));
        if (Mathf.Abs(clampedTop - top) > .1f) { content.anchoredPosition = new(content.anchoredPosition.x, clampedTop); top = clampedTop; }
        int firstRow = Mathf.Max(0, Mathf.FloorToInt(top / (TileHeight + Gap)) - 1);
        int first = firstRow * columns;
        int visible = Mathf.Min(count - first, (Mathf.CeilToInt(height / (TileHeight + Gap)) + 2) * columns);
        visible = Mathf.Max(0, visible);
        while (views.Count < visible) { views.Add(create(content)); bindings.Add(-1); }
        float tileWidth = Mathf.Max(1, (width - (columns - 1) * Gap) / columns);
        for (int i = 0; i < views.Count; i++)
        {
            var view = views[i]; bool active = i < visible;
            if (view.activeSelf != active) view.SetActive(active);
            if (!active) { bindings[i] = -1; continue; }
            int index = first + i;
            var rect = (RectTransform)view.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new(0, 1);
            rect.sizeDelta = new(tileWidth, TileHeight);
            rect.anchoredPosition = new(index % columns * (tileWidth + Gap), -Mathf.Floor(index / (float)columns) * (TileHeight + Gap));
            if (bindings[i] != index) { bindings[i] = index; bind(view, index); }
        }
    }
    private void OnDestroy()
    {
        if (scroll != null) scroll.onValueChanged.RemoveListener(OnScroll);
        views.Clear(); bindings.Clear();
    }
}
