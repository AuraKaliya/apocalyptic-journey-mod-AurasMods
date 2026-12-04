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
        internal ContentPackage(string provider, Version version, string root, IReadOnlyDictionary<string,PublishedFile> files)
        { Provider = provider; Version = version; Root = Path.GetFullPath(root); Folder = new DirectoryInfo(Root).Name; Files = files; }
    }
}
