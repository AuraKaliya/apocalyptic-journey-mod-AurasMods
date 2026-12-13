using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;

namespace AuraTools.Storage
{
    internal static partial class LegacySettings
    {
        private static SystemFileField Bool(string name, bool value = true) => new SystemFileField(name, FileValueKind.Boolean, false, value ? "true" : "false");
        private static SystemFileField Integer(string name, string value) => new SystemFileField(name, FileValueKind.Integer, false, value);
        private static SystemFileField Text(string name, string json) => new SystemFileField(name, FileValueKind.String, false, json);
        private static SystemFileField ArrayField(string name, string json = "[]") => new SystemFileField(name, FileValueKind.Array, false, json);
        private static SystemFileField Map(string name) => new SystemFileField(name, FileValueKind.Object, false, "{}");
        private static SystemFileField Section(string name) => new SystemFileField(name, FileValueKind.Object);

        internal static Result<Unit> Register(ISystemFileApi files)
        {
            var schemas = new[]
            {
                Settings("SkinSettings", 5, new[] { "resourceOverrides", "selectionSchemaVersion", "enabledSkinIds", "autoInstallBundledSkins" },
                    Bool("enabled"), Bool("autoInstallBundledSkins"), Bool("showEntrySkinButton"), Bool("syncRemote"),
                    Integer("selectionSchemaVersion","0"), Integer("overrideMigrationVersion","0"), Bool("candidateSelectionConfigured",false),
                    ArrayField("legacyOverrideCleanup"), ArrayField("enabledSkinIds"), Map("resourceOverrides")),
                Settings("PixelEmojiSettings", 1, new[] { "maxFavorites", "favoriteIds" },
                    Bool("enabled",false), Bool("syncRemote"), Integer("maxFavorites","64"), ArrayField("favoriteIds")),
                Settings("CardVisualSettings", 2, new[] { "themes","dynamicEffects","dynamicEffectOverrides" },
                    Bool("enabled"), Map("themes"), Map("dynamicEffectOverrides")),
                Settings("AudioSettings", 7, new[] { "battleBgm","cardUse","voice" },
                    Section("battleBgm"), Section("cardUse"), Section("voice")),
                Settings("SkillCgSettings", 10, new[] { "cardUseCg","eventCg","roleEntries","roles","maxRequestAgeSeconds" },
                    Bool("enabled"), Section("cardUseCg"), Section("eventCg"), Map("roleEntries"), Map("roleSelections"),
                    ArrayField("manualRoleEntries"), Bool("syncRemote"), Integer("maxQueueLength","8")),
                Settings("MatchExperienceSettings", 33, new[] { "starterDeck","safeBox","modSync","feast","matchRecords" },
                    Section("starterDeck"), Section("safeBox"), Section("modSync"), Section("feast"), Section("cardRefresh"), Section("matchRecords")),
                Settings("LoggingSettings", 5, new[] { "fileNamePattern", "stackTraceMode","minimumLevel","maxQueueLength" },
                    Bool("enabled"), Bool("performanceDiagnostics",false), Text("fileNamePattern","\"AuraTools-{date}.log\""),
                    Text("minimumLevel","\"Info\""), Bool("mirrorUnityLog",false), Bool("mirrorCommandsLog",false),
                    ArrayField("unityLogTypes","[\"Warning\",\"Error\",\"Exception\",\"Assert\"]"), Text("stackTraceMode","\"ErrorsOnly\""),
                    Integer("maxQueueLength","1024"), Integer("flushIntervalMs","1000"), Integer("maxRetainedLogFiles","10")),
                Settings("AuraToolsSettings", 2, new[] { "matchExperience","pixelEmoji","skillCg","cardVisual" },
                    Section("audio"), Section("matchExperience"), Section("pixelEmoji"), Section("skillCg"), Section("skin"), Section("cardVisual"), Section("logging")),
                ModuleSchema(),
                new SystemFileSchema("ConfiguredStart",1,new[]{Bool("enabled",false),Bool("perRole",false),Text("career","\"\""),Text("familiar","\"\""),Map("global"),ArrayField("roles"),ArrayField("labels")}),
                new SystemFileSchema("StartWorkspace",1,new[]{Section("draft"),Section("applied"),Integer("appliedRevision","0"),Bool("pending",false)}),
                new SystemFileSchema("OrdinaryStartPreset",1,new[]{Text("career","\"\""),Text("familiar","\"\""),
                    Bool("replaceDeck",false),ArrayField("cards"),Bool("replaceRelics",false),ArrayField("relics")}),
                new SystemFileSchema("Preset", 1, new[] { new SystemFileField("presetId",FileValueKind.String),
                    new SystemFileField("modules",FileValueKind.Array), Integer("minimumReaderVersion","1"), Text("displayName","\"\"") },
                    legacyVersionField:"schemaVersion", legacyIdentityField:"presetId", legacyFormat:"AuraTools.Preset",
                    validatorId:"AuraTools.Preset1", validate:ValidatePreset)
            };
            foreach (var schema in schemas)
            {
                var registered = files.RegisterSystemFile(schema);
                if (!registered.IsSuccess) return registered;
            }
            var result = files.RegisterDataMigration("CardVisualSettings", 1, 2, "AuraTools.CardVisual.ExplicitOverrides", UpgradeCardVisual);
            if (result.IsSuccess) result = RegisterHistory(files);
            if (result.IsSuccess) result = LegacyMediaMigrations.Register(files);
            return result;
        }

