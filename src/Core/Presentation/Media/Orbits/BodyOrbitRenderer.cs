using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal sealed class BodyOrbitRenderer : MonoBehaviour
{
    private const int MaxVertices = 1600;
    private const float Tau = Mathf.PI * 2f;
    private const float DefaultBoostSeconds = 0.95f;
    private const float MinBoundsSize = 0.01f;
    private const float AlphaBoundsThreshold = 0.08f;
    private const float OrbitBoxFill = 0.92f;
    private const float CoreRibbonWidthMultiplier = 2.1f;
    private const float FlowRibbonWidthMultiplier = 3.35f;
    private const float VeilRibbonWidthMultiplier = 2.45f;

    private static readonly BodyOrbitGeometry.OrbitRail[] Rails = BodyOrbitGeometry.Rails;
    private static readonly Vector2 OrbitBoundsFocus = new(0.5f, 0.46f);
    private readonly Dictionary<int, Bounds?> AlphaBoundsCache = new();
    private readonly Dictionary<int, Dictionary<int, bool>> MaterialPropertyCache = new();

    private readonly List<Vector3> vertices = new(MaxVertices);
    private readonly List<Vector2> uvs = new(MaxVertices);
    private readonly List<Vector2> localUvs = new(MaxVertices);
    private readonly List<Color> colors = new(MaxVertices);
    private readonly List<int> triangles = new(MaxVertices * 3);

    private SpriteRenderer? targetRenderer;
    private Mesh? backCoreMesh;
    private Mesh? backDetailMesh;
    private Mesh? backFlameMesh;
    private Mesh? frontCoreMesh;
    private Mesh? frontDetailMesh;
    private Mesh? frontFlameMesh;
    private MeshRenderer? backCoreRenderer;
    private MeshRenderer? backDetailRenderer;
    private MeshRenderer? backFlameRenderer;
    private MeshRenderer? frontCoreRenderer;
    private MeshRenderer? frontDetailRenderer;
    private MeshRenderer? frontFlameRenderer;
    private Material? backCoreMaterial;
    private Material? backDetailMaterial;
    private Material? backFlameMaterial;
    private Material? frontCoreMaterial;
    private Material? frontDetailMaterial;
    private Material? frontFlameMaterial;
    private float boostUntil;
    private float boostAmount;
    private float actionPulse;
    private Sprite? lastGeometrySprite;
    private Bounds lastGeometryBounds;
    private float nextGeometryUpdate;
    private int unreadableTextureId;
    private int lastSortingLayerId = int.MinValue;
    private int lastSortingOrder = int.MinValue;
    private NativeOrbitMaterials resources=null!;
    private Func<bool> original=null!;
    private float CurrentTime=>Time.unscaledTime;
    private float CurrentDeltaTime=>Time.unscaledDeltaTime;

    internal void Configure(SpriteRenderer renderer,NativeOrbitMaterials prepared,Func<bool> stillOriginal)
    {
        targetRenderer = renderer;resources=prepared;original=stillOriginal;
        transform.localPosition = Vector3.zero;
        transform.localRotation = Quaternion.identity;
        transform.localScale = Vector3.one;

        EnsureLayer("BackCore", false, true, ref backCoreMesh, ref backCoreRenderer, ref backCoreMaterial);
        EnsureLayer("BackDetail", false, false, ref backDetailMesh, ref backDetailRenderer, ref backDetailMaterial);
        EnsureLayer("BackFlames", false, false, ref backFlameMesh, ref backFlameRenderer, ref backFlameMaterial);
        EnsureLayer("FrontCore", true, true, ref frontCoreMesh, ref frontCoreRenderer, ref frontCoreMaterial);
        EnsureLayer("FrontDetail", true, false, ref frontDetailMesh, ref frontDetailRenderer, ref frontDetailMaterial);
        EnsureLayer("FrontFlames", true, false, ref frontFlameMesh, ref frontFlameRenderer, ref frontFlameMaterial);
        SyncSorting(force: true);
        TryBuildGeometryFromTarget(true);
    }

    public void BoostForAction(string action)
    {
        var normalized = (action ?? "").Trim();
        boostAmount = string.Equals(normalized, "Skill", StringComparison.OrdinalIgnoreCase)
            ? 1f
            : string.Equals(normalized, "Attack", StringComparison.OrdinalIgnoreCase)
                ? 0.68f
                : 0.42f;
        boostUntil = CurrentTime + DefaultBoostSeconds;
    }

    private void LateUpdate()
    {
        if(original==null||!original()||targetRenderer==null||!targetRenderer.enabled||targetRenderer.sprite==null)
        { ClearAllMeshes(); return; }
        TryBuildGeometryFromTarget(false);
    }

    private void TryBuildGeometryFromTarget(bool force)
    {
        if (targetRenderer == null || targetRenderer.sprite == null)
        {

            return;
        }

        var now = CurrentTime;
        var sprite = targetRenderer.sprite;
        SyncSorting();
        var bounds = GetOrbitBounds(sprite);
        if (bounds.size.x < MinBoundsSize || bounds.size.y < MinBoundsSize)
        {

            return;
        }

        actionPulse = Mathf.MoveTowards(actionPulse, now < boostUntil ? boostAmount : 0f, CurrentDeltaTime * 2.8f);
        var intensity = 0.55f + actionPulse * 0.42f;
        UpdateMaterial(backCoreMaterial, -1f, intensity * 0.52f);
        UpdateMaterial(backDetailMaterial, -1f, intensity * 0.58f);
        UpdateMaterial(backFlameMaterial, -1f, intensity * 0.64f);
        UpdateMaterial(frontCoreMaterial, 1f, intensity * 0.76f);
        UpdateMaterial(frontDetailMaterial, 1f, intensity * 0.86f);
        UpdateMaterial(frontFlameMaterial, 1f, intensity * 0.98f);

        var spriteChanged = !ReferenceEquals(sprite, lastGeometrySprite);
        var boundsChanged = spriteChanged || BoundsChanged(bounds, lastGeometryBounds);
        if (!force && !spriteChanged && !boundsChanged && now < nextGeometryUpdate)
        {
            return;
        }

        lastGeometrySprite = sprite;
        lastGeometryBounds = bounds;
        nextGeometryUpdate = now + (actionPulse > 0.03f ? 1f/30f : 1f/18f);
        BuildGeometry(bounds, intensity);


    }

    private void BuildGeometry(Bounds bounds, float intensity)
    {
        BuildCoreLayer(backCoreMesh, bounds, false, intensity * 0.38f);
        BuildStreamLayer(backDetailMesh, bounds, false, intensity * 0.48f, false);
        BuildStreamLayer(backFlameMesh, bounds, false, intensity * 0.24f, true);
        BuildCoreLayer(frontCoreMesh, bounds, true, intensity * 0.76f);
        BuildStreamLayer(frontDetailMesh, bounds, true, intensity * 0.94f, false);
        BuildStreamLayer(frontFlameMesh, bounds, true, intensity * 0.42f, true);
    }

    private void ClearAllMeshes()
    {
        ClearMesh(backCoreMesh);
        ClearMesh(backDetailMesh);
        ClearMesh(backFlameMesh);
        ClearMesh(frontCoreMesh);
        ClearMesh(frontDetailMesh);
        ClearMesh(frontFlameMesh);
        lastGeometrySprite = null;
    }

    private static bool BoundsChanged(Bounds current, Bounds previous)
    {
        return (current.center - previous.center).sqrMagnitude > 0.000001f
            || (current.size - previous.size).sqrMagnitude > 0.000001f;
    }

    private void OnDestroy()
    {
        NativeOrbitMaterials.DestroyAll(new[]
        {
            backCoreMaterial,
            backDetailMaterial,
            backFlameMaterial,
            frontCoreMaterial,
            frontDetailMaterial,
            frontFlameMaterial
        });
        DestroyMesh(backCoreMesh);
        DestroyMesh(backDetailMesh);
        DestroyMesh(backFlameMesh);
        DestroyMesh(frontCoreMesh);
        DestroyMesh(frontDetailMesh);
        DestroyMesh(frontFlameMesh);
    }

    private static void DestroyMesh(Mesh? mesh)
    {
        if (mesh != null)
        {
            Destroy(mesh);
        }
    }

    private void EnsureLayer(
        string name,
        bool frontLayer,
        bool coreLayer,
        ref Mesh? mesh,
        ref MeshRenderer? meshRenderer,
        ref Material? material)
    {
        var childName = "Aura.BodyOrbit." + name;
        var child = transform.Find(childName);
        if (child == null)
        {
            var go = new GameObject(childName, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.layer=gameObject.layer;
            child = go.transform;
        }

        mesh = new Mesh
        {
            name = childName + "_Mesh"
        };
        mesh.MarkDynamic();
        child.GetComponent<MeshFilter>().sharedMesh = mesh;

        material = resources.Clone(frontLayer,coreLayer);
        meshRenderer = child.GetComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = material;
    }

    private void SyncSorting(bool force = false)
    {
        if (targetRenderer == null)
        {
            return;
        }

        if (!force
            && targetRenderer.sortingLayerID == lastSortingLayerId
            && targetRenderer.sortingOrder == lastSortingOrder)
        {
            return;
        }

        lastSortingLayerId = targetRenderer.sortingLayerID;
        lastSortingOrder = targetRenderer.sortingOrder;

        ApplySorting(backCoreRenderer, -3);
        ApplySorting(backDetailRenderer, -2);
        ApplySorting(backFlameRenderer, -1);
        ApplySorting(frontCoreRenderer, 1);
        ApplySorting(frontDetailRenderer, 2);
        ApplySorting(frontFlameRenderer, 3);
    }

    private void ApplySorting(MeshRenderer? renderer, int offset)
    {
        if (renderer == null || targetRenderer == null)
        {
            return;
        }

        renderer.sortingLayerID = targetRenderer.sortingLayerID;
        renderer.sortingOrder = targetRenderer.sortingOrder + offset;
    }

    private void UpdateMaterial(Material? material, float layer, float intensity)
    {
        if (material == null)
        {
            return;
        }

        SetFloatIfPresent(material, resources.Time, CurrentTime);
        SetFloatIfPresent(material, resources.Intensity, intensity);
        SetFloatIfPresent(material, resources.Layer, layer);
    }

    private void SetFloatIfPresent(Material material, int propertyId, float value)
    {
        if (HasPropertyCached(material, propertyId))
        {
            material.SetFloat(propertyId, value);
        }
    }

    private bool HasPropertyCached(Material material, int propertyId)
    {
        var materialId = material.GetInstanceID();
        if (!MaterialPropertyCache.TryGetValue(materialId, out var properties))
        {
            properties = new Dictionary<int, bool>();
            MaterialPropertyCache[materialId] = properties;
        }

        if (!properties.TryGetValue(propertyId, out var hasProperty))
        {
            hasProperty = material.HasProperty(propertyId);
            properties[propertyId] = hasProperty;
        }

        return hasProperty;
    }

    private void BuildCoreLayer(Mesh? mesh, Bounds bounds, bool frontLayer, float intensity)
    {
        BeginMesh();
        var time = CurrentTime;
        foreach (var rail in Rails)
        {
            AddCoreRibbon(rail, bounds, time, frontLayer, intensity);
        }

        EndMesh(mesh);
    }


    private void BeginMesh()
    {
        vertices.Clear();
        uvs.Clear();
        localUvs.Clear();
        colors.Clear();
        triangles.Clear();
    }

    private void EndMesh(Mesh? mesh)
    {
        if (mesh == null)
        {
            return;
        }

        mesh.Clear();
        if (vertices.Count == 0)
        {
            return;
        }

        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uvs);
        mesh.SetUVs(1, localUvs);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateBounds();
    }

    private static void ClearMesh(Mesh? mesh)
    {
        if (mesh != null)
        {
            mesh.Clear();
        }
    }

    private Bounds GetOrbitBounds(Sprite sprite)
    {
        var full = sprite.bounds;
        var alpha = TryGetAlphaBounds(sprite, full);
        var fullFocus = new Vector2(
            full.min.x + full.size.x * OrbitBoundsFocus.x,
            full.min.y + full.size.y * OrbitBoundsFocus.y);
        var alphaFocus = alpha.HasValue
            ? new Vector2(
                alpha.Value.min.x + alpha.Value.size.x * OrbitBoundsFocus.x,
                alpha.Value.min.y + alpha.Value.size.y * OrbitBoundsFocus.y)
            : fullFocus;
        var center = Vector2.Lerp(fullFocus, alphaFocus, 0.22f);
        var fullBox = Mathf.Max(full.size.x, full.size.y);
        var alphaBox = alpha.HasValue ? Mathf.Max(alpha.Value.size.x, alpha.Value.size.y) : fullBox;
        var boxSize = Mathf.Max(fullBox * OrbitBoxFill, alphaBox * 1.08f);
        var width = Mathf.Max(boxSize, MinBoundsSize);
        var height = Mathf.Max(boxSize, MinBoundsSize);

        return new Bounds(
            new Vector3(center.x, center.y, full.center.z),
            new Vector3(Mathf.Max(width, MinBoundsSize), Mathf.Max(height, MinBoundsSize), full.size.z));
    }

    private Bounds? TryGetAlphaBounds(Sprite sprite, Bounds full)
    {
        var texture = sprite.texture;
        if (texture == null)
        {
            return null;
        }

        var key = sprite.GetInstanceID();
        if (AlphaBoundsCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        try
        {
            var rect = sprite.textureRect;
            var minX = 1f;
            var minY = 1f;
            var maxX = 0f;
            var maxY = 0f;
            var found = false;
            var sampleGrid = Mathf.Max(16, 96);
            var stepX = Mathf.Max(1, Mathf.RoundToInt(rect.width / sampleGrid));
            var stepY = Mathf.Max(1, Mathf.RoundToInt(rect.height / sampleGrid));

            for (var y = 0; y < rect.height; y += stepY)
            {
                for (var x = 0; x < rect.width; x += stepX)
                {
                    var u = (rect.x + x + 0.5f) / texture.width;
                    var v = (rect.y + y + 0.5f) / texture.height;
                    if (texture.GetPixelBilinear(u, v).a < AlphaBoundsThreshold)
                    {
                        continue;
                    }

                    var nx = x / rect.width;
                    var ny = y / rect.height;
                    minX = Mathf.Min(minX, nx);
                    minY = Mathf.Min(minY, ny);
                    maxX = Mathf.Max(maxX, nx);
                    maxY = Mathf.Max(maxY, ny);
                    found = true;
                }
            }

            if (!found)
            {
                AlphaBoundsCache[key] = null;
                return null;
            }

            var paddingX = Mathf.Clamp((maxX - minX) * 0.08f, 0.025f, 0.07f);
            var paddingY = Mathf.Clamp((maxY - minY) * 0.06f, 0.02f, 0.06f);
            minX = Mathf.Clamp01(minX - paddingX);
            maxX = Mathf.Clamp01(maxX + paddingX);
            minY = Mathf.Clamp01(minY - paddingY);
            maxY = Mathf.Clamp01(maxY + paddingY);

            var min = new Vector2(
                Mathf.Lerp(full.min.x, full.max.x, minX),
                Mathf.Lerp(full.min.y, full.max.y, minY));
            var max = new Vector2(
                Mathf.Lerp(full.min.x, full.max.x, maxX),
                Mathf.Lerp(full.min.y, full.max.y, maxY));
            var result = new Bounds(
                new Vector3((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f, full.center.z),
                new Vector3(Mathf.Max(max.x - min.x, MinBoundsSize), Mathf.Max(max.y - min.y, MinBoundsSize), full.size.z));
            AlphaBoundsCache[key] = result;
            return result;
        }
        catch (UnityException)
        {
            AlphaBoundsCache[key] = null;
            return null;
        }
    }

    private void BuildStreamLayer(Mesh? mesh, Bounds bounds, bool frontLayer, float intensity, bool outerVeil)
    {
        BeginMesh();
        var time = CurrentTime;
        foreach (var rail in Rails)
        {
            AddStreamRibbon(rail, bounds, time, frontLayer, intensity, outerVeil);
        }

        EndMesh(mesh);
    }

    private void AddCoreRibbon(BodyOrbitGeometry.OrbitRail rail, Bounds bounds, float time, bool frontLayer, float intensity)
    {
        var coreSections = 96;
        if (coreSections < 2)
        {
            return;
        }

        var firstVertex = vertices.Count;
        for (var section = 0; section < coreSections; section++)
        {
            var t = section / (float)(coreSections - 1);
            var sample = BodyOrbitGeometry.Sample(bounds, rail, time, actionPulse, t);
            var tangent = BodyOrbitGeometry.Tangent(bounds, rail, time, actionPulse, t);
            var normal = new Vector2(-tangent.y, tangent.x);
            var layerFade = LayerFade(sample.Depth, frontLayer);
            if (!frontLayer)
            {
                layerFade = OccludeBackLayer(layerFade, sample, bounds, rail);
            }

            var widthCurve = 0.38f + Mathf.Sin((1f - t) * Mathf.PI) * 0.42f;
            var headGlow = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.2f, 0f, t));
            var width = bounds.size.x * rail.CoreWidthScale * (widthCurve + headGlow * 0.5f) * Mathf.Lerp(0.96f, 1.22f, actionPulse);
            width *= CoreRibbonWidthMultiplier;
            var alphaCurve = Mathf.Pow(1f - t, 1.15f) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1f, 0.78f, t));
            var alpha = Mathf.Clamp01(layerFade * intensity * rail.AlphaScale * alphaCurve * 1.15f);
            var drift = normal * (Mathf.Sin(time * 1.55f + rail.Phase + section * 0.23f) * bounds.size.x * 0.005f);
            AddRibbonSection(sample.Position + drift, normal, width, alpha, 1f - t);
        }

        AddStripTriangles(firstVertex, coreSections);
    }

    private void AddStreamRibbon(BodyOrbitGeometry.OrbitRail rail, Bounds bounds, float time, bool frontLayer, float intensity, bool outerVeil)
    {
        var coreSections = 96;
        if (coreSections < 2)
        {
            return;
        }

        var firstVertex = vertices.Count;
        for (var section = 0; section <= coreSections; section++)
        {
            var t = section / (float)coreSections;
            var sample = SmoothSample(bounds, rail, time, t);
            var tangent = SmoothTangent(bounds, rail, time, t);
            var normal = new Vector2(-tangent.y, tangent.x);
            var layerFade = LayerFade(sample.Depth, frontLayer);
            if (!frontLayer)
            {
                layerFade = OccludeBackLayer(layerFade, sample, bounds, rail);
            }

            var orbitWave = Mathf.Sin(t * Mathf.PI * 5f + time * (1.15f + Mathf.Abs(rail.Speed) * 0.55f) + rail.Phase) * 0.5f + 0.5f;
            var envelope = Mathf.Lerp(0.82f, 1.18f, orbitWave);
            var frontGlow = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.1f, 0.88f, sample.Depth));
            var widthScale = outerVeil
                ? Mathf.Lerp(0.74f, 1.18f, envelope)
                : Mathf.Lerp(0.34f, 0.64f, envelope) + frontGlow * 0.08f;
            var width = bounds.size.x
                * (outerVeil ? rail.TongueWidthScale : rail.CoreWidthScale)
                * sample.Scale
                * widthScale
                * Mathf.Lerp(0.84f, 1.04f, actionPulse);
            width *= outerVeil ? VeilRibbonWidthMultiplier : FlowRibbonWidthMultiplier;
            var alphaCurve = Mathf.Lerp(0.72f, 1f, orbitWave) * Mathf.Lerp(0.82f, 1.12f, frontGlow);
            var alphaScale = outerVeil ? 0.22f : 0.86f;
            var alpha = Mathf.Clamp01(layerFade * intensity * rail.AlphaScale * alphaCurve * alphaScale);
            var floatOffset = Mathf.Sin(time * 1.35f + t * Mathf.PI * 10f + rail.Phase)
                * bounds.size.x
                * rail.FlickerAmplitude
                * (outerVeil ? 0.35f : 0.18f);
            var trailU = Mathf.Repeat(t + rail.Phase * 0.061f, 1f);
            AddRibbonSection(sample.Position + normal * floatOffset, normal, width, alpha, trailU, t);
        }

        AddStripTriangles(firstVertex, coreSections + 1);
    }

    private BodyOrbitGeometry.OrbitSample SmoothSample(Bounds bounds, BodyOrbitGeometry.OrbitRail rail, float time, float t)
    {
        var before = BodyOrbitGeometry.Sample(bounds, rail, time, actionPulse, t - 0.012f);
        var current = BodyOrbitGeometry.Sample(bounds, rail, time, actionPulse, t);
        var after = BodyOrbitGeometry.Sample(bounds, rail, time, actionPulse, t + 0.012f);
        var position = (before.Position + current.Position * 2f + after.Position) * 0.25f;
        var depth = (before.Depth + current.Depth * 2f + after.Depth) * 0.25f;
        var scale = (before.Scale + current.Scale * 2f + after.Scale) * 0.25f;
        return new BodyOrbitGeometry.OrbitSample(position, depth, scale);
    }

    private Vector2 SmoothTangent(Bounds bounds, BodyOrbitGeometry.OrbitRail rail, float time, float t)
    {
        var before = SmoothSample(bounds, rail, time, t - 0.016f);
        var after = SmoothSample(bounds, rail, time, t + 0.016f);
        var tangent = (after.Position - before.Position).normalized;
        return tangent.sqrMagnitude < 0.001f ? Vector2.right : tangent;
    }



    private float OccludeBackLayer(float layerFade, BodyOrbitGeometry.OrbitSample sample, Bounds bounds, BodyOrbitGeometry.OrbitRail rail)
    {
        var silhouette = BodyMaskAlpha(sample.Position, bounds);
        var behindBody = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.02f, -0.78f, sample.Depth));
        var bodyCover = Mathf.Clamp01(silhouette * behindBody * rail.OcclusionStrength * 1.08f);
        return layerFade * (1f - bodyCover);
    }

    private void AddRibbonSection(Vector2 center, Vector2 normal, float width, float alpha, float u, float localU = -1f)
    {
        var half = width * 0.5f;
        var left = center - normal * half;
        var right = center + normal * half;
        var localX = localU >= 0f ? localU : u;

        vertices.Add(new Vector3(left.x, left.y, 0f));
        vertices.Add(new Vector3(right.x, right.y, 0f));
        uvs.Add(new Vector2(u, 0f));
        uvs.Add(new Vector2(u, 1f));
        localUvs.Add(new Vector2(localX, 0f));
        localUvs.Add(new Vector2(localX, 1f));

        var color = new Color(1f, 1f, 1f, alpha);
        colors.Add(color);
        colors.Add(color);
    }

    private void AddStripTriangles(int firstVertex, int sectionCount)
    {
        for (var i = 0; i < sectionCount - 1; i++)
        {
            var a = firstVertex + i * 2;
            var b = a + 2;
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(a + 1);
            triangles.Add(a + 1);
            triangles.Add(b);
            triangles.Add(b + 1);
        }
    }



    private static float LayerFade(float depth, bool frontLayer)
    {
        return frontLayer
            ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.08f, 0.58f, depth))
            : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.58f, 0.1f, depth));
    }

    private float BodyMaskAlpha(Vector2 localPoint, Bounds bounds)
    {
        return Mathf.Max(SampledSpriteAlpha(localPoint, bounds), FallbackBodyMask(localPoint, bounds));
    }

    private float SampledSpriteAlpha(Vector2 localPoint, Bounds bounds)
    {
        var renderer = targetRenderer;
        var sprite = renderer?.sprite;
        var texture = sprite?.texture;
        if (sprite == null || texture == null || unreadableTextureId == texture.GetInstanceID())
        {
            return 0f;
        }

        var normalized = new Vector2(
            Mathf.InverseLerp(bounds.min.x, bounds.max.x, localPoint.x),
            Mathf.InverseLerp(bounds.min.y, bounds.max.y, localPoint.y));
        if (normalized.x <= 0f || normalized.x >= 1f || normalized.y <= 0f || normalized.y >= 1f)
        {
            return 0f;
        }

        try
        {
            var rect = sprite.textureRect;
            var u = (rect.x + rect.width * normalized.x) / texture.width;
            var v = (rect.y + rect.height * normalized.y) / texture.height;
            return texture.GetPixelBilinear(u, v).a;
        }
        catch (UnityException)
        {
            unreadableTextureId = texture.GetInstanceID();
            return 0f;
        }
    }

    private static float FallbackBodyMask(Vector2 localPoint, Bounds bounds)
    {
        var uv = new Vector2(
            Mathf.InverseLerp(bounds.min.x, bounds.max.x, localPoint.x),
            Mathf.InverseLerp(bounds.min.y, bounds.max.y, localPoint.y));
        if (uv.x <= 0f || uv.x >= 1f || uv.y <= 0f || uv.y >= 1f)
        {
            return 0f;
        }

        var torso = EllipseMask(uv, new Vector2(0.52f, 0.48f), new Vector2(0.14f, 0.27f));
        var dress = EllipseMask(uv, new Vector2(0.52f, 0.25f), new Vector2(0.2f, 0.2f));
        var hair = EllipseMask(uv, new Vector2(0.44f, 0.54f), new Vector2(0.28f, 0.22f));
        var rightSleeve = EllipseMask(uv, new Vector2(0.67f, 0.38f), new Vector2(0.16f, 0.2f));
        return Mathf.Max(Mathf.Max(torso, dress), Mathf.Max(hair, rightSleeve));
    }

    private static float EllipseMask(Vector2 uv, Vector2 center, Vector2 radius)
    {
        var dx = (uv.x - center.x) / Mathf.Max(radius.x, 0.001f);
        var dy = (uv.y - center.y) / Mathf.Max(radius.y, 0.001f);
        var distance = dx * dx + dy * dy;
        return 1f - Mathf.SmoothStep(0.72f, 1f, distance);
    }

}
