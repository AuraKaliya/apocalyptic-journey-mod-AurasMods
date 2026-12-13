#nullable enable
using System;
using System.IO;
using System.Collections.Generic;
using Aura.Core.Hosting.Modules;
using Aura.Core.Api.Content;
using Aura.Core.Content.Catalog;
using Aura.Core.Content.Resources;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Networking.Consistency
{
    // The same immutable archive is read by IResourceApi.ResolveResource(exact) and ReadPublished.
    internal sealed class RoomArchive
    {
        private readonly string cache;
        private readonly Dictionary<string,PublishedFile> proofs=new(StringComparer.Ordinal);
        internal RoomArchive(string dataRoot){ cache=AtomicFileStore.Resolve(dataRoot,"Cache/Resources"); }
        private string Metadata(PublishedResource r)=>AtomicFileStore.Resolve(cache,"Manifests/"+AtomicFileStore.Key(r.Identity.Id+"@"+r.Identity.Version)+".json");
        private string Blob(PublishedResource r)=>AtomicFileStore.Resolve(cache,"Blobs/"+r.Identity.Sha256+Path.GetExtension(r.Descriptor.PackagePath).ToLowerInvariant());
        internal bool Has(PublishedResource r)
        {
            try
            {
                var meta=ResourceCatalog.Decode(File.ReadAllText(Metadata(r)));
                string path=Blob(r);
                if(!meta.Identity.Equals(r.Identity)||meta.ByteLength!=r.ByteLength||!CatalogRules.Equal(meta.Descriptor,r.Descriptor))return false;
                if(!proofs.TryGetValue(path,out var file)||file.Size!=r.ByteLength||file.Digest!=r.Identity.Sha256)
                    proofs[path]=file=new PublishedFile(path,"resource",r.ByteLength,r.Identity.Sha256);
                file.VerifySource();
                return true;
            }
            catch(Exception ex) when(Recoverable(ex)){return false;}
        }
        internal byte[] Chunk(PublishedResource r,long offset)
        {
            string file=Blob(r);
            if(offset<0 || offset>r.ByteLength || offset%ReleaseEvidence.ChunkSize!=0) throw new InvalidDataException("Invalid transfer offset.");
            using var input=File.OpenRead(file);
            if(input.Length!=r.ByteLength)throw new InvalidDataException("Published source size changed.");
            input.Position=offset;
            byte[] part=new byte[(int)Math.Min(ReleaseEvidence.ChunkSize,r.ByteLength-offset)];
            int done=0;
            while(done<part.Length){int n=input.Read(part,done,part.Length-done);if(n==0)throw new EndOfStreamException();done+=n;}
            return part;
        }
        internal string CreateStaging()
        {
            string path=AtomicFileStore.Resolve(cache,"Blobs/."+Guid.NewGuid().ToString("N")+".partial");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using(var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) { stream.Flush(true); }
            return path;
        }
        internal void Accept(PublishedResource r,string staging)
        {
            if(new FileInfo(staging).Length!=r.ByteLength || AtomicFileStore.Fingerprint(staging)!=r.Identity.Sha256)
                throw new InvalidDataException("Received byte length or SHA-256 differs from "+r.Identity);
            var metadata=Metadata(r);
            if(File.Exists(metadata)) VerifyExisting(r,metadata);
            string blob=Blob(r);
            proofs.Remove(blob);
            if(!File.Exists(blob))
            {
                try { File.Move(staging,blob); } catch(IOException) when(File.Exists(blob)) { }
            }
            if(AtomicFileStore.Fingerprint(blob)!=r.Identity.Sha256) File.Replace(staging,blob,null);
            if(!ResourceCatalog.InstallOnce(metadata,AtomicFileStore.Utf8(ResourceCatalog.Encode(r).ToString(Formatting.None))))
                VerifyExisting(r,metadata);
            if(!Has(r)) throw new InvalidDataException("Published release could not be verified after receipt.");
        }
        private static void VerifyExisting(PublishedResource expected,string path)
        {
            var old=ResourceCatalog.Decode(File.ReadAllText(path));
            if(!old.Identity.Equals(expected.Identity) || old.ByteLength!=expected.ByteLength || !CatalogRules.Equal(old.Descriptor,expected.Descriptor))
                throw new InvalidDataException("Another immutable publication owns "+expected.Identity.Id+"@"+expected.Identity.Version);
        }
        internal static bool Recoverable(Exception ex)=>ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
            ex is ArgumentException || ex is FormatException || ex is OverflowException || ex is JsonException || ex is InvalidOperationException ||
            ex is System.Collections.Generic.KeyNotFoundException || ex is BadImageFormatException || ex is NotSupportedException ||
            ex is System.Reflection.TargetInvocationException;
    }
}
