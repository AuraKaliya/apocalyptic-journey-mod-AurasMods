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
        if(next!=Page.Library)CloseExchange();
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
            GuiControls.Heading("Changed",delete?"删除「"+TitleOf(draft!.Content)+"」？":TitleOf(draft!.Content)+" 有未保存的修改"),
            Button("Stay","取消")
        };
        if(delete)
        {
            options.Add(Label("DeleteScope","从作品库移除当前设计稿。已制作的卡牌和已发布的版本会保留。"));
            options.Add(GuiControls.Danger("ConfirmDelete","确认删除"));
            return GuiControls.SplitColumns("RemoveDocument",GuiControls.List("DeleteActions",options),Proof("LastLook"));
        }
        if(!drop)options.Add(GuiControls.Primary("SaveThenOpen","保存并切换"));
        options.Add(GuiControls.Danger("DropThenOpen",drop?"放弃未保存的修改":"放弃修改并切换"));
        return GuiControls.SplitColumns("SwitchDocument",GuiControls.List("ConfirmSwitch",options),Proof("CurrentProof"));
    }

    private Result<Unit> OpenDocument(string key)
    {
        if(draft!=null&&key=="Open/"+draft.LocalId)return Navigate(editorTab);
        if(dirty)
        {
            if(key.StartsWith("Open/",StringComparison.Ordinal))
            {
                var candidate=workshop.OpenDraft(WorkKind.Card,key.Substring(5));
                if(!candidate.IsSuccess)return Fault(candidate.Error);
                if(!CanEdit(candidate.Value))return Message(UnavailableDesign);
            }
            pendingSwitch=key;
            return Refresh();
        }
        if(key=="DropDocument")return Navigate(Page.Welcome);
        if(draft!=null)
        {
            var saved=CheckpointWork();
            if(!saved.IsSuccess)return Fault(saved.Error);
        }
        if(key=="Import")
        {
            page=Page.Library;
            return ExchangeAction("ChooseWorkFile","")??Refresh();
        }
        if(key=="StudioNew"||key=="Blank")return NewBlueprint(0);
        if(key.StartsWith("Template/",StringComparison.Ordinal)&&int.TryParse(key.Substring(9),out int index))
            return NewBlueprint(index);
        var next=workshop.OpenDraft(WorkKind.Card,key.Substring(5));
        return next.IsSuccess?ActivateDraft(next.Value):Fault(next.Error);
    }

    private Result<Unit> CompleteSwitch(bool save)
    {
        if(editing==null||workshop is not IWorkshopEditHistoryApi historyApi)return Message("无法切换当前作品。");
        if(save)
        {
            var result=historyApi.SaveEditor(editing,CaptureWorkView());
            if(!result.IsSuccess)return Fault(result.Error);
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
        if(page==Page.Art&&reference!=null)return CropCommand(key,value);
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
        if(key=="Close"&&page==Page.Graph&&fromNode.Length!=0)
        {
            fromNode=chosenOutput="";
            return Message("");
        }
        if(key=="Close")
            return page is Page.Welcome or Page.Graph or Page.Card or Page.Art?CloseWorkspace(false):
                Navigate(draft==null?Page.Welcome:editorTab);
        if(key is "StudioNew" or "Blank" or "DropDocument" or "Import" ||
            key.StartsWith("Template/",StringComparison.Ordinal)||key.StartsWith("Open/",StringComparison.Ordinal))
            return OpenDocument(key);
        if(key=="ReturnLibrary"||key=="Browse")return Navigate(Page.Library);
        if(key=="LibrarySearch"){libraryPage=0;librarySearch=value;return Refresh();}
        if(key=="ShelfNext"||key=="ShelfPrevious"){libraryPage+=key=="ShelfNext"?1:-1;return Refresh();}
        if(page==Page.Welcome)
        {
            if(key=="UseTemplate")return OpenDocument("Template/"+featured);
            if(key.StartsWith("Example/",StringComparison.Ordinal)&&int.TryParse(key.Substring(8),out int example)
                &&example>0&&example<Templates.Length)
            {featured=example;return Refresh();}
        }
        if(Enum.TryParse<Page>(key,out var tab))return Navigate(tab);
        if(draft==null)return null;
        if(key=="DeleteWork"&&!dirty){pendingSwitch=key;return Refresh();}
        if(key=="DuplicateWork"&&editing!=null&&workshop is IWorkLibrary libraryApi)
        {
            var result=libraryApi.DuplicateEditor(editing);
            return result.IsSuccess?RestoreWorkEditor(result.Value):Fault(result.Error);
        }
        if(key=="Craft"&&workshop is IWorkshopCraftApi crafter)
        {
            var issues=workshop.ValidateDraft(draft);
            if(!issues.IsSuccess)return Fault(issues.Error);
            if(issues.Value.Count!=0)return Review();
            craftAttempt??=Guid.NewGuid().ToString("N");
            var result=crafter.CraftCard(draft,craftAttempt);
            if(!result.IsSuccess)return Fault(result.Error);
            craftAttempt=null;
            return Message("已将「"+TitleOf(draft.Content)+"」制作到仓库");
        }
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
        if(check.Value.Count==0)return Message("作品检查通过，可以制作到仓库。");
        page=editorTab=Page.Graph;
        ShowBlueprintIssues(check.Value);
        return Message(IssueCaption(check.Value[0]));
    }
}
