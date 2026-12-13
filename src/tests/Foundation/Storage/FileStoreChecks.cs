using System;
using System.IO;
using System.Text;
using Aura.Foundation.Storage;

namespace Aura.Foundation.Tests;

internal static class FileStoreChecks
{
    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private static void Main(string[] args)
    {
        if(args.Length!=2 || args[0]!="files")throw new ArgumentException("Expected files and isolated directory");
        string root=Directory.CreateDirectory(args[1]).FullName;
        string path=AtomicFileStore.Resolve(root,"storage/current.json");
        if(AtomicFileStore.Fingerprint(path)!="")throw new IOException("Missing file has a fingerprint");
        foreach(string invalid in new[]{"../outside","a//b","a/./b","a/b.","/outside",@"a\b","C:other"})
            Reject<InvalidDataException>(()=>AtomicFileStore.Resolve(root,invalid));
        Reject<DecoderFallbackException>(()=>AtomicFileStore.ReadUtf8(new byte[]{0xff}));
        if(AtomicFileStore.Key("abc")!="ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")
            throw new InvalidOperationException("Key must be SHA-256 of UTF-8 bytes");
        foreach(string value in new[]{"首次保存","替换后的内容"})
        {
            byte[] bytes=AtomicFileStore.Utf8(value);
            AtomicFileStore.Write(path,bytes);
            if(File.ReadAllText(path)!=value || AtomicFileStore.Fingerprint(path)!=AtomicFileStore.Digest(bytes))
                throw new IOException("Published bytes differ from staged bytes");
        }
        if(Directory.GetFiles(Path.GetDirectoryName(path)!).Length!=1)throw new IOException("Temporary file remained");
        Console.WriteLine("PASS files");
    }
}
