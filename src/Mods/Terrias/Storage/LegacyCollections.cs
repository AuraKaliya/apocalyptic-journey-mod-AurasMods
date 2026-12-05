using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;

namespace Terrias.Storage
{
    internal static partial class LegacyCollections
    {
        private const string Kind = "SpiritCollection";
        private const int Current = 13;
        private static readonly string[] Components = { "Identity", "Source", "Growth", "Element", "Ascension", "Training", "Equipment", "Metadata" };

        internal static Result<Unit> Register(ISystemFileApi files)
        {
            var schema = new SystemFileSchema(Kind, Current, new[]
            {
                Field("Instances", FileValueKind.Array, "[]"), Field("Revision", FileValueKind.Integer, "0"),
                Field("DefaultPartySlots", FileValueKind.Array, "[]"), Field("DefaultActiveSpiritUid", FileValueKind.String, "\"\""),
                Field("ProcessedCaptureTokens", FileValueKind.Object, "{}"), Field("ProcessedBattleTokens", FileValueKind.Array, "[]"),
                Field("ArtifactInventory", FileValueKind.Object, "{}"), Field("LegacyCardMigrationVersion", FileValueKind.Integer, "0"),
                Field("InitialRosterGrantVersion", FileValueKind.Integer, "0"), Field("Version", FileValueKind.Integer, "13")
            }, legacyVersionField: "Version", legacyDefaultVersion: 0, legacyMarkers: new[] { "Instances", "ProcessedCaptureTokens", "ArtifactInventory" },
            validatorId: "Terrias.SpiritCollection.Components13", validate: Validate);
            var result = files.RegisterSystemFile(schema);
            if (!result.IsSuccess) return result;
            for (int version = 0; version <= 12; version++)
            {
                int sourceVersion = version;
                result = files.RegisterDataMigration(Kind, version, Current, "Terrias.SpiritCollection." + version + ".To13",
                    json => Migrate(json, sourceVersion));
                if (!result.IsSuccess) return result;
            }
            return result;
        }

        private static SystemFileField Field(string name, FileValueKind kind, string fallback) =>
            new SystemFileField(name, kind, false, fallback);

        private static XElement Read(string json)
        {
            using var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(json), XmlDictionaryReaderQuotas.Max);
            return XElement.Load(reader, LoadOptions.None);
        }

