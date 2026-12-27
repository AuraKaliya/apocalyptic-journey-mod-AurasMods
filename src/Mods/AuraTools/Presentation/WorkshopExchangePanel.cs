using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private WorkImportFile? importFile;
    private IDisposable? workPicker;
    private int importPage;
    private void DrawImportDetails(List<ViewComponent> rows,WorkContent content)
    {
        int count=content.ImportReview.Count+content.OriginalReferences.Count;
        if(count==0)return;
        importPage=Math.Max(0,Math.Min(importPage,(count-1)/6));
        int from=importPage*6;
        rows.Add(Row("ReviewPages",Label("ReviewPrivate","导入参考 · 仅编辑可见"),Button("ReviewBack","上一页",from>0),Button("ReviewNext","下一页",from+6<count)));
        for(int i=from;i<Math.Min(count,from+6);i++)
        {
            if(i<content.ImportReview.Count){rows.Add(Label("ImportReview."+i,content.ImportReview[i]));continue;}
            int slot=i-content.ImportReview.Count;var item=content.OriginalReferences[slot];
            if(item.Kind=="PublishedStatus")
            {
                var live=ResolveStatus(item.Id);
                rows.Add(Label("ReviewSource."+i,live==null?"原状态已不可用":live.Name+"　"+StatusOwner(live)));
                if(live!=null)rows.Add(Button("RebindStatus/"+slot+"/"+item.ObservedVersion,"对照「"+live.Name+"」的当前来源"));
            }
            else rows.Add(Label("ReviewSource."+i,item.Name+"　"+item.OwnerName));
        }
    }
    private void CloseExchange()
    {workPicker?.Dispose();workPicker=null;importFile=null;}
    private void DrawExchange(List<ViewComponent> rows)
    {
        if(workshop is not IWorkshopExchangeApi)return;
        rows.Add(Button("ChooseWorkFile","导入作品",!dirty));
        if(importFile==null)return;
        rows.Add(Label("FileSummary","待导入作品　"+importFile.Rows.Count(e=>e.Kind==kind)));

        rows.Add(Button("ExportImportOriginal","导出所选完整原文件"));
        foreach(var e in importFile.Rows.Where(e=>e.Kind==kind))
        {
            string title=e.Name.Length>0?e.Name:"第 "+(e.Index+1)+" 项";
            if(e.Issue.Length>0){rows.Add(Label("FileIssue."+e.Index,title+"　"+e.Issue));continue;}

            string source=e.OriginalRelease.HasValue?"　"+e.OriginalRelease.Value.Version:"";
            rows.Add(Button("ImportWork/"+importFile.Sha256+"/"+e.Index,title+source+"　导入副本",!dirty));
        }
    }
    private Result<Unit>? ExchangeAction(string key,string value)
    {
        if(workshop is not IWorkshopExchangeApi api)return null;
        if(key=="ReviewBack"||key=="ReviewNext"){importPage+=key=="ReviewBack"?-1:1;return Refresh();}
        if(key.StartsWith("RebindStatus/",StringComparison.Ordinal)&&draft!=null)
        {
            var target=key.Split('/');
            if(target.Length!=3||!int.TryParse(target[1],out int slot)||slot<0||slot>=draft.Content.OriginalReferences.Count)
                return Message("原引用已经变化。");
            var r=draft.Content.OriginalReferences[slot];
            if(r.Kind!="PublishedStatus"||r.ObservedVersion!=target[2])return Message("原引用已经变化。");
            var current=api.CurrentStatusSource(r.Id);if(!current.IsSuccess)return Fault(current.Error);
            if(current.Value==r.ObservedVersion)return Message("此状态仍使用原发布来源。");
            var graph=draft.Content.Blueprint;
            var node=graph?.Nodes.FirstOrDefault(n=>n.StatusId==r.Id);
            if(node==null||graph==null)return Message("当前蓝图没有使用此状态。");
            if(!LoadStatusCatalog()||!statusMeta.TryGetValue(r.Id,out var found))return Message("来源已变化，请重新选择状态。");
            page=editorTab=Page.Graph;SelectInDiagram(node.Id);
            Inspect(GraphPane.States);
            statePage=statusCandidates.TakeWhile(item=>item.NativeId!=r.Id).Count()/PageSize;
            visibleSources[r.Id]=current.Value;
            statusChosen=found.Item;
            return StatusAction("Compare",graph);
        }
        Result<Unit> PathResult(Result<string> result)=>result.IsSuccess?Message("已导出至 "+result.Value):Fault(result.Error);
        if(key=="ChooseWorkFile")
        {
            if(dirty)return Message("请先保存当前编辑。");
            var original = scopes.LocalPlayer;
            var selected=api.ChooseWorkFile(result=>
            {
                workPicker = null;
                if (!visible || page != Page.Library || !scopes.HasLocalPlayer || !scopes.LocalPlayer.Equals(original)) return;
                if(!result.IsSuccess){Fault(result.Error);return;}
                importFile=result.Value;
                int matches=result.Value.Rows.Count(e=>e.Kind==kind);
                Message(matches>0?"已读取 "+matches+" 项，请选择要导入的作品。":
                    kind==WorkKind.Card?"没有卡牌作品，表情文件请在「像素表情」中导入。":"没有表情作品，卡牌文件请在「卡牌工坊」中导入。");
            });
            if(!selected.IsSuccess)return Fault(selected.Error);
            importFile = null; workPicker = selected.Value; return Message("请选择作品文件。");
        }
        if(key=="ExportImportOriginal"&&importFile!=null)return PathResult(api.ExportOriginal(importFile));
        if(key=="ExportWork"&&draft!=null)return PathResult(api.ExportDraft(draft));
        if(key=="ExportDraftOriginal"&&draft!=null)return PathResult(api.ExportImportedOriginal(draft));
        if(key.StartsWith("ExportRelease/",StringComparison.Ordinal))
        {
            string id=key.Substring("ExportRelease/".Length);
            var match=browser.Where(b=>ReleaseKey(b)==id).ToArray();
            return match.Length==1?PathResult(api.ExportRelease(match[0])):Message("原发布项已变化。");
        }
        if(!key.StartsWith("ImportWork/",StringComparison.Ordinal))return null;
        var parts=key.Split('/');
        if(dirty||importFile==null||parts.Length!=3||parts[1]!=importFile.Sha256||!int.TryParse(parts[2],out int i)||i<0||i>=importFile.Rows.Count)
            return Message("原文件选择已更换或当前草稿尚未保存。");
        var entry=importFile.Rows[i];
        if(entry.Kind!=kind)return Message("请在对应的工坊中导入这份作品。");
        var imported=api.ImportWork(importFile,i,"w"+Guid.NewGuid().ToString("N"));
        if(!imported.IsSuccess)return Fault(imported.Error);
        CloseExchange();
        return ActivateDraft(imported.Value, "已打开草稿　"+imported.Value.Content.Name);
    }
}
