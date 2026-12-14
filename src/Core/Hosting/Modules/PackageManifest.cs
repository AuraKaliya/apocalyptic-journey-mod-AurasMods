#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Hosting.Modules
{
    internal sealed class PublishedFile
    {
        private readonly object verification = new object();
        private (long Write,long Created)? lastVerified;
        internal string FullPath { get; }
        internal string Role { get; }
        internal long Size { get; }
        internal string Digest { get; }

        internal PublishedFile(string fullPath, string role, long size, string digest)
        {
            FullPath = Path.GetFullPath(fullPath);
            Role = role;
            Size = size;
            Digest = digest;
        }

        internal byte[] ReadVerified()
        {
            using var input=File.OpenRead(FullPath);
            if(input.Length!=Size||Size>int.MaxValue)
                throw new InvalidDataException("Published file size differs: "+FullPath);
            var bytes=new byte[(int)Size];
            for(int offset=0;offset<bytes.Length;)
            {
                int count=input.Read(bytes,offset,bytes.Length-offset);
                if(count==0)throw new EndOfStreamException(FullPath);
                offset+=count;
            }
            using var stream=new MemoryStream(bytes,false);
            Verify(stream);
            return bytes;
        }

        internal void Verify(Stream contents)
        {
            if (contents.Length != Size || !string.Equals(FileFingerprint.Sha256(contents), Digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Published file size or digest differs: " + FullPath);
        }

        // Package descriptors belong to one activation. Reuse the proof for
        // unchanged catalogue queries only. Transfers and actual byte reads
        // still verify the exact bytes, independently of this fast path.
        internal bool VerifySource()
        {
            lock(verification)
            {
                var info=new FileInfo(FullPath);
                if(info.Length!=Size)throw new InvalidDataException("Published file size or digest differs: "+FullPath);
                var stamp=(info.LastWriteTimeUtc.Ticks,info.CreationTimeUtc.Ticks);
                if(lastVerified==stamp)return false;
                using(var stream=File.OpenRead(FullPath))
                {
                    Verify(stream);
                    info.Refresh();
                    if(info.Length!=Size || stamp!=(info.LastWriteTimeUtc.Ticks,info.CreationTimeUtc.Ticks))
                        throw new IOException("Published file changed while verifying: "+FullPath);
                    lastVerified=stamp;
                }
                return true;
            }
        }
    }

    internal sealed class ModuleDeclaration
    {
        internal string Provider { get; }
        internal string LocalId { get; }
        internal string Key => Provider + "/" + LocalId;
        internal PublishedFile AssemblyFile { get; }
        internal string EntryType { get; }
        internal string[] Dependencies { get; }
        internal string[] Required { get; }
        internal string[] Optional { get; }

        internal ModuleDeclaration(string provider, string id, PublishedFile assemblyFile, string entryType,
            string[] dependencies, string[] required, string[] optional)
        {
            Provider = provider;
            LocalId = id;
            AssemblyFile = assemblyFile;
            EntryType = entryType;
            Dependencies = dependencies;
            Required = required;
            Optional = optional;
        }
    }

    internal sealed class PackageManifest
    {
        internal string Id { get; }
        internal Version ProductVersion { get; }
        internal Version BundledCore { get; }
        internal Version BundledApi { get; }
        internal ModuleDeclaration[] Modules { get; }
        internal string Root { get; }
        internal string Descriptor { get; }
        internal IReadOnlyDictionary<string,PublishedFile> Files { get; }

        private PackageManifest(string id, Version productVersion, Version bundledCore, Version bundledApi, ModuleDeclaration[] modules,
            string root, IReadOnlyDictionary<string,PublishedFile> files,string descriptor)
        {
            Id = id;
            ProductVersion = productVersion;
            BundledCore = bundledCore;
            BundledApi = bundledApi;
            Modules = modules;
            Root = root;
            Files = files;
            Descriptor=descriptor;
        }

        internal static PackageManifest Read(string directory, Version runningApi)
        {
            var root = Path.GetFullPath(directory);
            ResolveFile(root, "ModConfig.json");
            var descriptor=File.ReadAllText(ResolveFile(root,"CorePackage.json"));
            var json = JObject.Parse(descriptor,
                new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (json["schemaVersion"]?.Type != JTokenType.Integer || (int)json["schemaVersion"]! != 1)
                throw new InvalidDataException("Unsupported CorePackage schemaVersion: " + json["schemaVersion"]);
            string id = Identifier(Text(json, "productId"));
            Version productVersion = ReadVersion(json, "productVersion");
            Version bundledCore = ReadVersion(json, "coreVersion");
            Version bundledApi = ReadVersion(json, "apiVersion");
            var range = json["requiredApi"] as JObject ?? throw new InvalidDataException("Missing requiredApi.");
            Version minimum = ReadVersion(range, "minInclusive"), maximum = ReadVersion(range, "maxExclusive");
            if (bundledApi < ApiGeneration.Minimum)
                throw new InvalidDataException($"UnsupportedVersion: provider={id} bundled API {bundledApi} predates {ApiGeneration.Minimum}.");
            if (maximum <= minimum || runningApi < minimum || runningApi >= maximum)
                throw new InvalidDataException($"UnsupportedVersion: provider={id} requires API [{minimum},{maximum}), running={runningApi}.");

            var files = ReadFiles(root, json);
            CheckSharedAssembly(files, "Runtime/Aura.Core.Api.dll", "api", "Aura.Core.Api", bundledApi);
            CheckSharedAssembly(files, "Runtime/Aura.Core.dll", "core", "Aura.Core", bundledCore);
            CheckSharedAssembly(files, "Runtime/Aura.Foundation.dll", "foundation", "Aura.Foundation", null);
            CheckSharedAssembly(files, "Runtime/0Harmony.dll", "dependency", "0Harmony", new Version(2, 4, 2, 0));
            FileWithRole(files, "Scripts/Entry.dll", "entry");
            var moduleIds = new HashSet<string>(StringComparer.Ordinal);
            var modules = new List<ModuleDeclaration>();
            foreach (var module in Objects(json, "modules"))
            {
                string localId = Identifier(Text(module, "id"));
                if (!moduleIds.Add(localId)) throw new InvalidDataException("Duplicate module: " + id + "/" + localId);
                var assembly = FileWithRole(files, Text(module, "assembly"), "product");
                if (!string.Equals(Path.GetExtension(assembly.FullPath), ".dll", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Module assembly must be a DLL: " + assembly.FullPath);
                string[] dependencies = Strings(module, "dependsOn").Select(value => DependencyKey(id, value)).Distinct(StringComparer.Ordinal).ToArray();
                modules.Add(new ModuleDeclaration(id, localId, assembly, Text(module, "entryType"), dependencies,
                    Strings(module, "requiredCapabilities"), Strings(module, "optionalCapabilities")));
            }
            return new PackageManifest(id, productVersion, bundledCore, bundledApi, modules.ToArray(),root,files,descriptor);
        }

        private static Dictionary<string, PublishedFile> ReadFiles(string root, JObject json)
        {
            var files = new Dictionary<string, PublishedFile>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in Objects(json, "files"))
            {
                string path = Text(entry, "path");
                if (path.Equals("CorePackage.json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The release manifest cannot contain its own digest.");
                string fullPath = ResolveFile(root, path);
                string role = Text(entry, "role"), digest = Text(entry, "sha256");
                if (digest.Length != 64 || !digest.All(Uri.IsHexDigit)) throw new InvalidDataException("Invalid SHA-256 for " + path);
                if (entry["size"]?.Type != JTokenType.Integer || (long)entry["size"]! < 0)
                    throw new InvalidDataException("Invalid byte length for " + path);
                var file = new PublishedFile(fullPath, role, (long)entry["size"]!, digest);
                if (!files.TryAdd(path, file)) throw new InvalidDataException("Duplicate published path: " + path);
                // The game rewrites Enabled and workshop fields after installation.
                if (!path.Equals("ModConfig.json", StringComparison.OrdinalIgnoreCase))
                {
                    file.VerifySource();
                }
            }
            return files;
        }

        private static string ResolveFile(string root, string relative)
        {
            if (Path.IsPathRooted(relative) || relative.IndexOfAny(new[] { '\\', ':' }) >= 0)
                throw new InvalidDataException("Expected a package-relative path: " + relative);
            string current = root;
            foreach (string segment in relative.Split('/'))
            {
                if (segment.Length == 0 || segment.EndsWith(".", StringComparison.Ordinal) || segment.EndsWith(" ", StringComparison.Ordinal)
                    || segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException("Invalid package path: " + relative);
                current = Path.Combine(current, segment);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Published file crosses a reparse point: " + relative);
            }
            return current;
        }

        private static PublishedFile FileWithRole(Dictionary<string, PublishedFile> files, string path, string role)
        {
            if (!files.TryGetValue(path, out var file) || !string.Equals(file.Role, role, StringComparison.Ordinal))
                throw new InvalidDataException("Expected a published " + role + " at " + path);
            return file;
        }

        private static void CheckSharedAssembly(Dictionary<string, PublishedFile> files, string path, string role,
            string name, Version? version)
        {
            var assembly = AssemblyName.GetAssemblyName(FileWithRole(files, path, role).FullPath);
            if (assembly.Name != name || (version != null && NormalizeVersion(assembly.Version!) != version))
                throw new InvalidDataException("Published assembly identity mismatch: " + path + " contains " + assembly.FullName);
        }

        internal static Version NormalizeVersion(Version version) =>
            new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));

        private static Version ReadVersion(JObject item, string field)
        {
            string text = Text(item, field);
            if (!Version.TryParse(text, out var version)) throw new InvalidDataException("Invalid " + field + ": " + text);
            return NormalizeVersion(version);
        }

        private static string Text(JObject item, string field)
        {
            var token = item[field];
            if (token?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)token))
                throw new InvalidDataException("Missing or invalid text field: " + field);
            return (string)token!;
        }

        private static IEnumerable<JObject> Objects(JObject item, string field)
        {
            var array = item[field] as JArray ?? throw new InvalidDataException("Missing array: " + field);
            foreach (var value in array)
                yield return value as JObject ?? throw new InvalidDataException("Expected objects in " + field);
        }

        private static string[] Strings(JObject item, string field)
        {
            if (item[field] == null) return Array.Empty<string>();
            var array = item[field] as JArray ?? throw new InvalidDataException("Expected an array in " + field);
            if (array.Any(value => value.Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)value)))
                throw new InvalidDataException("Expected nonempty strings in " + field);
            return array.Select(value => (string)value!).Distinct(StringComparer.Ordinal).ToArray();
        }

        private static string Identifier(string id)
        {
            if (id != id.Trim() || id.IndexOfAny(new[] { '/', '\\' }) >= 0 || id.Any(char.IsControl))
                throw new InvalidDataException("Invalid provider or module ID: " + id);
            return id;
        }

        private static string DependencyKey(string provider, string value)
        {
            var ids = value.Split('/');
            if (ids.Length == 1) return provider + "/" + Identifier(value);
            if (ids.Length == 2 && ids.All(id => id.Length > 0)) return Identifier(ids[0]) + "/" + Identifier(ids[1]);
            throw new InvalidDataException("Expected a local module ID or provider/module in dependsOn: " + value);
        }
    }
}
