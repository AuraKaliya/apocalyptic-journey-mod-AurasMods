using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Media;

/// <summary>Host-thread state shared by all waiters. No request belongs to the first view's coroutine.</summary>
internal sealed class MediaFile : IDisposable
{
    private UnityWebRequest? request;
    private readonly bool audio,readable,borrowed;
    private bool closed,failed;
    private Texture2D? texture;
    private Texture2D? alternate;
    private TextureWrapMode? primary;
    private Sprite? native;
    private Dictionary<(float,string?),Sprite>? pictures;
    internal AudioClip? Clip {get;private set;}
    private MediaFile(bool audio=false,bool readable=false,bool borrowed=false)
    { this.audio=audio;this.readable=readable;this.borrowed=borrowed; }

    internal bool Usable=>!closed&&!failed&&(request!=null||(audio?Clip!=null:borrowed?native!=null:texture!=null));

    internal static MediaFile Borrow(AudioClip? clip)=>clip!=null?
        new MediaFile(audio:true,borrowed:true){Clip=clip}:throw new InvalidDataException("Missing native audio.");
    internal static MediaFile Borrow(Sprite? sprite)=>sprite!=null?
        new MediaFile(borrowed:true){native=sprite}:throw new InvalidDataException("Missing native sprite.");
    internal static MediaFile Own(Texture2D? image)=>image!=null?
        new MediaFile{texture=image}:throw new InvalidDataException("Missing projected artwork.");
    internal static MediaFile Decode(byte[] data,bool readable)=>Own(DecodeTexture(data,readable));

    internal static bool ProbeFrame(byte[] bytes)
    {
        using var decoded=Decode(bytes,false);
        return decoded.Picture()!=null;
    }

    private static bool CanCopyOnDevice=>SystemInfo.graphicsDeviceType!=UnityEngine.Rendering.GraphicsDeviceType.Null&&
        (SystemInfo.copyTextureSupport&UnityEngine.Rendering.CopyTextureSupport.Basic)!=0;

    private static Texture2D DecodeTexture(byte[] data,bool readable)
    {
        var image=new Texture2D(2,2,TextureFormat.RGBA32,false);
        try
        {
            if(!image.LoadImage(data,!readable&&CanCopyOnDevice)||image.width<1||image.height<1)
                throw new InvalidDataException("Image could not be decoded.");
            image.filterMode=FilterMode.Bilinear;
            image.wrapMode=TextureWrapMode.Clamp;
            return image;
        }
        catch {DestroyOwned(image);throw;}
    }

    internal static bool SmallMapPng(byte[] header,long length)
    {
        if(header.Length<24||length<24||length>384*1024)return false;
        int Side(int i)=>(header[i]<<24)|(header[i+1]<<16)|(header[i+2]<<8)|header[i+3];
        return Side(0)==unchecked((int)0x89504e47)&&Side(4)==0x0d0a1a0a&&Side(12)==0x49484452&&
            Side(16) is >0 and <=512&&Side(20) is >0 and <=512;
    }

    internal static MediaFile Begin(string path,bool audio,bool readable,bool smallMap)
    {
        if(!audio&&smallMap&&path.EndsWith(".png",StringComparison.OrdinalIgnoreCase))
        {
            using var reader=new BinaryReader(File.OpenRead(path));
            long size=reader.BaseStream.Length;
            if(SmallMapPng(reader.ReadBytes(24),size))
            {
                reader.BaseStream.Position=0;
                return Decode(reader.ReadBytes((int)size),readable);
            }
        }
        var uri=new Uri(Path.GetFullPath(path));
        if(!uri.IsFile)throw new InvalidDataException("A verified local media file was expected.");
        var item=new MediaFile(audio,readable);
        var loading=audio?UnityWebRequestMultimedia.GetAudioClip(uri.AbsoluteUri,NativeMediaSource.TypeFor(path)):
            UnityWebRequestTexture.GetTexture(uri.AbsoluteUri,!readable&&CanCopyOnDevice);
        try { loading.SendWebRequest();item.request=loading;return item; }
        catch {loading.Dispose();throw;}
    }

