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
    internal static class SettingsFiles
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
                new SystemFileSchema("ConfiguredStart",1,new[]{Bool("enabled",false),Bool("perRole",false),Text("career","\"\""),Text("familiar","\"\""),Map("global"),ArrayField("roles"),ArrayField("labels")}),
                new SystemFileSchema("StartWorkspace",1,new[]{Section("draft"),Section("applied"),Integer("appliedRevision","0")}),
                new SystemFileSchema("Preset",1,new[]{
                    new SystemFileField("format",FileValueKind.String),
                    new SystemFileField("schemaVersion",FileValueKind.Integer),
                    new SystemFileField("presetId",FileValueKind.String),
                    new SystemFileField("modules",FileValueKind.Array),Integer("minimumReaderVersion","1"),Text("displayName","\"\"")
                }, documentField:"presetId", validatorId:"AuraTools.Preset1", validate:ValidatePreset)
            };
            foreach (var schema in schemas)
            {
                var registered = files.RegisterSystemFile(schema);
                if (!registered.IsSuccess) return registered;
            }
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

        private static Result<Unit> ValidatePreset(string json) => ValidatePreset(Read(json));

        internal static Result<Unit> ValidatePreset(XElement root)
        {
            if ((string?)root.Element("format") != "AuraTools.Preset" || !PresetReader.ReadsVersion(root, true))
                return Result<Unit>.Failure(CoreErrorCode.UnsupportedVersion, "请选择当前版本的妙妙工具预设。");
            if ((string?)root.Element("presetId")?.Attribute("type") != "string" || string.IsNullOrWhiteSpace((string?)root.Element("presetId")) ||
                (string?)root.Element("modules")?.Attribute("type") != "array")
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "预设名称或模块列表无效。");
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