        private static SystemFileSchema Settings(string kind, int version, IEnumerable<string> markers, params SystemFileField[] fields)
        {
            string? module = kind switch
            {
                "SkinSettings" => "presentation.skin", "SkillCgSettings" => "presentation.skill-cg",
                "CardVisualSettings" => "presentation.card-visual", "PixelEmojiSettings" => "presentation.pixel-emoji",
                "LoggingSettings" => "system.file-logging", _ => null
            };
            var ownerStore=new LegacyOwnerStorage("AuraToolsExp",module==null?Array.Empty<string>():new[]{module});
            return new SystemFileSchema(ownerStore,kind,version,fields,legacyVersionField:"schemaVersion",legacyMarkers:markers);
        }

        // Unlike the five whole-setting modules above, these saved just one named part of the old aggregate.
        private static readonly Dictionary<string,int> ModuleVersions = new Dictionary<string,int>(StringComparer.Ordinal)
        {
            ["gameplay.starter-deck"]=2, ["gameplay.random-role"]=1, ["gameplay.card-refresh"]=0,
            ["gameplay.feast"]=2, ["presentation.feast-cg"]=1, ["gameplay.safe-box"]=0,
            ["presentation.battle-bgm"]=0, ["presentation.card-use-audio"]=0, ["presentation.character-voice"]=0,
            ["presentation.card-use-cg"]=1, ["presentation.event-cg"]=3, ["records.damage-statistics"]=0,
            ["records.battle-replay"]=0, ["records.adventure-archive"]=2, ["multiplayer.mod-sync"]=0,
            ["multiplayer.lobby-status"]=1, ["system.preset-library"]=1, ["system.mod-health"]=1
        };

        private static SystemFileSchema ModuleSchema() => new SystemFileSchema(
            new LegacyOwnerStorage("AuraToolsExp", ModuleVersions.Keys,true),"ModuleSettings",1,
            new[] { new SystemFileField("moduleId",FileValueKind.String),new SystemFileField("settings",FileValueKind.Object),
                new SystemFileField("migratedFrom",FileValueKind.String,false) }, legacyVersionField:"schemaVersion",
            legacyIdentityField:"moduleId",legacyMarkers:new[]{"moduleId","settings"},
            validatorId:"AuraTools.ModuleSettings1",validate:ValidateModule);

        private static Result<Unit> ValidateModule(string json)
        {
            var root=Read(json);
            var id=root.Element("moduleId")!.Value;
            if (!ModuleVersions.TryGetValue(id,out var maximum)) return Result<Unit>.Failure(CoreErrorCode.UnsupportedVersion,"Unknown legacy module: " + id);
            var settings=root.Element("settings")!;
            var version=settings.Element("schemaVersion");
            if (version!=null)
            {
                if ((string?)version.Attribute("type")!="number" || !int.TryParse(version.Value,out var n) || n<1)
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid module settings version.");
                if (n>maximum) return Result<Unit>.Failure(CoreErrorCode.UnsupportedVersion,"Newer module settings: " + id);
            }
            var enabled=settings.Element("enabled");
            if (enabled!=null && (string?)enabled.Attribute("type")!="boolean")
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid enabled flag for " + id);
            return Result<Unit>.Success(Unit.Value);
        }

        internal static XElement Read(string json)
        {
            using var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(json), XmlDictionaryReaderQuotas.Max);
            return XElement.Load(reader, LoadOptions.None);
        }

        internal static string Write(XElement root)
        {
            // Mono's JSON reader can leave an empty text node inside null, [] and {}.
            // Its JSON writer rejects text in those nodes, including an empty string.
            foreach(var node in root.DescendantsAndSelf())
            {
                string? type=(string?)node.Attribute("type");
                if((type=="null" || type=="array" || type=="object") && !node.HasElements && node.Value.Length==0)
                    node.RemoveNodes();
            }
            using var bytes = new MemoryStream();
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(bytes, Encoding.UTF8, false))
            { root.WriteTo(writer); writer.Flush(); }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        private static Result<string> UpgradeCardVisual(string json)
        {
            var root = Read(json);
            var old = root.Element("dynamicEffects");
            var current = root.Element("dynamicEffectOverrides");
            if ((old != null && (string?)old.Attribute("type") != "object") || (current != null && (string?)current.Attribute("type") != "object"))
                return Result<string>.Failure(CoreErrorCode.InvalidInput, "Card visual overrides must be an object.");
            if (current == null) { current = new XElement("dynamicEffectOverrides", new XAttribute("type","object")); root.Add(current); }
            if (old != null)
            {
                // JsonReaderWriterFactory represents non-XML map keys as item elements with the original key in an attribute.
                static string Key(XElement entry) => (string?)entry.Attribute("item") ?? entry.Name.LocalName;
                var keys = new HashSet<string>(current.Elements().Select(Key), StringComparer.OrdinalIgnoreCase);
                foreach (var item in old.Elements())
                    if (keys.Add(Key(item))) current.Add(new XElement(item));
                old.Remove();
            }
            root.SetElementValue("schemaVersion", "2");
            return Result<string>.Success(Write(root));
        }

        internal static Result<Unit> ValidatePreset(string json)
        {
            var root = Read(json);
            var reader = root.Element("minimumReaderVersion");
            if (reader != null && (!int.TryParse(reader.Value, out var version) || version < 1 || version > 1))
                return Result<Unit>.Failure(CoreErrorCode.UnsupportedVersion, "This preset requires a different reader.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var module in root.Element("modules")!.Elements())
            {
                var id = module.Element("moduleId");
                var payload = module.Element("payload");
                if ((string?)id?.Attribute("type") != "string" || string.IsNullOrWhiteSpace(id!.Value) ||
                    (string?)payload?.Attribute("type") != "object" || !ids.Add(id.Value))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Invalid or duplicate preset module identity or payload.");
            }
            return Result<Unit>.Success(Unit.Value);
        }
    }
}
