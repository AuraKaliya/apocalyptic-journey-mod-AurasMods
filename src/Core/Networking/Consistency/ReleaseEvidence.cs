#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Networking.Consistency;
using Aura.Core.Content.Resources;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Networking.Consistency
{
    internal static class ReleaseEvidence
    {
        internal const int ChunkSize=8192;
        internal static bool IsDigest(string digest)=>digest.Length==64 && digest.All(Uri.IsHexDigit);
        internal static bool PublishPath(string path)
        {
            if (string.IsNullOrEmpty(path) || path.Length>400 || path.IndexOfAny(new[]{'\\',':'})>=0 || Path.IsPathRooted(path)) return false;
            return path.Split('/').All(p=>p.Length!=0 && !p.EndsWith(".",StringComparison.Ordinal) && !p.EndsWith(" ",StringComparison.Ordinal) &&
                p.IndexOfAny(Path.GetInvalidFileNameChars())<0 && !(p.Equals("ModData",StringComparison.OrdinalIgnoreCase) || p.Equals("ModsData",StringComparison.OrdinalIgnoreCase)) &&
                !p.Equals("Drafts",StringComparison.OrdinalIgnoreCase));
        }
        internal static RoomPackage FromPackage(PackageManifest p,string name,string author,string workshop,bool enabled)
        {
            var entries=new JArray();
            foreach (var file in p.Files.OrderBy(x=>x.Key,StringComparer.Ordinal))
            {
                if (!PublishPath(file.Key)) throw new InvalidDataException("Release manifest includes a private or invalid path.");
                if (file.Key.Equals("ModConfig.json",StringComparison.OrdinalIgnoreCase)) continue;
                var path=AtomicFileStore.Resolve(p.Root,file.Key);
                if(!string.Equals(path,file.Value.FullPath,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Release path changed.");
                file.Value.VerifySource();
                entries.Add(new JArray(file.Key,file.Value.Role,file.Value.Size,file.Value.Digest.ToLowerInvariant()));
            }
            var descriptor=File.ReadAllText(AtomicFileStore.Resolve(p.Root,"CorePackage.json"));
            if(descriptor!=p.Descriptor)throw new InvalidDataException("Release manifest changed during inspection.");
            var native=JObject.Parse(descriptor);
            var cfg=JObject.Parse(File.ReadAllText(AtomicFileStore.Resolve(p.Root,"ModConfig.json")));
            var hostMetadata=new JArray((string?)cfg["ModName"]??"",(string?)cfg["ModVersion"]??"",(string?)cfg["ModAuthor"]??"",
                (string?)cfg["ModDescription"]??"",(string?)cfg["IconPath"]??"",(bool?)cfg["MustSame"]??true,
                new JArray((cfg["Dependencies"] as JArray??new JArray()).Values<string>().OrderBy(x=>x,StringComparer.Ordinal)));
            var modules=new JArray();
            foreach (var m in p.Modules.OrderBy(m=>m.Key,StringComparer.Ordinal))
                modules.Add(new JArray(m.Key,m.EntryType,m.AssemblyFile.Digest,new JArray(m.Dependencies.OrderBy(x=>x,StringComparer.Ordinal)),
                    new JArray(m.Required.OrderBy(x=>x,StringComparer.Ordinal)),new JArray(m.Optional.OrderBy(x=>x,StringComparer.Ordinal))));
            var evidence=new JArray(p.Id,p.ProductVersion.ToString(),p.BundledCore.ToString(),p.BundledApi.ToString(),
                (string?)native["requiredApi"]?["minInclusive"]??"",(string?)native["requiredApi"]?["maxExclusive"]??"",hostMetadata,modules,entries);
            return new RoomPackage(p.Id,name,author,workshop,enabled,p.ProductVersion.ToString(),p.BundledCore.ToString(),
                AtomicFileStore.Digest(AtomicFileStore.Utf8(evidence.ToString(Formatting.None))),"release-v1");
        }
        internal static PackageManifest ReadCandidate(string dir,PackageManifest? active=null)
        {
            var text=File.ReadAllText(AtomicFileStore.Resolve(dir,"CorePackage.json"));
            // Only a running, already admitted provider may reuse its file proofs.
            // Install and receive always call this with no active package.
            if(active!=null&&string.Equals(active.Root,dir,StringComparison.OrdinalIgnoreCase)&&active.Descriptor==text)return active;
            var descriptor=Parse(text);
            if(Array(descriptor,"files",8192).Any(f=>!PublishPath(Str(f,"path",400))))
                throw new InvalidDataException("Private or invalid file in release manifest.");
            // Verifying bytes for a future startup does not require the presently loaded API to satisfy the acquired package.
            var minimum=Version.Parse(Str(descriptor["requiredApi"]??throw new InvalidDataException("Missing API range."),"minInclusive"));
            return PackageManifest.Read(dir,PackageManifest.NormalizeVersion(minimum));
        }
        internal static JObject Manifest(MemberReleaseManifest m)=>new JObject { ["revision"]=m.Revision,["core"]=m.RunningCore,
            ["packages"]=new JArray(m.Packages.Select(p=>new JObject { ["id"]=p.Id,["name"]=p.Name,["author"]=p.Author,["workshop"]=p.WorkshopId,
                ["enabled"]=p.Enabled,["version"]=p.Version,["core"]=p.BundledCore,["sha"]=p.ReleaseDigest,["evidence"]=p.Evidence,
                ["restart"]=p.RequiresRestart,["runningVersion"]=p.RunningProductVersion,["runningSha"]=p.RunningReleaseDigest })),
            ["resources"]=new JArray(m.Resources.Select(ResourceCatalog.Encode)),["dependencies"]=new JArray(m.DependencyReleases.Select(ResourceCatalog.Encode)),
            ["unavailable"]=new JArray(m.Unavailable) };
        internal static MemberReleaseManifest ReadManifest(string member,JObject body)
        {
            var pkgs=Array(body,"packages",512).Select(t=>
            {
                var digest=Str(t,"sha",64);
                var proof=Str(t,"evidence",300);
                if (digest.Length!=0 && (!IsDigest(digest) || proof!="release-v1")) throw new InvalidDataException("Unrecognized release fingerprint.");
                if (t["enabled"]?.Type!=JTokenType.Boolean) throw new InvalidDataException("Invalid enabled state.");
                string actual=t["runningSha"]==null?"":Str(t,"runningSha",64);
                if(actual.Length!=0 && !IsDigest(actual))throw new InvalidDataException("Unverified running release digest.");
                return new RoomPackage(Str(t,"id"),Str(t,"name"),Str(t,"author"),Str(t,"workshop"),(bool)t["enabled"]!,
                    Str(t,"version"),Str(t,"core"),digest,proof,(bool?)t["restart"]??false,t["runningVersion"]==null?"":Str(t,"runningVersion"),actual);
            }).ToArray();
            return new MemberReleaseManifest(member,Long(body,"revision"),Str(body,"core"),pkgs,Array(body,"resources",2048).Select(ReadResource),
                Array(body,"dependencies",4096).Select(ReadResource),Array(body,"unavailable",2048).Select(t=>
                    t.Type==JTokenType.String && ((string)t!).Length<=500?(string)t!:throw new InvalidDataException("Invalid unavailable resource.")));
        }
        internal static PublishedResource ReadResource(JToken token)
        {
            if (token.Type!=JTokenType.Object || !(token["dependencies"] is JArray deps) || deps.Count>128)
                throw new InvalidDataException("Invalid resource dependencies.");
            var r=ResourceCatalog.Decode(token.ToString(Formatting.None));
            if (!PublishPath(r.Descriptor.PackagePath) || r.ByteLength<0 ||
                !Enum.IsDefined(typeof(ResourceKind),r.Descriptor.Kind) || !Enum.IsDefined(typeof(ResourceSyncPolicy),r.Descriptor.Policy) ||
                r.Descriptor.Kind==ResourceKind.AuthoredCard && r.Descriptor.Policy!=ResourceSyncPolicy.SyncFromAllMembers ||
                r.Descriptor.Dependencies.Any(x=>!IsDigest(x.Sha256) || !ValidId(x))) throw new InvalidDataException("Unsupported or private published resource.");
            return r;
        }
        internal static bool ValidId(PublishedResourceRef r)=>r.Version!=null && r.Version.Build>=0 &&
            Content.Catalog.CatalogRules.Identifier(r.Id.Provider.Value) && Content.Catalog.CatalogRules.Identifier(r.Id.LocalId);
        internal static JArray Array(JToken value,string key,int max) => value[key] is JArray a && a.Count<=max?a:throw new InvalidDataException("Invalid "+key);
        internal static string Str(JToken t,string key,int max=160) =>
            t[key]?.Type==JTokenType.String && ((string)t[key]!).Length<=max && !((string)t[key]!).Any(char.IsControl)?
                (string)t[key]!:throw new InvalidDataException("Invalid "+key);
        internal static long Long(JToken t,string key)=>
            t[key]?.Type==JTokenType.Integer && (long)t[key]!>=0?(long)t[key]!:throw new InvalidDataException("Invalid "+key);
        internal static JObject Parse(string packet)=>JObject.Parse(packet,new JsonLoadSettings { DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error });
    }
}
