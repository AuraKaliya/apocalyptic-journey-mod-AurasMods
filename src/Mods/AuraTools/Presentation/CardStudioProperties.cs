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
    private bool comparingCopy,proofCollapsed;

    private WorkshopCardText? CardText()
    {
        if(draft==null || workshop is not IWorkshopDescriptionApi descriptions)return null;
        var result=descriptions.InspectCardText(draft);
        return result.IsSuccess?result.Value:null;
    }

    private bool NeedsReview(WorkshopCardText? copy) => draft!=null&&copy?.NeedsReview(draft.Content)==true;

    // A draw/discard trigger can never inherit the target selected when a card is played.
    // Locate those nodes first when a design has conflicts in multiple triggers.
    private static WorkDiagnostic[] TargetConflicts(WorkshopCardText? copy) =>
        copy?.Issues.Where(d=>d.RequiresUseTarget).OrderBy(d=>d.TargetConflictAt==WorkTrigger.Use).ToArray()
        ??Array.Empty<WorkDiagnostic>();

    private bool CanCraft(WorkshopCardText? copy=null)=>workshop is IWorkshopCraftApi &&
        graphIssues.Count==0 && (copy??CardText()) is {Issues.Count:0,Effects.Length:>0};

    private ViewComponent Properties(WorkshopCardText? copy)
    {
        var c=draft!.Content;
        var basic=GuiControls.Section("Basic","基础属性");
        var rows=new List<ViewComponent>{
            proofCollapsed?GuiControls.Toolbar("BasicHeader",basic,Command("ToggleProof","展开预览")):basic,
            Input("Name",c.Name,"卡牌名称")
        };
        if(string.IsNullOrWhiteSpace(c.Name))rows.Add(Label("NameWarning","请填写卡牌名称。"));
        else if(c.Name.Length>128)rows.Add(Label("NameWarning","卡牌名称最多可填写 128 个字符。"));
        else if(c.Name.Sum(ch=>ch<128?1:2)>14)rows.Add(Label("NameWarning","名称较长，请检查牌面显示。"));
        rows.Add(Row("PriceAndRarity",Label("Energy","能量费用"),
            Row("Costs",Command("Less","−",c.Cost>0),
                new ViewComponent("Cost",ComponentKind.Input,c.Cost.ToString(),accessibleName:"能量费用"),Command("MoreEnergy","＋",c.Cost<99)),
            Label("Grade","等阶"),GuiControls.Segments("Grades",GuiControls.Choice("Rarity/1","一阶",c.Rarity==1),
                GuiControls.Choice("Rarity/2","二阶",c.Rarity==2),GuiControls.Choice("Rarity/3","三阶",c.Rarity==3))));
        rows.Add(Row("UseAndTags",Label("CardType","使用方式"),
            GuiControls.Segments("Targeting",GuiControls.Choice("Aim","选择目标 · 攻击牌",c.Blueprint?.Targeted==true),
                GuiControls.Choice("NoAim","无需目标 · 技能牌",c.Blueprint?.Targeted!=true)),
            GuiControls.CheckBox("WorkBurnout","焚毁",c.Burnout),GuiControls.CheckBox("WorkRetain","保留",c.Retain)));
        DrawDescription(rows,c,copy);
        rows.Add(GuiControls.Section("Flavor","风味文字"));
        rows.Add(new ViewComponent("WorkNote",ComponentKind.Input,c.Note,accessibleName:"风味文字"));
        if(c.Note.Length>4096)rows.Add(Label("FlavorWarning","风味文字最多可填写 4096 个字符。"));
        ViewComponent? aside=null;
        if(!proofCollapsed)
        {
            var preview=new List<ViewComponent>
            {
                GuiControls.Toolbar("ExampleHeader",GuiControls.Section("Example","实时预览"),Command("ToggleProof","收起")),
                Proof("Proof"),GuiControls.TableRow("PreviewActions",Command("Enlarge","放大查看"))
            };
            Keywords(preview,c);
            aside=GuiControls.List("ProofColumn",preview);
        }
        return GuiControls.Studio("PropertySheet",null,GuiControls.List("Props",rows),aside);
    }

    private static void Keywords(List<ViewComponent> rows,WorkContent content)
    {
        if(!content.Burnout&&!content.Retain)return;
        rows.Add(GuiControls.Section("Keywords","词条说明"));
        if(content.Burnout)rows.Add(Label("Keyword/Burnout","焚毁　使用后，这张牌将移出本场战斗。"));
        if(content.Retain)rows.Add(Label("Keyword/Retain","保留　回合结束时，这张牌留在手中。"));
    }

    private void DrawDescription(List<ViewComponent> rows,WorkContent c,WorkshopCardText? copy)
    {
        bool custom=c.UseCustomDescription,stale=NeedsReview(copy);
        string generated=copy?.Automatic??"";
        bool ready=generated.Length is >0 and <=2048;
        rows.Add(Row("CopyMode",GuiControls.Section("Copy","效果说明"),
            GuiControls.Segments("CopySwitch",GuiControls.Choice("AutoCopy","自动生成",!custom),
                GuiControls.Choice("CustomCopy","自定义",custom))));
        var conflict=TargetConflicts(copy);
        if(conflict.Length>0)
        {
            var trigger=conflict[0].TargetConflictAt;
            rows.Add(Label("TargetConflict",trigger switch
            {
                WorkTrigger.Draw=>"抽到时没有选中目标，请修改节点的作用对象。",
                WorkTrigger.Discard=>"丢弃时没有选中目标，请修改节点的作用对象。",
                _=>conflict.Length+" 处效果仍在使用选中目标，请重新选择作用对象。"
            }));
            var locate=Command("LocateIssue","定位节点");
            rows.Add(trigger==WorkTrigger.Use&&c.Blueprint?.Targeted==false
                ?GuiControls.TableRow("CopyActions",locate,Command("RestoreTarget","恢复选择目标"))
                :GuiControls.TableRow("CopyActions",locate));
            return;
        }
        if(generated.Length==0)
            rows.Add(Label("Unfinished",copy?.Issues.FirstOrDefault() is {} issue?IssueCaption(issue):"效果尚未完成。"));
        else if(!ready)rows.Add(Label("LongCopy","自动说明超过 2048 个字符，请使用简短的自定义说明。"));
        if(custom&&(stale||comparingCopy)&&generated.Length>0)
        {
            if(stale)rows.Add(Label("ReviewWarning","蓝图效果已修改，请核对说明。"));
            rows.Add(GuiControls.TableRow("CompareHead",Label("ManualTitle","当前说明"),Label("AutomaticTitle","自动说明")));
            rows.Add(GuiControls.TableRow("ComparedVersions",Column("CopyPaper/ManualVersion",Label("ManualVersion",c.Description)),
                Column("CopyPaper/AutomaticVersion",Label("AutomaticVersion",generated))));
            rows.Add(GuiControls.TableRow("CopyActions",Command("KeepCopy","保留当前说明"),Label("ActionSpace",""),
                GuiControls.Primary("UseGenerated","使用自动说明",ready)));
        }
        else if(custom)
        {
            rows.Add(new ViewComponent("Description",ComponentKind.Input,c.CustomDescription,accessibleName:"自定义说明"));
            if(string.IsNullOrWhiteSpace(c.Description)||c.Description.Length>2048)
                rows.Add(Label("CopyWarning","请填写 1 至 2048 个字符的卡牌说明。"));
            rows.Add(GuiControls.TableRow("CopyActions",Command("CompareCopy","对照自动说明",generated.Length>0),Label("ActionSpace",""),
                Command("UseGenerated","使用自动稿",ready)));
        }
        else
        {
            if(generated.Length>0)rows.Add(Column("CopyPaper/AutomaticDescription",Label("AutomaticDescription",generated)));
            rows.Add(GuiControls.TableRow("CopyActions",Command("ViewGraph","查看蓝图"),Label("ActionSpace",""),
                Command("CopyGenerated","复制为自定义",ready)));
        }
    }

    private Result<Unit>? CopyCommand(string key)
    {
        var c=draft!.Content;
        switch(key)
        {
            case "ToggleProof":proofCollapsed=!proofCollapsed;return Refresh();
            case "ViewGraph":return Navigate(Page.Graph);
            case "Enlarge":return Navigate(Page.Preview);
            case "AutoCopy":
                comparingCopy=false;
                if(!c.UseCustomDescription)return Refresh();
                c.UseCustomDescription=false;
                return Edited();
            case "CustomCopy":
                if(c.UseCustomDescription)return Refresh();
                c.UseCustomDescription=true;
                comparingCopy=false;
                if(c.CustomDescription.Length==0&&CardText() is {} initial)
                {
                    c.CustomDescription=initial.Automatic.Length<=2048?initial.Automatic:"";
                    c.ReviewedEffects=initial.Effects;
                }
                return Edited();
            case "CompareCopy":comparingCopy=true;return Refresh();
            case "UseGenerated":case "CopyGenerated":case "KeepCopy":
                var copy=CardText();
                if(copy==null||copy.Automatic.Length==0)return Message("请先完成蓝图。");
                if(key!="KeepCopy"&&copy.Automatic.Length>2048)
                    return Message("自动说明过长，请自行编写简短说明。");
                if(key=="UseGenerated")c.UseCustomDescription=false;
                else
                {
                    if(key=="CopyGenerated")c.Description=copy.Automatic;
                    c.ReviewedEffects=copy.Effects;
                }
                comparingCopy=false;
                return Edited();
            case "RestoreTarget":
                if(c.Blueprint?.Targeted!=false||TargetConflicts(CardText()).FirstOrDefault()?.TargetConflictAt!=WorkTrigger.Use)
                    return Message("请重新检查节点的作用对象。");
                c.Blueprint.Targeted=true;
                return Edited();
            case "LocateIssue":
                if(c.Blueprint==null||TargetConflicts(CardText()).FirstOrDefault() is not {} issue)
                    return Message("请重新检查作品。");
                page=editorTab=Page.Graph;
                return FocusNode(c.Blueprint,issue.Path.Split('.')[1]);
            default:return null;
        }
    }
}
