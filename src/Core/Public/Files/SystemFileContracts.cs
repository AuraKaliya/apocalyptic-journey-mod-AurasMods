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
        /// <summary>Optional required string field mirroring the document name when copying or renaming a file.</summary>
        public string? DocumentField { get; }
        public string? ValidatorId { get; }
        public Func<string, Result<Unit>>? Validate { get; }
        public SystemFileSchema(string kind, int version, IEnumerable<SystemFileField> fields, string? documentField = null,
            string? validatorId = null, Func<string, Result<Unit>>? validate = null)
        {
            Kind = kind; Version = version; Fields = new List<SystemFileField>(fields).AsReadOnly();
            DocumentField = documentField;
            ValidatorId = validatorId; Validate = validate;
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
        Result<ISystemFileSession> CreateSystemFile(SystemFileId file, string initialJson);
        Result<ISystemFileSession> OpenSystemFile(SystemFileId file, bool readOnly = false);
        Result<SystemFileSnapshot> ReadSystemFile(ISystemFileSession file);
        Result<Unit> ReplaceDraft(ISystemFileSession file, string json);
        Result<StepId> SaveSystemFile(IStagingContext write, ISystemFileSession file, Revision expected);
        Result<StepId> SaveSystemFile(IStagingContext write, ISystemFileSession file, Revision expected, string json);
        Result<Unit> CloseSystemFile(ISystemFileSession file, DirtyFilePolicy policy, IStagingContext? write = null);
    }
}
