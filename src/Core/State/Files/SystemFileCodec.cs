using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.State.Files
{
    internal sealed class FileRuleException : Exception
    {
        internal readonly CoreError Error;
        internal FileRuleException(CoreErrorCode code, string reason, string? path = null) : base(reason)
        { Error = new CoreError(code, reason, path, null, null); }
    }

    internal sealed class SystemFileCodec
    {
        internal readonly Dictionary<SessionAccess,SystemFileSchema> Holders = new Dictionary<SessionAccess,SystemFileSchema>();
        private KeyValuePair<SessionAccess,SystemFileSchema> Holder => Holders.Count > 0
            ? Holders.OrderBy(pair=>pair.Key.Module.Value,StringComparer.Ordinal).First()
            : throw new FileRuleException(CoreErrorCode.ScopeClosed,"The schema provider has ended.");
        internal SystemFileSchema Schema => Holder.Value;
        internal readonly string Signature;
        private readonly List<(string[] Path, SystemFileField Field, JToken? Default)> fields =
            new List<(string[], SystemFileField, JToken?)>();
        internal sealed class Migration
        {
            internal readonly int To;
            internal readonly string Id;
            internal readonly Dictionary<SessionAccess,Func<string,Result<string>>> Holders = new Dictionary<SessionAccess,Func<string,Result<string>>>();
            internal Migration(int to,string id) { To=to;Id=id; }
        }
        internal readonly Dictionary<int, Migration> Migrations = new Dictionary<int, Migration>();
        internal void Release(SessionAccess owner)
        {
            Holders.Remove(owner);
            foreach (var pair in Migrations.ToArray())
            {
                pair.Value.Holders.Remove(owner);
                if(pair.Value.Holders.Count==0) Migrations.Remove(pair.Key);
            }
        }

        internal SystemFileCodec(SessionAccess registrar, SystemFileSchema schema)
        {
            if (schema.Version < 1) throw new InvalidDataException("A file schema version must be positive.");
            if ((schema.Validate == null) != (schema.ValidatorId == null) || (schema.ValidatorId != null && string.IsNullOrWhiteSpace(schema.ValidatorId)))
                throw new InvalidDataException("A file validator requires a stable ID.");
            Holders.Add(registrar,schema);
            var names = new HashSet<string>(StringComparer.Ordinal);
            var rows = new JArray();
            foreach (var field in schema.Fields.OrderBy(f => f.Path, StringComparer.Ordinal))
            {
                var path = PropertyPath(field.Path);
                string key = new JArray(path).ToString(Formatting.None);
                if (!names.Add(key)) throw new InvalidDataException("Duplicate file field: " + field.Path);
                JToken? fallback = field.DefaultJson == null ? null : OperationJournal.Parse(field.DefaultJson);
                if (fallback != null && (field.Required || !Matches(fallback, field.Kind)))
                    throw new InvalidDataException("Only an optional field may declare a default of its own type: " + field.Path);
                fields.Add((path, field, fallback));
                rows.Add(new JArray(key, (int)field.Kind, field.Required, fallback == null ? JValue.CreateNull() : OperationJournal.Canonical(fallback)));
            }
            fields.Sort((left, right) => left.Path.Length.CompareTo(right.Path.Length));
            var storage = schema.LegacyStorage;
            if (storage != null && (string.IsNullOrWhiteSpace(storage.WriterId) || storage.ModuleIds.Any(string.IsNullOrWhiteSpace) ||
                storage.ModuleIds.Distinct(StringComparer.Ordinal).Count() != storage.ModuleIds.Count ||
                (storage.PreserveModuleDocument && storage.ModuleIds.Count==0))) throw new InvalidDataException("Invalid legacy owner-storage declaration.");
            Signature = new JArray(schema.Kind, schema.Version, new JValue(schema.LegacyVersionField), new JValue(schema.LegacyIdentityField),
                new JValue(schema.LegacyFormat), new JValue(schema.LegacyDefaultVersion), new JArray(schema.LegacyMarkers.OrderBy(s => s, StringComparer.Ordinal)),
                new JValue(schema.ValidatorId), rows, storage == null ? JValue.CreateNull() :
                new JArray(storage.WriterId, storage.PreserveModuleDocument, new JArray(storage.ModuleIds.OrderBy(s=>s,StringComparer.Ordinal)))).ToString(Formatting.None);
        }

        private static string[] PropertyPath(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException("Missing file field path.");
            if (!value.StartsWith("/", StringComparison.Ordinal)) return new[] { value };
            var path = value.Substring(1).Split('/');
            if (path.Any(s => s.Length == 0)) throw new InvalidDataException("Empty file field component: " + value);
            return path.Select(p => p.Replace("~1", "/").Replace("~0", "~")).ToArray();
        }

        private static bool Matches(JToken token, FileValueKind kind) => kind switch
        {
            FileValueKind.String => token.Type == JTokenType.String,
            FileValueKind.Integer => token.Type == JTokenType.Integer,
            FileValueKind.Number => token.Type == JTokenType.Integer || token.Type == JTokenType.Float,
            FileValueKind.Boolean => token.Type == JTokenType.Boolean,
            FileValueKind.Object => token.Type == JTokenType.Object,
            FileValueKind.Array => token.Type == JTokenType.Array,
            _ => false
        };

        internal JObject Validate(string json)
        {
            var body = OperationJournal.Parse(json) as JObject ?? throw new InvalidDataException("System file payload must be an object.");
            foreach (var rule in fields)
            {
                JObject? container = body;
                for (int i = 0; i < rule.Path.Length - 1; i++)
                {
                    if (container![rule.Path[i]] == null) { container = null; break; }
                    container = container[rule.Path[i]] as JObject ?? throw new FileRuleException(CoreErrorCode.InvalidInput, "Parent field must be an object.", rule.Field.Path);
                }
                if (container == null)
                {
                    // Child requirements apply when an explicitly optional parent exists.
                    bool optionalAncestor = fields.Any(parent => !parent.Field.Required && parent.Path.Length < rule.Path.Length &&
                        parent.Path.SequenceEqual(rule.Path.Take(parent.Path.Length)) && !HasPath(body, parent.Path));
                    if (rule.Field.Required && !optionalAncestor)
                        throw new FileRuleException(CoreErrorCode.InvalidInput, "Missing required parent object.", rule.Field.Path);
                    continue;
                }
                string leaf = rule.Path[rule.Path.Length - 1];
                if (container.TryGetValue(leaf, StringComparison.Ordinal, out var value))
                {
                    if (!Matches(value, rule.Field.Kind))
                        throw new FileRuleException(CoreErrorCode.InvalidInput, "Invalid type for " + rule.Field.Path, rule.Field.Path);
                }
                else if (rule.Default != null) container.Add(leaf, rule.Default.DeepClone());
                else if (rule.Field.Required) throw new FileRuleException(CoreErrorCode.InvalidInput, "Missing required field: " + rule.Field.Path, rule.Field.Path);
            }
            var holder = Holder;
            if (holder.Value.Validate != null)
            {
                Result<Unit> valid;
                try
                {
                    using var guard = ExecutionGuard.Restrict(holder.Key);
                    valid = holder.Value.Validate(body.ToString(Formatting.None)) ?? throw new InvalidDataException("Validator returned no result.");
                }
                catch (Exception ex) { throw new FileRuleException(CoreErrorCode.InvalidInput, Schema.ValidatorId + ": " + ex.Message); }
                if (!valid.IsSuccess) throw new FileRuleException(valid.Error.Code, valid.Error.Message, valid.Error.FieldPath);
            }
            return body;
        }

        private static bool HasPath(JObject body, string[] path)
        {
            JToken? value = body;
            foreach (string component in path) value = (value as JObject)?[component];
            return value != null;
        }

        internal (string Json, long Revision, bool Converted, JObject? LegacySource) Read(byte[] bytes, SystemFileId file, string provider, bool import = false)
        {
            var obj = OperationJournal.Parse(AtomicFileStore.ReadUtf8(bytes)) as JObject ?? throw new InvalidDataException("Expected a system file.");
            bool currentEnvelope = (string?)obj["format"] == "Aura.SystemFile";
            long revision = 0;
            JObject? origin = null;
            int sourceVersion;
            JObject payload;
            if (currentEnvelope)
            {
                if (obj["formatVersion"]?.Type != JTokenType.Integer || (int)obj["formatVersion"]! != 1)
                    throw new FileRuleException(CoreErrorCode.UnsupportedVersion, "Unsupported system-file envelope.");
                // The write generation is optional for first-release envelopes; when present it must be a
                // lowercase 32 hex GUID so two rebuilds of the same payload cannot share their raw bytes.
                JToken? writeId = obj["writeId"];
                if (writeId != null && (writeId.Type != JTokenType.String || !ValidWriteId((string?)writeId)))
                    throw new FileRuleException(CoreErrorCode.InvalidInput, "Invalid system-file write generation.");
                if ((string?)obj["provider"] != provider || (string?)obj["kind"] != file.Kind ||
                    (string?)obj["document"] != file.Document || (string?)obj["ownerKind"] != file.Owner.Kind.ToString() || (string?)obj["owner"] != file.Owner.Id)
                    throw new FileRuleException(CoreErrorCode.Conflict, "System file identity or owner mismatch.");
                if (obj["revision"]?.Type != JTokenType.Integer || (revision = (long)obj["revision"]!) <= 0)
                    throw new InvalidDataException("Invalid system file revision.");
                sourceVersion = Version(obj, "schemaVersion");
                payload = obj["payload"] as JObject ?? throw new InvalidDataException("Missing system file payload.");
                origin = obj["legacySource"] as JObject;
            }
            else
            {
                if (Schema.LegacyStorage != null)
                {
                    (obj,revision,origin) = LegacyOwnerFileReader.Unwrap(Schema.LegacyStorage,obj,file,import,bytes);
                }
                if (Schema.LegacyVersionField == null || (string?)obj["format"] != Schema.LegacyFormat ||
                    (Schema.LegacyMarkers.Count > 0 && !Schema.LegacyMarkers.Any(name => obj[name] != null)) ||
                    (obj["formatVersion"] != null && obj["payload"] != null))
                    throw new FileRuleException(CoreErrorCode.UnsupportedVersion, "No registered legacy format matches this file.");
                if (Schema.LegacyIdentityField != null && (string?)obj[Schema.LegacyIdentityField] != file.Document)
                    throw new FileRuleException(CoreErrorCode.Conflict, "Legacy document identity mismatch.", Schema.LegacyIdentityField);
                sourceVersion = obj[Schema.LegacyVersionField] == null && Schema.LegacyDefaultVersion.HasValue
                    ? Schema.LegacyDefaultVersion.Value : Version(obj, Schema.LegacyVersionField);
                payload = obj;
            }
            if (sourceVersion > Schema.Version) throw new FileRuleException(CoreErrorCode.UnsupportedVersion,
                "Unsupported file schema " + sourceVersion + ", current " + Schema.Version + ".");
            string json = payload.ToString(Formatting.None);
            int version = sourceVersion;
            while (version < Schema.Version)
            {
                if (!Migrations.TryGetValue(version, out var migration))
                    throw new FileRuleException(CoreErrorCode.UnsupportedVersion, "Missing migration from schema " + version + ".");
                Result<string> migrated;
                try
                {
                    var converter = migration.Holders.OrderBy(h=>h.Key.Module.Value,StringComparer.Ordinal).First();
                    using var guard = ExecutionGuard.Restrict(converter.Key);
                    migrated = converter.Value(json) ?? throw new InvalidDataException("Converter returned no result.");
                }
                catch (Exception ex) { throw new FileRuleException(CoreErrorCode.InvalidInput, migration.Id + ": " + ex.Message); }
                if (!migrated.IsSuccess) throw new FileRuleException(migrated.Error.Code, migration.Id + ": " + migrated.Error.Message);
                json = migrated.Value;
                version = migration.To;
            }
            var validated = Validate(json);
            bool converted = !currentEnvelope || sourceVersion != Schema.Version || !JToken.DeepEquals(payload, validated);
            return (validated.ToString(Formatting.None), revision, converted, origin);
        }

        private static int Version(JObject obj, string field)
        {
            if (obj[field]?.Type != JTokenType.Integer || (int)obj[field]! < 0) throw new InvalidDataException("Invalid schema version field: " + field);
            return (int)obj[field]!;
        }

        internal byte[] Encode(SystemFileId file, string provider, long revision, string json, JObject? legacySource, string? writeId = null)
        {
            var envelope = new JObject
            {
                ["format"] = "Aura.SystemFile", ["formatVersion"] = 1, ["kind"] = file.Kind, ["schemaVersion"] = Schema.Version,
                ["provider"] = provider, ["document"] = file.Document, ["ownerKind"] = file.Owner.Kind.ToString(),
                ["owner"] = file.Owner.Id, ["revision"] = revision, ["payload"] = Validate(json)
            };
            if (legacySource != null) envelope.Add("legacySource",legacySource.DeepClone());
            // Every new write carries the session's generation so a rebuilt document always differs on disk.
            if (writeId != null)
            {
                if (!ValidWriteId(writeId)) throw new InvalidDataException("Invalid system-file write generation.");
                envelope.Add("writeId", writeId);
            }
            return AtomicFileStore.Utf8(envelope.ToString(Formatting.None));
        }

        /// <summary>A write generation is 32 lowercase hex characters. Old envelopes have no such field.</summary>
        internal static bool ValidWriteId(string? value)
        {
            if (value == null || value.Length != 32) return false;
            foreach (char c in value)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }
    }
}
