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
    private Result<Unit> Navigate(Page next)
    {
        if(next!=Page.Graph&&page==Page.Graph)EndChain();
        DetachConfirmation();
        comparingCopy=false;
        if(next!=Page.Library&&kind!=WorkKind.Card)CloseExchange();
        if(next is Page.Library or Page.Releases or Page.Welcome)InvalidateCollection();
        if(page==Page.Art&&next!=Page.Art)ResetArtworkSelection();
        if(next is Page.Card or Page.Art or Page.Graph)editorTab=next;
        page=next;status="";
        return Refresh();
    }

    private ViewComponent SwitchPrompt()
    {
        bool drop=pendingSwitch=="DropDocument", delete=pendingSwitch=="DeleteWork";
        var options=new List<ViewComponent>
        {
            GuiControls.Heading("Changed",delete?"删除「"+WorkName(draft!.Content)+"」？":WorkName(draft!.Content)+" 有未保存的修改"),
            Button("Stay","取消")
        };
        if(delete)
        {
            options.Add(Label("DeleteScope","删除后保留仓库实牌和历史原件。此作品无法再以原身份更新，可从历史版本创建新作品。"));
            options.Add(GuiControls.Danger("ConfirmDelete","确认删除"));
            return GuiControls.SplitColumns("RemoveDocument",GuiControls.List("DeleteActions",options),Proof("LastLook"));
        }
        if(!drop)options.Add(GuiControls.Primary("SaveThenOpen","保存并切换"));
        options.Add(GuiControls.Danger("DropThenOpen",drop?"放弃未保存的修改":"放弃修改并切换"));
        return GuiControls.SplitColumns("SwitchDocument",GuiControls.List("ConfirmSwitch",options),Proof("CurrentProof"));
    }

    private Result<Unit> OpenDocument(string key)
    {
        string request=key;
        bool locate=key.StartsWith("Repair/",StringComparison.Ordinal);
        if(locate)key="Open/"+key.Substring(7);
        Result<Unit> FinishOpen(Result<Unit> opened) =>
            locate&&opened.IsSuccess&&popup.Length==0&&draft!=null&&key=="Open/"+draft.LocalId?Review():opened;
        if(draft!=null&&key=="Open/"+draft.LocalId)return FinishOpen(Navigate(editorTab));
        if(dirty)
        {
            if(key.StartsWith("Open/",StringComparison.Ordinal))
            {
                var candidate=workshop.OpenDraft(WorkKind.Card,key.Substring(5));
                if(!candidate.IsSuccess)return Fault(candidate.Error);
                if(!CanEdit(candidate.Value))return Message(UnavailableDesign);
            }
            pendingSwitch=request;
            return Refresh();
        }
        if(key=="DropDocument")return Navigate(Page.Welcome);
        if(draft!=null)
        {
            var saved=CheckpointWork();
            if(!saved.IsSuccess)return Fault(saved.Error);
        }
        if(key is "CopySaved" or "AcceptFile" or "CopyEdition" or "RestoreEdition" or "DuplicateSelected" or "EditSelected")
            return BeginCollectionEdit(key);
        if(key=="StudioNew"||key=="Blank")return NewBlueprint(0);
        if(key.StartsWith("Template/",StringComparison.Ordinal))
        {
            int index=Enumerable.Range(1,CatalogTemplates.Length).FirstOrDefault(i=>TemplateKey(i)==key);
            return index==0?Message("模板已变化，请重新选择。"):NewBlueprint(index);
        }
        var next=workshop.OpenDraft(WorkKind.Card,key.Substring(5));
        return next.IsSuccess?FinishOpen(ActivateDraft(next.Value)):Fault(next.Error);
    }

    private Result<Unit> CompleteSwitch(bool save)
    {
        if(editing==null||workshop is not IWorkshopEditHistoryApi historyApi)return Message("无法切换当前作品。");
        if(pendingSwitch.StartsWith("Template/",StringComparison.Ordinal) &&
            !Enumerable.Range(1,CatalogTemplates.Length).Any(i=>TemplateKey(i)==pendingSwitch))
        {pendingSwitch="";return Message("模板已撤回，已保留当前编辑内容。");}
        if(save)
        {
            var result=historyApi.SaveEditor(editing,CaptureWorkView());
            InvalidateCollection();
            if(!result.IsSuccess)
            {
                if(result.Error.Code is not (CoreErrorCode.Conflict or CoreErrorCode.StaleRevision))return Fault(result.Error);
                pendingSwitch="";popup="Conflict";
                return Message("已保留编辑内容。处理完保存冲突后可重新切换作品。");
            }
            editing=result.Value;draft=editing.Draft;
        }
        else
        {
            var discarded=historyApi.DiscardEditor(editing);
            if(!discarded.IsSuccess)return Fault(discarded.Error);
            ResetArtEditor();ResetGraphEditor();editing=null;draft=null;page=Page.Welcome;
        }
        dirty=false;
        var next=pendingSwitch;pendingSwitch="";
        return OpenDocument(next);
    }

    private Result<Unit>? StudioCommand(ViewContext context,string key,string value)
    {
        if(page==Page.Graph&&draft?.Content.Blueprint is {} graph)
        {
            if(key.StartsWith("N/",StringComparison.Ordinal))return Navigate(key.Substring(2),value,graph);
            if(key.StartsWith("I/",StringComparison.Ordinal))return IssueAction(key,graph);
            if(key=="ValidateGraph")return Review();
            if(inspector==GraphPane.States&&key.StartsWith("S/",StringComparison.Ordinal))return StatusAction(key.Substring(2),graph);
            if(inspector==GraphPane.States&&statusConfirm&&key=="Close"){statusConfirm=false;return Refresh();}
        }
        if(page==Page.Graph&&InTrial&&key=="Close"&&trialPage.Length>0)return TrialAction("T/Back",value);
        if(page==Page.Graph&&InTrial&&key.StartsWith("T/",StringComparison.Ordinal))return TrialAction(key,value);
        if(page==Page.Art&&ArtInterruption(key,value) is {} artAction)return artAction;
        if(pendingSwitch.Length>0)
        {
            if(key=="ConfirmDelete"&&pendingSwitch=="DeleteWork"&&editing!=null&&workshop is IWorkLibrary library)
            {
                var result=library.DeleteSavedWork(editing);
                if(!result.IsSuccess)return Fault(result.Error);
                ClearEditor();author=scopes.LocalPlayer;visible=true;page=Page.Library;
                return Message("作品已从作品库移除。");
            }
            if(key=="SaveThenOpen"||key=="DropThenOpen")return CompleteSwitch(key=="SaveThenOpen");
            pendingSwitch="";return Message("");
        }
        if(CollectionAction(key,value) is {} collectionAction)return collectionAction;
        if(key=="Close"&&page==Page.Graph&&deletingFragment.Length!=0)
        {
            deletingFragment="";
            return Message("");
        }
        if(key=="Close"&&page==Page.Graph&&fromNode.Length!=0)
        {
            fromNode=chosenOutput="";
            return Message("");
        }
        if(key=="Close"&&page==Page.Graph&&!inspectorHidden&&inspector!=GraphPane.Parameters)
        {
            Inspect(GraphPane.Parameters);
            return Message("");
        }
        if(page==Page.Preview&&draft!=null)return ProofCommand(key);
        if(key=="Close")
            return page is Page.Welcome or Page.Graph or Page.Card or Page.Art?CloseWorkspace(false):
                Navigate(draft==null?Page.Welcome:editorTab);
        if(key is "StudioNew" or "Blank" or "DropDocument" or "Import" ||
            key.StartsWith("Template/",StringComparison.Ordinal)||key.StartsWith("Open/",StringComparison.Ordinal)||key.StartsWith("Repair/",StringComparison.Ordinal))
            return OpenDocument(key);
        if(key=="ReturnLibrary"||key=="Browse")return Navigate(Page.Library);
        if(key=="LibrarySearch"){libraryPage=0;librarySearch=value;return Refresh();}
        if(key=="ShelfNext"||key=="ShelfPrevious"){libraryPage+=key=="ShelfNext"?1:-1;return Refresh();}
        if(page==Page.Welcome)
        {
            if(key=="UseTemplate")return OpenDocument(TemplateKey(featured));
            if(key.StartsWith("Example/",StringComparison.Ordinal)&&int.TryParse(key.Substring(8),out int example)
                &&example>0&&example<TemplateLimit)
            {featured=example;return Refresh();}
        }
        if(Enum.TryParse<Page>(key,out var tab))return Navigate(tab);
        if(draft==null)return null;
        if(page==Page.Card&&CopyCommand(key) is {} propertyResult)return propertyResult;
        if(key=="DeleteWork"&&!dirty){pendingSwitch=key;return Refresh();}
        if(key=="DuplicateWork"&&editing!=null&&workshop is IWorkLibrary libraryApi)
        {
            var result=libraryApi.DuplicateEditor(editing);
            return result.IsSuccess?RestoreWorkEditor(result.Value):Fault(result.Error);
        }
        if(key=="Craft"&&page is Page.Card or Page.Graph or Page.Art)return RequestCraft();
        if(key=="Validate")return Review();
        if(key=="Practice")
        {
            page=editorTab=Page.Graph;
            return EditBlueprint("B/Practice","");
        }
        if(key=="Cost")
        {
            if(!int.TryParse(value,out int cost)||cost<0||cost>99)return Message("费用须介于 0 到 99。");
            draft.Content.Cost=cost;return Edited();
        }
        if(key=="Less"||key=="MoreEnergy")
        {
            draft.Content.Cost=Math.Clamp(draft.Content.Cost+(key=="Less"?-1:1),0,99);return Edited();
        }
        if(key.StartsWith("Rarity/",StringComparison.Ordinal)&&int.TryParse(key.Substring(7),out var rarity)&&rarity>=1&&rarity<=3)
        {
            draft.Content.Rarity=rarity;return Edited();
        }
        if(key=="Aim"||key=="NoAim")
        {
            if(draft.Content.Blueprint==null)return Message("请先检查蓝图。");
            draft.Content.Blueprint.Targeted=key=="Aim";return Edited();
        }
        if(page==Page.Art)return ArtCommand(context,key,value);
        return null;
    }
    private Result<Unit> Review()
    {
        var check=workshop.ValidateDraft(draft!);
        if(!check.IsSuccess)return Fault(check.Error);
        if(check.Value.Count>0)return RouteIssues(check.Value);
        graphIssues=check.Value;
        if(NeedsReview(CardText()))return ReviewCopy();
        if(page==Page.Graph)ShowBlueprintIssues(check.Value);
        return Message("作品检查通过，可以制作到仓库。");
    }
}
