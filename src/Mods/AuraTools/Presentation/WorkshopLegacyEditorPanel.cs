using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private IDisposable? legacyEditPicker;
    private LegacyCardEditorSession? legacyEditPreview;
    private int legacyPreviewPage;

    private void DrawLegacyEditor(List<ViewComponent> rows)
    {
        if(kind!=WorkKind.Card || workshop is not IWorkshopLegacyEditorApi || workshop is not IWorkshopEditHistoryApi)return;
        // Core also cancels without a callback on an account change. A returned handle is only
        // for closing the panel. The original service owns the one-active-request guard.
        rows.Add(Button("OldEditor.Choose","打开旧卡牌编辑记录",!dirty));
        var original=legacyEditPreview;
        if(original==null||!scopes.HasLocalPlayer||!original.Author.Equals(scopes.LocalPlayer))return;
        rows.Add(Label("OldEditor.Origin","旧存储修订 "+original.SourceRevision+"　SHA-256 "+original.SourceSha256));
        if(original.Current==null||original.Baseline==null)
        {
            rows.Add(Label("OldEditor.Empty","旧编辑器当时没有打开作品。"));
            rows.Add(Button("OldEditor.Cancel","关闭旧记录预览"));
            return;
        }
        rows.Add(Label("OldEditor.Card",original.Current.Name+"　原作品 "+original.OriginalId+"　修订 "+original.OriginalRevision));
        rows.Add(Label("OldEditor.Totals","可撤销 "+original.Undo.Count+" 步，可重做 "+original.Redo.Count+" 步。"));
        const int slice=6;
        legacyPreviewPage=Math.Max(0,legacyPreviewPage);
        var details=PreviewEditor(original).Skip(legacyPreviewPage*slice).Take(slice+1).ToArray();
        for(int i=0;i<Math.Min(slice,details.Length);i++)rows.Add(Label("OldEditor.Detail."+i,details[i]));
        rows.Add(Row("OldEditor.Pages",Button("OldEditor.Previous","上一页",legacyPreviewPage>0),
            Button("OldEditor.Next","下一页",details.Length>slice)));
        rows.Add(Label("OldEditor.Target","确认后，使用上方的新作品 ID 建立本人的编辑工作区。旧文本缓冲保存在恢复字段中。"));
        rows.Add(Button("OldEditor.Import","以新 ID 恢复编辑",!dirty&&newId.Trim().Length>0));
        rows.Add(Button("OldEditor.Cancel","关闭旧记录预览"));
    }

    private static IEnumerable<string> PreviewEditor(LegacyCardEditorSession original)
    {
        static string State(string heading,WorkContent data)=>heading+"　"+data.Name+"　费用 "+data.Cost+"　品级 "+data.Rarity+
            "　节点 "+(data.Blueprint?.Nodes.Count??data.Nodes.Count);
        yield return State("当前稿",original.Current!);yield return State("保存基线",original.Baseline!);
        var v=original.Viewport;
        string PageName(int number)=>number switch {0=>"效果节点",1=>"作品信息",2=>"卡面",5=>"生成脚本",6=>"作品库",_=>number.ToString()};
        yield return "原页面　"+PageName(v.Page)+"　上次编辑页　"+PageName(v.EditorPage);
        yield return v.CanApplyGraphView?"原节点视口　("+v.OriginX.ToString("G5")+"，"+v.OriginY.ToString("G5")+")　缩放 "+v.AppliedGraphZoom.ToString("G5"):"打开时按已恢复节点容纳全图";
        yield return "旧像素视口　缩放 "+v.PixelZoom+"　平移 ("+v.PixelPanX+"，"+v.PixelPanY+")　调色板 "+v.PixelColor;
        yield return "节点搜索　"+v.GraphSearch+"　旧类别　"+v.GraphCategory;
        yield return "旧作品库搜索　"+v.LibrarySearch+"　旧模板视图　"+(v.LibraryTemplates?"开":"关");
        yield return "原卡面选择　"+v.ArtworkSelection+"　取自游戏卡图　"+(v.GameArtwork?"是":"否");
        yield return "旧节点面板　目录折叠 "+(v.PaletteCollapsed?"是":"否")+"　属性折叠 "+(v.InspectorCollapsed?"是":"否");
        yield return "旧画布　工具号 "+v.PixelTool+"　网格 "+(v.PixelGrid?"开":"关");
        for(int i=0;i<original.Undo.Count;i++)yield return State("撤销 "+(i+1),original.Undo[i]);
        for(int i=0;i<original.Redo.Count;i++)yield return State("重做 "+(i+1),original.Redo[i]);
        foreach(var id in v.Selection)yield return "原选中节点　"+id;
        foreach(var name in v.CollapsedCategories)yield return "折叠的节点类别　"+name;
        foreach(var p in v.ScrollPositions)yield return "页面滚动　"+p.Key+"　"+p.Value;
        foreach(var p in v.InnerScrollPositions)yield return "区域滚动　"+p.Key+"　"+p.Value;
        foreach(var p in v.PendingInputs)yield return "原未提交输入　"+p.Key+"　"+p.Value;
    }

    private Result<Unit> LegacyEditorAction(string key)
    {
        if(page!=Page.Library||kind!=WorkKind.Card||!scopes.HasLocalPlayer||!author.Equals(scopes.LocalPlayer))
            return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"旧编辑记录已离开原作者的作品库。");
        if(key=="OldEditor.Cancel"){ClearLegacyEditor();return Refresh();}
        if(key=="OldEditor.Previous"||key=="OldEditor.Next"){legacyPreviewPage+=key=="OldEditor.Next"?1:-1;return Refresh();}
        if(dirty) return Message("请先保存或放弃当前草稿。");
        if(key=="OldEditor.Choose" && workshop is IWorkshopLegacyEditorApi files)
        {
            var original=scopes.LocalPlayer;
            var selected=files.ChooseLegacyEditor(result=>{
                legacyEditPicker=null;
                if(!visible || page!=Page.Library || kind!=WorkKind.Card || !scopes.HasLocalPlayer || !scopes.LocalPlayer.Equals(original))return;
                if(!result.IsSuccess){Fault(result.Error);return;}
                legacyEditPreview=result.Value;legacyPreviewPage=0;Message("已读取原件，可以预览并恢复到新工作区。");
            });
            if(!selected.IsSuccess)return Fault(selected.Error);
            legacyEditPreview=null;legacyEditPicker=selected.Value;return Message("选择 CustomCardEditor.json。");
        }
        var preview=legacyEditPreview;
        if(key!="OldEditor.Import" || workshop is not IWorkshopEditHistoryApi history || preview?.Current==null ||
            preview.Baseline==null || !preview.Author.Equals(scopes.LocalPlayer))
            return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请选择本人的旧编辑记录。");
        var fresh=workshop.OpenDraft(WorkKind.Card,newId.Trim(),true);
        if(!fresh.IsSuccess)return Fault(fresh.Error);
        var imported=history.ImportEditor(fresh.Value,new WorkEditArchive(preview.Current,preview.Baseline,preview.Undo,preview.Redo,LegacyEditorImportView.From(preview)));
        if(!imported.IsSuccess)return Fault(imported.Error);
        ClearLegacyEditor();
        status = "已恢复工作区 " + imported.Value.Draft.LocalId + "，保存后可从草稿库打开。";
        return RestoreWorkEditor(imported.Value);
    }

    private void ClearLegacyEditor()
    {legacyEditPicker?.Dispose();legacyEditPicker=null;legacyEditPreview=null;legacyPreviewPage=0;}
}
