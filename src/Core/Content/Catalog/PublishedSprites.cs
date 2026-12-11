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

internal sealed partial class ContentCatalog
{
    private Dictionary<string,List<PublishedSprite>>? spriteCatalog;
    // Build from the loader's verified manifest. A replay never supplies a filesystem root or a new file name.
    internal IReadOnlyList<PublishedSprite> PublishedSprites(string path)
    {
        if(!path.StartsWith("Mods/",StringComparison.OrdinalIgnoreCase))return Array.Empty<PublishedSprite>();
        if(spriteCatalog==null)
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
        }
        return spriteCatalog.TryGetValue(path,out var result)?result:Array.Empty<PublishedSprite>();
    }
    internal byte[] ReadPublishedSprite(string request,PublishedSprite recorded)
    {
        var file=PublishedSprites(request).SingleOrDefault(x=>x.Provider==recorded.Provider&&x.File==recorded.File&&
            string.Equals(x.Digest,recorded.Digest,StringComparison.OrdinalIgnoreCase));
        if(file==null||!packages.TryGetValue(file.Provider,out var pkg)||!pkg.Files.TryGetValue(file.File,out var original)||
            original.Role!="resource"||!string.Equals(AtomicFileStore.Resolve(pkg.Root,file.File),original.FullPath,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("缺少录制时的发布图像 "+recorded.Provider+"@"+recorded.Version+"/"+recorded.File);
        return ReadPublished(original);
    }
}
