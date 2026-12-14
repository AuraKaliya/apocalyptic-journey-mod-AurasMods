using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Content.Catalog;
using Aura.Core.Presentation.Media;
using UnityEngine;

namespace Aura.Core.Replay;

// Active only while drawing a structured take. Historical documents keep their original asset restrictions.
internal sealed class StructuredArt : IDisposable
{
    [ThreadStatic] internal static StructuredArt? Active;
    private readonly ContentCatalog? content;
    private readonly IReadOnlyDictionary<string,PublishedSprite[]> references;
    private readonly Dictionary<string,Sprite[]> cache=new(StringComparer.OrdinalIgnoreCase);
    private readonly List<ResourceLease<Sprite>> owned=new();
    internal StructuredArt(ContentCatalog? content,IReadOnlyDictionary<string,PublishedSprite[]> references)
    {this.content=content;this.references=references;}
    internal static bool IsRecorded(string path)=>path.StartsWith("Mods/",StringComparison.OrdinalIgnoreCase)||
        path.StartsWith("AuraWorkshop/",StringComparison.Ordinal);
    internal Sprite[] Resolve(string request)
    {
        if(cache.TryGetValue(request,out var existing))return existing;
        if(content==null||!references.TryGetValue(request,out var images)||images.Length is <1 or >2048)
            throw new InvalidDataException("这场战斗没有可核对的发布图像 "+request);
        if(request.StartsWith("AuraWorkshop/",StringComparison.Ordinal))
        {
            if(images.Length!=1||!content.MatchesWorkImage(request,images[0]))
                throw new InvalidDataException("缺少录制时的创作卡原画 "+request);
            var lease=content.MediaResources.TableSprite(request);
            owned.Add(lease);
            return cache[request]=new[]{lease.Value};
        }
        // A frame name belongs to this take. Never rename a shared sprite or a borrowed host frame.
        var batch=new List<ResourceLease<Sprite>>();
        try
        {
            foreach(var entry in images)
            {
                var bytes=content.ReadPublishedSprite(request,entry);
                batch.Add(content.MediaResources.NamedFrame(entry.Digest,bytes,Path.GetFileNameWithoutExtension(entry.File)));
            }
            var sprites=batch.Select(lease=>lease.Value).ToArray();
            owned.AddRange(batch);
            return cache[request]=sprites;
        }
        catch
        {
            foreach(var lease in batch)lease.Dispose();
            throw;
        }
    }
    public void Dispose()
    {
        foreach(var lease in owned)lease.Dispose();
        owned.Clear();cache.Clear();
    }
}
