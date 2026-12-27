using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation;

internal sealed partial class WorkshopPanel
{
    private CardTemplate[]? templates;
    private CardTemplate[] CatalogTemplates => templates ??=
        workshop is IWorkshopExamples api && api.ListCardTemplates() is { IsSuccess:true } list
            ? list.Value.ToArray() : Array.Empty<CardTemplate>();
    private int TemplateLimit => CatalogTemplates.Length+1;
    private CardTemplate TemplateAt(int i) => CatalogTemplates[i-1];
    private string TemplateKey(int i) => "Template/"+ReleaseKey(TemplateAt(i).Reference);
    private int[] Combinations => Enumerable.Range(1,CatalogTemplates.Length).Where(i=>TemplateAt(i).Combination).ToArray();

    private Result<WorkDraft> CopyTemplate(int i)
    {
        if (i<1 || i>=TemplateLimit || workshop is not IWorkshopExamples api)
            return Result<WorkDraft>.Failure(CoreErrorCode.SourceUnavailable,"此模板暂不可用。");
        var copy=api.CopyExample(TemplateAt(i).Reference);
        if (!copy.IsSuccess || copy.Value.Content.Blueprint==null) return copy;
        foreach (var node in copy.Value.Content.Blueprint.Nodes.Where(n=>n.StatusId.Length!=0))
            if (workshop is not IWorkshopExchangeApi sources || !sources.CurrentStatusSource(node.StatusId).IsSuccess)
                node.StatusId="";
        return copy;
    }

    private Result<Unit> NewBlueprint(int preset)
    {
        Result<WorkDraft> opened;
        if (preset==0)
        {
            if (workshop is not IWorkshopBlueprintApi api) return Message("蓝图编辑暂不可用。");
            var entry=api.CreateNode("entry.Use","n0");
            if (!entry.IsSuccess) return Fault(entry.Error);
            opened=workshop.OpenDraft(WorkKind.Card,"w"+Guid.NewGuid().ToString("N"),true);
            if (!opened.IsSuccess) return Fault(opened.Error);
            var blank=opened.Value.Content;
            blank.Name="未命名卡牌";blank.Description="";blank.Origin="自建";
            blank.Nodes.Clear();blank.Edges.Clear();
            blank.Blueprint=new WorkBlueprint {Targeted=true,Nodes={entry.Value}};
        }
        else opened=CopyTemplate(preset);
        if (!opened.IsSuccess) return Fault(opened.Error);
        var card=opened.Value.Content;
        var statusRead=card.Blueprint!.Nodes.FirstOrDefault(n=>n.TypeId=="value.Read.BuffStacks");
        card.Art=new PixelArt { Width=64, Height=64, Frames={new PixelFrame {Rgba=new byte[64*64*4]}} };
        var activated=ActivateDraft(opened.Value);
        if(!activated.IsSuccess||statusRead==null||statusRead.StatusId.Length!=0)return activated;
        SelectInDiagram(statusRead.Id);
        return Message("请选择要判断的状态，再制作这张卡牌。");
    }
}
