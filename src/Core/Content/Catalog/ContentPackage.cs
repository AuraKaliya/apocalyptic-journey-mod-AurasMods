#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Content.Catalog
{
    internal sealed class ContentPackage
    {
        internal string Provider { get; }
        internal string Root { get; }
        internal string Folder { get; }
        internal Version Version { get; }
        internal IReadOnlyDictionary<string, PublishedFile> Files { get; }
        private HashSet<string>? frameFolders;
        internal static bool FrameExtension(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg";
        internal static bool FrameFile(string path,PublishedFile source)=>source.Role=="resource"&&
            source.Size is >0 and <=32*1024*1024&&FrameExtension(path);
        // The package file list was verified by the module loader. Never probe arbitrary Mods/ directories.
        internal bool HasFrameFolder(string address)
        {
            if(!address.StartsWith("Mods/"+Folder+"/",StringComparison.Ordinal))return false;
            if(frameFolders==null)
            {
                frameFolders=new HashSet<string>(StringComparer.Ordinal);
                foreach(var file in Files)
                {
                    if(!FrameFile(file.Key,file.Value))continue;
                    int slash=file.Key.LastIndexOf('/');
                    if(slash>0)frameFolders.Add("Mods/"+Folder+"/"+file.Key.Substring(0,slash));
                }
            }
            return frameFolders.Contains(address);
        }
        internal ContentPackage(string provider, Version version, string root, IReadOnlyDictionary<string,PublishedFile> files)
        { Provider = provider; Version = version; Root = Path.GetFullPath(root); Folder = new DirectoryInfo(Root).Name; Files = files; }
    }
}
