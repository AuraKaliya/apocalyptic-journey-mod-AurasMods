using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private int[]? originalFilters;
    private Result<Unit> Browse(Shelf next)
    {
        lookup="";showGraph=false;bulk=false;marked.Clear();
        shelf=next;
        return Navigate(next==Shelf.Published?Page.Releases:Page.Library);
    }
    private Result<Unit> Information()
    {
        if(draft==null)return Message("请先打开设计稿。");
        infoName=WorkName(draft.Content);infoNote=draft.Content.PersonalNote;
        popup="Information";return Message("");
    }

    private Result<Unit> BeginCollectionEdit(string action)
    {
        Result<WorkEditSession> opened;
        if(action=="CopySaved")
        {
            var check=Recovery.InspectDamage(focusWork);
            if(!check.IsSuccess||check.Value is not {EditorOnly:true} broken||broken.ResourceChanged(pendingCopy))
                return Message("异常记录或保存版本已变化，请重新选择作品。");
            pendingCopy=null;opened=Recovery.CopySaved(broken);
        }
        else if(action=="AcceptFile"&&SelectedFile is {} file)
            opened=Cards.ImportCard(file.File,file.Row.Index);
        else if(action=="CopyEdition"&&(shelf==Shelf.Available?selectedRemote:selectedEdition) is {} edition)
            opened=Cards.CopyRelease(edition);
        else
        {
            string local=action=="RestoreEdition"?CurrentEdition()?.LocalId??"":focusWork;
            var saved=workshop.OpenDraft(WorkKind.Card,local);
            if(!saved.IsSuccess)return Fault(saved.Error);
            var session=History.OpenEditor(saved.Value);
            if(!session.IsSuccess)return Fault(session.Error);
            if(session.Value.SavedChanged||session.Value.Dirty)
            {
                var recovered=RestoreWorkEditor(session.Value);
                return recovered.IsSuccess?Message("已恢复这份作品的未保存修改，请先处理后再操作。"):recovered;
            }
            if(action=="DuplicateSelected")opened=((IWorkLibrary)workshop).DuplicateEditor(session.Value);
            else if(action=="RestoreEdition"&&selectedEdition is {} versionId)
                opened=Cards.RestoreRelease(session.Value,versionId);
            else
            {
                var restored=RestoreWorkEditor(session.Value);
                return restored.IsSuccess&&draft!=null?Information():restored;
            }
        }
        if(!opened.IsSuccess)return Fault(opened.Error);
        var result=RestoreWorkEditor(opened.Value);
        if(!result.IsSuccess||draft==null)return result;
        if(action=="AcceptFile")return Message("已打开独立副本。保存后才会加入作品库。");
        return Message(action=="RestoreEdition"?"已恢复到编辑区。保存后可发布更高版本。":"已打开独立副本。");
    }

    private Result<Unit> DialogAction(string key,string value)
    {
        if(key is "CancelDialog" or "Close")
        {
            if(popup=="Filters"&&originalFilters!=null)originalFilters.CopyTo(filters,0);
            popup="";return Message("");
        }
        if(key=="PersonalTitle"){infoName=value;return Refresh();}
        if(key=="PersonalNote"){infoNote=value;return Refresh();}
        if(key=="PieceName"){fragmentName=value;return Refresh();}
        if(key=="ClearFilters"){Array.Clear(filters,0,filters.Length);return Refresh();}
        if(key.StartsWith("SetFilter/",StringComparison.Ordinal))
        {
            var point=key.Split('/');
            if(point.Length==3&&int.TryParse(point[1],out int index)&&index>=0&&index<filters.Length&&
                int.TryParse(point[2],out int v)&&v>=0&&v<filterLabels[index].Length)filters[index]=v;
            return Refresh();
        }
        if(key=="ReloadSaved"&&editing!=null&&popup=="Conflict")
        {
            var latest=workshop.OpenDraft(WorkKind.Card,editing.Draft.LocalId);
            if(!latest.IsSuccess)return Fault(latest.Error);
            var clear=History.DiscardEditor(editing);
            if(!clear.IsSuccess)return Fault(clear.Error);
            popup="";
            return ActivateDraft(latest.Value);
        }
        if(key!="ConfirmDialog")return Refresh();
        switch(popup)
        {
            case "RemoveDamage" when damage!=null&&damage.LocalId==focusWork&&draft?.LocalId!=focusWork:
                var removed=Recovery.RemoveDamage(damage);
                popup="";InvalidateCollection();
                return removed.IsSuccess?Message("已从我的作品移除该条目，其他作品和历史版本均已保留。"):Message("记录已变化或无法读取，未移除。");
            case "Information" when draft!=null:
                if(infoName.Length>100||infoName.Any(char.IsControl)||infoNote.Length>1024)return Message("作品名最多 100 字，备注最多 1024 字。");
                draft.Content.WorkTitle=infoName.Trim()==draft.Content.Name?"":infoName.Trim();
                draft.Content.PersonalNote=infoNote;
                popup="";InvalidateCollection();
                var stored=CheckpointWork();
                if(!stored.IsSuccess)return Fault(stored.Error);
                return SaveStudioDocument();
            case "Conflict" when editing!=null:
                var duplicate=((IWorkLibrary)workshop).DuplicateEditor(editing);
                if(!duplicate.IsSuccess)return Fault(duplicate.Error);
                // The new workspace and the recent pointer are durable before retiring the old conflict.
                var closed=History.DiscardEditor(editing);
                popup="";
                var restored=RestoreWorkEditor(duplicate.Value);
                return restored.IsSuccess&&!closed.IsSuccess?Message("已创建副本。原工作区已变化，暂时保留两份编辑。"):restored;
            case "Filters":libraryPage=0;break;
            case "RenamePiece":case "RemovePiece":
                var piece=Piece();if(piece==null)return Message("片段已变化。");
                var change=popup=="RemovePiece"?((IWorkshopBlueprintEditingApi)workshop).DeleteFragment(piece.Id):Cards.RenameFragment(piece,fragmentName.Trim());
                if(!change.IsSuccess)return Fault(change.Error);
                fragments=null;break;
            case "Stop":case "Restart":
                if(confirmEdition is not {} reference||!reference.Equals(selectedEdition))return Message("版本已变化，请取消并重新选择。");
                var changed=Cards.SetPublishing(reference,popup=="Restart");
                if(!changed.IsSuccess)return Fault(changed.Error);
                InvalidateCollection();
                break;
        }
        popup="";return Message("");
    }

    private Result<Unit>? CollectionAction(string key,string value)
    {
        if(popup.Length!=0)return DialogAction(key,value);
        if(key=="ManageWork"&&page==Page.Library&&shelf==Shelf.Personal&&!bulk)
        {manageWork=manageWork==focusWork?"":focusWork;return Refresh();}
        if(manageWork.Length>0)
        {
            manageWork="";
            if(key=="Close")return Refresh();
        }
        if(key=="Close"&&showGraph&&page is Page.Library or Page.Welcome){showGraph=false;return Message("");}
        if(key=="Close"&&page==Page.Library&&bulk){bulk=false;marked.Clear();return Message("");}
        if(key=="Close"&&page==Page.Library&&shelf!=Shelf.Personal)return Browse(Shelf.Personal);
        if(key=="Close"&&page==Page.Files||key=="CancelImport"){workPicker?.Dispose();workPicker=null;return Navigate(beforeFiles);}
        if(key=="Close"&&page==Page.Publication||key=="CancelPublish"){publishTarget=null;return Navigate(beforePublication);}
        if(key=="Close"&&page==Page.Releases)return Browse(Shelf.Personal);
        if(key=="Close"&&page==Page.Library&&draft==null)return Navigate(Page.Welcome);
        if(key=="Close"&&page==Page.Welcome&&draft!=null)return CloseWorkspace(false);
        if(Index(key,"Category/",categories.Length,out int group)){templateGroup=group;templatePage=0;return Message("");}
        if(Index(key,"Example/",TemplateLimit,out int preset)&&preset>0){featured=preset;return Message("");}
        if(Index(key,"Permission/",rights.Length,out var level)){permission=(CardPermission)level;return Message("");}
        if(Index(key,"File/",receipts.Count,out var file)){fileIndex=file;ReloadReceipt(file);return Message("");}
        if(key.StartsWith("Select/",StringComparison.Ordinal)){focusWork=key.Substring(7);return Message("");}
        if(key.StartsWith("Mark/",StringComparison.Ordinal)||key.StartsWith("Unmark/",StringComparison.Ordinal))
        {
            string local=key.Substring(key.IndexOf('/')+1);if(!marked.Remove(local))marked.Add(local);
            return Message("");
        }
        if(key.StartsWith("Piece/",StringComparison.Ordinal)){fragmentId=key.Substring(6);return Message("");}
        if(key.StartsWith("Series/",StringComparison.Ordinal))
        {
            selectedEdition=Editions().FirstOrDefault(e=>e.LocalId==key.Substring(7))?.Reference;
            return Message("");
        }
        if(key.StartsWith("Edition/",StringComparison.Ordinal))
        {
            string? id=CurrentEdition()?.LocalId;
            selectedEdition=Editions().FirstOrDefault(e=>e.LocalId==id&&e.Reference.Version.ToString()==key.Substring(8))?.Reference;
            return Message("");
        }
        if(key.StartsWith("Remote/",StringComparison.Ordinal))
        {
            var available=workshop.ListAvailable(WorkKind.Card);
            if(available.IsSuccess)selectedRemote=available.Value.FirstOrDefault(e=>ReleaseKey(e)==key.Substring(7));
            return Message("");
        }
        Result<Unit> Exported(Result<string> result)=>result.IsSuccess?Message("已导出至 "+result.Value):Fault(result.Error);
        switch(key)
        {
            case "Continue":return Navigate(editorTab);
            case "Home":showGraph=bulk=false;marked.Clear();templatePage=0;return Navigate(Page.Welcome);
            case "MyLibrary":case "ReturnLibrary":case "Browse":case "Library":return Browse(Shelf.Personal);
            case "AllIdeas":case "Templates":templatePage=0;return Browse(Shelf.Templates);
            case "Fragments":return Browse(Shelf.Fragments);
            case "Releases":return Browse(Shelf.Published);
            case "Available":return Browse(Shelf.Available);
            case "ShowGraph":case "HideGraph":showGraph=key=="ShowGraph";return Refresh();
            case "UseTemplate":showGraph=false;return OpenDocument(TemplateKey(featured));
            case "ExamplesPrevious":case "ExamplesNext":templatePage+=key=="ExamplesNext"?1:-1;return Refresh();
            case "Filters":popup=key;originalFilters=(int[])filters.Clone();return Message("");
            case "ClearSearch":Array.Clear(filters,0,filters.Length);librarySearch="";starred=false;libraryPage=0;return Message("");
            case "Starred":starred=!starred;libraryPage=0;return Message("");
            case "ToggleSort":alphabetical=!alphabetical;libraryPage=0;return Message("");
            case "Bulk":bulk=!bulk;marked.Clear();return Message("");
            case "ExportBatch":case "ExportSelected":return ExportSelection();
            case "BackupDamage" when damage!=null:return Exported(Recovery.BackupDamage(damage));
            case "CopySaved" when damage?.EditorOnly==true:pendingCopy=damage;return OpenDocument(key);
            case "RemoveDamage" when damage!=null&&draft?.LocalId!=focusWork:popup=key;return Message("");
            case "ReloadShelf":InvalidateCollection();return Message("");
            case "FavoriteCard" when Stored(focusWork) is {} chosen:
                var set=Cards.SetFavorite(chosen,!Inventory().Any(r=>r.LocalId==focusWork&&r.Favorite));
                InvalidateCollection();return set.IsSuccess?Message(""):Fault(set.Error);
            case "Lookup":lookup=value;return Message("");
            case "WorkInfo":return Information();
            case "EditSelected" when focusWork==draft?.LocalId:return Information();
            case "EditSelected":case "DuplicateSelected":case "AcceptFile":case "RestoreEdition":case "CopyEdition":
                return OpenDocument(key);
            case "LoadPiece":
                return PickForPanel<WorkSavedFragment>(fileSelection.ChooseFragment,f=>{fragmentId=f.Id;fragments=null;lookup="";return Message("片段已导入。");});
            case "SavePiece" when Piece() is {} saved:return Exported(Cards.ExportFragment(saved));
            case "RenamePiece":case "RemovePiece":fragmentName=Piece()?.Name??"";popup=key;return Message("");
            case "InsertPiece" when Piece() is {} part:
                if(draft==null)return Message("请先打开当前蓝图。");
                var inserted=((IWorkshopBlueprintEditingApi)workshop).PasteNodes(draft,part.Fragment,0,0);
                if(!inserted.IsSuccess)return Fault(inserted.Error);
                if(inserted.Value.Graph.Nodes.Any(n=>inserted.Value.Inserted.Contains(n.Id)&&n.StatusId.Length>0&&ResolveStatus(n.StatusId)==null))
                    return Message("片段引用的状态在本机不可用，请先恢复来源。");
                page=editorTab=Page.Graph;return PasteDiagram(part.Fragment,part.Name);
            case "Import" when receipts.Count>0:
                ReloadReceipts();beforeFiles=page;return Navigate(Page.Files);
            case "Import":case "ChooseWorkFile":
                return PickForPanel<IReadOnlyList<WorkImportFile>>(fileSelection.ChooseCards,ReceiveFiles);
            case "SaveOriginal" when SelectedFile is {} original:
                return Exported(((IWorkshopExchangeApi)workshop).ExportOriginal(original.File));
            case "ExportPlain" when draft!=null:return Exported(Cards.ExportWithoutArt(draft));
            case "ReleaseSelected":return StartPublication(Stored(focusWork));
            case "NewVersion" when CurrentEdition() is {} latest:return StartPublication(Stored(latest.LocalId));
            case "Publish":return StartPublication(draft);
            case "Version" when page==Page.Publication:releaseVersion=value.Trim();return Refresh();
            case "PublicSignature" when page==Page.Publication:signature=value.Trim();return Refresh();
            case "PublicNote":notes=value;return Refresh();
            case "InPool":case "ShareOnly":pool=key=="InPool";return Message("");
            case "ChangeArt" when publishTarget!=null:
                var target=publishTarget.LocalId;
                if(draft?.LocalId==target){browseArt=true;return Navigate(Page.Art);}
                var navigated=OpenDocument("Open/"+target);
                if(navigated.IsSuccess&&pendingSwitch.Length==0&&draft?.LocalId==target){browseArt=true;return Navigate(Page.Art);}
                return navigated;
            case "ConfirmPublish" when publishTarget!=null&&Version.TryParse(releaseVersion,out var number):
                var published=Cards.PublishCard(publishTarget,number,new CardPublication(permission,pool,notes,signature));
                if(!published.IsSuccess)return Fault(published.Error);
                selectedEdition=published.Value.Reference;publishTarget=null;return Browse(Shelf.Published);
            case "ExportEdition" when selectedEdition is {} reference:
                return Exported(((IWorkshopExchangeApi)workshop).ExportRelease(reference));
            case "Stop":case "Restart":confirmEdition=selectedEdition;popup=key;return Message("");
            case "EnlargeRemote":popup="InspectRemote";return Message("");
            case "CompareLatest":popup="CompareLatest";return Message("");
        }
        return null;
    }
}
