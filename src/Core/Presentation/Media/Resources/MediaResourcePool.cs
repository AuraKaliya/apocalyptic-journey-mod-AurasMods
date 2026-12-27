using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Content.Catalog;
using Aura.Foundation.Storage;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

/// <summary>One decoded source per verified identity, media format and CPU read requirement.
/// The caller resolves eligibility in its actual scope before obtaining a lease.</summary>
internal sealed class MediaResourcePool : IDisposable
{
    private readonly ContentCatalog catalog;
    private readonly ResourceLeases<(string Identity,bool Readable),MediaFile> entries;
    private readonly Action<bool,long> measured;
    internal MediaResourcePool(ContentCatalog catalog,Action<Exception> report,Action<bool,long> measured)
    {
        this.catalog=catalog;
        this.measured=measured;
        entries=new(report);
    }

    // Only ResourceCatalog.PresentationFile returns these verified content-addressed paths.
    internal static string FileIdentity(string path,bool audio)
    {
        string digest=Path.GetFileNameWithoutExtension(path);
        if(!Path.IsPathFullyQualified(path)||digest.Length!=64||!digest.All(Uri.IsHexDigit))
            throw new InvalidDataException("Expected a verified media file.");
        return audio?"audio/"+digest+Path.GetExtension(path).ToLowerInvariant():"image/"+digest;
    }

    private ResourceLease<MediaFile> Open(string identity,bool readable,Func<MediaFile> load)
    {
        var key=(identity,readable);
        if(!readable&&entries.Contains((identity,true),file=>file.Usable))key=(identity,true);
        var start=System.Diagnostics.Stopwatch.GetTimestamp();
        bool hit=true;
        try { return entries.Acquire(key,()=>{hit=false;return load();},item=>item.Usable); }
        finally { measured(hit,start); }
    }

    internal ResourceLease<MediaFile> Request(string path,bool audio,bool readable=false,bool smallMap=false)
    {
        // Published files, including the idle shared with InitBound, have no game redirect.
        if(Path.IsPathFullyQualified(path))
            return Open(FileIdentity(path,audio),readable,()=>MediaFile.Begin(path,audio,readable,smallMap));
        if(NativeMediaSource.MusicKey(path,out var list,out int index))
        {
            if(!audio||!NativeMediaSource.Canonical(list))throw new InvalidDataException("Invalid native music address.");
            return Open(path,false,()=>MediaFile.Borrow(NativeMediaSource.MusicClip(list,index)));
        }
        if(GameMedia.TryResolveAddress(path,out var kind,out var key))
        {
            if(kind!=(audio?ResourceKind.Audio:ResourceKind.Image))throw new InvalidDataException("Native media kind mismatch.");
            // The host can replace a redirect while an earlier consumer still holds its own lease.
            if(!NativeMediaSource.TryCanonical(key,out var canonical))throw new InvalidDataException("Native media source changed.");
            return Open((audio?"host/audio/":"host/image/")+canonical,false,()=>audio?
                MediaFile.Borrow(NativeMediaSource.Clip(canonical)):MediaFile.Borrow(NativeMediaSource.Sprite(canonical)));
        }
        throw new InvalidDataException("Expected a verified media file or game address.");
    }

    internal bool AllowsProofImage(string icon)=>catalog.AllowsProofImage(icon);

    internal ResourceLease<Sprite> Sprite(string path)
    {
        if(GameMedia.TryResolveAddress(path,out _,out _))
            return Request(path,false).Select(file=>file.Picture());
        FileIdentity(path,false);
        return Sprite(Path.GetFileNameWithoutExtension(path),()=>File.ReadAllBytes(path));
    }

    // InitBound measures transparent edges on the very first frame. Join the same readable
    // pool entry used by the asynchronous motion loader, even if the map is already loading it.
    internal ResourceLease<Sprite> RoleFrame(string path,string digest)
    {
        if(FileIdentity(path,false)!="image/"+digest)throw new InvalidDataException("Role frame differs from the selected release.");
        return Image(digest,()=>File.ReadAllBytes(path),true).Select(file=>file.Picture());
    }

    internal ResourceLease<Sprite> DraftSprite(Api.Presentation.ViewBitmap picture)
    {
        var id="rgba/"+picture.Width+"x"+picture.Height+"/"+AtomicFileStore.Digest(picture.Bytes);
        return Open(id,false,()=>MediaFile.Own(PixelTexture.Create(picture.Width,picture.Height,picture.Bytes)))
            .Select(file=>file.Picture());
    }

