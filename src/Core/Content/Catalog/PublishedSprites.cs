using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Foundation.Storage;

namespace Aura.Core.Content.Catalog;

internal sealed class PublishedSprite
{
    public string Provider="",Version="",File="",Digest="";
}

// A worker receives a verified file descriptor captured on the owner thread, never the mutable catalog.
internal sealed class PublishedSpriteSource
{
    internal readonly string Digest;
    internal readonly string Name;
    internal readonly Func<byte[]> Read;
    internal readonly Action Verify;
    internal PublishedSpriteSource(string digest,string name,Func<byte[]> read,Action verify)
    {Digest=digest;Name=name;Read=read;Verify=verify;}
}

internal sealed partial class ContentCatalog
{
    private Dictionary<string,List<PublishedSprite>>? spriteCatalog;
    private int spritePackages;
    internal bool ManagedFolder(string folder)=>packages.Values.Any(package=>
        package.Folder.Equals(folder,StringComparison.OrdinalIgnoreCase));

    // Build from the loader's verified manifest. A replay never supplies a filesystem root or a new file name.
    internal IReadOnlyList<PublishedSprite> PublishedSprites(string path)
    {
        if(!path.StartsWith("Mods/",StringComparison.OrdinalIgnoreCase))return Array.Empty<PublishedSprite>();
        if(spriteCatalog==null||spritePackages!=packages.Count)
        {
            var index=new Dictionary<string,List<PublishedSprite>>(StringComparer.OrdinalIgnoreCase);
            foreach(var package in packages.Values)
            foreach(var item in package.Files)
            {
                if(item.Value.Role!="resource"||item.Value.Size<=0||item.Value.Size>32*1024*1024)continue;
                string file=item.Key.Replace('\\','/');
                string extension=Path.GetExtension(file).ToLowerInvariant();
                if(extension is not (".png" or ".jpg" or ".jpeg"))continue;
                string key="Mods/"+package.Folder+"/"+file;
                var descriptor=new PublishedSprite{Provider=package.Provider,Version=package.Version.ToString(),File=file,Digest=item.Value.Digest};
                void Add(string name)
                {
                    if(!index.TryGetValue(name,out var set))index[name]=set=new List<PublishedSprite>();
                    set.Add(descriptor);
                }
                Add(key);Add(key.Substring(0,key.Length-extension.Length));Add(key.Substring(0,key.LastIndexOf('/')));
            }
            spriteCatalog=index;
            spritePackages=packages.Count;
        }
        return spriteCatalog.TryGetValue(path,out var result)?result:Array.Empty<PublishedSprite>();
    }
    private PublishedSpriteSource? CaptureSprite(PublishedSprite file,long limit)
    {
        if(!packages.TryGetValue(file.Provider,out var pkg)||!pkg.Files.TryGetValue(file.File,out var original)||
            original.Role!="resource"||original.Size>limit||!string.Equals(file.Digest,original.Digest,StringComparison.OrdinalIgnoreCase)||
            !string.Equals(AtomicFileStore.Resolve(pkg.Root,file.File),original.FullPath,StringComparison.OrdinalIgnoreCase))
            return null;
        return new PublishedSpriteSource(original.Digest,Path.GetFileNameWithoutExtension(file.File),()=>resources.ReadPackageOriginal(original),()=>original.VerifySource());
    }
    // Extensionless table keys use the same precedence as ResourceLoader.CustomLoad. The index also has
    // folder entries for recorded frame sequences, so require a complete match before accepting any file.
    internal PublishedSpriteSource? OriginalSprite(string address,long sizeLimit=32*1024*1024)
    {
        var chosen=TableImage(address);
        return chosen==null?null:CaptureSprite(chosen,sizeLimit);
    }
    internal PublishedSprite? TableImage(string address)
    {
        if(string.IsNullOrWhiteSpace(address)||!address.StartsWith("Mods/",StringComparison.Ordinal))return null;
        PublishedSprite? chosen=null;
        int best=int.MaxValue;
        bool ambiguous=false;
        foreach(var entry in PublishedSprites(address))
        {
            if(!packages.TryGetValue(entry.Provider,out var package))continue;
            string key="Mods/"+package.Folder+"/"+entry.File;
            int rank=key.Equals(address,StringComparison.OrdinalIgnoreCase)?0:
                key.Equals(address+".png",StringComparison.OrdinalIgnoreCase)?1:
                key.Equals(address+".jpg",StringComparison.OrdinalIgnoreCase)?2:
                key.Equals(address+".jpeg",StringComparison.OrdinalIgnoreCase)?3:-1;
            if(rank<0||rank>best||rank>0&&Path.HasExtension(address))continue;
            ambiguous=rank==best;
            chosen=entry;best=rank;
        }
        return ambiguous?null:chosen;
    }
    internal IEnumerable<PublishedSpriteSource> OriginalFrames(string folder)
    {
        if(!folder.StartsWith("Mods/",StringComparison.Ordinal))yield break;
        foreach(var entry in PublishedSprites(folder))
        {
            if(!packages.TryGetValue(entry.Provider,out var package))continue;
            string key="Mods/"+package.Folder+"/"+entry.File;
            if(!key.Substring(0,key.LastIndexOf('/')).Equals(folder,StringComparison.OrdinalIgnoreCase)||
                !ContentPackage.FrameFile(entry.File,package.Files[entry.File]))continue;
            if(CaptureSprite(entry,32*1024*1024) is {} source)yield return source;
        }
    }
    internal byte[] ReadPublishedSprite(string request,PublishedSprite recorded)
    {
        var file=PublishedSprites(request).SingleOrDefault(x=>x.Provider==recorded.Provider&&x.File==recorded.File&&
            string.Equals(x.Digest,recorded.Digest,StringComparison.OrdinalIgnoreCase));
        if(file==null||CaptureSprite(file,32*1024*1024) is not {} source)
            throw new InvalidDataException("缺少录制时的发布图像 "+recorded.Provider+"@"+recorded.Version+"/"+recorded.File);
        return source.Read();
    }
}
