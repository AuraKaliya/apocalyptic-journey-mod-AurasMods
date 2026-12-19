using System;
using System.Linq;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class WorkshopDescriptionChecks
{
    internal static void Run(WorkshopContext context)
    {
        var api=context.Api;
        var copy=(IWorkshopDescriptionApi)api;
        var tools=(IWorkshopBlueprintApi)api;
        var history=context.History;
        var draft=Take(api.OpenDraft(WorkKind.Card,"text",true));
        var editor=Take(history.OpenEditor(draft));
        var c=draft.Content;
        c.Name="护盾后攻击";
        c.Nodes.Clear();c.Edges.Clear();
        c.Art=new PixelArt{Width=1,Height=1,Frames={new PixelFrame{Rgba=new byte[4]}}};
        var graph=c.Blueprint=new WorkBlueprint{Targeted=true};
        var entry=Take(tools.CreateNode("entry.Use","entry"));
        var shield=Take(tools.CreateNode("effect.Shield","shield"));
        shield.Actor="Self";
        shield.Numbers["a"]=new WorkOperand{Filled=true,Value=5};
        var hit=Take(tools.CreateNode("effect.Damage","hit"));
        hit.Actor="Target";hit.Numbers["a"]=new WorkOperand{Filled=true,Value=6};
        graph.Nodes.AddRange(new[]{entry,shield,hit});
        graph.Edges.Add(new WorkEdge{From="entry",To="shield"});
        graph.Edges.Add(new WorkEdge{From="shield",To="hit"});
        var first=Take(copy.InspectCardText(draft));
        Check(first.Automatic=="获得 5 点护盾，对目标造成 6 点普通伤害。"&&first.Effects.Length>0,"单入口自动说明未遵循效果顺序。");
        c.Description="我的手写稿";c.ReviewedEffects=first.Effects;
        hit.X+=80;c.Note="风味";c.Cost=2;c.Art.Frames[0].Rgba[3]=255;
        graph.Edges[0].Waypoints.Add(new WorkWaypoint{X=33,Y=20});
        Check(Take(copy.InspectCardText(draft)).Effects==first.Effects,"调整节点、连线或卡面使手写稿误过期。");
        editor=Take(history.RecordEdit(editor,c,new WorkEditorView()));
        var older=editor;
        hit.Numbers["a"].Value=11;
        var changed=Take(copy.InspectCardText(draft));
        Check(changed.Effects!=c.ReviewedEffects&&changed.Automatic.Contains("11")&&
            Take(copy.DescribeCard(draft))=="我的手写稿","蓝图改动覆盖手写正文或生成结果未更新。");
        editor=Take(history.RecordEdit(editor,c,new WorkEditorView()));
        Check(changed.NeedsReview(editor.Draft.Content)&&
            !((IWorkshopCraftApi)api).CraftEditor(editor,"unreviewed",changed.Effects,c.Description).IsSuccess,
            "未经重新核对的手写稿绕过了制作检查。");
        c.UseCustomDescription=false;
        editor=Take(history.RecordEdit(editor,c,new WorkEditorView()));
        Check(!((IWorkshopCraftApi)api).CraftEditor(older,"superseded",first.Effects,"我的手写稿").IsSuccess,
            "接受了已被下一次编辑替代的制作确认。");
        var opened=Take(history.ResumeLastEditor(WorkKind.Card))!;
        Check(opened.Draft.Content.CustomDescription=="我的手写稿"&&!opened.Draft.Content.UseCustomDescription&&
            Take(copy.DescribeCard(opened.Draft))==changed.Automatic,"重开工作区后丢失私人手写缓冲或自动稿。");
        Check(!WorkFormat.WriteContent(c,localEdit:false).ToString().Contains("我的手写稿")&&
            !WorkFormat.WriteContent(c,true,true).ToString().Contains("我的手写稿"),"未启用正文泄漏到交换或成品。");
        var saved=Take(history.SaveEditor(opened,new WorkEditorView()));
        var reloaded=Take(api.OpenDraft(WorkKind.Card,"text"));
        Check(reloaded.Content.CustomDescription=="我的手写稿"&&reloaded.Content.ReviewedEffects==first.Effects&&
            reloaded.Content.Description==""&&Take(copy.DescribeCard(reloaded))==changed.Automatic,
            "保存自动稿后手写缓冲丢失或成为生效的说明。");
        graph.Targeted=false;c.UseCustomDescription=true;
        Check(Take(api.ValidateDraft(draft)).Any(d=>d.TargetConflictAt==WorkTrigger.Use),"手写说明掩盖无效的目标引用。");
        foreach(var trigger in new[]{WorkTrigger.Draw,WorkTrigger.Discard})
        {
            graph.Nodes[0]=Take(tools.CreateNode("entry."+trigger,"entry"));
            foreach(bool targeted in new[]{false,true})
            {
                graph.Targeted=targeted;
                Check(Take(copy.InspectCardText(draft)).Issues.Any(d=>d.TargetConflictAt==trigger),
                    "抽到、丢弃时引用选中目标的冲突被出牌方式掩盖。");
            }
        }
        graph.Nodes[0]=entry;
        graph.Targeted=true;c.CustomDescription="";
        Check(Take(api.ValidateDraft(draft)).Any(d=>d.Path=="description"),"未填写的自定义说明应保持错误状态。");
        Take(((IWorkLibrary)api).DeleteSavedWork(saved));
    }
}
