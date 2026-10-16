using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using AuraToolsExp.Dll.Features.PixelEmoji;

namespace AuraToolsExp.Dll.Features.CustomCards;

internal enum CardImageFit { Contain, Cover, Stretch }

/// <summary>Bottom-left RGBA raster, independent of Unity textures and atlas storage.</summary>
internal sealed class CardImageRaster
{
    internal int Width { get; }
    internal int Height { get; }
    internal uint[] Pixels { get; }
    internal CardImageRaster(int width,int height,uint[] pixels)
    {
        if(width<1||height<1||width>4096||height>4096||pixels==null||pixels.Length!=width*height)throw new ArgumentException(TextCatalog.Text("图片尺寸或像素数据无效。"));
        Width=width;Height=height;Pixels=pixels;
    }
    internal uint Sample(double u,double v)
    {
        double x=Math.Max(0,Math.Min(Width-1,u*Width-.5)),y=Math.Max(0,Math.Min(Height-1,v*Height-.5));
        int x0=(int)x,y0=(int)y,x1=Math.Min(Width-1,x0+1),y1=Math.Min(Height-1,y0+1);
        double fx=x-x0,fy=y-y0,r=0,g=0,b=0,a=0;
        void Add(uint pixel,double weight)
        {
            double alpha=(pixel&255)*weight;a+=alpha;r+=(pixel>>24)*alpha;g+=((pixel>>16)&255)*alpha;b+=((pixel>>8)&255)*alpha;
        }
        Add(Pixels[y0*Width+x0],(1-fx)*(1-fy));Add(Pixels[y0*Width+x1],fx*(1-fy));Add(Pixels[y1*Width+x0],(1-fx)*fy);Add(Pixels[y1*Width+x1],fx*fy);
        if(a<=0)return 0;
        return ((uint)Math.Round(r/a)<<24)|((uint)Math.Round(g/a)<<16)|((uint)Math.Round(b/a)<<8)|(uint)Math.Round(a);
    }
}

internal sealed class CardImagePlacement
{
    internal CardImageFit Fit=CardImageFit.Contain;
    internal double Zoom=1,OffsetX,OffsetY;
    internal (double Width,double Height,double X,double Y) Bounds(int width,int height)
    {
        if(!Enum.IsDefined(typeof(CardImageFit),Fit)||double.IsNaN(Zoom)||double.IsInfinity(Zoom)||double.IsNaN(OffsetX)||double.IsInfinity(OffsetX)||double.IsNaN(OffsetY)||double.IsInfinity(OffsetY))
            throw new ArgumentException(TextCatalog.Text("裁剪位置无效。"));
        if(Fit==CardImageFit.Stretch)return (1,1,0,0);
        double reference=Fit==CardImageFit.Contain?Math.Max(width,height):Math.Min(width,height);
        double zoom=Fit==CardImageFit.Cover?Math.Max(1,Math.Min(8,Zoom)):1;
        double w=width/reference*zoom,h=height/reference*zoom;
        double dx=Math.Abs(w-1)/2,dy=Math.Abs(h-1)/2;
        return (w,h,(1-w)/2+Math.Max(-dx,Math.Min(dx,OffsetX)),(1-h)/2+Math.Max(-dy,Math.Min(dy,OffsetY)));
    }
    internal void Reset(CardImageFit fit){Fit=fit;Zoom=1;OffsetX=OffsetY=0;}
}

internal static class CardBlueprintImage
{
    internal static CustomCardArtwork Convert(CardImageRaster source,int size,CardImagePlacement placement)
    {
        if(size!=64&&size!=128)throw new ArgumentOutOfRangeException(nameof(size));
        var bounds=placement.Bounds(source.Width,source.Height);var pixels=new byte[size*size];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++)
        {
            double u=((x+.5)/size-bounds.X)/bounds.Width,v=((y+.5)/size-bounds.Y)/bounds.Height;
            if(u<0||u>=1||v<0||v>=1)continue;
            uint sample=source.Sample(u,v);if((sample&255)<=76.5)continue;
            int bestDistance=int.MaxValue;byte best=0;
            for(byte i=1;i<PixelEmojiCodec.PaletteRgba.Length;i++)
            {
                uint color=PixelEmojiCodec.PaletteRgba[i];int r=(int)(color>>24)-(int)(sample>>24),g=(int)((color>>16)&255)-(int)((sample>>16)&255),b=(int)((color>>8)&255)-(int)((sample>>8)&255);
                int distance=r*r+g*g+b*b;if(distance<bestDistance){bestDistance=distance;best=i;}
            }
            pixels[y*size+x]=best;
        }
        return new(){Size=size,UsePixels=true,TemplateIcon="",Pixels=System.Convert.ToBase64String(pixels)};
    }

    internal static void UpgradeLegacyCanvas(CustomCardArtwork artwork)
    {
        if(artwork==null||!CardPixelCanvas.IsValid(artwork.Size,artwork.Pixels))throw new InvalidOperationException(TextCatalog.Text("旧卡面数据无效，原稿保持不变。"));
        if(artwork.Size==32&&CardPixelCanvas.IsValid(32,artwork.Pixels))
        {
            artwork.Pixels=System.Convert.ToBase64String(IndexedPixelCanvas.Resize(System.Convert.FromBase64String(artwork.Pixels),32,64));artwork.Size=64;
        }
        if(artwork.UsePixels)artwork.TemplateIcon="";
    }
}