    internal ResourceLease<Sprite>? RecreationSprite(PublishedResourceRef reference,string subject)
    {
        var item=catalog.ResourceStore.RecreationSource(reference);
        if(item==null)return null;
        bool standalone=subject==reference.Id.ToString();
        if(!item.Descriptor.AllowsRecreation(standalone?"*":subject)||
           standalone&&item.Descriptor.DisplayName==null)return null;
        if(!standalone)
        {
            var row=GameConfigManager.Instance?.AllowedRow(DataType.Card,subject);
            if(row==null||!row.TryGetValue("Icon",out var icon)||catalog.TableImage(icon) is not {} current||
               current.Provider!=reference.Id.Provider.Value||current.File!=item.Descriptor.PackagePath||
               current.Digest!=reference.Sha256)return null;
        }
        var path=catalog.ResourceStore.PresentationFile(item);
        return path.IsSuccess?Sprite(path.Value):null;
    }

    internal ResourceLease<Sprite> TableSprite(string path)
    {
        if(path.StartsWith("Mods/",StringComparison.Ordinal))
        {
            var original=catalog.OriginalSprite(path)??throw new InvalidDataException("Image was not in the verified package.");
            return Sprite(original);
        }
        if(path.StartsWith("AuraWorkshop/",StringComparison.Ordinal))
        {
            if(!catalog.HasWorkshopImage(path))throw new InvalidDataException("Artwork is not available.");
            return Open(path,false,()=>MediaFile.Own(catalog.CreateWorkshopImage(path))).Select(file=>file.Picture());
        }
        return Sprite(GameMedia.Sprite(path));
    }

    internal ResourceLease<Sprite> EmbeddedSprite(string name)
    {
        string key="Aura.Core.GUI.Icons."+name+".png";
        return Open("embedded/"+key,false,()=>{
            using var stream=typeof(MediaResourcePool).Assembly.GetManifestResourceStream(key)??throw new InvalidDataException("Missing embedded icon.");
            using var data=new MemoryStream();
            stream.CopyTo(data);
            return MediaFile.Decode(data.ToArray(),false);
        }).Select(file=>file.Picture());
    }

    // Sync callers are restricted to host consumers which need a result immediately (table, icon, shader).
    private ResourceLease<MediaFile> Image(string digest,Func<byte[]> bytes,bool readable,bool verified=false)
    {
        if(digest.Length!=64||!digest.All(Uri.IsHexDigit))throw new InvalidDataException("Image digest is missing.");
        byte[] Read()
        {
            byte[] data=bytes();
            if(!verified&&AtomicFileStore.Digest(data)!=digest)throw new InvalidDataException("Image bytes changed before decoding.");
            return data;
        }
        var lease=Open("image/"+digest,readable,()=>MediaFile.Decode(Read(),readable));
        try { lease.Value.EnsureImmediate(Read);return lease; }
        catch {lease.Dispose();throw;}
    }

    internal ResourceLease<Sprite> Sprite(PublishedSpriteSource source)
    {
        // A different path may have supplied identical bytes. Verify this file before reusing them.
        if(entries.Contains(("image/"+source.Digest,false))||entries.Contains(("image/"+source.Digest,true)))
            source.Verify();
        return Image(source.Digest,source.Read,false,true).Select(item=>item.Picture());
    }

    // Bytes captured and verified against a pinned package or model sidecar before decoding.
    internal ResourceLease<Texture2D> VerifiedTexture(string digest,byte[] verifiedBytes)=>
        Image(digest,()=>verifiedBytes,false,true).Select(item=>item.TextureFor(TextureWrapMode.Clamp));

    internal ResourceLease<Sprite> NamedFrame(string digest,byte[] verifiedBytes,string frame)=>
        Image(digest,()=>verifiedBytes,false,true).Select(item=>item.Picture(100,frame));

    internal ResourceLease<Texture2D> Texture(PublishedSpriteSource source,byte[] verifiedBytes,TextureWrapMode wrap,bool readable=false)=>
        Image(source.Digest,()=>verifiedBytes,readable,true).Select(item=>item.TextureFor(wrap));

    internal ResourceLease<Sprite> Sprite(string digest,Func<byte[]> bytes,float pixelsPerUnit=100)=>
        Image(digest,bytes,false).Select(item=>item.Picture(pixelsPerUnit));

    // The caller resolved the current publication and its blob before acquiring a sampler.
    internal ResourceLease<Texture2D> FileTexture(string path,string digest,TextureWrapMode wrap)
    {
        if(FileIdentity(path,false)!="image/"+digest)throw new InvalidDataException("Image address differs from the selected release.");
        return Texture(digest,()=>File.ReadAllBytes(path),wrap);
    }

    internal ResourceLease<Texture2D> Texture(string digest,Func<byte[]> bytes,TextureWrapMode wrap,bool readable=false)=>
        Image(digest,bytes,readable).Select(item=>item.TextureFor(wrap));

    public void Dispose()=>entries.Dispose();
}