        private static string Write(XElement root)
        {
            using var output = new MemoryStream();
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(output, Encoding.UTF8, false))
            { root.WriteTo(writer); writer.Flush(); }
            return Encoding.UTF8.GetString(output.ToArray());
        }

        private static XElement Value(string name, string type, string? value = null) => new XElement(name, new XAttribute("type", type), value);

        private static Result<string> Migrate(string json, int sourceVersion)
        {
            var root = Read(json);
            var instances = root.Element("Instances");
            if (instances != null && (string?)instances.Attribute("type") != "array")
                return Result<string>.Failure(CoreErrorCode.InvalidInput, "Instances is not an array.");
            if (sourceVersion < 12 && instances != null)
            {
                int index = 0;
                foreach (var instance in instances.Elements())
                {
                    if ((string?)instance.Attribute("type") != "object")
                        return Result<string>.Failure(CoreErrorCode.InvalidInput, "Invalid spirit at index " + index);
                    Component(instance, "Identity", ("SpiritUid","SpiritUid","string",""), ("SpeciesId","SpeciesId","string",""), ("ProfileId","ProfileId","string",""));
                    Component(instance, "Source", ("Snapshot","Capture","object",null), ("Presentation","Presentation","object",null), ("CapturedAt","CapturedAt","string",""));
                    Component(instance, "Growth", ("Level","Level","number","1"), ("Experience","Experience","number","0"), ("Aptitude","Aptitude","number","60"), ("Speed","Speed","number","0"));
                    Component(instance, "Element", ("ElementId","ElementId","string",""), ("ElementSource","Source","string",""), ("ElementAssignmentRevision","AssignmentRevision","number","0"));
                    Component(instance, "Ascension", ("GuiyuanValue","GuiyuanValue","number","0"), ("GuiyuanAllocations","Allocations","object",null));
                    Component(instance, "Training", ("TrainingPlanVersion","TrainingPlanVersion","number","0"), ("InherentAbilityPlanVersion","InherentAbilityPlanVersion","number","0"),
                        ("ResolvedInherentIntentIds","ResolvedInherentIntentIds","array",null), ("ResolvedInherentPassiveId","ResolvedInherentPassiveId","string",""),
                        ("LearnedIntentIds","LearnedIntentIds","array",null), ("EquippedIntentIds","EquippedIntentIds","array",null),
                        ("LearnedPassiveIds","LearnedPassiveIds","array",null), ("EquippedPassiveId","EquippedPassiveId","string",""), ("UnlockPlan","UnlockPlan","array",null),
                        ("NewAbilityIds","NewAbilityIds","array",null), ("LoadoutRevision","LoadoutRevision","number","0"), ("LoadoutHash","LoadoutHash","string",""));
                    Component(instance, "Equipment", ("ArtifactLoadout","ArtifactLoadout","object",null));
                    Component(instance, "Metadata", ("Favorite","Favorite","boolean","false"), ("Locked","Locked","boolean","false"));
                    // Older games could assign a fresh UID when this field was absent. Re-importing the same bytes must yield the same individual.
                    var uid = instance.Element("Identity")?.Element("SpiritUid");
                    if (uid != null && uid.Value.Length == 0)
                    {
                        using var sha = SHA256.Create();
                        var seed = index.ToString(CultureInfo.InvariantCulture) + "/" + instance.ToString(SaveOptions.DisableFormatting);
                        uid.Value = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(seed))).Replace("-", "").ToLowerInvariant();
                    }
                    index++;
                }
            }
            root.Element("Version")?.Remove();
            root.Add(Value("Version","number","13"));
            return Result<string>.Success(Write(root));
        }

        private static void Component(XElement instance, string name, params (string Old, string New, string Type, string? Default)[] fields)
        {
            var target = instance.Element(name);
            if (target == null)
            {
                target = Value(name, "object");
                target.Add(Value("Version", "number", "1"));
                instance.Add(target);
            }
            if ((string?)target.Attribute("type") != "object") throw new InvalidDataException("Invalid component: " + name);
            foreach (var field in fields)
            {
                var source = instance.Element(field.Old);
                var existing = target.Element(field.New);
                if (source != null && (string?)source.Attribute("type") != field.Type)
                    throw new InvalidDataException("Invalid legacy field " + field.Old);
                if (existing == null)
                {
                    var value = source == null ? Value(field.New, field.Type, field.Default) : new XElement(source);
                    value.Name = field.New;
                    target.Add(value);
                }
                else if (source != null)
                {
                    var old = new XElement(source) { Name = field.New };
                    if (!XNode.DeepEquals(existing, old)) throw new InvalidDataException("Conflicting legacy and component field " + field.Old);
                }
                source?.Remove();
            }
        }

        private static Result<Unit> Validate(string json)
        {
            var root = Read(json);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (root.Element("Version")?.Value != "13") return Result<Unit>.Failure(CoreErrorCode.UnsupportedVersion, "Unexpected spirit payload version.");
            foreach (var instance in root.Element("Instances")!.Elements())
            {
                foreach (string component in Components)
                {
                    var node = instance.Element(component);
                    if ((string?)node?.Attribute("type") != "object") return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Missing spirit component: " + component);
                    var version = node!.Element("Version");
                    if (version != null && ((string?)version.Attribute("type") != "number" || version.Value != "1"))
                        return Result<Unit>.Failure(CoreErrorCode.UnsupportedVersion, "Unsupported component version: " + component);
                }
                var uid = instance.Element("Identity")!.Element("SpiritUid");
                var enemy = instance.Element("Source")!.Element("Capture")?.Element("EnemyId");
                if ((string?)uid?.Attribute("type") != "string" || string.IsNullOrWhiteSpace(uid!.Value) ||
                    (string?)enemy?.Attribute("type") != "string" || string.IsNullOrWhiteSpace(enemy!.Value))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "A spirit requires an individual ID and its captured enemy ID.");
                if (!ids.Add(uid.Value)) return Result<Unit>.Failure(CoreErrorCode.Conflict, "Duplicate spirit individual ID: " + uid.Value);
            }
            return Result<Unit>.Success(Unit.Value);
        }
    }
}
