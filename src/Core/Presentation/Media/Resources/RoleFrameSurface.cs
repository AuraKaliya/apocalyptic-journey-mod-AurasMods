using System;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

// Runtime-owned, per renderer. The immutable source sprite can be shared
// with the map or another consumer and must never be written to.
internal sealed class RoleFrameSurface : IDisposable
{
    private readonly RoleFrameTransition frames;
    private readonly byte[] pixels;
    private readonly Texture2D texture;
    private readonly Sprite sprite;
    private int index=-1,step=-1;

    internal RoleFrameSurface(RoleFrameTransition frames,Sprite original)
    {
        this.frames=frames;
        pixels=new byte[frames.PixelBytes];
        texture=new Texture2D(frames.Width,frames.Height,TextureFormat.RGBA32,false){
            filterMode=original.texture.filterMode,wrapMode=TextureWrapMode.Clamp};
        try
        {
            sprite=Sprite.Create(texture,new Rect(0,0,frames.Width,frames.Height),Vector2.one*.5f,
                original.pixelsPerUnit,0,SpriteMeshType.FullRect);
        }
        catch{MediaFile.DestroyOwned(texture);throw;}
    }

    internal Sprite Draw(int pose,int phase)
    {
        if(index!=pose||step!=phase)
        {
            frames.Draw(pose,phase,pixels);
            texture.LoadRawTextureData(pixels);
            texture.Apply(false,false);
            index=pose;step=phase;
        }
        return sprite;
    }

    public void Dispose()
    {
        if(sprite!=null)MediaFile.DestroyOwned(sprite);
        if(texture!=null)MediaFile.DestroyOwned(texture);
    }
}
