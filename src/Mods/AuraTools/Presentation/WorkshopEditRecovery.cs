using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private WorkEditSession? editing;

    // Retain the stored draft and its recovery ledger. A missing named effect or
    // incomplete simple chain must never lock the author out of all other works.
    private Result<Unit> RecoverLibrary(string reason)
    {
        editing=null;recoveredView=null;draft=null;dirty=false;
        pendingSwitch=popup="";page=Page.Library;
        ResetGraphEditor();ResetArtEditor();ResetCandidate();
        return Message(reason);
    }
    private WorkEditorView? recoveredView;

    private WorkEditorView CaptureWorkView()
    {
        var fields = recoveredView == null ? new Dictionary<string,string>(StringComparer.Ordinal) :
            new Dictionary<string,string>(recoveredView.Fields,StringComparer.Ordinal);
        string Val(double n) => n.ToString("R",CultureInfo.InvariantCulture);
        fields["diagram.x"] = Val(diagramX); fields["diagram.y"] = Val(diagramY); fields["diagram.scale"] = Val(diagramScale);
        fields["graph.groupName"] = groupName; CaptureBlueprintView(fields);
        fields["graph.from"] = fromNode; fields["graph.output"] = chosenOutput;
        fields["graph.selected"] = selectedNode; fields["graph.filter"] = filter;
        fields["graph.palettePage"] = Val(palettePage); fields["graph.nodePage"] = Val(nodePage);
        fields["version"] = version; fields["studio.artMode"]=browseArt?"gallery":"draw";
        fields["preview.trigger"] = previewTrigger.ToString();
        fields["art.zoom"]=Val(artViewport.Zoom);fields["art.panX"]=Val(artViewport.PanX);fields["art.panY"]=Val(artViewport.PanY);
        fields["art.grid"]=artViewport.ShowGrid?"1":"0";
        fields["art.frame"] = Val(frame); fields["art.width"] = Val(width); fields["art.height"] = Val(height);
        fields["art.brush"] = brush.ToString("X8",CultureInfo.InvariantCulture); fields["art.tool"] = tool.ToString();
        fields["art.offsetX"] = Val(offsetX); fields["art.offsetY"] = Val(offsetY);
        fields["art.scale"] = Val(scale); fields["art.opacity"] = Val(opacity);
        IEnumerable<string> selection=diagramSelection;
        if(plays.Count>1&&plays[1].PreviousView is {} authorView)
        {
            fields["diagram.x"]=Val(authorView.X);fields["diagram.y"]=Val(authorView.Y);fields["diagram.scale"]=Val(authorView.Scale);
            fields["graph.selected"]=authorView.Node;selection=authorView.Selection;
        }
        return new WorkEditorView { Page = editorTab.ToString(), Selected = selection.OrderBy(k => k,StringComparer.Ordinal).ToList(), Fields = fields };
    }

    private Result<Unit> RestoreWorkEditor(WorkEditSession recovered)
    {
        deletingFragment="";
        ResetArtEditor(); ResetGraphEditor(); ResetCandidate();
        importPage = 0;
        editing = recovered; draft = recovered.Draft; kind = draft.Kind; dirty = recovered.Dirty || recovered.SavedChanged;
        recoveredView = recovered.View;
        var fields = recovered.View.Fields;
        string Field(string name,string fallback = "") => fields.TryGetValue(name,out var value) ? value : fallback;
        double Number(string name,double fallback,double min,double max) =>
            double.TryParse(Field(name),NumberStyles.Float,CultureInfo.InvariantCulture,out var value) && double.IsFinite(value)
                ? Math.Clamp(value,min,max) : fallback;
        page = Enum.TryParse<Page>(recovered.View.Page,out var p) && p is Page.Graph or Page.Art or Page.Card ? p : Page.Card;
        editorTab=page;
        var converted=EnsureBlueprint();
        if(!converted.IsSuccess)return RecoverLibrary("上次编辑的效果暂时无法展开。已保留原稿，可先打开其他作品。");
        var graph = draft.Content.Blueprint;
        var ids = (graph?.Nodes.Select(n => n.Id) ?? draft.Content.Nodes.Select(n => n.Id)).ToHashSet(StringComparer.Ordinal);
        diagramSelection.UnionWith(recovered.View.Selected.Where(ids.Contains));
        selectedNode = Field("graph.selected"); if (!ids.Contains(selectedNode)) selectedNode = diagramSelection.FirstOrDefault() ?? ids.FirstOrDefault() ?? "";
        groupName = Field("graph.groupName"); if (groupName.Length > 128) groupName = "";
        RestoreBlueprintView(fields);
        fromNode = Field("graph.from"); chosenOutput = Field("graph.output");
        var from = graph?.Nodes.FirstOrDefault(n => n.Id == fromNode);
        if (from != null && workshop is IWorkshopBlueprintApi nodes)
        {
            var catalog = nodes.GetNodeCatalog();
            if (!catalog.IsSuccess || !catalog.Value.Any(d => d.TypeId == from.TypeId && d.Ports.Any(port => port.Output && port.Id == chosenOutput)))
                fromNode = chosenOutput = "";
        }
        else fromNode = chosenOutput = "";
        filter = Field("graph.filter"); palettePage = (int)Number("graph.palettePage",0,0,128); nodePage = (int)Number("graph.nodePage",0,0,128);
        diagramX = Number("diagram.x",-20,-10000000,10000000); diagramY = Number("diagram.y",-20,-10000000,10000000);
        diagramScale = Number("diagram.scale",1,.0001,3); restoredDiagramPosition = fields.ContainsKey("diagram.x") && fields.ContainsKey("diagram.y");
        width = (int)Number("art.width",draft.Content.Art?.Width ?? 16,1,128); height = (int)Number("art.height",draft.Content.Art?.Height ?? 16,1,128);
        artViewport.Restore(Number("art.zoom",1,.5,8),Number("art.panX",0,-4,4),Number("art.panY",0,-4,4));
        artViewport.ShowGrid=Field("art.grid","1")=="1";
        frame = (int)Number("art.frame",0,0,Math.Max(0,(draft.Content.Art?.Frames.Count ?? 1)-1));
        if (uint.TryParse(Field("art.brush"),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out var rgba)) brush = rgba;
        if (Enum.TryParse<ArtTool>(Field("art.tool"),out var selectedTool) && Enum.IsDefined(typeof(ArtTool),selectedTool)&&selectedTool!=ArtTool.Move) tool = selectedTool;
        offsetX = (int)Number("art.offsetX",0,-100000,100000); offsetY = (int)Number("art.offsetY",0,-100000,100000);
        scale = (int)Number("art.scale",100,1,1600); opacity = (int)Number("art.opacity",45,0,100);
        version = Field("version","1.0.0"); browseArt = Field("studio.artMode",draft.Content.Art==null?"gallery":"draw")=="gallery";
        previewTrigger = Enum.TryParse<WorkTrigger>(Field("preview.trigger"),out var t) && Enum.IsDefined(typeof(WorkTrigger),t) ? t : WorkTrigger.Use;
        if(!recovered.SavedChanged)return Refresh();
        InvalidateCollection();
        popup="Conflict";
        return Message("作品库已有新修改。当前编辑与最新保存的内容均已保留。");
    }

    private bool restoredDiagramPosition;
    private Result<Unit> MoveWorkHistory(bool redo)
    {
        if (workshop is not IWorkshopEditHistoryApi api || editing == null) return Message("当前没有个人编辑工作区。");
        var result = api.MoveHistory(editing,redo,CaptureWorkView());
        if (!result.IsSuccess) return Fault(result.Error);
        ResetTrial(false); editing = result.Value; draft = editing.Draft; dirty = editing.Dirty || editing.SavedChanged;
        InvalidateCheck(); deletingFragment=""; fromNode = chosenOutput = ""; status = ""; ResetCandidate();
        width = draft.Content.Art?.Width ?? width; height = draft.Content.Art?.Height ?? height;
        frame = Math.Min(frame,Math.Max(0,(draft.Content.Art?.Frames.Count ?? 1) - 1));
        var converted=EnsureBlueprint();
        if(!converted.IsSuccess)return RecoverLibrary("上次编辑的效果暂时无法展开。已保留原稿，可先打开其他作品。");
        if(page==Page.Art)browseArt=draft.Content.Art==null;
        return Refresh();
    }

    private Result<Unit> CheckpointWork()
    {
        if (editing == null || draft == null || workshop is not IWorkshopEditHistoryApi api) return Result<Unit>.Success(Unit.Value);
        if (!scopes.HasLocalPlayer || !author.Equals(scopes.LocalPlayer))
            return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"原本机作者已退出编辑。");
        if (!editing.Draft.Resource.Equals(draft.Resource))
            return Result<Unit>.Failure(CoreErrorCode.Conflict, "当前作品与编辑工作区不匹配，请重新打开此草稿。");
        var result = api.RecordEdit(editing,draft.Content,CaptureWorkView());
        if (!result.IsSuccess)
        {
            // A failed checkpoint cannot become a publishable snapshot. Fetch this same work's
            // authoritative workspace to restore the previous picture and both history stacks.
            var failed = result.Error;
            var saved = workshop.OpenDraft(draft.Kind,draft.LocalId);
            if (!saved.IsSuccess && draft.Revision.Value == 0) saved = workshop.OpenDraft(draft.Kind,draft.LocalId,true);
            if (saved.IsSuccess)
            {
                var prior = api.OpenEditor(saved.Value);
                if (prior.IsSuccess) RestoreWorkEditor(prior.Value);
                else dirty = true;
            }
            else dirty = true;
            status = failed.Message; Refresh();
            return Result<Unit>.Failure(failed);
        }
        editing = result.Value; draft = editing.Draft; recoveredView = editing.View; dirty = editing.Dirty || editing.SavedChanged;
        return Result<Unit>.Success(Unit.Value);
    }
}
