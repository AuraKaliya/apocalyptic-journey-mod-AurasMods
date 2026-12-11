using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.State.Files
{
    internal sealed partial class SystemFileStore
    {
        private readonly string root;
        private readonly OperationCoordinator operations;
        private readonly Dictionary<(string Provider, string Kind), SystemFileCodec> codecs = new Dictionary<(string, string), SystemFileCodec>();
        private readonly Dictionary<string, FileSession> writers = new Dictionary<string, FileSession>(StringComparer.Ordinal);
        private readonly HashSet<FileSession> openFiles = new HashSet<FileSession>();
        private readonly Dictionary<string, (ScopeRef Scope, int Readers)> openScopes = new Dictionary<string, (ScopeRef, int)>(StringComparer.Ordinal);
        private readonly Action<string>? log;
        internal SystemFileStore(string dataRoot, OperationCoordinator transactions, Action<string>? log = null)
        { root = Path.GetFullPath(dataRoot); operations = transactions; this.log = log; }

        internal ISystemFileApi Bind(SessionAccess access) => new Api(this, access);
        internal static Result<ISystemFileSession> OpenManagedDocument(ISystemFileApi files, IStagingContext write, SystemFileId id, string? initial) =>
            files is Api api ? api.OpenManaged(write, id, initial) : Result<ISystemFileSession>.Failure(CoreErrorCode.NotAuthorized, "Unknown managed file service.");
        internal static void ReleaseManagedDocument(ISystemFileApi files, ISystemFileSession handle)
        { if (files is Api api) api.ReleaseManaged(handle); }
        internal static Result<StepId> StageManagedDocument(ISystemFileApi service,IStagingContext write,
            ISystemFileSession document,Revision expected,string json) => service is Api api
            ? api.StageSave(write,document,expected,json,true)
            : Result<StepId>.Failure(CoreErrorCode.NotAuthorized,"Unrecognized managed file service.");
        // The owner prefix groups files. The full digest includes owner, provider, kind and document so prefixes may collide safely.
        // One owner root drives documents, rename intents and every listing so paths cannot drift apart.
        internal static string OwnerRoot(OwnerRef owner) => "Profiles/" +
            AtomicFileStore.Key(owner.Kind + "/" + owner.Id).Substring(0,12);
        internal static string Relative(string provider, SystemFileId file) => OwnerDirectory(file.Owner) + "/" +
            AtomicFileStore.Key(OperationTargets.File(new ProviderId(provider),file)) + ".json";
        // Shared with the management facet so a listing scans exactly the directory Relative writes to.
        internal static string OwnerDirectory(OwnerRef owner) => OwnerRoot(owner) + "/Files";

        private sealed class FileSession : ISystemFileSession
        {
            internal readonly Api Api;
            internal readonly SystemFileCodec Codec;
            internal readonly string Relative;
            internal readonly FileStream? Lease;
            internal readonly string WriteId;
            internal string Json, BaseHash;
            internal long Revision;
            internal JObject? LegacySource;
            internal bool Dirty, Closed, CloseOnCommit;
            internal OperationId? Staged;
            internal string? StagedJson, StagedHash;
            public SystemFileId File { get; }
            public ScopeRef Scope { get; }
            public bool IsReadOnly => Lease == null;
            internal FileSession(Api api, SystemFileCodec codec, SystemFileId file, ScopeRef scope, string relative, FileStream? lease,
                string json, long revision, string hash, bool dirty, string writeId)
            {
                Api = api; Codec = codec; File = file; Scope = scope; Relative = relative; Lease = lease;
                Json = json; Revision = revision; BaseHash = hash; Dirty = dirty; WriteId = writeId;
            }
        }

        private sealed partial class Api : ISystemFileApi
        {
            private readonly SystemFileStore store;
            private readonly SessionAccess access;
            private readonly HashSet<FileSession> sessions = new HashSet<FileSession>();
            internal Api(SystemFileStore store, SessionAccess access)
            {
                this.store = store; this.access = access;
                access.Observe(change =>
                {
                    if (change.Kind == ScopeChangeKind.Closed && change.Scope.Kind == ScopeKind.SystemFile)
                        foreach (var file in sessions.Where(s => s.Scope.Equals(change.Scope)).ToArray()) Close(file);
                });
                access.OnClose(() =>
                {
                    foreach (var file in sessions.ToArray()) Close(file);
                    foreach (var pair in store.codecs.ToArray())
                    {
                        pair.Value.Release(access);
                        if (pair.Value.Holders.Count!=0) continue;
                        store.codecs.Remove(pair.Key);
                        foreach (var affected in store.openFiles.Where(file=>file.Codec==pair.Value).ToArray()) affected.Api.Close(affected);
                    }
                });
            }

            private Result<T> Checked<T>(Func<Result<T>> operation)
            {
                try { return operation(); }
                catch (FileRuleException ex) { return Result<T>.Failure(ex.Error); }
                catch (Exception ex) when (ex is JsonException || ex is InvalidDataException || ex is ArgumentException ||
                    ex is FormatException || ex is OverflowException || ex is InvalidCastException)
                { return Result<T>.Failure(CoreErrorCode.InvalidInput, ex.Message); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    Diag.For(store.log,"data.file.failed")?.Write(("provider",access.Provider),("module",access.Module),("reason",ex));
                    return Result<T>.Failure(CoreErrorCode.SourceUnavailable, ex.Message);
                }
            }

            private static bool ValidId(string? value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() && !value.Any(char.IsControl);
            public Result<Unit> RegisterSystemFile(SystemFileSchema schema) => Checked(() =>
            {
                var control = access.CheckControl();
                if (!control.IsSuccess) return control;
                if (schema == null || !ValidId(schema.Kind) || schema.Fields.Any(f => f == null))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Invalid system file declaration.");
                var key = (access.Provider.Value, schema.Kind);
                var codec = new SystemFileCodec(access, schema);
                if (store.codecs.TryGetValue(key, out var previous))
                {
                    if (previous.Signature != codec.Signature) return Result<Unit>.Failure(CoreErrorCode.Conflict, "File kind already has a different schema.");
                    previous.Holders.TryAdd(access,schema);
                    return Result<Unit>.Success(Unit.Value);
                }
                store.codecs.Add(key, codec);
                return Result<Unit>.Success(Unit.Value);
            });

            public Result<Unit> RegisterDataMigration(string kind, int from, int to, string converterId, Func<string, Result<string>> convert) => Checked(() =>
            {
                var control = access.CheckControl();
                if (!control.IsSuccess) return control;
                if (!store.codecs.TryGetValue((access.Provider.Value, kind), out var codec))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "Unknown system file kind.");
                if (!codec.Holders.ContainsKey(access)) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "Only a registered schema owner can register a migration.");
                if (from < 0 || to <= from || to > codec.Schema.Version || !ValidId(converterId) || convert == null)
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Invalid migration version range or converter.");
                if (codec.Migrations.TryGetValue(from, out var old))
                {
                    if (old.To != to || old.Id != converterId) return Result<Unit>.Failure(CoreErrorCode.Conflict, "A migration already starts at this version.");
                }
                else { old = new SystemFileCodec.Migration(to,converterId); codec.Migrations.Add(from,old); }
                old.Holders.TryAdd(access,convert);
                return Result<Unit>.Success(Unit.Value);
            });

            public Result<ISystemFileSession> CreateSystemFile(SystemFileId file, string initialJson) =>
                Checked(() => Open(file, false, initialJson ?? throw new ArgumentNullException(nameof(initialJson)), null));
            public Result<ISystemFileSession> ImportLegacySystemFile(SystemFileId file, byte[] source) =>
                Checked(() => Open(file, false, null, source ?? throw new ArgumentNullException(nameof(source))));
            public Result<ISystemFileSession> OpenSystemFile(SystemFileId file, bool readOnly = false) =>
                Checked(() => Open(file, readOnly, null, null));

            /// <summary>Management-only creation with a caller-chosen write generation so a rename stays deterministic.</summary>
            internal Result<ISystemFileSession> CreateSystemFileWithWriteId(SystemFileId file, string initialJson, string writeId) =>
                Checked(() =>
                {
                    if (initialJson == null) return Result<ISystemFileSession>.Failure(CoreErrorCode.InvalidInput, "Missing document content.");
                    if (!SystemFileCodec.ValidWriteId(writeId))
                        return Result<ISystemFileSession>.Failure(CoreErrorCode.InvalidInput, "Invalid system-file write generation.");
                    return Open(file, false, initialJson, null, null, writeId);
                });

            /// <summary>Returns the session generation and the exact pending byte digest without touching disk.</summary>
            internal Result<(string WriteId, string Digest)> PrepareManagedWrite(ISystemFileSession handle, long revision, string json)
            {
                if (!(handle is FileSession file) || file.Api != this || file.Closed || file.IsReadOnly)
                    return Result<(string WriteId, string Digest)>.Failure(CoreErrorCode.NotAuthorized, "Foreign or read-only file handle.");
                if (json == null) return Result<(string WriteId, string Digest)>.Failure(CoreErrorCode.InvalidInput, "Missing document content.");
                string contents = file.Codec.Validate(json).ToString(Formatting.None);
                byte[] bytes = file.Codec.Encode(file.File, access.Provider.Value, revision, contents, file.LegacySource, file.WriteId);
                return Result<(string WriteId, string Digest)>.Success((file.WriteId, AtomicFileStore.Digest(bytes)));
            }

            internal Result<ISystemFileSession> OpenManaged(IStagingContext write, SystemFileId file, string? initial) =>
                Checked(() => Open(file, false, initial, null, write));
            internal void ReleaseManaged(ISystemFileSession handle)
            { if (handle is FileSession file && ReferenceEquals(file.Api, this) && !file.Staged.HasValue) Close(file); }
            private Result<ISystemFileSession> Open(SystemFileId file, bool readOnly, string? initial, byte[]? source, IStagingContext? staging = null, string? writeId = null)
            {
                var health = readOnly || staging != null ? access.CheckRead(access.Runtime) : access.CheckControl();
                if (!health.IsSuccess) return Result<ISystemFileSession>.Failure(health.Error);
                if (staging != null)
                {
                    var allowed = store.operations.ValidateStaging(access, staging);
                    if (!allowed.IsSuccess) return Result<ISystemFileSession>.Failure(allowed.Error);
                }
                if (!ValidId(file.Kind) || !ValidId(file.Document) || !ValidId(file.Owner.Id))
                    return Result<ISystemFileSession>.Failure(CoreErrorCode.InvalidInput, "File kind, document and owner are required.");
                if (writeId != null && !SystemFileCodec.ValidWriteId(writeId))
                    return Result<ISystemFileSession>.Failure(CoreErrorCode.InvalidInput, "Invalid system-file write generation.");
                if (!access.CanRead(file.Owner) || (!readOnly && !access.CanWrite(file.Owner, file.Owner.Kind == OwnerKind.Team)))
                    return Result<ISystemFileSession>.Failure(CoreErrorCode.NotAuthorized, "Document owner does not grant this access.");
                if (!store.codecs.TryGetValue((access.Provider.Value, file.Kind), out var codec))
                    return Result<ISystemFileSession>.Failure(CoreErrorCode.SourceUnavailable, "Unknown file kind: " + file.Kind);
                string relative = Relative(access.Provider.Value, file);
                string path = AtomicFileStore.Resolve(store.root, relative);
                bool creating = initial != null || source != null;
                if (store.writers.TryGetValue(relative, out var writer))
                {
                    if (creating) return Result<ISystemFileSession>.Failure(CoreErrorCode.Conflict, "Document already has a writer.");
                    if (!readOnly && writer.Api == this) return Result<ISystemFileSession>.Success(writer);
                    readOnly = true;
                }
                FileStream? lease = null;
                try
                {
                    if (!readOnly)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                        try { lease = new FileStream(AtomicFileStore.Resolve(store.root, relative + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                        catch (IOException ex) when ((ex.HResult & 0xffff) == 32 || (ex.HResult & 0xffff) == 33 ||
                            ex.Message.IndexOf("sharing violation",StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (creating) return Result<ISystemFileSession>.Failure(CoreErrorCode.Conflict, "The document is in use.");
                            readOnly = true;
                        }
                    }
                    bool exists;
                    try { File.GetAttributes(path); exists = true; }
                    catch (FileNotFoundException) { exists = false; }
                    catch (DirectoryNotFoundException) { exists = false; }
                    if (creating && exists) return Result<ISystemFileSession>.Failure(CoreErrorCode.Conflict, "Document already exists.");
                    if (!creating && !exists) return Result<ISystemFileSession>.Failure(new CoreError(CoreErrorCode.SourceUnavailable, "Document does not exist.","systemFile.missing",null,null));
                    string body, hash = "";
                    long revision = 0;
                    bool dirty = creating;
                    JObject? legacySource = null;
                    if (initial != null) body = codec.Validate(initial).ToString(Formatting.None);
                    else
                    {
                        byte[] bytes = source ?? System.IO.File.ReadAllBytes(path);
                        var decoded = codec.Read(bytes, file, access.Provider.Value, source != null);
                        body = decoded.Json;
                        revision = decoded.Revision;
                        legacySource = decoded.LegacySource;
                        if (source == null) hash = AtomicFileStore.Digest(bytes);
                        dirty |= decoded.Converted;
                        if(decoded.Converted)Diag.For(store.log,"data.file.migrated")?.Write(("provider",access.Provider),("document",file.Document),
                            ("revision",revision),("schema",codec.Schema.Version),("committed",false));
                    }
                    if (!store.openScopes.TryGetValue(relative, out var scope))
                    {
                        var created = access.OpenSystemFileScope(file.Owner, relative);
                        if (!store.openScopes.TryGetValue(relative,out scope)) scope=(created,0);
                    }
                    store.openScopes[relative] = (scope.Scope, scope.Readers + 1);
                    // Each session owns a fresh write generation. Saving the same JSON in a new session therefore
                    // produces different raw bytes and a different raw digest than an identical earlier document.
                    var session = new FileSession(this, codec, file, scope.Scope, relative, lease, body, revision, hash, dirty,
                        writeId ?? Guid.NewGuid().ToString("N")) { LegacySource=legacySource };
                    if (!readOnly) store.writers.Add(relative, session);
                    sessions.Add(session);
                    store.openFiles.Add(session);
                    lease = null;
                    Diag.For(store.log,"data.file.opened")?.Write(("provider",access.Provider),("module",access.Module),
                        ("document",file.Document),("scope",scope.Scope.InstanceId),("scopeKind",ScopeKind.SystemFile),
                        ("revision",revision),("readOnly",readOnly),("creating",creating));
                    return Result<ISystemFileSession>.Success(session);
                }
                finally { lease?.Dispose(); }
            }

            private Result<FileSession> Resolve(ISystemFileSession file, bool forWrite, bool staging = false)
            {
                var health = forWrite && !staging ? access.CheckControl() : access.CheckRead(access.Runtime);
                if (!health.IsSuccess) return Result<FileSession>.Failure(health.Error);
                if (!(file is FileSession session) || session.Api != this)
                    return Result<FileSession>.Failure(CoreErrorCode.NotAuthorized, "Foreign file handle.");
                if (session.Closed) return Result<FileSession>.Failure(CoreErrorCode.ScopeClosed, "File session has closed.");
                var live = access.CheckRead(session.Scope);
                if (!live.IsSuccess) return Result<FileSession>.Failure(live.Error);
                if (!access.CanRead(session.File.Owner) || (forWrite && (session.IsReadOnly || !access.CanWrite(session.File.Owner, session.File.Owner.Kind == OwnerKind.Team))))
                    return Result<FileSession>.Failure(CoreErrorCode.NotAuthorized, "File is read-only for this caller.");
                return Result<FileSession>.Success(session);
            }

            public Result<SystemFileSnapshot> ReadSystemFile(ISystemFileSession handle) => Checked(() =>
            {
                var result = Resolve(handle, false);
                if (!result.IsSuccess) return Result<SystemFileSnapshot>.Failure(result.Error);
                var file = result.Value;
                byte[]? bytes = null;
                if (file.IsReadOnly || (!file.Dirty && !file.Staged.HasValue))
                    bytes = System.IO.File.ReadAllBytes(AtomicFileStore.Resolve(store.root,file.Relative));
                if (store.operations.FilePending(file.Relative))
                    return Result<SystemFileSnapshot>.Failure(CoreErrorCode.NeedsReconciliation,"This document belongs to an unfinished durable operation.");
                if (bytes != null)
                {
                    string hash=AtomicFileStore.Digest(bytes);
                    if (hash!=file.BaseHash)
                    {
                        var current=file.Codec.Read(bytes,file.File,access.Provider.Value);
                        file.BaseHash=hash; file.Revision=current.Revision; file.Json=current.Json; file.Dirty=current.Converted; file.LegacySource=current.LegacySource;
                    }
                }
                return Result<SystemFileSnapshot>.Success(new SystemFileSnapshot(file.File, file.Codec.Schema.Version, new Revision(file.Revision), file.Json, file.Dirty));
            });

            public Result<Unit> ReplaceDraft(ISystemFileSession handle, string json) => Checked(() =>
            {
                var result = Resolve(handle, true);
                if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
                var file = result.Value;
                if (file.Staged.HasValue) return Result<Unit>.Failure(CoreErrorCode.Conflict, "The draft is staged for a pending write.");
                file.Json = file.Codec.Validate(json).ToString(Formatting.None);
                file.Dirty = true;
                return Result<Unit>.Success(Unit.Value);
            });

            public Result<StepId> SaveSystemFile(IStagingContext write, ISystemFileSession handle, Revision expected) =>
                StageSave(write,handle,expected,null);
            public Result<StepId> SaveSystemFile(IStagingContext write, ISystemFileSession handle, Revision expected, string json) =>
                json == null ? Result<StepId>.Failure(CoreErrorCode.InvalidInput,"Missing staged file content.") : StageSave(write,handle,expected,json);
            internal Result<StepId> StageSave(IStagingContext write, ISystemFileSession handle, Revision expected, string? candidate, bool allowReplacement=false) => Checked(() =>
            {
                var window = store.operations.ValidateStaging(access, write);
                if (!window.IsSuccess) return Result<StepId>.Failure(window.Error);
                var result = Resolve(handle, true, true);
                if (!result.IsSuccess) return Result<StepId>.Failure(result.Error);
                var file = result.Value;
                if (file.Staged.HasValue && (!allowReplacement || !file.Staged.Value.Equals(write.Operation)))
                    return Result<StepId>.Failure(CoreErrorCode.Conflict, "Document already staged.");
                if (expected.Value != file.Revision)
                    return Result<StepId>.Failure(new CoreError(CoreErrorCode.StaleRevision, "Wrong document revision.", "revision", file.Revision, new[] { file.File.Document }));
                long revision = checked(file.Revision + 1);
                string contents = candidate == null ? file.Json : file.Codec.Validate(candidate).ToString(Formatting.None);
                byte[] bytes = file.Codec.Encode(file.File, access.Provider.Value, revision, contents, file.LegacySource, file.WriteId);
                string digest = AtomicFileStore.Digest(bytes);
                if (file.Staged.HasValue)
                {
                    var replacement=store.operations.ReplaceStagedFile(access,write,OperationTargets.File(access.Provider,file.File),bytes,digest);
                    if(replacement.IsSuccess){file.StagedHash=digest;file.StagedJson=contents;}
                    return replacement;
                }
                var staged = store.operations.StageFile(access, write, file.Relative, file.BaseHash, bytes, file.File, file.Revision, revision,
                    () =>
                    {
                        var path = AtomicFileStore.Resolve(store.root, file.Relative);
                        if (!System.IO.File.Exists(path)) return file.BaseHash.Length == 0 ? file.Revision : 0;
                        return file.Codec.Read(System.IO.File.ReadAllBytes(path), file.File, access.Provider.Value).Revision;
                    },
                    () => { var current = Resolve(file, true, true); return current.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(current.Error); },
                    () =>
                    {
                        file.BaseHash = file.StagedHash!; file.Revision = revision; file.Json = file.StagedJson!; file.Dirty = false;
                        Diag.For(store.log,"data.file.saved")?.Write(("provider",access.Provider),("module",access.Module),
                            ("operation",write.Operation),("scope",file.Scope.InstanceId),("scopeKind",ScopeKind.SystemFile),
                            ("document",file.File.Document),("revision",revision),("bytes",bytes.Length));
                        if (file.CloseOnCommit) Close(file);
                    },
                    () => { file.Staged = null; file.StagedHash=null; file.StagedJson=null; file.CloseOnCommit = false; });
                if (staged.IsSuccess) { file.Staged = write.Operation;file.StagedHash=digest;file.StagedJson=contents; }
                return staged;
            });

            public Result<Unit> CloseSystemFile(ISystemFileSession handle, DirtyFilePolicy policy, IStagingContext? write = null)
            {
                bool releasingReader = write == null && policy == DirtyFilePolicy.Discard && handle is FileSession reader && reader.Api == this && reader.IsReadOnly;
                var control = releasingReader ? access.CheckRead(access.Runtime) : access.CheckControl();
                if (!control.IsSuccess) return control;
                var existing = Resolve(handle, false);
                if (!existing.IsSuccess) return Result<Unit>.Failure(existing.Error);
                var file = existing.Value;
                if (!Enum.IsDefined(typeof(DirtyFilePolicy), policy)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Unknown dirty policy.");
                if (file.Staged.HasValue) return Result<Unit>.Failure(CoreErrorCode.Conflict, "An operation still owns this draft.");
                if (file.Dirty && !file.IsReadOnly)
                {
                    if (policy == DirtyFilePolicy.RequireClean) return Result<Unit>.Failure(CoreErrorCode.Conflict, "File has an unsaved draft.");
                    if (policy == DirtyFilePolicy.Save)
                    {
                        if (write == null) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "Saving on close requires a transaction.");
                        var saved = SaveSystemFile(write, file, new Revision(file.Revision));
                        if (!saved.IsSuccess) return Result<Unit>.Failure(saved.Error);
                        file.CloseOnCommit = true;
                        return Result<Unit>.Success(Unit.Value);
                    }
                }
                Close(file);
                return Result<Unit>.Success(Unit.Value);
            }

            private void Close(FileSession file)
            {
                if (file.Closed) return;
                file.Closed = true;
                sessions.Remove(file);
                store.openFiles.Remove(file);
                if (file.Lease != null) { store.writers.Remove(file.Relative); file.Lease.Dispose(); }
                if (store.openScopes.TryGetValue(file.Relative, out var scope))
                {
                    if (scope.Readers > 1) store.openScopes[file.Relative] = (scope.Scope, scope.Readers - 1);
                    else { store.openScopes.Remove(file.Relative); access.CloseSystemFileScope(scope.Scope); }
                }
            }
        }
    }
}
