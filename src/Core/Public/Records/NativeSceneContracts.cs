using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Records;

/// <summary>One instance of a visible, native renderable in the authenticated player's battle. Matrix maps its original local vertices to clip coordinates.</summary>
public sealed class RecordedVisualPiece
{
    public string Group {get;internal set;}="";
    public string Instance {get;internal set;}="";
    public string Definition {get;internal set;}="";
    public long Generation {get;internal set;}
    public string Template {get;internal set;}="";
    public string Part {get;internal set;}="";
    public string Shader {get;internal set;}="";
    public string Texture {get;internal set;}="";
    public string TextureFilter {get;internal set;}="";
    public string TextureWrapU {get;internal set;}="";
    public string TextureWrapV {get;internal set;}="";
    public string Geometry {get;internal set;}="";
    public string Text {get;internal set;}="";
    public string Sprite {get;internal set;}="";
    public IReadOnlyList<float> Matrix {get;internal set;}=Array.Empty<float>();
    public IReadOnlyList<float> WorldMatrix {get;internal set;}=Array.Empty<float>();
    public IReadOnlyList<float> ViewMatrix {get;internal set;}=Array.Empty<float>();
    public IReadOnlyList<float> ProjectionMatrix {get;internal set;}=Array.Empty<float>();
    public IReadOnlyList<float> Eye {get;internal set;}=Array.Empty<float>();
    public IReadOnlyList<string> ShaderKeywords {get;internal set;}=Array.Empty<string>();
    public int Queue {get;internal set;}=-1;
    public bool IsCanvas {get;internal set;}
    public int SortingGroupLayer {get;internal set;}
    public int SortingGroupOrder {get;internal set;}
    public string SortingGroup {get;internal set;}="";
    public float SortingGroupDepth {get;internal set;}
    public IReadOnlyList<float> Tint {get;internal set;}=Array.Empty<float>();
    public float Depth {get;internal set;}
    public int Layer {get;internal set;}
    public int Order {get;internal set;}
    public int CanvasOrder {get;internal set;}
    public IReadOnlyList<float> TextureTransform {get;internal set;}=Array.Empty<float>();
    public bool Overlay {get;internal set;}
    public IReadOnlyDictionary<string,float> Numbers {get;internal set;}=new Dictionary<string,float>();
    public IReadOnlyDictionary<string,string> Colors {get;internal set;}=new Dictionary<string,string>();
}
/// <summary>Format 1 stores vertices and original UV channels as flat arrays, RGBA vertex colors as RRGGBBAA, and triangle indices.</summary>
public sealed class RecordedVisualGeometry
{
    public int Version {get;internal set;}=1;
    public IReadOnlyList<float> Positions {get;internal set;}=Array.Empty<float>();
    public IReadOnlyList<float> Uv {get;internal set;}=Array.Empty<float>();
    public IReadOnlyList<float> Uv2 {get;internal set;}=Array.Empty<float>();
    public IReadOnlyList<uint> Colors {get;internal set;}=Array.Empty<uint>();
    public IReadOnlyList<int> Triangles {get;internal set;}=Array.Empty<int>();
}
/// <summary>Private native scene. An incomplete sample and elapsed time beyond HoldMilliseconds mark a gap.</summary>
public sealed class RecordedNativeScene
{
    public int Version {get;internal set;}=1;
    public int Width {get;internal set;}public int Height {get;internal set;}
    public int HoldMilliseconds {get;internal set;}
    /// <summary>Format 2 only. SHA-256 of the authorized battle camera PNG. Each indexed
    /// native mesh projects into this image. Empty for format 1 and missing frames.</summary>
    public string CameraColor {get;internal set;}="";
    public string ClearColor {get;internal set;}="";
    public IReadOnlyList<RecordedVisualPiece> Pieces {get;internal set;}=Array.Empty<RecordedVisualPiece>();
    public IReadOnlyList<string> Gaps {get;internal set;}=Array.Empty<string>();
}
/// <summary>Additional read interface on IRecordApi. Resolve only files referenced by this observation in this local sealed or live view.</summary>
public interface IRecordNativeSceneApi
{
    Result<RecordedVisualGeometry> GetOriginalGeometry(string recordId,string observationId,string sha256);
    Result<byte[]> GetOriginalTexturePng(string recordId,string observationId,string sha256);
}
