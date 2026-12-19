#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Files;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop
{
    // The index holds author-owned names and exact release references. Each draft and historical
    // original is a separate document. A received resource never acquires an entry in this index.
    internal sealed class WorkshopFiles
    {
        internal const string Index = "Workshop.Library", Draft = "Workshop.Draft", Original = "Workshop.Original", Editor = "Workshop.Editor", Recent = "Workshop.Recent";
        internal const string Crafted = "Workshop.Crafted";
        internal const string PendingCrafts = "Workshop.PendingCrafts";
        internal const string Practices = "Workshop.Practices";
        internal const string Fragments = "Workshop.Fragments";
        private readonly SessionAccess storage;
        private readonly ISystemFileApi files;
        private readonly IOperationApi operations;
        private readonly OperationCoordinator coordinator;
        private readonly HashSet<SystemFileId> writers = new HashSet<SystemFileId>();
        private readonly Result<Unit> schemas;

        internal WorkshopFiles(SessionAccess storage, SystemFileStore store, OperationCoordinator coordinator)
        {
            this.storage = storage;
            this.coordinator = coordinator;
            files = store.Bind(storage);
            operations = coordinator.Bind(storage);
            schemas = Register();
        }

        private Result<Unit> Register()
        {
            foreach (string kind in new[] { Index, Draft, Original, Editor, Recent, Crafted, PendingCrafts, Fragments, Practices })
            {
                var result = files.RegisterSystemFile(new SystemFileSchema(kind, 1, new[] { new SystemFileField("data", FileValueKind.Object) }));
                if (!result.IsSuccess) return result;
            }
            return Result<Unit>.Success(Unit.Value);
        }

        internal sealed class Document : IDisposable
        {
            private readonly ISystemFileApi files;
            private readonly Action released;
            private bool closed;
            internal readonly ISystemFileSession Session;
            internal readonly Revision Revision;
            internal readonly JObject Data;
            internal readonly string OriginalHash;
            internal readonly bool InitiallyDirty;
            internal Document(ISystemFileApi files, ISystemFileSession session, Revision revision, JObject data, string originalHash, bool initiallyDirty, Action released)
            { this.files = files; Session = session; Revision = revision; Data = data; OriginalHash = originalHash; InitiallyDirty = initiallyDirty; this.released = released; }
            public void Dispose()
            {
                if (closed) return;
                closed = true; SystemFileStore.ReleaseManagedDocument(files, Session); released();
            }
        }

        internal static JObject EmptyIndex() => new JObject { ["drafts"] = new JObject(), ["releases"] = new JObject() };
        internal static bool Missing(CoreError error) => error.Code == CoreErrorCode.SourceUnavailable && error.FieldPath == "systemFile.missing";
        internal void Recover() => coordinator.RecoverAuthorized(storage);

        internal Result<Document> Open(string kind, string id, bool write = false, JObject? initial = null, IStagingContext? staging = null)
        {
            if (!schemas.IsSuccess) return Result<Document>.Failure(schemas.Error);
            var file = new SystemFileId(kind, id, storage.LocalPlayer);
            if (write && !writers.Add(file)) return Result<Document>.Failure(CoreErrorCode.Conflict, "作品正被另一笔编辑或发布占用。");
            void Release() { if (write) writers.Remove(file); }
            var opened = staging == null ? files.OpenSystemFile(file, !write) : SystemFileStore.OpenManagedDocument(files, staging, file, null);
            if (!opened.IsSuccess && Missing(opened.Error) && initial != null && write)
            {
                string seed = new JObject { ["data"] = initial }.ToString(Formatting.None);
                opened = staging == null ? files.CreateSystemFile(file, seed) : SystemFileStore.OpenManagedDocument(files, staging, file, seed);
            }
            if (!opened.IsSuccess) { Release(); return Result<Document>.Failure(opened.Error); }
            if (write && opened.Value.IsReadOnly)
            {
                SystemFileStore.ReleaseManagedDocument(files, opened.Value); Release();
                return Result<Document>.Failure(CoreErrorCode.Conflict, "作品正由另一个写入者编辑。");
            }
            var snap = files.ReadSystemFile(opened.Value);
            if (!snap.IsSuccess)
            {
                SystemFileStore.ReleaseManagedDocument(files, opened.Value); Release();
                return Result<Document>.Failure(snap.Error);
            }
            try
            {
                var data = OperationJournal.Parse(snap.Value.Json)["data"] as JObject;
                if (data == null) throw new System.IO.InvalidDataException("作品系统文件缺少 data 对象。");
                return Result<Document>.Success(new Document(files, opened.Value, snap.Value.Revision, data, AtomicFileStore.Key(snap.Value.Json), snap.Value.IsDirty, Release));
            }
            catch
            {
                SystemFileStore.ReleaseManagedDocument(files, opened.Value); Release();
                throw;
            }
        }

        internal Result<PublishedResourceRef> StagePublication(SessionAccess caller, IStagingContext write,
            Func<IStagingContext, List<Document>, Result<PublishedResourceRef>> prepare, Func<Result<Unit>> verify, Action committed)
        {
            var held = new List<Document>();
            var author = storage.LocalPlayer;
            return coordinator.StagePersonalFiles(caller, write, storage, token => prepare(token, held),
                () => storage.HasLocalPlayer && storage.LocalPlayer.Equals(author) ? verify() :
                    Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "发布前本机作者已更换。"),
                committed, () => { foreach (var doc in held) doc.Dispose(); });
        }
        internal Result<StepId> Stage(IStagingContext write, Document doc) => files.SaveSystemFile(write, doc.Session, doc.Revision,
            new JObject { ["data"] = doc.Data }.ToString(Formatting.None));

        internal Result<OperationStart> BeginPublication(string intent, string payload) => operations.BeginOperation(
            new OperationRequest(storage.Runtime, intent, storage.LocalPlayer, "Workshop.Publish", payload));
        internal Result<Receipt> CommitPublication(IWriteTransaction tx) => operations.Commit(tx);
        internal void CancelPublication(IWriteTransaction tx) => operations.Cancel(tx, CancelReason.PrerequisiteLost);

        internal Result<Unit> Commit(string purpose, params Document[] writes)
        {
            var values = writes.Select(d => new JObject { ["data"] = d.Data }.ToString(Formatting.None)).ToArray();
            var evidence = new JArray(writes.Select((d, i) => new JArray(d.Session.File.Document, d.Revision.Value, d.OriginalHash, AtomicFileStore.Key(values[i]))));
            string logical = "work/" + AtomicFileStore.Key(purpose + evidence);
            var actor = storage.LocalPlayer;
            var intent = logical;
            Result<OperationStart> start;
            while (true)
            {
                start = operations.BeginOperation(new OperationRequest(storage.Runtime, intent, actor, "Workshop." + purpose, evidence.ToString(Formatting.None)));
                if (!start.IsSuccess) return Result<Unit>.Failure(start.Error);
                if (start.Value.IsNew) break;
                var old = operations.GetOperationResult(start.Value.Operation);
                Result<Unit> Uncertain() => Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation, "作品操作与当前实值尚待核对 " + start.Value.Operation);
                if (!old.IsSuccess || !storage.HasLocalPlayer || !storage.LocalPlayer.Equals(actor)) return Uncertain();
                bool committedBefore = old.Value.Status == OperationStatus.Committed;
                if (!committedBefore && (old.Value.Status is not (OperationStatus.Rejected or OperationStatus.Cancelled) ||
                    old.Value.Steps.Any(step => step.Applied))) return Uncertain();
                for (int i = 0; i < writes.Length; i++)
                {
                    var doc = writes[i];
                    var current = files.ReadSystemFile(doc.Session);
                    if (!current.IsSuccess) return Uncertain();
                    if (committedBefore)
                    {
                        if (current.Value.IsDirty || current.Value.Revision.Value != doc.Revision.Value + 1 ||
                            !JToken.DeepEquals(OperationJournal.Parse(current.Value.Json),OperationJournal.Parse(values[i]))) return Uncertain();
                    }
                    else if (current.Value.Revision.Value != doc.Revision.Value || current.Value.IsDirty != doc.InitiallyDirty ||
                        AtomicFileStore.Key(current.Value.Json) != doc.OriginalHash) return Uncertain();
                }
                if (committedBefore) return Result<Unit>.Success(Unit.Value);
                // Derive the next attempt from the previous receipt. Concurrent retriers converge on the same attempt.
                intent = logical + "/" + AtomicFileStore.Key(start.Value.Operation.Value);
            }
            var tx = start.Value.Transaction!;
            for (int i = 0; i < writes.Length; i++)
            {
                var doc = writes[i];
                var staged = files.SaveSystemFile(tx, doc.Session, doc.Revision, values[i]);
                if (staged.IsSuccess) continue;
                operations.Cancel(tx, CancelReason.PrerequisiteLost);
                return Result<Unit>.Failure(staged.Error);
            }
            var committed = operations.Commit(tx);
            if (!committed.IsSuccess) return Result<Unit>.Failure(committed.Error);
            return committed.Value.Status == OperationStatus.Committed ? Result<Unit>.Success(Unit.Value) :
                Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation, committed.Value.Reason);
        }
    }
}
