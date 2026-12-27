using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

/// <summary>Bounded, reused geometry owned solely by a field presentation instance.</summary>
internal sealed class SceneryMesh : IDisposable
{
    private readonly GameObject root;
    private readonly Mesh mesh;
    private readonly bool worldCoordinates;
    private readonly List<Vector3> vertices;
    private readonly List<Color32> colors;
    private readonly List<Vector2> uvs;
    private readonly List<int> triangles;
    private bool disposed;
    private Matrix4x4 inverse;

    internal SceneryMesh(string name, Transform parent, Material material, string layer, int order, bool worldCoordinates = false)
        : this(name,parent,material,layer,order,worldCoordinates,48,72) { }

    // The three scenery sheets contain at most twelve quads each. Only the two
    // effect meshes need space for hundreds of points, and grow for richer providers.
    internal SceneryMesh(string name,Transform parent,Material material,string layer,int order,bool worldCoordinates,int points,int indices)
    {
        vertices=new(points);colors=new(points);uvs=new(points);triangles=new(indices);
        this.worldCoordinates = worldCoordinates;
        root = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        root.transform.SetParent(parent, false);
        mesh = new Mesh { name = name + ".Mesh" };
        mesh.MarkDynamic();
        if(worldCoordinates)inverse=ParentMatrix;
        root.GetComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = Renderer = root.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        // The isolated editor only has Default. Preserve the game layer order in its offscreen camera.
        bool preview = Application.isEditor && !Application.isPlaying;
        renderer.sortingLayerName = preview ? "Default" : layer;
        renderer.sortingOrder = order + (preview ? layer == "foreground" ? 400 : layer == "middleground" ? 200 : 0 : 0);
        renderer.allowOcclusionWhenDynamic = false;
    }

    internal MeshRenderer Renderer { get; }
    internal Transform Parent=>root.transform.parent;
    internal Matrix4x4 ParentMatrix=>root.transform.worldToLocalMatrix;

    public void Clear()
    {
        if(worldCoordinates)inverse=ParentMatrix;
        vertices.Clear();
        colors.Clear();
        uvs.Clear();
        triangles.Clear();
    }

    public void Quad(Rect rect, Color bottom, Color top, Rect? uv = null)
    {
        var texture = uv ?? new Rect(0f, 0f, 1f, 1f);
        var index = vertices.Count;
        Vertex(new Vector2(rect.xMin, rect.yMin), bottom, new Vector2(texture.xMin, texture.yMin));
        Vertex(new Vector2(rect.xMin, rect.yMax), top, new Vector2(texture.xMin, texture.yMax));
        Vertex(new Vector2(rect.xMax, rect.yMax), top, new Vector2(texture.xMax, texture.yMax));
        Vertex(new Vector2(rect.xMax, rect.yMin), bottom, new Vector2(texture.xMax, texture.yMin));
        Triangle(index, index + 1, index + 2);
        Triangle(index, index + 2, index + 3);
    }

    // Identical unit directions for all circles of a given resolution. Retain the
    // original floating point end point so the seam also matches the authored image.
    private static readonly Vector2[]?[] circles = new Vector2[53][];
    private static Vector2[] Circle(int segments)
    {
        if(segments<=0||segments>=circles.Length)throw new ArgumentOutOfRangeException(nameof(segments));
        if(circles[segments] is {} known)return known;
        var result=new Vector2[segments+1];
        for(int i=0;i<=segments;i++)
        {
            float angle=i*Mathf.PI*2f/segments;
            result[i]=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
        }
        return circles[segments]=result;
    }

    public void Glow(Vector2 center, float radiusX, float radiusY, Color color, int segments = 24)
    {
        if (color.a <= 0.001f || radiusX <= 0f || radiusY <= 0f) return;
        var index = vertices.Count;
        Vertex(center, color, Vector2.one * 0.5f);
        Color32 edge = new Color(color.r, color.g, color.b, 0f);
        var unit=Circle(segments);
        for (var i = 0; i <= segments; i++)
        {
            var direction = unit[i];
            Vertex(center + new Vector2(direction.x * radiusX, direction.y * radiusY), edge,
                direction * 0.5f + Vector2.one * 0.5f);
            if (i > 0) Triangle(index, index + i + 1, index + i);
        }
    }

    public void Ring(Vector2 center, float radiusX, float radiusY, float thickness, Color color, int segments = 48)
    {
        if (color.a <= 0.001f) return;
        var unit=Circle(segments);
        var outer=new Vector2(radiusX,radiusY);
        var inner=new Vector2(radiusX-thickness,Math.Max(0f,radiusY-thickness));
        Color32 tint=color;
        // Adjacent segments share both ends. Preserve winding and the original diagonal.
        for(int i=0;i<=segments;i++)
        {
            var index=vertices.Count;
            Vertex(center+Vector2.Scale(unit[i],outer),tint,Vector2.zero);
            Vertex(center+Vector2.Scale(unit[i],inner),tint,Vector2.zero);
            if(i==0)continue;
            Triangle(index-2,index,index+1);
            Triangle(index-2,index+1,index-1);
        }
    }

    public void Petal(Vector2 center, float size, float angle, Color color)
    {
        var index = vertices.Count;
        var along = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * size;
        var across = new Vector2(-along.y, along.x) * 0.45f;
        Vertex(center - along, color, Vector2.zero);
        Vertex(center + across, color, Vector2.zero);
        Vertex(center + along, color, Vector2.zero);
        Vertex(center - across, color, Vector2.zero);
        Triangle(index, index + 1, index + 2);
        Triangle(index, index + 2, index + 3);
    }

    private void Face(Vector2 a,Vector2 b,Vector2 c,Color color)
    {
        var index=vertices.Count;
        Vertex(a,color,Vector2.zero);Vertex(b,color,Vector2.zero);Vertex(c,color,Vector2.zero);
        Triangle(index,index+1,index+2);
    }
    public void Spark(Vector2 p,float size,Color color)
    {
        Face(p+new Vector2(-size*.14f,0),p+new Vector2(size*.14f,0),p+Vector2.up*size,color);
        Face(p+new Vector2(size*.14f,0),p+new Vector2(-size*.14f,0),p-Vector2.up*size,color);
        Face(p+new Vector2(0,size*.12f),p+new Vector2(0,-size*.12f),p-Vector2.right*size*.75f,color);
        Face(p+new Vector2(0,-size*.12f),p+new Vector2(0,size*.12f),p+Vector2.right*size*.75f,color);
    }
    internal void Paint(UnityEngine.Rendering.CommandBuffer target)
    {
        if(!disposed&&mesh.vertexCount!=0)
            target.DrawMesh(mesh,root.transform.localToWorldMatrix,Renderer.sharedMaterial,0,0);
    }

    internal void Empty()
    {
        if(disposed||mesh.vertexCount==0)return;
        Clear();mesh.Clear();
    }

    public void Commit()
    {
        if (disposed) return;
        mesh.Clear();
        mesh.SetVertices(vertices);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0, true);
    }

    private void Vertex(Vector2 position, Color32 color, Vector2 uv)
    {
        var point = new Vector3(position.x, position.y, 0f);
        vertices.Add(worldCoordinates ? inverse.MultiplyPoint3x4(point) : point);
        colors.Add(color);
        uvs.Add(uv);
    }

    private void Triangle(int a, int b, int c)
    {
        triangles.Add(a);
        triangles.Add(b);
        triangles.Add(c);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (root != null)
        {
            root.SetActive(false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(root);
            else UnityEngine.Object.DestroyImmediate(root);
        }
        if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
        else UnityEngine.Object.DestroyImmediate(mesh);
    }
}