    internal bool Poll()
    {
        if(closed||failed)throw new InvalidOperationException("This load is no longer active.");
        var loading=request;
        if(loading==null)return true;
        if(!loading.isDone)return false;
        request=null;
        try
        {
            if(loading.result!=UnityWebRequest.Result.Success)throw new IOException(loading.error);
            if(audio)
            {
                Clip=DownloadHandlerAudioClip.GetContent(loading);
                if(Clip==null)throw new InvalidDataException("Missing decoded audio.");
            }
            else
            {
                texture=DownloadHandlerTexture.GetContent(loading);
                if(texture==null||texture.width<1||texture.height<1)throw new InvalidDataException("Missing decoded image.");
                texture.wrapMode=TextureWrapMode.Clamp;
                texture.filterMode=FilterMode.Bilinear;
            }
            return true;
        }
        catch {failed=true;throw;}
        finally {loading.Dispose();}
    }

    // A synchronous consumer joins the same entry. A pending request is replaced only after decoding succeeds.
    internal void EnsureImmediate(Func<byte[]> bytes)
    {
        if(Poll())return;
        var image=DecodeTexture(bytes(),readable);
        try {CancelRequest();}
        catch {DestroyOwned(image);throw;}
        texture=image;
    }

    internal Texture2D TextureFor(TextureWrapMode wrap)
    {
        if(texture==null||closed)throw new InvalidOperationException("Texture not ready.");
        if(wrap is not (TextureWrapMode.Clamp or TextureWrapMode.Repeat))throw new ArgumentOutOfRangeException(nameof(wrap));
        // The first sampler uses the original. Allocate a second only if a different
        // consumer requests it, without changing the sampler of an existing lease.
        if(!primary.HasValue)
        {
            texture.wrapMode=wrap;
            primary=wrap;
        }
        if(wrap==primary.Value)return texture;
        if(alternate==null)
        {
            alternate=texture.isReadable?Object.Instantiate(texture):CopySampler(texture);
            alternate.wrapMode=wrap;
        }
        return alternate;
    }

    // Instantiate cannot copy a GPU-only texture in the editor. Use the exact
    // format and mip layout, and never upload the blank CPU buffer after the copy.
    private static Texture2D CopySampler(Texture2D source)
    {
        if(!CanCopyOnDevice)throw new InvalidDataException("A second sampler needs a readable source or texture copy support.");
        var copy=new Texture2D(source.width,source.height,source.format,source.mipmapCount,!source.isDataSRGB);
        try
        {
            copy.filterMode=source.filterMode;
            copy.anisoLevel=source.anisoLevel;
            copy.mipMapBias=source.mipMapBias;
            copy.Apply(false,true);
            Graphics.CopyTexture(source,copy);
            return copy;
        }
        catch{DestroyOwned(copy);throw;}
    }

    internal Sprite Picture(float pixelsPerUnit=100,string? frame=null)
    {
        if(!Usable||audio||request!=null)throw new InvalidOperationException("Sprite not ready.");
        if(borrowed)return native!;
        pictures??=new();
        var key=(pixelsPerUnit,frame);
        if(pictures.TryGetValue(key,out var existing)&&existing!=null)return existing;
        var source=TextureFor(TextureWrapMode.Clamp);
        var sprite=Sprite.Create(source,new Rect(0,0,source.width,source.height),Vector2.one*.5f,pixelsPerUnit,0,frame==null?SpriteMeshType.FullRect:SpriteMeshType.Tight);
        if(sprite==null)throw new InvalidDataException("Sprite could not be created.");
        if(frame!=null)sprite.name=frame;
        return pictures[key]=sprite;
    }

    private void CancelRequest()
    {
        var pending=request;
        request=null;
        if(pending==null)return;
        try {if(!pending.isDone)pending.Abort();}
        finally {pending.Dispose();}
    }

    internal static void DestroyOwned(Object value)
    {
        if(Application.isPlaying)Object.Destroy(value);
        else Object.DestroyImmediate(value);
    }

    public void Dispose()
    {
        if(closed)return;
        closed=true;
        CancelRequest();
        if(borrowed)return;
        if(pictures!=null)foreach(var sprite in pictures.Values)if(sprite!=null)DestroyOwned(sprite);
        if(alternate!=null)DestroyOwned(alternate);
        if(texture!=null)DestroyOwned(texture);
        if(Clip!=null)DestroyOwned(Clip);
    }
}
