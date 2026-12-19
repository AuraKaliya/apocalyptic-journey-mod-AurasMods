#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Core.Content.Catalog;
using Aura.Core.Content.Resources;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop
{
    internal sealed partial class WorkshopService
    {
        private Result<IReadOnlyList<DraftSummary>> ListDrafts(SessionAccess access, WorkKind kind)
        {
            if (!access.HasLocalPlayer || !Enum.IsDefined(typeof(WorkKind), kind))
                return Result<IReadOnlyList<DraftSummary>>.Failure(CoreErrorCode.InvalidInput, "请选定本机作者及作品种类。");
            var opened = files.Open(WorkshopFiles.Index, "library");
            if (!opened.IsSuccess) return WorkshopFiles.Missing(opened.Error) ?
                Result<IReadOnlyList<DraftSummary>>.Success(Array.Empty<DraftSummary>()) : Result<IReadOnlyList<DraftSummary>>.Failure(opened.Error);
            using var index = opened.Value;
            var list = Entries(index, "drafts").Properties().Select(p => p.Value)
                .Where(row => (string?)row["provider"] == access.Provider.Value && (string?)row["kind"] == kind.ToString())
                .Select(row=>new DraftSummary(WorkFormat.RequiredText(row,"local"),(string?)row["name"]??"",
                    (string?)row["title"]??"",(bool?)row["favorite"]==true,(long?)row["created"]??0,(long?)row["saved"]??0,(long?)row["revision"]??0))
                .OrderBy(x=>x.Name,StringComparer.Ordinal).ThenBy(x=>x.LocalId,StringComparer.Ordinal).ToArray();
            return Result<IReadOnlyList<DraftSummary>>.Success(list);
        }

        private Result<WorkDraft> OpenDraft(SessionAccess access, WorkKind kind, string localId, bool create)
        {
            if (!access.HasLocalPlayer || !CatalogRules.Identifier(localId) || !Enum.IsDefined(typeof(WorkKind), kind))
                return Result<WorkDraft>.Failure(CoreErrorCode.InvalidInput, "作品需要已加载的玩家档案、稳定 ID 和有效种类。");
            var id = WorkFormat.Id(access.Provider, access.LocalPlayer, kind, localId);
            var opened = files.Open(WorkshopFiles.Draft, id.LocalId);
            if (!opened.IsSuccess)
            {
                if (!create || !WorkshopFiles.Missing(opened.Error)) return Result<WorkDraft>.Failure(opened.Error);
                var content = new WorkContent { Name = localId };
                if (kind == WorkKind.Card) content.Nodes.Add(new WorkNode { Kind = WorkNodeKind.Start, Id = "start" });
                else content.Art = new PixelArt { Width = 24, Height = 24, Frames = new List<PixelFrame> { new PixelFrame { Rgba = new byte[24 * 24 * 4] } } };
                return Result<WorkDraft>.Success(new WorkDraft(kind, localId, id, new Revision(0), content));
            }
            using var document = opened.Value;
            if (create) return Result<WorkDraft>.Failure(CoreErrorCode.Conflict, "同一作品已存在，请打开原草稿。");
            return ReadDraft(document, id, kind, localId);
        }

        private static Result<WorkDraft> ReadDraft(WorkshopFiles.Document document, ResourceId id, WorkKind kind, string localId)
        {
            if ((bool?)document.Data["deleted"] == true)
                return Result<WorkDraft>.Failure(CoreErrorCode.SourceUnavailable,"此作品已从作品库移除。");
            if ((string?)document.Data["id"] != id.ToString() || (string?)document.Data["kind"] != kind.ToString() || (string?)document.Data["local"] != localId)
                return Result<WorkDraft>.Failure(CoreErrorCode.Conflict, "草稿文件与请求身份不同。");
            var content = WorkFormat.ReadContent(document.Data["content"] as JObject ?? throw new InvalidDataException("设计稿缺少作品内容。"), kind);
            return Result<WorkDraft>.Success(new WorkDraft(kind, localId, id, document.Revision, content, document.Data["import"] is JObject));
        }

        private Result<WorkDraft> SaveDraft(SessionAccess access, WorkDraft draft, WorkshopFiles.Document? editor = null, JObject? import = null)
        {
            var guard = CheckDraft(access, draft);
            if (!guard.IsSuccess) return Result<WorkDraft>.Failure(guard.Error);
            JObject content = WorkFormat.WriteContent(draft.Content);
            WorkFormat.Encode(content);
            var parsed = WorkFormat.ReadContent(content, draft.Kind);
            var opened = files.Open(WorkshopFiles.Draft, draft.Resource.LocalId, true, draft.Revision.Value == 0 ? new JObject() : null);
            if (!opened.IsSuccess) return Result<WorkDraft>.Failure(opened.Error);
            using var document = opened.Value;
            if (!document.Revision.Equals(draft.Revision)) return Result<WorkDraft>.Failure(Stale(document.Revision));

            if (draft.Revision.Value > 0)
            {
                var prior = ReadDraft(document, draft.Resource, draft.Kind, draft.LocalId);
                if (!prior.IsSuccess) return prior;

                if (editor != null && !new WorkEditorLedger(draft.Kind,editor.Data).MatchesSaved(prior.Value))
                    return Result<WorkDraft>.Failure(new CoreError(CoreErrorCode.Conflict,"正式草稿已换为另一份保存内容，已保留原工作区与当前正式稿。","editor.baseline",document.Revision.Value,null));
                if (JToken.DeepEquals(document.Data["content"], content))
                {
                    if (editor == null) return prior;
                    MarkEditorSaved(draft.Revision.Value);
                    var savedEditor = files.Commit("SaveEditor", editor);
                    return savedEditor.IsSuccess ? prior : Result<WorkDraft>.Failure(savedEditor.Error);
                }
            }
            document.Data["id"] = draft.Resource.ToString(); document.Data["kind"] = draft.Kind.ToString();
            document.Data["local"] = draft.LocalId; document.Data["content"] = content;
            void MarkEditorSaved(long revision)
            {
                if (editor == null) return;
                editor.Data["savedRevision"] = revision;
                editor.Data["baseline"] = editor.Data["current"]!.DeepClone();
                new WorkEditorLedger(draft.Kind,editor.Data).Compact();
            }
            MarkEditorSaved(checked(draft.Revision.Value + 1));
            import ??= editor?.Data["incoming"] as JObject;
            if (import != null) document.Data["import"] = import;
            Result<Unit> stored;
            {
                var indexOpen = files.Open(WorkshopFiles.Index, "library", true, WorkshopFiles.EmptyIndex());
                if (!indexOpen.IsSuccess) return Result<WorkDraft>.Failure(indexOpen.Error);
                using var index = indexOpen.Value;
                var rows=Entries(index,"drafts");
                var key=draft.Resource.ToString();
                var old=rows[key];
                var now=DateTime.UtcNow.Ticks;
                rows[key] = new JObject
                { ["provider"] = access.Provider.Value, ["kind"] = draft.Kind.ToString(), ["local"] = draft.LocalId, ["name"] = parsed.Name,
                  ["title"]=parsed.WorkTitle, ["revision"]=draft.Revision.Value+1, ["saved"]=now, ["created"]=(long?)old?["created"]??now,
                  ["favorite"]=(bool?)old?["favorite"]==true, ["import"]=document.Data["import"]?.DeepClone() };
                stored = editor == null ? files.Commit(draft.Revision.Value>0?"SaveDraft":"CreateDraft", document, index) :
                    files.Commit(draft.Revision.Value>0?"SaveEditor":"CreateEditorDraft", document, index, editor);
            }
            return stored.IsSuccess ? Result<WorkDraft>.Success(new WorkDraft(draft.Kind, draft.LocalId, draft.Resource,
                new Revision(checked(draft.Revision.Value + 1)), parsed, document.Data["import"] is JObject)) : Result<WorkDraft>.Failure(stored.Error);
        }

        private static CoreError Stale(Revision actual) => new CoreError(CoreErrorCode.StaleRevision, "草稿已有新修订，请重新打开。",
            "revision", actual.Value, null);
        private static JObject Entries(WorkshopFiles.Document library, string key) => library.Data[key] as JObject ??
            throw new InvalidDataException("作品索引缺少 " + key);
        private static PublishedResource IndexedRelease(JToken row) => row is JObject && row["release"] is JObject release ?
            ResourceCatalog.Decode(release.ToString(Formatting.None)) : throw new InvalidDataException("作者索引缺少发布清单。");

        private Result<WorkRelease> Publish(SessionAccess access, WorkDraft draft, Version version,CardPublication? policy=null)
        {
            var guard = CheckDraft(access, draft);
            if (!guard.IsSuccess) return Result<WorkRelease>.Failure(guard.Error);
            if (version == null || version.Build < 0) return Result<WorkRelease>.Failure(CoreErrorCode.InvalidInput, "请指定完整的发布版本。");
            var payload = new JArray(draft.Resource.ToString(), version.ToString(), draft.Revision.Value).ToString(Formatting.None);
            var begin = files.BeginPublication("work/publish/" + Guid.NewGuid().ToString("N"), payload);
            if (!begin.IsSuccess) return Result<WorkRelease>.Failure(begin.Error);
            var tx = begin.Value.Transaction!;
            Result<PublishedResourceRef> staged;
            try { staged = StagePublish(access, storage, tx, draft, version,policy); }
            catch { files.CancelPublication(tx); throw; }
            if (!staged.IsSuccess) { files.CancelPublication(tx); return Result<WorkRelease>.Failure(staged.Error); }
            var committed = files.CommitPublication(tx);
            if (!committed.IsSuccess) return Result<WorkRelease>.Failure(committed.Error);
            if (committed.Value.Status != OperationStatus.Committed)
                return Result<WorkRelease>.Failure(CoreErrorCode.NeedsReconciliation, committed.Value.Reason);
            if (localFailures.TryGetValue(staged.Value, out var issue) || !resources.ResolveResource(staged.Value, storage.Runtime).IsSuccess)
            {
                RecoverProfile();
                if (localFailures.TryGetValue(staged.Value, out issue)) return Result<WorkRelease>.Failure(issue);
            }
            var published = Read(staged.Value);
            return published.IsSuccess ? Result<WorkRelease>.Success(published.Value.Release) : Result<WorkRelease>.Failure(published.Error);
        }

        private Result<PublishedResourceRef> StagePublish(SessionAccess editor, SessionAccess caller, IStagingContext write, WorkDraft draft, Version version,CardPublication? policy=null)
        {
            var guard = CheckDraft(editor, draft);
            if (!guard.IsSuccess) return Result<PublishedResourceRef>.Failure(guard.Error);
            var provider = catalog.ProductVersion(editor.Provider.Value);
            if (version == null || version.Build < 0 || provider == null || draft.Revision.Value == 0)
                return Result<PublishedResourceRef>.Failure(CoreErrorCode.InvalidInput, "先保存草稿，再指定完整的新版本。");
            PublishedResource? retained = null;
            long originalRoom = catalog.ResourceStore.RoomEpoch;
            return files.StagePublication(caller, write, (token, held) => PreparePublication(token, held, draft, version, provider, item => retained = item, policy??new CardPublication()), () =>
            {
                if (retained == null) return Result<Unit>.Success(Unit.Value);
                if (catalog.ResourceStore.RoomEpoch != originalRoom) return Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "暂存作品后，资源核对所属房间已更换。");
                foreach (var dependency in retained.Descriptor.Dependencies)
                {
                    var old = catalog.ResourceStore.Dependency(dependency);
                    if (!old.IsSuccess) return Result<Unit>.Failure(old.Error);
                }
                return catalog.ResourceStore.CheckSlot(retained);
            }, () =>
            {
                RecoverProfile();
                Diag.For(log, "work.published")?.Write(
                    ("provider", editor.Provider), ("work", draft.Resource), ("version", version),
                    ("draftRevision", draft.Revision), ("operation", write.Operation));
            });
        }

        private Result<PublishedResourceRef> PreparePublication(IStagingContext write, List<WorkshopFiles.Document> held,
            WorkDraft requested, Version version, Version provider, Action<PublishedResource> pin,CardPublication policy)
        {
            var opened = files.Open(WorkshopFiles.Draft, requested.Resource.LocalId, true, staging: write);
            if (!opened.IsSuccess) return Result<PublishedResourceRef>.Failure(opened.Error);
            var document = opened.Value; held.Add(document);
            if (!document.Revision.Equals(requested.Revision)) return Result<PublishedResourceRef>.Failure(Stale(document.Revision));
            var read = ReadDraft(document, requested.Resource, requested.Kind, requested.LocalId);
            if (!read.IsSuccess) return Result<PublishedResourceRef>.Failure(read.Error);
            if (!JToken.DeepEquals(WorkFormat.WriteContent(requested.Content, true), WorkFormat.WriteContent(read.Value.Content, true)))
                return Result<PublishedResourceRef>.Failure(CoreErrorCode.StaleRevision, "编辑内容尚未保存，请保存后发布。");

            // Original bytes and the author's source declaration share one recoverable transaction.
            var indexOpen = files.Open(WorkshopFiles.Index, "library", true, staging: write);
            if (!indexOpen.IsSuccess) return Result<PublishedResourceRef>.Failure(indexOpen.Error);
            var index = indexOpen.Value; held.Add(index);
            string key = requested.Resource + "@" + version;
            var releases = Entries(index, "releases");
            var prior = releases[key] as JObject;
            var settings=WorkPublication.WritePolicy(policy);
            if (prior != null && (long?)prior["draftRevision"] == document.Revision.Value &&
                JToken.DeepEquals(WorkPublication.WritePolicy(WorkPublication.ReadPolicy(prior)),settings))
                return Result<PublishedResourceRef>.Success(IndexedRelease(prior).Identity);
            if(read.Value.Kind==WorkKind.Card&&new Api(this,storage).ReadText(read.Value).NeedsReview(read.Value.Content))
                return Result<PublishedResourceRef>.Failure(CoreErrorCode.Conflict,"请先核对手写说明与蓝图效果。");
            var sharing=Sharing(read.Value,false);
            if(!sharing.IsSuccess)return Result<PublishedResourceRef>.Failure(sharing.Error);
            var prepared = WorkPublication.Prepare(read.Value, version, provider, Lookup, catalog.ResourceStore.Dependency, StatusSource, StatusName,policy);
            if (!prepared.IsSuccess) return Result<PublishedResourceRef>.Failure(prepared.Error);
            var item = prepared.Value.Item;
            if (prior != null)
            {
                var first = IndexedRelease(prior);
                return first.Identity.Equals(item.Identity) ? Result<PublishedResourceRef>.Success(first.Identity) :
                    Result<PublishedResourceRef>.Failure(CoreErrorCode.Conflict, "该版本已有不同的原件 " + first.Identity);
            }
            if (releases.Properties().Select(p => IndexedRelease(p.Value))
                .Any(p => p.Identity.Id.Equals(requested.Resource) && p.Identity.Version.CompareTo(version) >= 0))
                return Result<PublishedResourceRef>.Failure(CoreErrorCode.StaleRevision, "新发布版本必须高于该作品已有版本。");
            var icon = ValidateGameIcon(prepared.Value);
            if (!icon.IsSuccess) return Result<PublishedResourceRef>.Failure(icon.Error);
            var slot = catalog.ResourceStore.CheckSlot(item);
            if (!slot.IsSuccess) return Result<PublishedResourceRef>.Failure(slot.Error);
            pin(item);
            string originalId = AtomicFileStore.Key(key);
            var originalOpen = files.Open(WorkshopFiles.Original, originalId, true, new JObject(), write);
            if (!originalOpen.IsSuccess) return Result<PublishedResourceRef>.Failure(originalOpen.Error);
            var original = originalOpen.Value; held.Add(original);
            if (original.Revision.Value != 0) return Result<PublishedResourceRef>.Failure(CoreErrorCode.NeedsReconciliation, "原件已存在，作者索引缺失 " + key);
            original.Data["payload"] = Convert.ToBase64String(prepared.Value.Bytes);
            foreach(var row in releases.Properties().Where(p=>p.Name.StartsWith(requested.Resource+"@",StringComparison.Ordinal)))
                row.Value["stopped"]=false;
            releases[key] = new JObject { ["local"]=requested.LocalId, ["name"]=string.IsNullOrWhiteSpace(read.Value.Content.WorkTitle)?read.Value.Content.Name:read.Value.Content.WorkTitle, ["policy"]=settings, ["utc"]=DateTime.UtcNow.Ticks, ["document"] = originalId, ["draftRevision"] = document.Revision.Value, ["release"] = ResourceCatalog.Encode(item) };
            var bytes = files.Stage(write, original);
            if (!bytes.IsSuccess) return Result<PublishedResourceRef>.Failure(bytes.Error);
            var source = files.Stage(write, index);
            return source.IsSuccess ? Result<PublishedResourceRef>.Success(item.Identity) : Result<PublishedResourceRef>.Failure(source.Error);
        }
    }
}
