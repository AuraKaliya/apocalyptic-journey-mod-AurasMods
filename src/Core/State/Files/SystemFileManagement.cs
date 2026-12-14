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
    // Optional management facet of the same provider-bound store. Nothing here accepts a provider from the
    // caller: every path is derived from access.Provider, the requested kind and the requested owner, and the
    // stored file name must equal that identity's digest before a document is listed or removed.
    internal sealed partial class SystemFileStore
    {
        // A rename intent is durable metadata under the same owner root. Its key binds provider, kind, owner and
        // both document names so another rename cannot reuse it.
        internal static string RenameIntentPath(string provider, SystemFileId source, string target) =>
            OwnerRoot(source.Owner) + "/RenameIntents/" + AtomicFileStore.Key(new JArray(provider, source.Kind,
                source.Owner.Kind.ToString(), source.Owner.Id, source.Document, target).ToString(Formatting.None)) + ".json";

        private sealed partial class Api : ISystemFileManagementApi
        {
            private const string IntentFormat = "Aura.FileRename.Intent";

            private sealed class RenameIntent
            {
                internal string Provider = "", Kind = "", OwnerKind = "", Owner = "", Source = "", Target = "";
                internal string SourceDigest = "", TargetWriteId = "", TargetDigest = "";
                internal long SourceRevision, TargetRevision;
            }

            public Result<SystemFileEntry> InspectSystemFile(ScopeRef scope, SystemFileId file) => Checked(() =>
            {
                var live = access.CheckRead(scope);
                if (!live.IsSuccess) return Result<SystemFileEntry>.Failure(live.Error);
                if (!ValidSource(file)) return Result<SystemFileEntry>.Failure(CoreErrorCode.InvalidInput, "文档身份无效。");
                if (!access.CanRead(file.Owner)) return Result<SystemFileEntry>.Failure(CoreErrorCode.NotAuthorized, "不能查看其他所有者的文档。");
                if (!store.codecs.TryGetValue((access.Provider.Value, file.Kind), out var codec))
                    return Result<SystemFileEntry>.Failure(CoreErrorCode.SourceUnavailable, "没有登记的文档类型。");
                string path = AtomicFileStore.Resolve(store.root, Relative(access.Provider.Value, file));
                var entry = InspectOwnerFile(codec, file.Kind, file.Owner, OwnerDirectory(file.Owner), path);
                return entry != null && entry.Document == file.Document
                    ? Result<SystemFileEntry>.Success(entry)
                    : Result<SystemFileEntry>.Failure(CoreErrorCode.SourceUnavailable, "没有找到对应的文档。");
            });

            public Result<IReadOnlyList<SystemFileEntry>> ListSystemFiles(ScopeRef scope, string kind, OwnerRef owner) => Checked(() =>
            {
                var live = access.CheckRead(scope);
                if (!live.IsSuccess) return Result<IReadOnlyList<SystemFileEntry>>.Failure(live.Error);
                if (!ValidId(kind)) return Result<IReadOnlyList<SystemFileEntry>>.Failure(CoreErrorCode.InvalidInput, "文档类型无效。");
                if (!access.CanRead(owner)) return Result<IReadOnlyList<SystemFileEntry>>.Failure(CoreErrorCode.NotAuthorized, "不能查看其他所有者的文档。");
                if (!store.codecs.TryGetValue((access.Provider.Value, kind), out var codec))
                    return Result<IReadOnlyList<SystemFileEntry>>.Failure(CoreErrorCode.SourceUnavailable, "没有登记的文档类型：" + kind);
                string directoryRelative = OwnerDirectory(owner);
                string directory = AtomicFileStore.Resolve(store.root, directoryRelative);
                var entries = new List<SystemFileEntry>();
                if (Directory.Exists(directory))
                {
                    foreach (string path in Directory.EnumerateFiles(directory, "*.json").OrderBy(item => item, StringComparer.Ordinal))
                    {
                        var entry = InspectOwnerFile(codec, kind, owner, directoryRelative, path);
                        if (entry != null) entries.Add(entry);
                    }
                }
                entries.Sort((left, right) => string.CompareOrdinal(left.Document, right.Document));
                return Result<IReadOnlyList<SystemFileEntry>>.Success(entries.AsReadOnly());
            });

            public Result<Revision> DuplicateSystemFile(ScopeRef scope, SystemFileId source, Revision expected,
                string sourceDigest, string document) => Checked(() =>
            {
                if (!ValidDigest(sourceDigest)) return Result<Revision>.Failure(CoreErrorCode.InvalidInput, "原件摘要无效。");
                string expectedDigest = sourceDigest.ToLowerInvariant();
                var guards = CheckManagedWrite(scope, source, document, out var codec);
                if (!guards.IsSuccess) return Result<Revision>.Failure(guards.Error);
                // Duplicating onto the source name is just "the target already exists", so report Conflict there.
                var target = new SystemFileId(source.Kind, document, source.Owner);
                string targetRelative = Relative(access.Provider.Value, target);
                if (System.IO.File.Exists(AtomicFileStore.Resolve(store.root, targetRelative)))
                    return Result<Revision>.Failure(CoreErrorCode.Conflict, "目标名称已存在。");
                if (store.operations.FilePending(targetRelative))
                    return Result<Revision>.Failure(CoreErrorCode.NeedsReconciliation, "目标名称属于未完成的持久操作。");
                string sourceRelative = Relative(access.Provider.Value, source);
                if (store.writers.ContainsKey(sourceRelative))
                    return Result<Revision>.Failure(CoreErrorCode.Conflict, "源预设正在被编辑。");
                if (store.operations.FilePending(sourceRelative))
                    return Result<Revision>.Failure(CoreErrorCode.NeedsReconciliation, "源预设属于未完成的持久操作。");
                var opened = OpenSystemFile(source, false);
                if (!opened.IsSuccess) return Result<Revision>.Failure(opened.Error);
                try
                {
                    // The source is copied under an exclusive writer lease so the revision and digest cannot move.
                    if (opened.Value.IsReadOnly) return Result<Revision>.Failure(CoreErrorCode.Conflict, "源预设被其它程序占用。");
                    var snapshot = ReadSystemFile(opened.Value);
                    if (!snapshot.IsSuccess) return Result<Revision>.Failure(snapshot.Error);
                    if (snapshot.Value.Revision.Value != expected.Value)
                        return Result<Revision>.Failure(Stale(source.Document, snapshot.Value.Revision.Value));
                    var sourceBytes = ReadDocumentBytes(sourceRelative);
                    if (!sourceBytes.IsSuccess) return Result<Revision>.Failure(sourceBytes.Error);
                    if (!string.Equals(AtomicFileStore.Digest(sourceBytes.Value), expectedDigest, StringComparison.Ordinal))
                        return Result<Revision>.Failure(StaleContent(source.Document, snapshot.Value.Revision.Value));
                    string payload = RewriteIdentity(codec!, snapshot.Value.Json, document);
                    // A fresh session generation keeps even an identical rebuilt document byte-distinct.
                    var created = CreateSystemFile(target, payload);
                    if (!created.IsSuccess) return Result<Revision>.Failure(created.Error);
                    try
                    {
                        var saved = SaveNewDocument(scope, created.Value, payload, "SystemFile.Duplicate");
                        if (!saved.IsSuccess) return Result<Revision>.Failure(saved.Error);
                        return Result<Revision>.Success(new Revision(1));
                    }
                    finally { CloseSystemFile(created.Value, DirtyFilePolicy.Discard); }
                }
                finally { CloseSystemFile(opened.Value, DirtyFilePolicy.Discard); }
            });

            public Result<Revision> RenameSystemFile(ScopeRef scope, SystemFileId source, Revision expected,
                string sourceDigest, string document) => Checked(() =>
            {
                if (!ValidDigest(sourceDigest)) return Result<Revision>.Failure(CoreErrorCode.InvalidInput, "原件摘要无效。");
                string expectedDigest = sourceDigest.ToLowerInvariant();
                var guards = CheckManagedWrite(scope, source, document, out var codec);
                if (!guards.IsSuccess) return Result<Revision>.Failure(guards.Error);
                if (string.Equals(document, source.Document, StringComparison.Ordinal))
                    return Result<Revision>.Failure(CoreErrorCode.InvalidInput, "新名称不能与原名称相同。");
                string sourceRelative = Relative(access.Provider.Value, source);
                var target = new SystemFileId(source.Kind, document, source.Owner);
                string targetRelative = Relative(access.Provider.Value, target);
                string targetPath = AtomicFileStore.Resolve(store.root, targetRelative);
                string intentPath = RenameIntentPath(access.Provider.Value, source, document);
                if (store.writers.ContainsKey(sourceRelative))
                    return Result<Revision>.Failure(CoreErrorCode.Conflict, "源预设正在被编辑。");
                if (store.operations.FilePending(sourceRelative))
                    return Result<Revision>.Failure(CoreErrorCode.NeedsReconciliation, "源预设属于未完成的持久操作。");
                if (store.operations.FilePending(targetRelative))
                    return Result<Revision>.Failure(CoreErrorCode.NeedsReconciliation, "目标名称属于未完成的持久操作。");
                bool targetExists = System.IO.File.Exists(targetPath);
                var opened = OpenSystemFile(source, false);
                if (!opened.IsSuccess)
                {
                    // A rename whose source unlink already happened may have leaked only its intent.
                    if (opened.Error.Code == CoreErrorCode.SourceUnavailable)
                    {
                        var completed = CompleteMissingSource(source, document, targetRelative, targetPath, intentPath, expected, expectedDigest);
                        if (completed.IsSuccess) return completed;
                    }
                    return Result<Revision>.Failure(opened.Error);
                }
                try
                {
                    // A caller that already holds the writer lease would silently share a draft. Renaming over a
                    // live draft cannot be ordered safely, so require an exclusive lease for the whole operation.
                    if (opened.Value.IsReadOnly)
                        return Result<Revision>.Failure(CoreErrorCode.Conflict, "源预设被其它程序占用。");
                    var snapshot = ReadSystemFile(opened.Value);
                    if (!snapshot.IsSuccess) return Result<Revision>.Failure(snapshot.Error);
                    if (snapshot.Value.Revision.Value != expected.Value)
                        return Result<Revision>.Failure(Stale(source.Document, snapshot.Value.Revision.Value));
                    var sourceBytes = ReadDocumentBytes(sourceRelative);
                    if (!sourceBytes.IsSuccess) return Result<Revision>.Failure(sourceBytes.Error);
                    string actualSourceDigest = AtomicFileStore.Digest(sourceBytes.Value);
                    if (!string.Equals(actualSourceDigest, expectedDigest, StringComparison.Ordinal))
                        return Result<Revision>.Failure(StaleContent(source.Document, snapshot.Value.Revision.Value));
                    if (targetExists)
                        return ResumeRename(source, sourceRelative, target, targetRelative, intentPath, expected, actualSourceDigest);
                    string payload = RewriteIdentity(codec!, snapshot.Value.Json, document);
                    // Reuse the generation of a matching interrupted intent so a retry produces the same bytes.
                    string targetWriteId = Guid.NewGuid().ToString("N");
                    var previous = ReadIntent(intentPath);
                    if (previous != null && IntentMatches(previous, source, document, expected.Value, actualSourceDigest))
                        targetWriteId = previous.TargetWriteId;
                    // The target session is created first: it owns the target .lock and its generation.
                    var created = CreateSystemFileWithWriteId(target, payload, targetWriteId);
                    if (!created.IsSuccess) { RemoveIntent(intentPath); return Result<Revision>.Failure(created.Error); }
                    try
                    {
                        var prepared = PrepareManagedWrite(created.Value, 1, payload);
                        if (!prepared.IsSuccess) { RemoveIntent(intentPath); return Result<Revision>.Failure(prepared.Error); }
                        // Persist the intent before the commit; it pins the exact bytes the target will have.
                        WriteIntent(intentPath, source, document, expected.Value, actualSourceDigest,
                            prepared.Value.WriteId, prepared.Value.Digest);
                        var saved = SaveNewDocument(scope, created.Value, payload, "SystemFile.Rename");
                        // A failed commit keeps the intent so a retry either reuses the generation or resumes the
                        // already-written target by its pinned digest.
                        if (!saved.IsSuccess) return Result<Revision>.Failure(saved.Error);
                        // Both leases are held here: source by the outer session, target by the created session.
                        var written = ReadDocumentBytes(targetRelative);
                        if (!written.IsSuccess || !string.Equals(AtomicFileStore.Digest(written.Value), prepared.Value.Digest, StringComparison.Ordinal))
                        {
                            RemoveIntent(intentPath);
                            return Result<Revision>.Failure(CoreErrorCode.NeedsReconciliation, "目标内容与改名意图不符，已保留双方。");
                        }
                        var removed = RemoveDocument(sourceRelative, "改名已提交，但旧预设尚未移除，请重试。");
                        if (!removed.IsSuccess) return Result<Revision>.Failure(removed.Error);
                        RemoveIntent(intentPath);
                        return Result<Revision>.Success(new Revision(1));
                    }
                    finally { CloseSystemFile(created.Value, DirtyFilePolicy.Discard); }
                }
                finally { CloseSystemFile(opened.Value, DirtyFilePolicy.Discard); }
            });

            public Result<Unit> DeleteSystemFile(ScopeRef scope, SystemFileId source, Revision expected, string sourceDigest) => Checked(() =>
            {
                if (!ValidDigest(sourceDigest)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "原件摘要无效。");
                string expectedDigest = sourceDigest.ToLowerInvariant();
                var write = access.CheckWrite(scope);
                if (!write.IsSuccess) return Result<Unit>.Failure(write.Error);
                if (!ValidSource(source)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "文档身份无效。");
                var owner = CheckOwnerWrite(source.Owner);
                if (!owner.IsSuccess) return Result<Unit>.Failure(owner.Error);
                if (!store.codecs.TryGetValue((access.Provider.Value, source.Kind), out var codec))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "没有登记的文档类型：" + source.Kind);
                string relative = Relative(access.Provider.Value, source);
                string path = AtomicFileStore.Resolve(store.root, relative);
                if (!System.IO.File.Exists(path)) return Result<Unit>.Success(Unit.Value);
                if (store.writers.ContainsKey(relative)) return Result<Unit>.Failure(CoreErrorCode.Conflict, "文档正在被编辑。");
                if (store.operations.FilePending(relative)) return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation, "文档属于未完成的持久操作。");
                // Take the same writer lease the file sessions use. A second game instance either fails here or
                // finds the unlink already done, so a confirmed delete cannot remove a recreated document.
                var lease = AcquireLease(relative);
                if (!lease.IsSuccess) return Result<Unit>.Failure(lease.Error);
                using var held = lease.Value;
                if (store.writers.ContainsKey(relative)) return Result<Unit>.Failure(CoreErrorCode.Conflict, "文档正在被编辑。");
                if (store.operations.FilePending(relative)) return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation, "文档属于未完成的持久操作。");
                byte[] bytes;
                try { bytes = System.IO.File.ReadAllBytes(path); }
                catch (FileNotFoundException) { return Result<Unit>.Success(Unit.Value); }
                catch (DirectoryNotFoundException) { return Result<Unit>.Success(Unit.Value); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                { return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "文档暂时不可读。"); }
                if (OperationJournal.Parse(AtomicFileStore.ReadUtf8(bytes)) is not JObject body)
                    throw new InvalidDataException("文档根节点必须是 JSON 对象。");
                long revision = SystemFileCodec.ReadRevision(body, source, access.Provider.Value);
                if (revision != expected.Value)
                    return Result<Unit>.Failure(Stale(source.Document, revision));
                if (!string.Equals(AtomicFileStore.Digest(bytes), expectedDigest, StringComparison.Ordinal))
                    return Result<Unit>.Failure(StaleContent(source.Document, revision));
                return RemoveDocument(relative, "删除已提交，但旧文档尚未移除，请重试。");
            });

            /// <summary>Resumes a rename that had committed the target but had not removed the source yet.</summary>
            private Result<Revision> ResumeRename(SystemFileId source, string sourceRelative, SystemFileId target,
                string targetRelative, string intentPath, Revision expected, string sourceDigest)
            {
                var intent = ReadIntent(intentPath);
                if (intent == null)
                    return Result<Revision>.Failure(CoreErrorCode.Conflict, "目标名称已存在，且没有匹配的改名意图。");
                if (!IntentMatches(intent, source, target.Document, expected.Value, sourceDigest))
                    return Result<Revision>.Failure(CoreErrorCode.Conflict, "目标名称已存在，改名凭据与意图不符。");
                if (store.writers.ContainsKey(targetRelative))
                    return Result<Revision>.Failure(CoreErrorCode.Conflict, "目标预设正在被编辑。");
                var lease = AcquireLease(targetRelative);
                if (!lease.IsSuccess) return Result<Revision>.Failure(lease.Error);
                using var targetLease = lease.Value;
                var targetBytes = ReadDocumentBytes(targetRelative);
                if (!targetBytes.IsSuccess)
                    return Result<Revision>.Failure(CoreErrorCode.SourceUnavailable, "目标预设暂时不可读。");
                if (!string.Equals(AtomicFileStore.Digest(targetBytes.Value), intent.TargetDigest, StringComparison.Ordinal))
                {
                    RemoveIntent(intentPath);
                    return Result<Revision>.Failure(CoreErrorCode.Conflict, "目标内容与改名意图不符，已保留双方。");
                }
                var removed = RemoveDocument(sourceRelative, "改名已提交，但旧预设尚未移除，请重试。");
                if (!removed.IsSuccess) return Result<Revision>.Failure(removed.Error);
                RemoveIntent(intentPath);
                return Result<Revision>.Success(new Revision(intent.TargetRevision));
            }

            /// <summary>Finishes cleanup when the source unlink already happened but the intent was left behind.</summary>
            private Result<Revision> CompleteMissingSource(SystemFileId source, string targetName, string targetRelative,
                string targetPath, string intentPath, Revision expected, string sourceDigest)
            {
                var intent = ReadIntent(intentPath);
                if (intent == null || !IntentMatches(intent, source, targetName, expected.Value, sourceDigest) ||
                    !System.IO.File.Exists(targetPath))
                    return Result<Revision>.Failure(CoreErrorCode.SourceUnavailable, "源预设不存在。");
                var lease = AcquireLease(targetRelative);
                if (!lease.IsSuccess) return Result<Revision>.Failure(CoreErrorCode.SourceUnavailable, "源预设不存在。");
                using var targetLease = lease.Value;
                var targetBytes = ReadDocumentBytes(targetRelative);
                if (!targetBytes.IsSuccess || !string.Equals(AtomicFileStore.Digest(targetBytes.Value), intent.TargetDigest, StringComparison.Ordinal))
                {
                    RemoveIntent(intentPath);
                    return Result<Revision>.Failure(CoreErrorCode.Conflict, "目标内容与改名意图不符，请手动核对。");
                }
                RemoveIntent(intentPath);
                return Result<Revision>.Success(new Revision(intent.TargetRevision));
            }

            private bool IntentMatches(RenameIntent intent, SystemFileId source, string target, long expectedRevision, string sourceDigest) =>
                string.Equals(intent.Provider, access.Provider.Value, StringComparison.Ordinal) &&
                string.Equals(intent.Kind, source.Kind, StringComparison.Ordinal) &&
                string.Equals(intent.OwnerKind, source.Owner.Kind.ToString(), StringComparison.Ordinal) &&
                string.Equals(intent.Owner, source.Owner.Id, StringComparison.Ordinal) &&
                string.Equals(intent.Source, source.Document, StringComparison.Ordinal) &&
                string.Equals(intent.Target, target, StringComparison.Ordinal) &&
                intent.SourceRevision == expectedRevision &&
                string.Equals(intent.SourceDigest, sourceDigest, StringComparison.Ordinal) &&
                intent.TargetRevision == 1;

            private void WriteIntent(string intentPath, SystemFileId source, string target, long sourceRevision,
                string sourceDigest, string targetWriteId, string targetDigest)
            {
                var body = new JObject
                {
                    ["format"] = IntentFormat,
                    ["formatVersion"] = 1,
                    ["provider"] = access.Provider.Value,
                    ["kind"] = source.Kind,
                    ["ownerKind"] = source.Owner.Kind.ToString(),
                    ["owner"] = source.Owner.Id,
                    ["source"] = source.Document,
                    ["target"] = target,
                    ["sourceRevision"] = sourceRevision,
                    ["sourceDigest"] = sourceDigest,
                    ["targetWriteId"] = targetWriteId,
                    ["targetRevision"] = 1,
                    ["targetDigest"] = targetDigest
                };
                AtomicFileStore.Write(AtomicFileStore.Resolve(store.root, intentPath), AtomicFileStore.Utf8(body.ToString(Formatting.None)));
            }

            /// <summary>Strictly parses one rename intent. Any missing or malformed field makes the intent unusable.</summary>
            private RenameIntent? ReadIntent(string intentPath)
            {
                try
                {
                    string path = AtomicFileStore.Resolve(store.root, intentPath);
                    if (!System.IO.File.Exists(path)) return null;
                    if (OperationJournal.Parse(AtomicFileStore.ReadUtf8(System.IO.File.ReadAllBytes(path))) is not JObject body) return null;
                    if ((string?)body["format"] != IntentFormat || body["formatVersion"]?.Type != JTokenType.Integer ||
                        (int)body["formatVersion"]! != 1) return null;
                    string? provider = Text(body, "provider"), kind = Text(body, "kind"), ownerKind = Text(body, "ownerKind"),
                        owner = Text(body, "owner"), source = Text(body, "source"), target = Text(body, "target");
                    string? sourceDigest = DigestText(body, "sourceDigest"), targetDigest = DigestText(body, "targetDigest"),
                        targetWriteId = WriteIdText(body, "targetWriteId");
                    if (provider == null || kind == null || ownerKind == null || owner == null || source == null ||
                        target == null || sourceDigest == null || targetDigest == null || targetWriteId == null) return null;
                    if (body["sourceRevision"]?.Type != JTokenType.Integer || body["targetRevision"]?.Type != JTokenType.Integer) return null;
                    long sourceRevision = (long)body["sourceRevision"]!, targetRevision = (long)body["targetRevision"]!;
                    if (sourceRevision < 0 || targetRevision != 1) return null;
                    return new RenameIntent
                    {
                        Provider = provider, Kind = kind, OwnerKind = ownerKind, Owner = owner, Source = source, Target = target,
                        SourceRevision = sourceRevision, SourceDigest = sourceDigest,
                        TargetRevision = targetRevision, TargetWriteId = targetWriteId, TargetDigest = targetDigest
                    };
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || IsDecodeError(ex))
                { return null; }
            }

            private static string? Text(JObject body, string key)
            {
                JToken? token = body[key];
                if (token == null || token.Type != JTokenType.String) return null;
                string? text = (string?)token;
                return string.IsNullOrWhiteSpace(text) ? null : text;
            }

            private static string? DigestText(JObject body, string key)
            {
                string? text = Text(body, key);
                return text != null && ValidDigest(text) ? text.ToLowerInvariant() : null;
            }

            private static string? WriteIdText(JObject body, string key)
            {
                string? text = Text(body, key);
                return text != null && SystemFileCodec.ValidWriteId(text) ? text : null;
            }

            private void RemoveIntent(string intentPath)
            {
                try { System.IO.File.Delete(AtomicFileStore.Resolve(store.root, intentPath)); }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            }

            private static bool ValidDigest(string? value) => value != null && value.Length == 64 && value.All(Uri.IsHexDigit);

            /// <summary>Takes the same writer lease the file sessions use, so the caller can re-read stable bytes.</summary>
            private Result<FileStream> AcquireLease(string relative)
            {
                try
                {
                    return Result<FileStream>.Success(new FileStream(AtomicFileStore.Resolve(store.root, relative + ".lock"),
                        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
                }
                catch (IOException ex) when (IsSharingConflict(ex))
                { return Result<FileStream>.Failure(CoreErrorCode.Conflict, "文档正在被其它程序使用。"); }
            }

            private static bool IsSharingConflict(IOException ex) => (ex.HResult & 0xffff) == 32 || (ex.HResult & 0xffff) == 33 ||
                ex.Message.IndexOf("sharing violation", StringComparison.OrdinalIgnoreCase) >= 0;

            private Result<byte[]> ReadDocumentBytes(string relative)
            {
                try { return Result<byte[]>.Success(System.IO.File.ReadAllBytes(AtomicFileStore.Resolve(store.root, relative))); }
                catch (FileNotFoundException) { return Result<byte[]>.Failure(CoreErrorCode.SourceUnavailable, "文档不存在。"); }
                catch (DirectoryNotFoundException) { return Result<byte[]>.Failure(CoreErrorCode.SourceUnavailable, "文档不存在。"); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                { return Result<byte[]>.Failure(CoreErrorCode.SourceUnavailable, "文档暂时不可读。"); }
            }

            /// <summary>Shared guards for duplicate and rename. The document argument is the requested target name.</summary>
            private Result<Unit> CheckManagedWrite(ScopeRef scope, SystemFileId source, string document, out SystemFileCodec? codec)
            {
                codec = null;
                var write = access.CheckWrite(scope);
                if (!write.IsSuccess) return write;
                if (!ValidSource(source)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "文档身份无效。");
                if (!ValidId(document)) return Result<Unit>.Failure(CoreErrorCode.InvalidInput, "目标名称无效。");
                var owner = CheckOwnerWrite(source.Owner);
                if (!owner.IsSuccess) return owner;
                if (!store.codecs.TryGetValue((access.Provider.Value, source.Kind), out var found))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable, "没有登记的文档类型：" + source.Kind);
                codec = found;
                return Result<Unit>.Success(Unit.Value);
            }

            private Result<Unit> CheckOwnerWrite(OwnerRef owner)
            {
                if (!access.HasLocalPlayer) return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "需要本机玩家档案。");
                if (!access.CanWrite(owner, owner.Kind == OwnerKind.Team))
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "没有权限修改此所有者的文档。");
                return Result<Unit>.Success(Unit.Value);
            }

            private static bool ValidSource(SystemFileId source) =>
                ValidId(source.Kind) && ValidId(source.Document) && ValidId(source.Owner.Id);

            private static CoreError Stale(string document, long current) =>
                new CoreError(CoreErrorCode.StaleRevision, "预设修订已变化。", "revision", current, new[] { document });

            private static CoreError StaleContent(string document, long current) =>
                new CoreError(CoreErrorCode.StaleRevision, "预设内容已变化。", "digest", current, new[] { document });

            /// <summary>Writes a new document through the existing staged writer. The caller closes the session.</summary>
            private Result<Unit> SaveNewDocument(ScopeRef scope, ISystemFileSession session, string json, string kind)
            {
                var operations = store.operations.Bind(access);
                var start = operations.BeginOperation(new OperationRequest(scope, Guid.NewGuid().ToString("N"), access.LocalPlayer, kind));
                if (!start.IsSuccess) return Result<Unit>.Failure(start.Error);
                if (start.Value.Transaction == null) return Result<Unit>.Failure(CoreErrorCode.Conflict, "目标文档已经存在。");
                var transaction = start.Value.Transaction!;
                var staged = SaveSystemFile(transaction, session, new Revision(0), json);
                if (!staged.IsSuccess) { operations.Cancel(transaction, CancelReason.Requested); return Result<Unit>.Failure(staged.Error); }
                var committed = operations.Commit(transaction);
                if (!committed.IsSuccess) return Result<Unit>.Failure(committed.Error);
                if (committed.Value.Status != OperationStatus.Committed)
                    return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation, "预设操作尚未提交：" + committed.Value.Reason);
                return Result<Unit>.Success(Unit.Value);
            }

            /// <summary>Change only the declared document name. Other modules retain their data.</summary>
            private static string RewriteIdentity(SystemFileCodec codec, string json, string document)
            {
                var payload = OperationJournal.Parse(json) as JObject ?? throw new InvalidDataException("预设内容必须是 JSON 对象。");
                if (codec.Schema.DocumentField is string identity) payload[identity] = document;
                return codec.Validate(payload.ToString(Formatting.None), document).ToString(Formatting.None);
            }

            /// <summary>Unlinks one sealed document. A failure leaves the file in place so a retry can finish.</summary>
            private Result<Unit> RemoveDocument(string relative, string retryMessage)
            {
                string path = AtomicFileStore.Resolve(store.root, relative);
                try
                {
                    System.IO.File.Delete(path);
                    return Result<Unit>.Success(Unit.Value);
                }
                catch (FileNotFoundException) { return Result<Unit>.Success(Unit.Value); }
                catch (DirectoryNotFoundException) { return Result<Unit>.Success(Unit.Value); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                { return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation, retryMessage); }
            }

            /// <summary>Reads one file of the owner directory or returns null when it is not a document of this provider.</summary>
            private SystemFileEntry? InspectOwnerFile(SystemFileCodec codec, string kind, OwnerRef owner, string directoryRelative, string path)
            {
                string name = Path.GetFileName(path);
                if (name.Length <= ".json".Length || !name.EndsWith(".json", StringComparison.Ordinal)) return null;
                string relative = directoryRelative + "/" + name;
                string? document = null;
                long revision = 0;
                try
                {
                    byte[] bytes = System.IO.File.ReadAllBytes(path);
                    string digest = AtomicFileStore.Digest(bytes);
                    if (OperationJournal.Parse(AtomicFileStore.ReadUtf8(bytes)) is not JObject body) return null;
                    if ((string?)body["format"] != "Aura.SystemFile" || body["formatVersion"]?.Type != JTokenType.Integer || (int)body["formatVersion"]! != 1) return null;
                    if ((string?)body["provider"] != access.Provider.Value || (string?)body["kind"] != kind) return null;
                    if ((string?)body["ownerKind"] != owner.Kind.ToString() || (string?)body["owner"] != owner.Id) return null;
                    document = (string?)body["document"];
                    if (!ValidId(document)) return null;
                    if (body["revision"]?.Type == JTokenType.Integer && (long)body["revision"]! > 0) revision = (long)body["revision"]!;
                    var file = new SystemFileId(kind, document!, owner);
                    if (!string.Equals(Relative(access.Provider.Value, file), relative, StringComparison.Ordinal)) return null;
                    if (store.operations.FilePending(relative))
                        return new SystemFileEntry(document!, new Revision(revision), digest, false, "文档属于未完成的持久操作。");
                    try
                    {
                        var decoded = codec.Read(bytes, file, access.Provider.Value);
                        return new SystemFileEntry(document!, new Revision(decoded.Revision), digest, true);
                    }
                    catch (FileRuleException ex)
                    { return new SystemFileEntry(document!, new Revision(revision), digest, false, ex.Error.Message); }
                    catch (Exception ex) when (IsDecodeError(ex))
                    { return new SystemFileEntry(document!, new Revision(revision), digest, false, ex.GetBaseException().Message); }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || IsDecodeError(ex))
                {
                    // A file that cannot even be identified is ignored: the directory may hold temporary or
                    // foreign content and listing must never fabricate a document identity.
                    return null;
                }
            }

            private static bool IsDecodeError(Exception ex) => ex is InvalidDataException || ex is JsonException ||
                ex is FormatException || ex is OverflowException || ex is InvalidCastException || ex is ArgumentException;
        }
    }
}
