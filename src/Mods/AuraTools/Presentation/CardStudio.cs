using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

/// <summary>One document, three editing tabs. Library, import and publishing never replace the editing context.</summary>
internal sealed partial class WorkshopPanel
{
    private Page editorTab=Page.Graph;
    private string pendingSwitch="", librarySearch="";
    private bool browseArt;
    private string? craftAttempt;
    private static ViewComponent Column(string key,params ViewComponent[] controls)=>
        new(key,ComponentKind.Column,children:controls);
    private static ViewComponent StudioButton(string key,string title,bool enabled)
    {
        string glyph=key switch
        {
            "Library"=>"Shelf","Save"=>"Save","WorkUndo"=>"Undo","WorkRedo"=>"Redo",
            "Validate"=>"Inspect","Practice"=>"Play","Preview"=>"Eye",
            "B/Arrange"=>"Arrange","D/Fit"=>"Fit","B/Nodes"=>"Layers","B/Guide"=>"Note",
            "ToggleProof" when title.Length==1=>"Panel","Enlarge"=>"Eye","ViewGraph"=>"Flow",
            "B/Palette" or "B/Inspector" when title.Length==1=>"Panel",_=>""
        };
        return glyph.Length==0?GuiControls.Action(key,title,enabled):
            new ViewComponent(key,ComponentKind.Button,title,resource:"gui.command/"+glyph,enabled:enabled);
    }
    private static ViewComponent Command(string key,string title,bool enabled=true)=>
        StudioButton(key,title,enabled).WithAction(GuiActionRole.Standard,size:GuiControlSize.Compact);
    private static ViewComponent Tab(string key,string caption,bool on)=>
        GuiControls.Action(key,caption).WithAction(GuiActionRole.Segment,on,size:GuiControlSize.Compact);
    private void ReleaseStudio()
    {
        pendingSwitch=librarySearch="";libraryPage=0;featured=2;
        ClearCollection();ResetTrial(true);
        comparingCopy=proofCollapsed=false;
        DetachConfirmation();
        ResetCandidate();
        reference?.Dispose();reference=null;
    }

    private Result<Unit> EnterStudio()
    {
        visible=true;status="";pendingSwitch="";
        if(workshop is IWorkshopEditHistoryApi api)
        {
            var resumed=api.ResumeLastEditor(WorkKind.Card);
            if(!resumed.IsSuccess)return RecoverLibrary("暂时无法恢复上次编辑。已保留原稿，可先打开其他作品。");
            if(resumed.Value!=null)return RestoreWorkEditor(resumed.Value);
        }
        draft=null;editing=null;dirty=false;page=Page.Welcome;
        return Refresh();
    }

    private ViewComponent StudioWindow(ViewContext context)
    {
        graphScope=context.Scope;graphLocale=context.Language;
        bool has=draft!=null;
        bool editingTab=page is Page.Card or Page.Graph or Page.Art;
        bool switching=pendingSwitch.Length!=0;
        bool cropping=page==Page.Art&&ArtPrompt;
        if(!switching&&(popup.Length>0||page is Page.Welcome or Page.Library or Page.Releases or Page.Files or Page.Publication))
            return CollectionWindow(context);
        if(has&&!switching&&page==Page.Preview)return ProductPreview();
        var copy=has&&page==Page.Card?CardText():null;
        var header=new List<ViewComponent>();
        var title=has?WorkName(draft!.Content)+(dirty?"    ·    未保存":"    ·    已保存"):"卡牌工坊";
        var actions=new List<ViewComponent>
        {
            Label("WorkTitle",has?"卡牌工坊    /    "+title:title)
        };
        if(!switching&&!cropping&&page!=Page.Welcome)
        {
            actions.Add(Command("StudioNew","新建"));
            actions.Add(Command("Library","作品库"));
            if(has)
            {
                actions.Add(Command("Save","保存",dirty));
                if(editingTab)actions.Add(GuiControls.Primary("Craft","制作到仓库",CanCraft(copy)));
                actions.Add(Command("More","更多"));
            }
        }
        actions.Add(Command("Close",cropping?"取消":switching?"返回":editingTab||page==Page.Welcome||!has?"关闭":"返回编辑"));
        header.Add(GuiControls.Toolbar("DocumentBar",actions.ToArray()));
        if(has&&!switching&&!cropping&&editingTab)
            header.Add(GuiControls.ToolStrip("EditorTabs",
                Tab("Graph","效果蓝图",page==Page.Graph),Tab("Card","卡牌属性",page==Page.Card),Tab("Art","卡面",page==Page.Art),
                Label("CommandSpace",""),Command("WorkUndo","撤销",editing?.CanUndo==true),Command("WorkRedo","重做",editing?.CanRedo==true),
                Command("Validate","作品检查"),Command("Practice","试算"),Command("Preview","成品预览")));
        var body=switching?SwitchPrompt():page switch
        {

            Page.More when has=>DocumentMenu(),
            Page.Graph when has=>BlueprintWorkspace(context),
            Page.Card when has=>Properties(copy),
            Page.Art when has=>Artwork(context),
            _=>Label("Empty","请选择一份作品。")
        };
        var feedback=Label("StudioMessage",status.Length>0?status:page switch
        {
            Page.Graph when inspector==GraphPane.States=>statusConfirm?"确认前请核对影响范围。返回可重新选择。":"按名称、别名或说明搜索，选中后可对照来源。",
            Page.Graph when InTrial=>PendingChoice!=null?"确认选择后继续当前试算。":trialPage=="Scene"?"应用后只更新当前练习。保存预设可供以后使用。":"试算不会改变战斗、仓库或已保存的作品。",
            Page.Graph=>"拖动端口连线，右键添加节点，中键平移。",
            Page.Card when NeedsReview(copy)=>"卡面使用手写说明，效果按蓝图结算。",
            Page.Art when !browseArt=>"滚轮缩放，中键拖动画布。按住空格拖动也可平移。",
            Page.Welcome=>"",
            _=>""
        });
        return GuiControls.Workspace("CardStudio",Column("StudioHeader",header.ToArray()),body,
            page==Page.Graph&&!switching ? GuiControls.Toolbar("StudioFooter",Label("StudioBack","Esc    "+GraphReturnLabel()),feedback,Command("B/Guide","节点指南")) : feedback);
    }

