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
    private string importAs="";
    private int importPage;
    private void DrawImportDetails(List<ViewComponent> rows,WorkContent content)
    {
        if(content.Art==null&&content.InactiveCanvas!=null)
            rows.Add(Button("AdoptOldCanvas","启用旧像素稿并继续绘制"));
        int count=content.ImportReview.Count+content.OriginalReferences.Count;
        if(count==0)return;
        importPage=Math.Max(0,Math.Min(importPage,(count-1)/6));
        int from=importPage*6;
        rows.Add(Row("ReviewPages",Label("ReviewPrivate","导入参考 · 仅编辑可见"),Button("ReviewBack","上一页",from>0),Button("ReviewNext","下一页",from+6<count)));
        for(int i=from;i<Math.Min(count,from+6);i++)
        {
            if(i<content.ImportReview.Count){rows.Add(Label("ImportReview."+i,content.ImportReview[i]));continue;}
            int slot=i-content.ImportReview.Count;var item=content.OriginalReferences[slot];
            rows.Add(Label("ReviewSource."+i,item.Id+"　"+item.Name+"　"+item.OwnerId+"　"+item.OwnerName+"　"+item.ObservedVersion));
            if(item.Kind=="PublishedStatus")
                rows.Add(Button("RebindStatus/"+slot+"/"+item.ObservedVersion,"采用 "+item.Id+" 的当前来源"));
        }
    }
    private void CloseExchange()
    {workPicker?.Dispose();workPicker=null;importFile=null;importAs="";}
    private void DrawExchange(List<ViewComponent> rows)
    {
        if(workshop is not IWorkshopExchangeApi)return;
        rows.Add(Button("ChooseWorkFile","导入作品或旧设计稿库",workPicker==null&&!dirty));
        if(importFile==null)return;
        rows.Add(Label("FileDigest","文件 SHA-256　"+importFile.Sha256));
        rows.Add(Input("ImportAs",importAs,"另存草稿 ID（留空沿用原 ID）"));
        rows.Add(Button("ExportImportOriginal","导出所选完整原文件"));
        foreach(var e in importFile.Rows)
        {
            string title=e.Name.Length>0?e.Name:"第 "+(e.Index+1)+" 项";
            if(e.Issue.Length>0){rows.Add(Label("FileIssue."+e.Index,title+"　"+e.Issue));continue;}
            string target=importAs.Length==0?e.SuggestedId:importAs;
            string source=e.OriginalRelease.HasValue?"　"+e.OriginalRelease.Value.Version:"";
            rows.Add(Button("ImportWork/"+importFile.Sha256+"/"+e.Index,title+source+"　保存为 "+target,!dirty));
        }
    }
    private Result<Unit>? ExchangeAction(string key,string value)
    {
        if(workshop is not IWorkshopExchangeApi api)return null;
        if(key=="ReviewBack"||key=="ReviewNext"){importPage+=key=="ReviewBack"?-1:1;return Refresh();}
        if(key=="AdoptOldCanvas"&&draft?.Content.InactiveCanvas is PixelArt canvas&&draft.Content.Art==null)
        {
            if(!Editable(canvas,WorkKind.Card))return Message("原像素画布的范围或颜色数据损坏。");
            ResetArtEditor();width=canvas.Width;height=canvas.Height;
            draft.Content.Art=new PixelArt{Width=width,Height=height,Frames=canvas.Frames.Select(f=>new PixelFrame{
                DurationMs=f.DurationMs,Rgba=(byte[])f.Rgba.Clone()}).ToList()};
            page=Page.Art;return Edited();
        }
        if(key.StartsWith("RebindStatus/",StringComparison.Ordinal)&&draft!=null)
        {
            var target=key.Split('/');
            if(target.Length!=3||!int.TryParse(target[1],out int slot)||slot<0||slot>=draft.Content.OriginalReferences.Count)
                return Message("原引用已经变化。");
            var r=draft.Content.OriginalReferences[slot];
            if(r.Kind!="PublishedStatus"||r.ObservedVersion!=target[2])return Message("原引用已经变化。");
            var current=api.CurrentStatusSource(r.Id);if(!current.IsSuccess)return Fault(current.Error);
            if(current.Value==r.ObservedVersion)return Message("此状态仍使用原发布来源。");
            r.ObservedVersion=current.Value;return Edited();
        }
        Result<Unit> PathResult(Result<string> result)=>result.IsSuccess?Message("已导出至 "+result.Value):Fault(result.Error);
        if(key=="ChooseWorkFile")
        {
            if(dirty)return Message("请先保存当前编辑，或在作品信息页放弃编辑。");
            if (workPicker != null) return Message("正在选择作品文件。");
            var original = scopes.LocalPlayer;
            var selected=api.ChooseWorkFile(result=>
            {
                workPicker = null;
                if (!visible || page != Page.Library || !scopes.HasLocalPlayer || !scopes.LocalPlayer.Equals(original)) return;
                if(!result.IsSuccess){Fault(result.Error);return;}
                importFile=result.Value;importAs="";
                Message("已读取 "+result.Value.Rows.Count+" 项。请选择要保存的草稿。");
            });
            if(!selected.IsSuccess)return Fault(selected.Error);
            importFile = null; importAs = ""; workPicker = selected.Value; return Message("请选择作品文件或旧设计稿库。");
        }
        if(key=="ImportAs"){importAs=value.Trim();return Refresh();}
        if(key=="ExportImportOriginal"&&importFile!=null)return PathResult(api.ExportOriginal(importFile));
        if(key=="ExportWork"&&draft!=null)return PathResult(api.ExportDraft(draft));
        if(key=="ExportDraftOriginal"&&draft!=null)return PathResult(api.ExportImportedOriginal(draft));
        if(key.StartsWith("ExportRelease/",StringComparison.Ordinal))
        {
            string id=key.Substring("ExportRelease/".Length);
            var match=browser.Where(b=>b.Sha256==id).ToArray();
            return match.Length==1?PathResult(api.ExportRelease(match[0])):Message("原发布项已变化。");
        }
        if(!key.StartsWith("ImportWork/",StringComparison.Ordinal))return null;
        var parts=key.Split('/');
        if(dirty||importFile==null||parts.Length!=3||parts[1]!=importFile.Sha256||!int.TryParse(parts[2],out int i)||i<0||i>=importFile.Rows.Count)
            return Message("原文件选择已更换或当前草稿尚未保存。");
        var entry=importFile.Rows[i];
        var imported=api.ImportWork(importFile,i,importAs.Length>0?importAs:entry.SuggestedId);
        if(!imported.IsSuccess)return Fault(imported.Error);
        importAs = "";
        return ActivateDraft(imported.Value, "已打开本机草稿 " + imported.Value.LocalId + "　修订 " + imported.Value.Revision);
    }
}
