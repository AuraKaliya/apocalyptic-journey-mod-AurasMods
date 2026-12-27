using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aura.Core.Presentation.Media;

// Keep the poster and the animated texture on one quad inside the sprite's own sorting group.
internal sealed class WorldPortrait : IDisposable
{
    private readonly SpriteRenderer role;
    private readonly SceneryMesh quad;
    private readonly Material material;
    private readonly Rect area;
    private Vector2 feet;
    private float size;
    private float alpha = 1;

    internal static bool Visible(SpriteRenderer role) =>
        role != null && role.enabled && !role.forceRenderingOff && role.sprite != null &&
        role.gameObject.activeInHierarchy && role.color.a > 0;

    internal WorldPortrait(Transform parent, SpriteRenderer role, int width, int height)
    {
        this.role = role;
        float unit = 1f / Mathf.Max(width, height);
        area = new Rect(-width * unit * .5f, 0, width * unit, height * unit);
        var shader = Shader.Find("Sprites/Default") ?? throw new InvalidOperationException("缺少场景精灵材质。");
        material = new Material(shader);
        quad = new SceneryMesh("Portrait", parent, material, role.sortingLayerName, role.sortingOrder, false, 4, 6);
        quad.Renderer.enabled = false;
    }

    internal void SetFrame(Texture texture, Rect uv)
    {
        material.mainTexture = texture;
        quad.Clear();
        quad.Quad(area, Color.white, Color.white, uv);
        quad.Commit();
    }

    internal void Place(Vector2 origin, float side)
    {
        feet = origin;
        size = side;
    }

    internal void PlaceBattle(BoxCollider? box, Transform? bottom, Camera? camera)
    {
        // InitBound measures the opaque idle pose once. Attack frames can have much larger canvases.
        Vector2 extent = box != null ? box.size : role.sprite.bounds.size;
        Vector2 foot = bottom != null ? bottom.localPosition - role.transform.localPosition :
            new Vector2(role.sprite.bounds.center.x, role.sprite.bounds.min.y);
        // A quarter of the target height, capped at about 33 px at 810p in the normal battle camera.
        float side = Mathf.Min(.45f, extent.y * .25f);
        float offset = extent.x * .5f + side * .55f;
        if (camera != null)
        {
            var left = new Vector3(foot.x - offset - side * .5f, foot.y, 0);
            if (role.transform.localScale.x < 0) left.x = -left.x;
            if (camera.WorldToViewportPoint(role.transform.TransformPoint(left)).x < 0) offset = -offset;
        }
        Place(new Vector2(foot.x - offset, foot.y), side);
    }

    internal bool Sync()
    {
        var renderer = quad.Renderer;
        if (!Visible(role) || size <= 0)
        {
            Hide();
            return false;
        }
        var node = renderer.transform;
        // The native body flips its transform when changing pose. Keep the companion on the same side.
        float sign = role.transform.localScale.x < 0 ? -1 : 1;
        var position = new Vector3(sign * feet.x, feet.y, 0);
        var scale = new Vector3(sign * size, size, 1);
        if (node.localPosition != position) node.localPosition = position;
        if (node.localScale != scale) node.localScale = scale;
        if (renderer.gameObject.layer != role.gameObject.layer) renderer.gameObject.layer = role.gameObject.layer;
        if (renderer.sortingLayerID != role.sortingLayerID) renderer.sortingLayerID = role.sortingLayerID;
        if (renderer.sortingOrder != role.sortingOrder) renderer.sortingOrder = role.sortingOrder;
        if (alpha != role.color.a)
        {
            alpha = role.color.a;
            material.color = new Color(1, 1, 1, alpha);
        }
        if (!renderer.enabled) renderer.enabled = true;
        return true;
    }

    internal void Hide()
    {
        if (quad.Renderer != null) quad.Renderer.enabled = false;
    }

    public void Dispose()
    {
        quad.Dispose();
        if (material == null) return;
        if (Application.isPlaying) Object.Destroy(material);
        else Object.DestroyImmediate(material);
    }
}