    private int featured=2;
    private int libraryPage;
    private ViewComponent DocumentMenu()
    {
        var rows=new List<ViewComponent>{GuiControls.Section("ActionsTitle","当前作品"),
            Button("Home","创作首页"),Button("WorkInfo","作品信息"),Button("ExportWork","导出当前作品"),
            Button("ExportPlain","导出不含卡面的设计稿"),Button("Releases","已发布的卡牌")};
        rows.Add(Button("Practice","效果试算"));
        if(workshop is IWorkLibrary)
        {
            rows.Add(Button("DuplicateWork","另存副本",draft!.Revision.Value>0));
            if(!dirty)rows.Add(GuiControls.Danger("DeleteWork","删除作品"));
        }
        if(draft!.HasImportOriginal)rows.Add(Button("ExportDraftOriginal","导出导入原件"));
        rows.Add(GuiControls.Section("Publication","发布作品"));
        rows.Add(Label("ReleaseHint","先对照版本、用途与其他玩家的权限，再确认发布。"));
        rows.Add(Button("Publish","发布已保存的版本",!dirty&&draft.Revision.Value>0));
        if(dirty)rows.Add(GuiControls.Danger("DropDocument","放弃未保存的编辑"));
        var deps=new List<ViewComponent>{GuiControls.Section("Resources","作品引用")};
        DrawImportDetails(deps,draft.Content);
        foreach(var dep in draft.Content.Dependencies)
        {
            var item=workshop.ReadRelease(dep);
            deps.Add(Label("Dependency/"+deps.Count,item.IsSuccess?TitleOf(item.Value.Content):"引用的作品已不可用"));
        }
        if(deps.Count==1)deps.Add(Label("NoReferences","没有外部作品引用"));
        return GuiControls.SplitColumns("DocumentMenu",GuiControls.List("Commands",rows),GuiControls.List("Used",deps));
    }

    private static string TitleOf(WorkContent c)=>string.IsNullOrWhiteSpace(c.Name)?"未命名卡牌":c.Name;
    private ViewComponent Proof(string key,string? icon=null,PixelArt? sample=null)=>ProofOf(key,draft!,icon,sample);
    private ViewComponent ProofOf(string key,WorkDraft work,string? icon=null,PixelArt? sample=null,string? templateCaption=null)
    {
        var c=work.Content;
        var art=icon==null&&(sample??c.Art) is {} bitmap&&Editable(bitmap,work.Kind)?
            new ViewBitmap(bitmap.Width,bitmap.Height,bitmap.Frames[0].Rgba):null;
        string description=c.Description;
        if(!c.UseCustomDescription)
        {
            var automatic=(workshop as IWorkshopDescriptionApi)?.DescribeCard(work);
            description=automatic is {IsSuccess:true} ? automatic.Value : "效果尚未完成";
        }
        else if(string.IsNullOrWhiteSpace(description))description="请填写说明";
        return new ViewComponent(key,new CardProof(TitleOf(c),templateCaption??description,
            c.Cost,c.Rarity,c.Retain,c.Burnout,c.Blueprint?.Targeted==true,icon??c.GameIcon,art,c.Note));
    }
}
