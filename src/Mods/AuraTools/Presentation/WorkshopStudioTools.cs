using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private readonly HashSet<string> favorites = new(StringComparer.Ordinal);
    private readonly List<string> recent = new();
    private IReadOnlyList<WorkSavedFragment>? fragments;
    private string deletingFragment = "";
    private (bool Left, bool Right)? temporarySides;

    private string GraphReturnLabel()
    {
        if (deletingFragment.Length>0) return "取消删除";
        if (fromNode.Length>0) return "取消连线";
        if (inspectorHidden) return "返回妙妙工具";
        return inspector switch
        {
            GraphPane.Parameters=>"返回妙妙工具", GraphPane.Issues=>"关闭检查",
            GraphPane.States when statusConfirm=>"返回选择",
            GraphPane.Practice=>trialPage switch{"Cards"=>"返回牌区","Buffs" or "Order" or "Delete" or "Save"=>"返回场景",
                ""=>"退出试算",_=>"返回试算"}, _=>"返回参数"
        };
    }

    private void InvalidateCheck()
    {
        graphIssues=Array.Empty<WorkDiagnostic>();inspection=null;related.Clear();
        if (inspector==GraphPane.Issues) inspector=GraphPane.Parameters;
    }

    private Result<Unit> SaveStudioDocument()
    {
        if (draft == null || !visible || !scopes.HasLocalPlayer || !author.Equals(scopes.LocalPlayer))
            return Message("请重新打开自己的作品。");
        if (editing != null && workshop is IWorkshopEditHistoryApi saveApi)
        {
            var savedWork = saveApi.SaveEditor(editing,CaptureWorkView());
            InvalidateCollection();
            if(!savedWork.IsSuccess&&savedWork.Error.Code is CoreErrorCode.StaleRevision or CoreErrorCode.Conflict)
            {popup="Conflict";return Message("已保留当前修改。请选择继续编辑、重新载入或另存副本。");}
            if (!savedWork.IsSuccess) return Fault(savedWork.Error);
            editing = savedWork.Value; draft = editing.Draft; dirty = editing.Dirty;
            return Message("已保存「"+WorkName(draft.Content)+"」");
        }
        var saved = workshop.SaveDraft(draft);
        if (!saved.IsSuccess) return Fault(saved.Error);
        draft = saved.Value; dirty = false; return Message("已保存「"+WorkName(draft.Content)+"」");
    }

    private bool FavoriteNode(string typeId) => favorites.Contains(typeId);
    private Result<Unit> ToggleFavorite(string typeId)
    {
        if (!favorites.Remove(typeId)) favorites.Add(typeId);
        return Message(favorites.Contains(typeId) ? "已加入节点收藏。" : "已移出节点收藏。");
    }

    private void RecentNode(string typeId)
    {
        recent.Remove(typeId);
        recent.Insert(0,typeId);
        if (recent.Count>8) recent.RemoveAt(8);
    }

    private void ResetStudioTools()
    {
        fragments=null;
        deletingFragment="";
        temporarySides=null;
        favorites.Clear();
        recent.Clear();
    }

    private Result<Unit> ToggleStudioSides()
    {
        if (temporarySides is {} previous)
        {
            (paletteHidden,inspectorHidden)=previous;
            temporarySides=null;
        }
        else if (paletteHidden && inspectorHidden) paletteHidden=inspectorHidden=false;
        else
        {
            temporarySides=(paletteHidden,inspectorHidden);
            paletteHidden=inspectorHidden=true;
        }
        return Refresh();
    }

    private Result<Unit> ToggleNodeCategory(string category)
    {
        var expanded=nodeCategory.Split(',',StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!expanded.Remove(category)) expanded.Add(category);
        nodeCategory=string.Join(",",expanded);
        if (category=="Fragments") { fragments=null; deletingFragment=""; }
        return Refresh();
    }

    // These recipes share the actual template nodes. An entry belongs to the destination draft.
    private static readonly int[] Combinations={2,3,4,5,6,7,9,11,12};
    private Result<Unit> InsertCombination(int id,IWorkshopBlueprintEditingApi api)
    {
        if(!Combinations.Contains(id))return Message("请选择节点库中的组合。");
        var template=BuildTemplate(id);
        if(!template.IsSuccess)return Fault(template.Error);
        var graph=template.Value;
        var entries=graph.Nodes.Where(n=>n.TypeId.StartsWith("entry.",StringComparison.Ordinal))
            .Select(n=>n.Id).ToHashSet(StringComparer.Ordinal);
        graph.Edges.RemoveAll(e=>entries.Contains(e.From)||entries.Contains(e.To));
        graph.Nodes.RemoveAll(n=>entries.Contains(n.Id));
        var encoded=api.CreateFragment(graph);
        return encoded.IsSuccess?PasteDiagram(encoded.Value,Templates[id]):Fault(encoded.Error);
    }

    private void DrawPersonalFragments(List<ViewComponent> rows)
    {
        if (workshop is not IWorkshopBlueprintEditingApi api) return;
        if(fragments==null)
        {
            var result=api.ListFragments();
            if (!result.IsSuccess) { rows.Add(Label("NoFragments","暂时无法读取个人片段。")); return; }
            fragments=result.Value;
        }
        if (fragments.Count==0) rows.Add(Label("NewFragment","选中节点后，在编辑栏中存为片段。"));
        foreach (var f in fragments)
        {
            if (deletingFragment==f.Id)
            {
                rows.Add(Label("DeleteFragment","删除「"+f.Name+"」？已插入的节点会保留。"));
                rows.Add(GuiControls.TableRow("FragmentChoice",Command("B/Extra/Keep","取消"),GuiControls.Danger("B/Extra/Remove/"+f.Id,"删除")));
            }
            else rows.Add(GuiControls.TableRow("Piece/"+f.Id,
                Command("B/Extra/Paste/"+f.Id,f.Name),Command("B/Extra/Delete/"+f.Id,"删除")));
        }
    }

    private Result<Unit> EditorTool(string key,string value)
    {
        if (draft?.Content.Blueprint is not {} graph) return Message("请重新打开蓝图。");
        if (key=="ZoomIn" || key=="ZoomOut")
            return ZoomAtCenter(key=="ZoomIn"?1.15:1/1.15);
        if (key=="Keep") { deletingFragment="";return Refresh(); }
        if (key.StartsWith("Add/",StringComparison.Ordinal))
            return EditBlueprint("B/Add/"+key.Substring(key.LastIndexOf('/')+1),"");
        if (key.StartsWith("Source/",StringComparison.Ordinal))
        {
            var wire=graph.Edges.FirstOrDefault(e=>e.To==selectedNode&&e.Input==key.Substring(7));
            return wire==null?Message("此连接已改变。"):EditBlueprint("B/Node/"+wire.From,"");
        }
        if (key.StartsWith("Go/",StringComparison.Ordinal))return JumpEntry(graph,key.Substring(3));
        if (workshop is not IWorkshopBlueprintEditingApi api) return Message("当前工作区不支持片段。");
        if (key.StartsWith("Combination/",StringComparison.Ordinal)&&int.TryParse(key.Substring(12),out int preset))
            return InsertCombination(preset,api);
        if (key=="SaveFragment")
        {
            if (diagramSelection.Count==0)return Message("请先选择要保存的节点。");
            var name=groupName.Trim();
            if (name.Length==0)
            {
                var selected=graph.Nodes.FirstOrDefault(n=>diagramSelection.Contains(n.Id));
                name=graph.Groups.FirstOrDefault(g=>g.Id==selected?.Group)?.Name??"";
            }
            if (name.Length==0)return Message("请先填写分组或片段名称。");
            var saved=api.SaveFragment(draft,diagramSelection,name);
            if (!saved.IsSuccess)return Fault(saved.Error);
            fragments=null;
            paletteHidden=false;
            if (!nodeCategory.Split(',').Contains("Fragments")) nodeCategory="Fragments,"+nodeCategory;
            return Message("已保存个人片段「"+saved.Value.Name+"」。");
        }
        var bits=key.Split('/');
        if (bits.Length!=2 || fragments?.FirstOrDefault(f=>f.Id==bits[1]) is not {} fragment)
            return Message("请重新选择个人片段。");
        if(bits[0]=="Delete"){deletingFragment=fragment.Id;return Refresh();}
        if(bits[0]=="Remove" && deletingFragment==fragment.Id)
        {
            var deleted=api.DeleteFragment(fragment.Id);
            deletingFragment="";fragments=null;
            return deleted.IsSuccess?Message("已移除个人片段。"):Fault(deleted.Error);
        }
        if(bits[0]=="Paste")
        {
            var current=api.ListFragments();
            if(!current.IsSuccess)return Fault(current.Error);
            fragments=current.Value;
            if(!fragments.Any(f=>f.Id==fragment.Id&&f.Fragment==fragment.Fragment))
                return Message("片段已变更，请重新选择。");
            return PasteDiagram(fragment.Fragment,fragment.Name);
        }
        return Message("此操作已失效。");
    }

    private Result<Unit> ZoomAtCenter(double factor)
    {
        double next=Math.Clamp(diagramScale*factor,.0001,3);
        diagramX += ViewDiagram.ViewWidth*.5*(1/diagramScale-1/next);
        diagramY += ViewDiagram.ViewHeight*.5*(1/diagramScale-1/next);
        diagramScale=next;
        return Refresh();
    }
}
