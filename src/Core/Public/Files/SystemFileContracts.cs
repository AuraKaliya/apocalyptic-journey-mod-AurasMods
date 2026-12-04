using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.State
{
    public enum FileValueKind { String, Integer, Number, Boolean, Object, Array }
    public enum DirtyFilePolicy { RequireClean, Discard, Save }

    /// <summary>A JSON property path. Only an absent property may receive its declared default.</summary>
    public sealed class SystemFileField
    {
        public string Path { get; }
        public FileValueKind Kind { get; }
        public bool Required { get; }
        public string? DefaultJson { get; }
        public SystemFileField(string path, FileValueKind kind, bool required = true, string? defaultJson = null)
        { Path = path; Kind = kind; Required = required; DefaultJson = defaultJson; }
    }

    public sealed class SystemFileSchema
    {
        public string Kind { get; }
        public int Version { get; }
        public IReadOnlyList<SystemFileField> Fields { get; }
        public string? LegacyVersionField { get; }
        public string? LegacyIdentityField { get; }
        public string? LegacyFormat { get; }
        public int? LegacyDefaultVersion { get; }
        public IReadOnlyList<string> LegacyMarkers { get; }
        public string? ValidatorId { get; }
        public Func<string, Result<Unit>>? Validate { get; }
        public LegacyOwnerStorage? LegacyStorage { get; }
        public SystemFileSchema(string kind, int version, IEnumerable<SystemFileField> fields,
            string? legacyVersionField = null, string? legacyIdentityField = null, string? legacyFormat = null,
            int? legacyDefaultVersion = null, IEnumerable<string>? legacyMarkers = null,
            string? validatorId = null, Func<string, Result<Unit>>? validate = null)
        {
            Kind = kind; Version = version; Fields = new List<SystemFileField>(fields).AsReadOnly();
            LegacyVersionField = legacyVersionField; LegacyIdentityField = legacyIdentityField; LegacyFormat = legacyFormat;
            LegacyDefaultVersion = legacyDefaultVersion;
            LegacyMarkers = new List<string>(legacyMarkers ?? Array.Empty<string>()).AsReadOnly();
            ValidatorId = validatorId; Validate = validate;
        }

        public SystemFileSchema(LegacyOwnerStorage storage, string kind, int version, IEnumerable<SystemFileField> fields,
            string? legacyVersionField = null, string? legacyIdentityField = null, string? legacyFormat = null,
            int? legacyDefaultVersion = null, IEnumerable<string>? legacyMarkers = null,
            string? validatorId = null, Func<string, Result<Unit>>? validate = null)
            : this(kind,version,fields,legacyVersionField,legacyIdentityField,legacyFormat,legacyDefaultVersion,legacyMarkers,validatorId,validate)
        { LegacyStorage = storage ?? throw new ArgumentNullException(nameof(storage)); }
    }

    /// <summary>Opt-in reader for the original AuraShared owner store. Its writer identifies the old MOD, never a player.</summary>
    public sealed class LegacyOwnerStorage
    {
        public string WriterId { get; }
        public IReadOnlyList<string> ModuleIds { get; }
        public bool PreserveModuleDocument { get; }
        public LegacyOwnerStorage(string writerId, IEnumerable<string>? moduleIds = null, bool preserveModuleDocument = false)
        {
            WriterId = writerId;
            ModuleIds = new List<string>(moduleIds ?? Array.Empty<string>()).AsReadOnly();
            PreserveModuleDocument = preserveModuleDocument;
        }
    }

    public readonly struct SystemFileId
    {
        public string Kind { get; }
        public string Document { get; }
        public OwnerRef Owner { get; }
        public SystemFileId(string kind, string document, OwnerRef owner) { Kind = kind; Document = document; Owner = owner; }
    }

    public interface ISystemFileSession
    {
        SystemFileId File { get; }
        ScopeRef Scope { get; }
        bool IsReadOnly { get; }
    }

    public sealed class SystemFileSnapshot
    {
        public SystemFileId File { get; }
        public int SchemaVersion { get; }
        public Revision Revision { get; }
        public string Json { get; }
        public bool IsDirty { get; }
        public SystemFileSnapshot(SystemFileId file, int schemaVersion, Revision revision, string json, bool isDirty)
        { File = file; SchemaVersion = schemaVersion; Revision = revision; Json = json; IsDirty = isDirty; }
    }

    /// <summary>Manages a provider's versioned local documents. Draft edits become durable only after their enclosing operation commits.</summary>
    public interface ISystemFileApi
    {
        Result<Unit> RegisterSystemFile(SystemFileSchema schema);
        Result<Unit> RegisterDataMigration(string kind, int from, int to, string converterId, Func<string, Result<string>> convert);
        Result<ISystemFileSession> CreateSystemFile(SystemFileId file, string initialJson);
        Result<ISystemFileSession> OpenSystemFile(SystemFileId file, bool readOnly = false);
        Result<ISystemFileSession> ImportLegacySystemFile(SystemFileId file, byte[] source);
        Result<SystemFileSnapshot> ReadSystemFile(ISystemFileSession file);
        Result<Unit> ReplaceDraft(ISystemFileSession file, string json);
        Result<StepId> SaveSystemFile(IStagingContext write, ISystemFileSession file, Revision expected);
        Result<StepId> SaveSystemFile(IStagingContext write, ISystemFileSession file, Revision expected, string json);
        Result<Unit> CloseSystemFile(ISystemFileSession file, DirtyFilePolicy policy, IStagingContext? write = null);
    }
}
