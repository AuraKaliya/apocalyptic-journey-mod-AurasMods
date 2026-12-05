using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Hosting.Bootstrap
{
    internal sealed class BootstrapPackage
    {
        internal const string ManifestName = "CorePackage.json";
        // Legacy bundles have three shared images. Load the combat hook library before Core when the selected release needs it.
        internal IEnumerable<(string Name, PackageFile File)> SharedImages()
        {
            if (CoreVersion >= new Version(0, 1, 5, 0)) yield return ("0Harmony", RequiredFile("Runtime/0Harmony.dll", "dependency"));
            yield return ("Aura.Core.Api", RequiredFile("Runtime/Aura.Core.Api.dll", "api"));
            yield return ("Aura.Foundation", RequiredFile("Runtime/Aura.Foundation.dll", "foundation"));
            yield return ("Aura.Core", RequiredFile("Runtime/Aura.Core.dll", "core"));
        }
        // GameConfigManager.LoadResource, build 25641160. Names such as EventList
        // and FightPartner differ from the DataType names the host passes to its reader.
        private static readonly HashSet<string> TableFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "EventList", "Map", "Card", "Enemy", "EnemyCard", "Level", "Partner", "PartnerCard", "FightPartner",
            "OutSideShop", "Hard", "Item", "Blessing", "Food", "Coin", "EnchTag", "Career", "Buff", "Destiny",
            "Relic", "KeyWordsDic", "Tutorial", "Announcement", "Dialogue", "Effect", "RoleData", "Task",
            "HouseDialogue", "HouseDialogueConfig", "Affection", "SlotCal", "SlotReward", "CardPack", "Achievement", "Narration"
        };
        private readonly Dictionary<string, PackageFile> files = new Dictionary<string, PackageFile>(StringComparer.OrdinalIgnoreCase);

        internal string Root { get; }
        internal string Product { get; }
        internal Version ProductVersion { get; }
        internal Version CoreVersion { get; }
        internal Version ApiVersion { get; }
        internal Version MinimumApi { get; }
        internal Version MaximumApi { get; }
        internal string[] ModuleIds { get; }
        private readonly string[] productAssemblies;
        internal string ManifestDigest { get; }
        internal IEnumerable<PackageFile> Files => files.Values;

        internal BootstrapPackage(string root)
        {
            Root = Path.GetFullPath(root);
            var manifest = PackageFile.ResolveExisting(Root, ManifestName);
            using var input = File.OpenRead(manifest);
            ManifestDigest = PackageFile.Digest(input);
            input.Position = 0;
            using var reader = new StreamReader(input);
            var data = JObject.Parse(reader.ReadToEnd(), new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
            if (data["schemaVersion"]?.Type != JTokenType.Integer || (int)data["schemaVersion"]! != 1)
                throw new InvalidDataException("Unsupported CorePackage schema.");
            Product = Text(data, "productId");
            ProductVersion = VersionOf(Text(data, "productVersion"));
            CoreVersion = VersionOf(Text(data, "coreVersion"));
            ApiVersion = VersionOf(Text(data, "apiVersion"));
            var range = data["requiredApi"] as JObject ?? throw new InvalidDataException("Missing requiredApi.");
            MinimumApi = VersionOf(Text(range, "minInclusive"));
            MaximumApi = VersionOf(Text(range, "maxExclusive"));
            if (MinimumApi >= MaximumApi)
                throw new InvalidDataException("Empty requiredApi range.");

            var modules = data["modules"] as JArray ?? throw new InvalidDataException("Missing modules.");
            productAssemblies = modules.Select(token => Text(token as JObject ?? throw new InvalidDataException("Invalid module."), "assembly")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            ModuleIds = modules.Select(token => Text(token as JObject ??
                    throw new InvalidDataException("Invalid modules entry."), "id"))
                .Distinct(StringComparer.Ordinal).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            var entries = data["files"] as JArray ?? throw new InvalidDataException("Missing files.");
            foreach (JToken token in entries)
            {
                var item = token as JObject ?? throw new InvalidDataException("Invalid files entry.");
                var relative = Text(item, "path");
                if (relative.Contains("\\") || relative.Contains(":") || relative.Split('/').Any(part => part.Length == 0 || part == "." || part == ".."))
                    throw new InvalidDataException("Invalid package-relative path: " + relative);
                if (item["size"]?.Type != JTokenType.Integer)
                    throw new InvalidDataException("Invalid size: " + relative);
                var size = (long)item["size"]!;
                var digest = Text(item, "sha256");
                if (size < 0 || digest.Length != 64 || !digest.All(Uri.IsHexDigit))
                    throw new InvalidDataException("Invalid size or SHA-256: " + relative);
                files.Add(relative, new PackageFile(Root, relative, Text(item, "role"), size, digest));
            }
        }

        private static string Text(JObject item, string name)
        {
            var token = item[name];
            var value = token?.Type == JTokenType.String ? (string?)token : null;
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("Missing or invalid " + name + ".");
            return value!;
        }

        internal static Version VersionOf(string value)
        {
            if (!Version.TryParse(value, out var version)) throw new InvalidDataException("Invalid version: " + value);
            return new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
        }

        internal PackageFile Entry => RequiredFile("Scripts/Entry.dll", "entry");

        internal void VerifyInstallLayout()
        {
            using(var entry=Entry.OpenVerified()) { }
            foreach (var image in SharedImages()) { using var verified = image.File.OpenVerified(); }
            if(productAssemblies.Length==0)throw new InvalidDataException("The release contains no product module.");
            foreach(var path in productAssemblies)
            {
                if(!path.StartsWith("Runtime/",StringComparison.OrdinalIgnoreCase) || !path.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Invalid product assembly path: "+path);
                using var module=RequiredFile(path,"product").OpenVerified();
            }
        }

        private PackageFile RequiredFile(string path, string role)
        {
            if (!files.TryGetValue(path, out var file) || file.Role != role)
                throw new InvalidDataException("Missing package file of role " + role + ": " + path);
            return file;
        }

        internal bool Supports(Version api) => MinimumApi <= api && api < MaximumApi;

        internal string SharedFingerprint()
        {
            return ApiVersion + "/" + string.Join("/", SharedImages().Select(image => image.File.Sha256));
        }

        internal SortedDictionary<string, string> CaptureNativeTables(out string? issue) =>
            ReadNativeTables(Root, files, out issue);

        internal static SortedDictionary<string, string> CaptureUnpublishedNativeTables(string root) =>
            ReadNativeTables(root, null, out _);

        private static SortedDictionary<string, string> ReadNativeTables(string root,
            Dictionary<string, PackageFile>? publishedFiles, out string? issue)
        {
            var actual = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var discovered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var errors = new List<string>();
            foreach (string area in new[] { "Data", "Text" })
            {
                if (!IsDirectory(Path.Combine(root, area))) continue;
                foreach (var folder in TableFolders)
                {
                    string relativeFolder = area + "/" + folder;
                    if (!IsDirectory(Path.Combine(root, relativeFolder))) continue;
                    string directory = PackageFile.ResolveExisting(root, relativeFolder);
                    // ExcelTableReader.ReadByFolder("Mods/...") enumerates direct files and
                    // tests these two lowercase suffixes. The separate Raw: reader is case-insensitive.
                    foreach (string path in Directory.EnumerateFiles(directory))
                    {
                        if (!IsTableName(path)) continue;
                        string relative = relativeFolder + "/" + Path.GetFileName(path);
                        using var input = File.OpenRead(PackageFile.ResolveExisting(root, relative));
                        string hash = PackageFile.Digest(input);
                        // The host prefixes row IDs with the source directory name.
                        actual.Add(Path.GetFileName(root) + "/" + relative, hash);
                        discovered.Add(relative);
                        if (publishedFiles == null) continue;
                        if (!publishedFiles.TryGetValue(relative, out var published))
                            errors.Add("Unlisted native table: " + relative);
                        else if (published.Role != "resource" || published.Size != input.Length || published.Sha256 != hash)
                            errors.Add("Published native table differs from disk: " + relative);
                    }
                }
            }
            foreach (string relative in publishedFiles?.Keys.AsEnumerable() ?? Array.Empty<string>())
            {
                var parts = relative.Split('/');
                if (parts.Length == 3 && (string.Equals(parts[0], "Data", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(parts[0], "Text", StringComparison.OrdinalIgnoreCase)) && TableFolders.Contains(parts[1]) &&
                    IsTableName(parts[2]) && !discovered.Contains(relative))
                    errors.Add("Missing published native table: " + relative);
            }
            issue = errors.Count == 0 ? null : string.Join(", ", errors.OrderBy(text => text, StringComparer.Ordinal));
            return actual;
        }

        private static bool IsTableName(string name) =>
            name.EndsWith(".csv", StringComparison.Ordinal) || name.EndsWith(".xlsx", StringComparison.Ordinal);

        private static bool IsDirectory(string path)
        {
            // Directory.Exists also returns false for access and I/O errors. Only a
            // genuinely absent table directory can be treated as an empty native input.
            try { return (File.GetAttributes(path) & FileAttributes.Directory) != 0; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        internal bool IsCurrent()
        {
            using var input = File.OpenRead(PackageFile.ResolveExisting(Root, ManifestName));
            return ManifestDigest == PackageFile.Digest(input);
        }
    }

    internal sealed class PackageFile
    {
        internal string Relative { get; }
        internal string PathOnDisk { get; }
        internal string Role { get; }
        internal long Size { get; }
        internal string Sha256 { get; }
        private readonly string root;

        internal PackageFile(string root, string relative, string role, long size, string sha256)
        {
            this.root = root;
            PathOnDisk = Path.Combine(root, relative);
            Relative = relative;
            Role = role;
            Size = size;
            Sha256 = sha256.ToLowerInvariant();
        }

        internal FileStream OpenVerified()
        {
            var input = File.OpenRead(ResolveExisting(root, Relative));
            try
            {
                if (input.Length != Size || Digest(input) != Sha256)
                    throw new InvalidDataException("Size or SHA-256 mismatch: " + PathOnDisk);
                input.Position = 0;
                return input;
            }
            catch
            {
                input.Dispose();
                throw;
            }
        }

        internal static string ResolveExisting(string root, string relative)
        {
            if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Linked package root: " + root);
            string current = root;
            foreach (string part in relative.Split('/'))
            {
                current = Path.Combine(current, part);
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Linked package path: " + relative);
            }
            return current;
        }

        internal static string Digest(Stream input)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        }
    }
}
