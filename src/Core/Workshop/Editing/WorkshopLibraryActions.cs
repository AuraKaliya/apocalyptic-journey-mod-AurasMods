using System;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;

namespace Aura.Core.Workshop;

internal sealed partial class WorkshopService
{
    private sealed partial class Api:IWorkLibrary
    {
        public Result<WorkEditSession> DuplicateEditor(WorkEditSession current)=>Run(true,()=>
        {
            var opened=AcquireEditor(current);
            if(!opened.IsSuccess)return Result<WorkEditSession>.Failure(opened.Error);
            using var doc=opened.Value;
            var snapshot=new WorkEditorLedger(current.Draft.Kind,doc.Data).State(current.Draft,doc.Revision);
            var seed=owner.OpenDraft(access,snapshot.Draft.Kind,"w"+Guid.NewGuid().ToString("N"),true);
            if(!seed.IsSuccess)return Result<WorkEditSession>.Failure(seed.Error);
            var draft=seed.Value;
            var copy=snapshot.Draft.Content;
            const string suffix=" · 副本";
            string title=string.IsNullOrWhiteSpace(copy.WorkTitle)?copy.Name:copy.WorkTitle;
            copy.WorkTitle=title.Substring(0,Math.Min(title.Length,100-suffix.Length)).TrimEnd()+suffix;
            copy.Origin="派生自 · "+title;
            return Start(new WorkDraft(draft.Kind,draft.LocalId,draft.Resource,draft.Revision,copy));
        });

        public Result<Unit> DeleteSavedWork(WorkEditSession current)=>Run(true,()=>
        {
            var opened=AcquireEditor(current);
            if(!opened.IsSuccess)return Result<Unit>.Failure(opened.Error);
            using var doc=opened.Value;
            var ledger=new WorkEditorLedger(current.Draft.Kind,doc.Data);
            var snapshot=ledger.State(current.Draft,doc.Revision);
            if(snapshot.Dirty||snapshot.SavedChanged)
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先保存修改，或放弃编辑后重新打开作品。");
            var draft=snapshot.Draft;
            var stored=owner.files.Open(WorkshopFiles.Draft,draft.Resource.LocalId,true);
            if(!stored.IsSuccess)return Result<Unit>.Failure(stored.Error);
            using var file=stored.Value;
            var original=ReadDraft(file,draft.Resource,draft.Kind,draft.LocalId);
            if(!original.IsSuccess)return Result<Unit>.Failure(original.Error);
            if(!ledger.MatchesSaved(original.Value))return Result<Unit>.Failure(Stale(file.Revision));
            var catalog=owner.files.Open(WorkshopFiles.Index,"library",true);
            if(!catalog.IsSuccess)return Result<Unit>.Failure(catalog.Error);
            using var index=catalog.Value;
            if(!Entries(index,"drafts").Remove(draft.Resource.ToString()))return Result<Unit>.Failure(Stale(file.Revision));
            var recent=owner.files.Open(WorkshopFiles.Recent,RecentKey(draft.Kind),true);
            if(!recent.IsSuccess)return Result<Unit>.Failure(recent.Error);
            using var pointer=recent.Value;
            // Tombstone the old identity. A stale editor must never resurrect a deleted work.
            file.Data.RemoveAll();file.Data["deleted"]=true;
            doc.Data.RemoveAll();doc.Data["active"]=false;
            if((string?)pointer.Data["resource"]!=draft.Resource.ToString())
                return owner.files.Commit("RemoveDraft",file,doc,index);
            pointer.Data.RemoveAll();
            return owner.files.Commit("RemoveDraft",file,doc,index,pointer);
        });
    }
}
