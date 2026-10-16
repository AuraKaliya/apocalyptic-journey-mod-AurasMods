using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.IO;
using System.Linq;
using UnityEngine;
using Object=UnityEngine.Object;

namespace AuraToolsExp.Dll.Features.CustomCards;

/// <summary>Owns a readable image copy. Catalog sprites and their atlas textures are always borrowed.</summary>
internal sealed class CustomCardImageSource : IDisposable
{
    // Unity's current API also exposes Span overloads whose core-library identity
    // is unavailable to net472. Bind the verified byte[] overload explicitly.
    private static readonly Func<Texture2D,byte[],bool,bool> Decode=(Func<Texture2D,byte[],bool,bool>)Delegate.CreateDelegate(
        typeof(Func<Texture2D,byte[],bool,bool>),typeof(ImageConversion).GetMethod("LoadImage",new[]{typeof(Texture2D),typeof(byte[]),typeof(bool)})
        ??throw new MissingMethodException(TextCatalog.Text("宿主未提供图片数组解码接口。")));
    internal CardImageRaster Raster { get; }
    internal Texture2D Texture { get; private set; }
    internal static int LiveSources { get; private set; }
    private bool disposed;
    private CustomCardImageSource(CardImageRaster raster,Texture2D texture){Raster=raster;Texture=texture;LiveSources++;}
    internal static CustomCardImageSource FromFile(string path)
    {
        var info=new FileInfo(path);if(!info.Exists||info.Length>8*1024*1024)throw new InvalidOperationException(TextCatalog.Text("底图文件无效或超过 8 MB。"));
        var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
        try
        {
            if(!Decode(texture,File.ReadAllBytes(path),false)||texture.width>4096||texture.height>4096)throw new InvalidOperationException(TextCatalog.Text("请选择不超过 4096 × 4096 的 PNG 或 JPG 图片。"));
            return new(Read(texture),texture);
        }
        catch{Object.Destroy(texture);throw;}
    }
    internal static CustomCardImageSource FromRaster(CardImageRaster raster)=>new(raster,CreateTexture(raster));
    internal static CustomCardImageSource FromSprite(Sprite sprite)
    {
        if(sprite==null||sprite.texture==null)throw new InvalidOperationException(TextCatalog.Text("卡面资源不可用。"));
        int width=Mathf.CeilToInt(sprite.rect.width),height=Mathf.CeilToInt(sprite.rect.height);
        if(width<1||height<1||width>4096||height>4096)throw new InvalidOperationException(TextCatalog.Text("卡面尺寸无效或超过 4096 × 4096。"));
        var uv=sprite.uv;var vertices=sprite.vertices;var indices=sprite.triangles;
        if(uv.Length==0||vertices.Length!=uv.Length)throw new InvalidOperationException(TextCatalog.Text("卡面图集坐标无效。"));
        float minU=uv.Min(p=>p.x),maxU=uv.Max(p=>p.x),minV=uv.Min(p=>p.y),maxV=uv.Max(p=>p.y);
        if(maxU<=minU||maxV<=minV)throw new InvalidOperationException(TextCatalog.Text("卡面图像区域无效。"));
        var region=ReadGpuRegion(sprite.texture,new(minU,minV,maxU-minU,maxV-minV));
        var pixels=new uint[width*height];
        var positions=vertices.Select(v=>v*sprite.pixelsPerUnit+sprite.pivot).ToArray();
        float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
        for(int triangle=0;triangle+2<indices.Length;triangle+=3)
        {
            int ia=indices[triangle],ib=indices[triangle+1],ic=indices[triangle+2];
            var a=positions[ia];var b=positions[ib];var c=positions[ic];float area=Cross(b-a,c-a);if(Math.Abs(area)<.000001f)continue;
            int left=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))));int right=Mathf.Min(width,Mathf.CeilToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))));
            int bottom=Mathf.Max(0,Mathf.FloorToInt(Mathf.Min(a.y,Mathf.Min(b.y,c.y))));int top=Mathf.Min(height,Mathf.CeilToInt(Mathf.Max(a.y,Mathf.Max(b.y,c.y))));
            for(int y=bottom;y<top;y++)for(int x=left;x<right;x++)
            {
                var point=new Vector2(x+.5f,y+.5f);float wb=Cross(point-a,c-a)/area,wc=Cross(b-a,point-a)/area,wa=1-wb-wc;
                if(wa<-.00001f||wb<-.00001f||wc<-.00001f)continue;
                var tex=uv[ia]*wa+uv[ib]*wb+uv[ic]*wc;
                pixels[y*width+x]=region.Sample((tex.x-minU)/(maxU-minU),(tex.y-minV)/(maxV-minV));
            }
        }
        return FromRaster(new(width,height,pixels));
    }
    private static CardImageRaster ReadGpuRegion(Texture source,Rect uv)
    {
        int width=Mathf.Clamp(Mathf.RoundToInt(source.width*uv.width),1,4096),height=Mathf.Clamp(Mathf.RoundToInt(source.height*uv.height),1,4096);
        var previous=RenderTexture.active;bool previousSrgb=GL.sRGBWrite;
        RenderTexture? target=null;Texture2D? readable=null;
        try
        {
            target=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;
            Graphics.Blit(source,target,new Vector2(uv.width,uv.height),new Vector2(uv.x,uv.y));
            RenderTexture.active=target;readable=new Texture2D(width,height,TextureFormat.RGBA32,false);
            readable.ReadPixels(new Rect(0,0,width,height),0,0,false);readable.Apply(false,false);
            return Read(readable);
        }
        finally
        {
            RenderTexture.active=previous;GL.sRGBWrite=previousSrgb;
            if(readable!=null)Object.Destroy(readable);if(target!=null)RenderTexture.ReleaseTemporary(target);
        }
    }
    private static CardImageRaster Read(Texture2D texture)
    {
        var colors=texture.GetPixels32();var values=new uint[colors.Length];
        for(int i=0;i<colors.Length;i++){var c=colors[i];values[i]=((uint)c.r<<24)|((uint)c.g<<16)|((uint)c.b<<8)|c.a;}
        return new(texture.width,texture.height,values);
    }
    private static Texture2D CreateTexture(CardImageRaster raster)
    {
        var texture=new Texture2D(raster.Width,raster.Height,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
        var values=new Color32[raster.Pixels.Length];for(int i=0;i<values.Length;i++){uint c=raster.Pixels[i];values[i]=new((byte)(c>>24),(byte)(c>>16),(byte)(c>>8),(byte)c);}
        texture.SetPixels32(values);texture.Apply(false,false);return texture;
    }
    public void Dispose(){if(disposed)return;disposed=true;if(Texture!=null)Object.Destroy(Texture);LiveSources--;}
}
