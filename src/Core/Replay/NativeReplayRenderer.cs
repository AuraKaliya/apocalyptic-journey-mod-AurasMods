using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Records;
using Aura.Foundation.Storage;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace Aura.Core.Replay;

/// <summary>Renders only recorded triangles, archived texture bytes and supported built-in shaders into a private target.</summary>
internal sealed class NativeReplayRenderer : IDisposable
{
    private static readonly HashSet<string> Shaders=new(StringComparer.Ordinal){"Sprites/Default","UI/Default","Unlit/Texture","Unlit/Transparent",
        "TextMeshPro/Distance Field","TextMeshPro/Mobile/Distance Field","TextMeshPro/Bitmap","TextMeshPro/Sprite"};
    private static readonly HashSet<string> Keywords=new(StringComparer.Ordinal){"UNITY_UI_CLIP_RECT","UNITY_UI_ALPHACLIP","OUTLINE_ON"};
    private readonly ReplaySceneTrack track;
    private readonly Dictionary<string,Texture2D> textures=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Mesh> shapes=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Material> materials=new(StringComparer.Ordinal);
    private long cacheBytes;
    private Color32[] black=Array.Empty<Color32>();
    private sealed class FrameBudgetExceeded : Exception
    {internal FrameBudgetExceeded():base("这张原画面的纹理与模型超过本机回放预算。"){}}
    private void Reserve(long additional)
    {if(additional<0||cacheBytes+additional>256L*1024*1024)throw new FrameBudgetExceeded();}
    private static readonly int MainTexture=Shader.PropertyToID("_MainTex"),Tint=Shader.PropertyToID("_Color");
    private static readonly int Eye=Shader.PropertyToID("_WorldSpaceCameraPos"),ScreenInfo=Shader.PropertyToID("_ScreenParams");
    internal NativeReplayRenderer(ReplaySceneTrack track){this.track=track;}
    private static bool Number(float n)=>!float.IsNaN(n)&&!float.IsInfinity(n);
    private static Matrix4x4 Matrix(IReadOnlyList<float> v)
    {
        if(v.Count!=16||v.Any(n=>!Number(n)))throw new InvalidDataException("原画面变换矩阵无效。");
        var m=new Matrix4x4();for(int i=0;i<16;i++)m[i]=v[i];return m;
    }
    private static Color ColorOf(string s)
    {
        if(s.Length!=8||!ColorUtility.TryParseHtmlString("#"+s,out var c))throw new InvalidDataException("原画面的颜色无效。");
        return c;
    }
    private static int PngInt(byte[] b,int i)=>(b[i]<<24)|(b[i+1]<<16)|(b[i+2]<<8)|b[i+3];
    private Texture2D OriginalTexture(RecordedVisualPiece piece)
    {
        if(!Enum.TryParse<FilterMode>(piece.TextureFilter,false,out var filter)||filter is not (FilterMode.Point or FilterMode.Bilinear)||
            !Enum.TryParse<TextureWrapMode>(piece.TextureWrapU,false,out var u)||!Enum.IsDefined(typeof(TextureWrapMode),u)||
            !Enum.TryParse<TextureWrapMode>(piece.TextureWrapV,false,out var v)||!Enum.IsDefined(typeof(TextureWrapMode),v))
            throw new InvalidDataException("该原纹理缺少可核对的采样与边缘方式。");
        string key=piece.Texture+"|"+filter+"|"+u+"|"+v;
        if(textures.TryGetValue(key,out var ready))return ready;
        var bytes=track.Read(piece.Texture);
        if(bytes.Length<33||PngInt(bytes,0)!=unchecked((int)0x89504e47)||PngInt(bytes,4)!=0x0d0a1a0a||PngInt(bytes,12)!=0x49484452)
            throw new InvalidDataException("原画面 PNG 表头损坏。");
        int width=PngInt(bytes,16),height=PngInt(bytes,20);
        if(width<=0||height<=0||width>8192||height>8192||(long)width*height>16777216)throw new InvalidDataException("归档纹理尺寸超出支持范围。");
        Reserve(4L*width*height);
        var texture=new Texture2D(2,2,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            if(!texture.LoadImage(bytes,true)||texture.width!=width||texture.height!=height)throw new InvalidDataException("无法解码已归档原图。");
            texture.filterMode=filter;texture.wrapModeU=u;texture.wrapModeV=v;texture.anisoLevel=0;
            textures.Add(key,texture);cacheBytes+=4L*width*height;return texture;
        }
        catch{Object.Destroy(texture);throw;}
    }
    private Mesh OriginalMesh(string id)
    {
        if(shapes.TryGetValue(id,out var ready))return ready;
        var g=RecordJson.Decode<RecordedVisualGeometry>(AtomicFileStore.ReadUtf8(track.Read(id)));
        int n=g.Positions.Count/3;
        if(g.Version!=1||n==0||n>600000||g.Positions.Count!=n*3||g.Uv.Count!=n*2||g.Uv2.Count!=0&&g.Uv2.Count!=n*2||
            g.Colors.Count!=0&&g.Colors.Count!=n||g.Triangles.Count==0||g.Triangles.Count%3!=0||g.Triangles.Count>1800000||
            g.Triangles.Any(i=>i<0||i>=n)||g.Positions.Any(v=>!Number(v))||g.Uv.Any(v=>!Number(v))||g.Uv2.Any(v=>!Number(v)))
            throw new InvalidDataException("原画面的形状或 UV 不完整。");
        Reserve((long)n*48+4L*g.Triangles.Count);
        var v=new Vector3[n];var uv=new Vector2[n];var uv2=g.Uv2.Count==0?null:new Vector2[n];var colors=new Color32[n];
        for(int i=0;i<n;i++)
        {
            v[i]=new Vector3(g.Positions[i*3],g.Positions[i*3+1],g.Positions[i*3+2]);uv[i]=new Vector2(g.Uv[i*2],g.Uv[i*2+1]);
            if(uv2!=null)uv2[i]=new Vector2(g.Uv2[i*2],g.Uv2[i*2+1]);
            uint c=g.Colors.Count==0?uint.MaxValue:g.Colors[i];colors[i]=new Color32((byte)(c>>24),(byte)(c>>16),(byte)(c>>8),(byte)c);
        }
        var mesh=new Mesh{hideFlags=HideFlags.HideAndDontSave,indexFormat=n>65535?IndexFormat.UInt32:IndexFormat.UInt16};
        try
        {
            mesh.vertices=v;mesh.uv=uv;if(uv2!=null)mesh.uv2=uv2;mesh.colors32=colors;mesh.triangles=g.Triangles.ToArray();
            mesh.RecalculateNormals();mesh.RecalculateBounds();mesh.UploadMeshData(true);
            shapes.Add(id,mesh);cacheBytes+=(long)n*48+4L*g.Triangles.Count;return mesh;
        }
        catch{Object.Destroy(mesh);throw;}
    }
    private Material OriginalMaterial(RecordedVisualPiece piece)
    {
        if(!Shaders.Contains(piece.Shader)||piece.ShaderKeywords.Any(k=>!Keywords.Contains(k)))throw new InvalidDataException("原片段使用了未支持的材质或关键字。");
        string key=piece.Shader+"|"+string.Join("|",piece.ShaderKeywords.OrderBy(k=>k,StringComparer.Ordinal));
        if(materials.TryGetValue(key,out var material))return material;
        var shader=Shader.Find(piece.Shader);
        if(shader==null||!shader.isSupported||shader.passCount!=1)throw new InvalidDataException("当前图形设备未提供原着色器 "+piece.Shader);
        material=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
        foreach(string keyword in piece.ShaderKeywords)material.EnableKeyword(keyword);
        // The recorded triangles were clipped on the recording side. An unbounded local clip avoids clipping twice.
        if(material.HasProperty("_ClipRect"))material.SetVector("_ClipRect",new Vector4(-1e12f,-1e12f,1e12f,1e12f));
        materials.Add(key,material);return material;
    }
    private static IEnumerable<RecordedVisualPiece> DrawOrder(RecordedNativeScene scene)=>scene.Pieces.Select((p,i)=>(p,i))
        .OrderBy(x=>x.p.Overlay?2:x.p.Queue>=0&&x.p.Queue<=2500?0:1)
        .ThenBy(x=>x.p.Queue<0?3000:x.p.Queue).ThenBy(x=>x.p.Queue<0?x.p.Layer:x.p.SortingGroupLayer)
        .ThenBy(x=>x.p.Queue<0?x.p.CanvasOrder:x.p.SortingGroupOrder)
        .ThenBy(x=>x.p.IsCanvas?0:x.p.Queue>=0&&x.p.Queue<=2500?x.p.SortingGroupDepth:-x.p.SortingGroupDepth)
        .ThenBy(x=>x.p.SortingGroup,StringComparer.Ordinal).ThenBy(x=>x.p.Layer).ThenBy(x=>x.p.Order)
        .ThenBy(x=>x.p.IsCanvas?0:-x.p.Depth).ThenBy(x=>x.i).Select(x=>x.p);
    private void Add(CommandBuffer commands,RecordedVisualPiece piece)
    {
        if(piece.Tint.Count!=4||piece.Tint.Any(v=>!Number(v)))throw new InvalidDataException("原图层颜色分量缺失。");
        var mat=OriginalMaterial(piece);var props=new MaterialPropertyBlock();
        var image=OriginalTexture(piece);props.SetTexture(MainTexture,image);
        var baseColor=Color.white;
        foreach(var entry in piece.Colors)
        {
            if(entry.Key is not ("_Color" or "_FaceColor" or "_OutlineColor"))throw new InvalidDataException("画面材质颜色字段不受支持。");
            var color=ColorOf(entry.Value);if(entry.Key=="_Color")baseColor=color;else props.SetColor(entry.Key,color);
        }
        foreach(var entry in piece.Numbers)
        {
            if(entry.Key is not ("_GradientScale" or "_FaceDilate" or "_OutlineWidth" or "_OutlineSoftness" or "_WeightNormal" or "_WeightBold" or
                "_ScaleRatioA" or "_Sharpness" or "_TextureWidth" or "_TextureHeight")||!Number(entry.Value))throw new InvalidDataException("画面材质数值字段不受支持。");
            props.SetFloat(entry.Key,entry.Value);
        }
        var tint=new Color(piece.Tint[0],piece.Tint[1],piece.Tint[2],piece.Tint[3]);
        if(mat.HasProperty(Tint))props.SetColor(Tint,baseColor*tint);
        else if(mat.HasProperty("_FaceColor"))
            props.SetColor("_FaceColor",(piece.Colors.TryGetValue("_FaceColor",out var face)?ColorOf(face):Color.white)*tint);
        else if(tint!=Color.white)throw new InvalidDataException("原着色器无法还原独立染色层。");
        Matrix4x4 model,view,projection;
        if(piece.WorldMatrix.Count!=0)
        {
            model=Matrix(piece.WorldMatrix);view=Matrix(piece.ViewMatrix);projection=Matrix(piece.ProjectionMatrix);
            if(piece.Eye.Count!=3||piece.Eye.Any(v=>!Number(v)))throw new InvalidDataException("原相机观察点缺失。");
            commands.SetGlobalVector(Eye,new Vector4(piece.Eye[0],piece.Eye[1],piece.Eye[2],1));
        }
        else
        {
            if(piece.Shader.Contains("Distance Field"))throw new InvalidDataException("旧录像缺少原字形着色所需的视图与模型矩阵。");
            model=Matrix4x4.identity;view=Matrix4x4.identity;projection=Matrix(piece.Matrix);
        }
        commands.SetViewProjectionMatrices(view,GL.GetGPUProjectionMatrix(projection,true));
        commands.DrawMesh(OriginalMesh(piece.Geometry),model,mat,0,0,props);
    }
    internal void Draw(RecordedNativeScene scene,Texture2D output)
    {
        if(SystemInfo.graphicsDeviceType==GraphicsDeviceType.Null)throw new InvalidDataException("图形设备不能重现原生场景。");
        if(cacheBytes>192L*1024*1024)Clear();
        long previousBytes=cacheBytes;
        try{DrawOriginal(scene,output);}
        catch(FrameBudgetExceeded) when(previousBytes!=0){Clear();DrawOriginal(scene,output);}
    }
    private void DrawOriginal(RecordedNativeScene scene,Texture2D output)
    {
        int w=output.width,h=output.height;float fit=Math.Min((float)w/scene.Width,(float)h/scene.Height);
        int vw=Mathf.Clamp(Mathf.RoundToInt(scene.Width*fit),1,w),vh=Mathf.Clamp(Mathf.RoundToInt(scene.Height*fit),1,h);
        var previous=RenderTexture.active;
        var target=RenderTexture.GetTemporary(vw,vh,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var eye=Shader.GetGlobalVector(Eye);var screen=Shader.GetGlobalVector(ScreenInfo);
        var commands=new CommandBuffer{name="Aura recorded native frame"};
        GL.PushMatrix();
        try
        {
            if (scene.Version==2)
            {
                var original=OriginalTexture(scene.Pieces[0]);
                if (original.width!=scene.Width || original.height!=scene.Height)
                    throw new InvalidDataException("本人原战斗画面的像素尺寸与归档不符。");
                Graphics.Blit(original,target);
            }
            else
            {
                commands.SetRenderTarget(target);commands.SetViewport(new Rect(0,0,vw,vh));commands.ClearRenderTarget(true,true,ColorOf(scene.ClearColor));
                commands.SetGlobalVector(ScreenInfo,new Vector4(vw,vh,1+1f/vw,1+1f/vh));
                foreach(var piece in DrawOrder(scene))Add(commands,piece);
                commands.SetGlobalVector(Eye,eye);commands.SetGlobalVector(ScreenInfo,screen);
                Graphics.ExecuteCommandBuffer(commands);
            }
            if(vw!=w||vh!=h)
            {
                if(black.Length!=w*h){black=new Color32[w*h];Array.Fill(black,new Color32(0,0,0,255));}
                output.SetPixels32(black);
            }
            RenderTexture.active=target;output.ReadPixels(new Rect(0,0,vw,vh),(w-vw)/2,(h-vh)/2);output.Apply(false);
        }
        finally
        {
            commands.Release();Shader.SetGlobalVector(Eye,eye);Shader.SetGlobalVector(ScreenInfo,screen);
            GL.PopMatrix();RenderTexture.active=previous;RenderTexture.ReleaseTemporary(target);
        }
    }
    private void Clear()
    {
        foreach(var image in textures.Values)Object.Destroy(image);textures.Clear();
        foreach(var mesh in shapes.Values)Object.Destroy(mesh);shapes.Clear();cacheBytes=0;
    }
    public void Dispose(){Clear();foreach(var material in materials.Values)Object.Destroy(material);materials.Clear();}
}
