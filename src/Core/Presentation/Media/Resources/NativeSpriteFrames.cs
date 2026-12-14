using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Aura.Foundation.Storage;
using Aura.Core.Content.Catalog;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal static class NativeSpriteFrames
{
    // EnemyItem owns the result it originally requested, including any redirect performed by ResourceLoader.
    // Preserve the host's order and lifetime. Only the inspector and the archive sort their own copies.
    internal static Sprite[] Host(string path)=>ResourceLoader.LoadAll<Sprite>(path);
    // Only actual enemy data can reach this probe. A third-party host mod without a Core
    // manifest may satisfy capture, but it cannot publish a candidate or replace a Core package.
    internal static bool ProbeHostMod(string folder,string owner,Action<string> log)
    {
        if(!NativeMediaSource.Unredirected(folder)||AAReleaseSetting.GetGroupNameByPath(folder)!=null)return false;
        string path=AtomicFileStore.Resolve(Globals.ModsPath,folder.Substring("Mods/".Length));
        if(!NativeMediaSource.Unredirected(path.Replace('\\','/'))||
            File.Exists(AtomicFileStore.Resolve(Globals.ModsPath,owner+"/CorePackage.json")))return false;
        return ProbeFrames(path,MediaFile.ProbeFrame,error=>
            Diag.For(log,"presentation.pose-unavailable")?.Write(("folder",folder),("reason",error.GetBaseException())));
    }

    // The host's batch loader abandons a partially decoded array on I/O failure. Check only
    // direct files, one at a time. These private inputs never participate in the publication cache.
    internal static bool ProbeFrames(string directory,Func<byte[],bool> decode,Action<Exception> report)
    {
        if(!Directory.Exists(directory))return false;
        foreach(var file in Directory.EnumerateFiles(directory))
        {
            if(!ContentPackage.FrameExtension(file))continue;
            try
            {
                var path=AtomicFileStore.Resolve(directory,Path.GetFileName(file));
                using var reader=new BinaryReader(File.OpenRead(path));
                long length=reader.BaseStream.Length;
                if(length is <1 or >32*1024*1024)continue;
                var bytes=reader.ReadBytes((int)length);
                if(bytes.Length==length&&decode(bytes))return true;
            }
            catch(Exception error) when(error is IOException or InvalidDataException or UnauthorizedAccessException or UnityException)
            {report(error);}
        }
        return false;
    }

    internal static Sprite[] Borrow(string folder)=>NativeMediaSource.Canonical(folder)?
        Host(folder)??Array.Empty<Sprite>():Array.Empty<Sprite>();
}

internal sealed partial class MediaService
{
    internal IEnumerable<PublishedSpriteSource> FrameSources(string folder)=>content.OriginalFrames(folder)
        .OrderBy(file=>file.Name.Length).ThenBy(file=>file.Name,StringComparer.Ordinal);

    // Capture needs a real dictionary frame AND a real pose. Do not apply the gallery fallback here.
    internal bool HasOriginalFrames(string folder)
    {
        if(!folder.StartsWith("Mods/",StringComparison.Ordinal))
            return NativeSpriteFrames.Borrow(folder).Any(sprite=>sprite!=null);
        int slash=folder.IndexOf('/',5);
        if(slash<=5)return false;
        string providerFolder=folder.Substring(5,slash-5);
        if(!content.ManagedFolder(providerFolder))return NativeSpriteFrames.ProbeHostMod(folder,providerFolder,log);
        foreach(var file in FrameSources(folder))
        {
            try
            {
                using var picture=Resources.Sprite(file);
                if(picture.Value!=null)return true;
            }
            catch(Exception error)
            {
                Diag.For(log,"presentation.pose-unavailable")?.Write(("folder",folder),("reason",error.GetBaseException()));
            }
        }
        return false;
    }
}
