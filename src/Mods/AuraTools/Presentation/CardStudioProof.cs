using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private WorkEditSession? confirming;
    private (string Resource,long Revision)? attemptEditor;
    private ViewComponent? confirmationCard;
    private string confirmedEffects="";
    private bool craftBusy,fromPreview;

    private void DetachConfirmation()
    {
        confirming=null;
        confirmationCard=null;
        confirmedEffects="";
        fromPreview=false;
    }

    private static bool Transparent(CardProof card)
    {
        if(card.Art==null)return false;
        var bytes=card.Art.Rgba;
        for(int i=3;i<bytes.Count;i+=4)if(bytes[i]!=0)return false;
        return true;
    }

    private ViewComponent ProductPreview()
    {
        var c=draft!.Content;
        bool confirm=confirming!=null;
        var header=GuiControls.Toolbar("ProofHeader",Command("ReturnEditor","返回编辑"),
            GuiControls.Heading("ProofTitle",confirm?"制作确认":"成品预览"),Command("Close","关闭"));
        var proof=confirmationCard??Proof("ExpandedProof");
        var card=proof.Card!;
        var rows=new List<ViewComponent>{
            Label("FullName",card.Name),
            Label("FullMeta",card.Cost+" 费　　 "+(card.Rarity==1?"一阶":card.Rarity==2?"二阶":"三阶")+"　　 "+(card.Targeted?"攻击牌":"技能牌")),
            GuiControls.Section("EffectTitle","卡牌效果"),Label("EffectBody",card.Description)
        };
        Keywords(rows,c);
        if(!string.IsNullOrWhiteSpace(card.Note))rows.Add(Label("FlavorText","“"+card.Note+"”"));
        var body=GuiControls.Studio("LargePreview",null,proof,GuiControls.List("FullText",rows));
        bool blank=confirm&&Transparent(card);
        var hint=status.Length>0?status:confirm
            ? (blank?"卡面完全透明，制作后将没有插画。\n":"")+"将向个人仓库添加 1 张「"+card.Name+"」。"
            : "Esc    返回编辑";
        var actions=new List<ViewComponent>{Label("StudioMessage",hint)};
        if(confirm)
        {
            actions.Add(blank?Command("ReturnToCanvas","返回绘制"):Command("CancelCraft","取消"));
            actions.Add(GuiControls.Primary("ConfirmCraft",blank?"仍然制作":"确认制作",!craftBusy));
        }
        else actions.Add(GuiControls.Primary("Craft","制作到仓库",CanCraft()));
        return GuiControls.Workspace("CardStudio",header,body,GuiControls.Toolbar("ProofActions",actions.ToArray()));
    }

    private Result<Unit> ProofCommand(string key)
    {
        if(craftBusy)return Message("正在制作卡牌。");
        if(key=="ReturnEditor")return Navigate(editorTab);
        if(key is "Close" or "CancelCraft")return Navigate(fromPreview?Page.Preview:editorTab);
        if(confirming==null)return key=="Craft"?RequestCraft():Message("请先查看成品。");
        if(key=="ReturnToCanvas"){browseArt=false;return Navigate(Page.Art);}
        if(key!="ConfirmCraft"||workshop is not IWorkshopCraftApi api||confirmationCard?.Card is not {} proof)
            return Message("请先确认当前制作操作。");
        if(!ReferenceEquals(confirming,editing)||!ReferenceEquals(draft,confirming.Draft))
            return ExpiredConfirmation("当前作品已修改，请重新确认。");

        // Keep the same receipt on a failed write. A separate confirmation after a successful
        // write is a deliberate request for another copy.
        var current=(confirming.Draft.Resource.ToString(),confirming.Revision.Value);
        if(craftAttempt==null||attemptEditor!=current)
        {
            attemptEditor=current;
            craftAttempt=Guid.NewGuid().ToString("N");
        }
        craftBusy=true;
        try
        {
            var result=api.CraftEditor(confirming,craftAttempt,confirmedEffects,proof.Description);
            if(!result.IsSuccess)
                return result.Error.Code==CoreErrorCode.StaleRevision?ExpiredConfirmation(result.Error.Message):Fault(result.Error);
            craftAttempt=null;
            attemptEditor=null;
            DetachConfirmation();
            page=editorTab;
            return Message("已将「"+proof.Name+"」制作到仓库。");
        }
        finally { craftBusy=false; }
    }

    private Result<Unit> ExpiredConfirmation(string message)
    {
        DetachConfirmation();
        page=editorTab;
        return Message(message);
    }

    private Result<Unit> RequestCraft()
    {
        if(editing==null||draft==null||workshop is not IWorkshopCraftApi)return Message("个人制作暂不可用。");
        var result=workshop.ValidateDraft(draft);
        if(!result.IsSuccess)return Fault(result.Error);
        if(result.Value.Count>0)return RouteIssues(result.Value);
        var copy=CardText();
        if(copy==null||copy.Effects.Length==0)return Message("请先完成蓝图。");
        if(NeedsReview(copy))return ReviewCopy();
        fromPreview=page==Page.Preview;
        confirming=editing;
        confirmationCard=Proof("ExpandedProof");
        confirmedEffects=copy.Effects;
        page=Page.Preview;
        return Message("");
    }

    private Result<Unit> ReviewCopy(bool beforePublish=false)
    {
        DetachConfirmation();
        page=editorTab=Page.Card;
        comparingCopy=true;
        return Message(beforePublish?"请先核对效果说明，保存后再发布。":"请核对修改后的效果说明。");
    }

    private Result<Unit> RouteIssues(IReadOnlyList<WorkDiagnostic> issues)
    {
        DetachConfirmation();
        var issue=issues[0];
        if(issue.Path.StartsWith("art",StringComparison.Ordinal)||issue.Path=="gameIcon")
        {
            page=editorTab=Page.Art;
            browseArt=issue.Path=="gameIcon";
            return Message(browseArt?"请选择有效的卡面素材。":IssueCaption(issue));
        }
        if(issue.Path is "name" or "cost" or "rarity" or "description" or "note")
        {
            page=editorTab=Page.Card;
            return Message(IssueCaption(issue));
        }
        if(issue.Path=="dependencies")
        {
            page=Page.More;
            return Message(IssueCaption(issue));
        }
        page=editorTab=Page.Graph;
        ShowBlueprintIssues(issues);
        return Message(IssueCaption(issue));
    }
}
