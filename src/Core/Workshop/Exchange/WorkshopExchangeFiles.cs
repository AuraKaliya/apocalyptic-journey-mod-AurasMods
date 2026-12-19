using System;
using System.IO;
using System.Text;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal static class WorkshopExchangeFiles
{
    internal const int SingleLimit=12*1024*1024;
    internal static bool Sha(string? text)=>text!=null&&text.Length==64&&System.Linq.Enumerable.All(text,Uri.IsHexDigit);
    private static string Author(string root,string provider,string player)
    {
        byte[] identity=AtomicFileStore.Utf8(new JArray(provider,player).ToString(Formatting.None));
        string dir=AtomicFileStore.Resolve(root,AtomicFileStore.Digest(identity).Substring(0,16));
        Directory.CreateDirectory(dir);
        using var stream=new MemoryStream(identity,false);
        Put(AtomicFileStore.Resolve(dir,"owner.json"),stream,AtomicFileStore.Digest(identity));
        return dir;
    }
    internal static (string Path,string Hash) Store(string root,string provider,string player,Stream input,string suffix)
    {
        if(input.Length<1||input.Length>SingleLimit)throw new InvalidDataException("作品文件为空或超过 12 MiB。");
        input.Position=0;string digest=FileFingerprint.Sha256(input);input.Position=0;
        string target=AtomicFileStore.Resolve(Author(root,provider,player),digest.Substring(0,32)+suffix);
        Put(target,input,digest);return(target,digest);
    }
    internal static string Backup(string root,string provider,string player,Stream input,string digest)
    {
        // Recovery archives preserve the physical file, including damaged and oversized editor journals.
        string path=AtomicFileStore.Resolve(Author(root,provider,player),digest+".recovery.json");
        input.Position=0;Put(path,input,digest);return path;
    }
    internal static FileStream Read(string root,string provider,string player,string digest)
    {
        if(!Sha(digest))throw new InvalidDataException("源文件摘要无效。");
        string path=AtomicFileStore.Resolve(Author(root,provider,player),digest.Substring(0,32)+".json");
        var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        try
        {
            if(stream.Length>SingleLimit||FileFingerprint.Sha256(stream)!=digest)throw new InvalidDataException("保存的原文件或作者身份不一致。");
            stream.Position=0;return stream;
        }
        catch{stream.Dispose();throw;}
    }
    private static void Put(string path,Stream content,string digest)
    {
        var existing=AtomicFileStore.Fingerprint(path);
        if(existing==digest)return;
        if(existing.Length!=0)throw new InvalidDataException("同名归档的完整摘要不同，原件已保留。");
        string temp=AtomicFileStore.Resolve(Path.GetDirectoryName(path)!,"."+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){content.CopyTo(output);output.Flush(true);}
            if(AtomicFileStore.Fingerprint(temp)!=digest)throw new IOException("写入的原件摘要不符。");
            try{File.Move(temp,path);}
            catch(IOException) when(AtomicFileStore.Fingerprint(path)==digest){}
            if(AtomicFileStore.Fingerprint(path)!=digest)throw new IOException("归档原件校验失败。");
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
