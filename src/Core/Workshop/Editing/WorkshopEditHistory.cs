using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api : IWorkshopEditHistoryApi
    {
        private Result<WorkDraft> ActualDraft(WorkKind kind,string local)
        {
            var saved = owner.OpenDraft(access,kind,local,false);
            return !saved.IsSuccess && WorkshopFiles.Missing(saved.Error) ? owner.OpenDraft(access,kind,local,true) : saved;
        }

        private string RecentKey(WorkKind kind) => AtomicFileStore.Key(access.Provider.Value + "/" + kind);
        private static CoreError Changed(Revision current) => new(CoreErrorCode.StaleRevision,
            "此编辑工作区已有新操作，请重新打开本人上次工作区。","editor.revision",current.Value,null);

        public Result<WorkEditSession> OpenEditor(WorkDraft original) => Run(true, () => Start(original));

        private Result<WorkEditSession> Start(WorkDraft request,JObject? incoming=null)
        {
            var guard = owner.CheckDraft(access,request); if (!guard.IsSuccess) return Result<WorkEditSession>.Failure(guard.Error);
            var actual = ActualDraft(request.Kind,request.LocalId); if (!actual.IsSuccess) return Result<WorkEditSession>.Failure(actual.Error);
            var draft = actual.Value;
            if (!request.Revision.Equals(draft.Revision)) return Result<WorkEditSession>.Failure(Stale(draft.Revision));
            var opened = owner.files.Open(WorkshopFiles.Editor,draft.Resource.LocalId,true,new JObject());
            if (!opened.IsSuccess) return Result<WorkEditSession>.Failure(opened.Error);
            using var doc = opened.Value;
            var recent = owner.files.Open(WorkshopFiles.Recent,RecentKey(draft.Kind),true,new JObject());
            if (!recent.IsSuccess) return Result<WorkEditSession>.Failure(recent.Error);
            using var pointer = recent.Value;
            bool existing = (bool?)doc.Data["active"] == true;
            bool redirect = (string?)pointer.Data["resource"] != draft.Resource.ToString();
            pointer.Data["local"] = draft.LocalId; pointer.Data["resource"] = draft.Resource.ToString();
            WorkEditorLedger ledger;
            if (existing)
            {
                ledger = new WorkEditorLedger(draft.Kind,doc.Data);
                ledger.Check(draft);
                var recovered = ledger.State(draft,doc.Revision);
                if (redirect)
                {
                    var linked = owner.files.Commit("OpenRecent",pointer);
                    if (!linked.IsSuccess) return Result<WorkEditSession>.Failure(linked.Error);
                }
                return Result<WorkEditSession>.Success(recovered);
            }
            if (doc.Revision.Value > 0 && (bool?)doc.Data["active"] != false)
                return Result<WorkEditSession>.Failure(CoreErrorCode.InvalidInput,"原工作区的版本或状态损坏，已保留原件。");
            doc.Data.RemoveAll(); doc.Data.Merge(WorkEditorLedger.Empty(draft));
            if(incoming!=null)doc.Data["incoming"]=incoming;
            ledger = new WorkEditorLedger(draft.Kind,doc.Data);
            // An unsaved work has no authoritative library entry yet. Freeze the supplied
            // title and blueprint only on the first open, after ownership and revision checks.
            var initial = draft.Revision.Value == 0 ? request.Content : draft.Content;
            ledger.Current = ledger.Add(initial);
            ledger.Baseline = ledger.Current;
            doc.Data["view"] = WorkEditorLedger.ViewData(new WorkEditorView { Page = initial.Blueprint == null ? "Card" : "Graph" });
            ledger.Compact();
            var stored = redirect ? owner.files.Commit("BeginEditor",doc,pointer) : owner.files.Commit("BeginEditor",doc);
            return stored.IsSuccess ? Result<WorkEditSession>.Success(ledger.State(draft,new Revision(doc.Revision.Value + 1))) :
                Result<WorkEditSession>.Failure(stored.Error);
        }

        public Result<WorkEditSession?> ResumeLastEditor(WorkKind kind) => Run(false, () =>
        {
            if (!access.HasLocalPlayer || !Enum.IsDefined(typeof(WorkKind),kind))
                return Result<WorkEditSession?>.Failure(CoreErrorCode.InvalidInput,"需要当前本机作者与有效作品类别。");
            var recent = owner.files.Open(WorkshopFiles.Recent,RecentKey(kind));
            if (!recent.IsSuccess) return WorkshopFiles.Missing(recent.Error) ? Result<WorkEditSession?>.Success(null) : Result<WorkEditSession?>.Failure(recent.Error);
            using var pointer = recent.Value;
            string? local = (string?)pointer.Data["local"];
            if (string.IsNullOrEmpty(local)) return Result<WorkEditSession?>.Success(null);
            var actual = ActualDraft(kind,local!); if (!actual.IsSuccess) return Result<WorkEditSession?>.Failure(actual.Error);
            var draft = actual.Value;
            if ((string?)pointer.Data["resource"] != draft.Resource.ToString())
                return Result<WorkEditSession?>.Failure(CoreErrorCode.NotAuthorized,"上次工作区与当前本机作品不匹配。");
            var opened = owner.files.Open(WorkshopFiles.Editor,draft.Resource.LocalId);
            if (!opened.IsSuccess) return Result<WorkEditSession?>.Failure(opened.Error);
            using var doc = opened.Value;
            if ((bool?)doc.Data["active"] == false) return Result<WorkEditSession?>.Success(null);
            var ledger = new WorkEditorLedger(kind,doc.Data); ledger.Check(draft);
            return Result<WorkEditSession?>.Success(ledger.State(draft,doc.Revision));
        });

        public Result<WorkEditSession> ConvertEditorChains(WorkEditSession original,
            IReadOnlyDictionary<string,(double X,double Y)> positions) => Run(true, () =>
        {
            if (original?.Draft.Kind != WorkKind.Card || positions == null)
                return Result<WorkEditSession>.Failure(CoreErrorCode.InvalidInput,"请选择简单卡牌作品。");
            return Change(original,original.View,ledger =>
            {
                // Normalization is not an author action. An undo that reached a simple chain
                // must still be able to redo the edit that followed it.
                var content = ledger.Get(ledger.Current);
                if (content.Blueprint != null) return false;
                var graph = owner.ConvertChains(content);
                if (graph.Nodes.Count != positions.Count) throw new InvalidDataException("原卡牌流程已变更，请重新打开作品。");
                foreach (var node in graph.Nodes)
                {
                    if (!positions.TryGetValue(node.Id,out var point) || !double.IsFinite(point.X) || !double.IsFinite(point.Y) ||
                        Math.Abs(point.X)>1_000_000 || Math.Abs(point.Y)>1_000_000)
                        throw new InvalidDataException("蓝图节点位置无效，请重新整理。");
                    node.X=point.X; node.Y=point.Y;
                }
                if (ledger.SavedRevision==0 && graph.Nodes.Count==1 && graph.Nodes[0].TypeId=="entry.Use") graph.Targeted=true;
                content.Blueprint=graph;
                content.Nodes.Clear(); content.Edges.Clear();
                // The same effects now have ports. Keep the existing authored text until an actual effect changes.
                if (content.UseCustomDescription && content.ReviewedEffects.Length==0)
                {
                    var draft=original.Draft;
                    content.ReviewedEffects=ReadText(new WorkDraft(draft.Kind,draft.LocalId,draft.Resource,draft.Revision,content)).Effects;
                }
                ledger.Current=ledger.Add(content);
                return true;
            });
        });

        public Result<WorkEditSession> RecordEdit(WorkEditSession original,WorkContent current,WorkEditorView view) =>
            Run(true, () => Change(original,view,ledger =>
            {
                string before = ledger.Current, next = ledger.Add(current);
                if (before == next) return false;
                ledger.Push(ledger.Undo,before); ledger.Redo.Clear(); ledger.Current = next; return true;
            }));

        public Result<WorkEditSession> MoveHistory(WorkEditSession original,bool redo,WorkEditorView view) =>
            Run(true, () => Change(original,view,ledger =>
            {
                var from = redo ? ledger.Redo : ledger.Undo; var to = redo ? ledger.Undo : ledger.Redo;
                if (from.Count == 0) return false;
                string next = (string)from[from.Count - 1]!;
                ledger.Get(next); // Reject a damaged checkpoint before replacing the current state.
                ledger.Push(to,ledger.Current); from.RemoveAt(from.Count - 1); ledger.Current = next; return true;
            }));

        private Result<WorkshopFiles.Document> AcquireEditor(WorkEditSession state)
        {
            if (state == null) return Result<WorkshopFiles.Document>.Failure(CoreErrorCode.InvalidInput,"缺少当前编辑工作区。");
            var guard = owner.CheckDraft(access,state.Draft);
            if (!guard.IsSuccess) return Result<WorkshopFiles.Document>.Failure(guard.Error);
            var opened = owner.files.Open(WorkshopFiles.Editor,state.Draft.Resource.LocalId,true);
            if (!opened.IsSuccess) return opened;
            var doc = opened.Value;
            if (doc.Revision.Equals(state.Revision) && (bool?)doc.Data["active"] == true && WorkEditorLedger.Stamp(doc.Data) == state.Stamp) return opened;
            doc.Dispose(); return Result<WorkshopFiles.Document>.Failure(Changed(doc.Revision));
        }

        private Result<WorkEditSession> Change(WorkEditSession state,WorkEditorView view,Func<WorkEditorLedger,bool> mutate)
        {
            var opened = AcquireEditor(state); if (!opened.IsSuccess) return Result<WorkEditSession>.Failure(opened.Error);
            using var doc = opened.Value; var ledger = new WorkEditorLedger(state.Draft.Kind,doc.Data);
            ledger.Check(state.Draft);
            var savedDraft = ActualDraft(state.Draft.Kind,state.Draft.LocalId);
            if (!savedDraft.IsSuccess) return Result<WorkEditSession>.Failure(savedDraft.Error);
            var snapshot = WorkEditorLedger.ViewData(view);
            bool changed = mutate(ledger);
            if (!changed && JToken.DeepEquals(doc.Data["view"],snapshot))
                return Result<WorkEditSession>.Success(ledger.State(savedDraft.Value,doc.Revision));
            doc.Data["view"] = snapshot; ledger.Compact();
            var stored = owner.files.Commit("EditWorkspace",doc);
            return stored.IsSuccess ? Result<WorkEditSession>.Success(ledger.State(savedDraft.Value,new Revision(doc.Revision.Value + 1))) :
                Result<WorkEditSession>.Failure(stored.Error);
        }

        public Result<WorkEditSession> SaveEditor(WorkEditSession state,WorkEditorView view) => Run(true, () =>
        {
            var opened = AcquireEditor(state); if (!opened.IsSuccess) return Result<WorkEditSession>.Failure(opened.Error);
            using var doc = opened.Value; var ledger = new WorkEditorLedger(state.Draft.Kind,doc.Data);
            ledger.Check(state.Draft);
            // Save exactly the checkpoint that was accepted. Local UI objects may already have changed.
            var current = ledger.State(state.Draft,doc.Revision);
            doc.Data["view"] = WorkEditorLedger.ViewData(view);
            var saved = owner.SaveDraft(access,current.Draft,doc);
            return saved.IsSuccess ? Result<WorkEditSession>.Success(ledger.State(saved.Value,new Revision(doc.Revision.Value + 1))) :
                Result<WorkEditSession>.Failure(saved.Error);
        });

        public Result<Unit> DiscardEditor(WorkEditSession state) => Run(true, () =>
        {
            var opened = AcquireEditor(state); if (!opened.IsSuccess) return Result<Unit>.Failure(opened.Error);
            using var doc = opened.Value;
            var recent = owner.files.Open(WorkshopFiles.Recent,RecentKey(state.Draft.Kind),true,new JObject());
            if (!recent.IsSuccess) return Result<Unit>.Failure(recent.Error);
            using var pointer = recent.Value;
            doc.Data.RemoveAll(); doc.Data["active"] = false;
            if ((string?)pointer.Data["resource"] != state.Draft.Resource.ToString()) return owner.files.Commit("DiscardEditor",doc);
            pointer.Data.RemoveAll();
            return owner.files.Commit("DiscardEditor",doc,pointer);
        });
    }
}
