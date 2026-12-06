using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop;
using static Aura.Product.Tests.Checks;

namespace Aura.Product.Tests;

internal static class WorkshopChecks
{
    private static readonly Version First = new(1, 0, 0);
    private static readonly Version Second = new(2, 0, 0);

    internal static void Run(string root)
    {
        using (var author = new WorkshopContext(root))
        {
            var draft = Take(author.Api.OpenDraft(WorkKind.Card, "alpha", true));
            var open = Take(author.History.OpenEditor(draft));
            var content = open.Draft.Content;
            content.Name = "三次触发";
            content.Description = "使用造成六点伤害，抽到获得三点护盾，丢弃恢复一点生命。";
            content.Burnout = content.Retain = true;
            content.Note = "原生标签";
            content.ImportReview.Add("private-marker");
            content.Nodes.Add(new WorkNode { Id = "hit", Kind = WorkNodeKind.Damage, Amount = 6 });
            content.Edges.Add(new WorkEdge { From = "start", To = "hit" });
            AddTrigger(content, WorkTrigger.Draw, WorkNodeKind.Shield, 3);
            AddTrigger(content, WorkTrigger.Discard, WorkNodeKind.Heal, 1);
            var view = new WorkEditorView { Page = "Graph", Selected = { "hit" } };
            var edited = Take(author.History.RecordEdit(open, content, view));
            Check(edited.Dirty && edited.CanUndo && !edited.CanRedo, "三条流程作为同一次编辑入栈");
            var stale = author.History.SaveEditor(open, view);
            Check(!stale.IsSuccess && stale.Error.Code == CoreErrorCode.StaleRevision, "旧窗口无法覆盖已接受的编辑");
            var undone = Take(author.History.MoveHistory(edited, false, view));
            Check(undone.CanRedo && undone.Draft.Content.Nodes.Count == 1 && undone.Dirty && undone.Draft.Revision.Value == 0, "撤销恢复原始入口，新稿仍待首次保存");
        }

        PublishedResourceRef first, second;
        WorkImportFile selected;
        using (var author = new WorkshopContext(root))
        {
            var resumed = Take(author.History.ResumeLastEditor(WorkKind.Card))!;
            Check(resumed.View.Page == "Graph" && resumed.CanRedo, "重开后保留视图和重做栈");
            var restored = Take(author.History.MoveHistory(resumed, true, resumed.View));
            var saved = Take(author.History.SaveEditor(restored, restored.View));
            Check(!saved.Dirty && saved.CanUndo && saved.Draft.Revision.Value > 0, "草稿与编辑基线原子推进");
            var draft = saved.Draft;
            Preview(author.Api, draft);
            var legacy = WorkFormat.WriteContent(draft.Content);
            legacy.Remove("rarity");
            legacy.Remove("retain");
            var defaults = WorkFormat.ReadContent(legacy, WorkKind.Card);
            Check(defaults.Rarity == 1 && !defaults.Retain && defaults.Burnout, "旧数据仅为允许缺失的字段补默认");

            var release = Take(author.Api.PublishDraft(draft, First));
            first = release.Reference;
            Check(Take(author.Api.PublishDraft(draft, First)).Reference.Equals(first) &&
                Take(author.Resources.ResolveResource(first, author.Runtime)).Descriptor.Policy == ResourceSyncPolicy.SyncFromAllMembers,
                "重复发布复用同一原件，资源按同步所有登记");
            var fields = Take(author.Content.ResolveNative(ContentKind.Card, release.NativeCardId!, author.Runtime)).Effective;
            Check(fields["Tag"] == "Burnout,Retain," && fields["Note"] == "原生标签" &&
                new[] { "UseScript", "DrawScript", "DropScript" }.All(key => fields[key].Length > 0),
                "原生卡表获得三个脚本、焚毁、保留和作者备注");
            var original = File.ReadAllBytes(Take(author.Exchange.ExportRelease(first)));
            var inspected = Take(author.Exchange.InspectWorkFile(original));
            Check(inspected.Rows.Single().OriginalRelease!.Value.Equals(first) && release.Content.ImportReview.Count == 0 &&
                !System.Text.Encoding.UTF8.GetString(original).Contains("private-marker"), "发布导出可核原摘要且剔除本地复核说明");

            var blueprint = (IWorkshopBlueprintApi)author.Api;
            var catalog = Take(blueprint.GetNodeCatalog());
            Check(catalog.Count == 76, "蓝图目录提供完整的 76 种节点");
            draft.Content.Blueprint = Take(blueprint.ConvertGraph(draft));
            draft.Content.Nodes.Clear();
            draft.Content.Edges.Clear();
            Preview(author.Api, draft);
            draft.Content.Name = "三次触发第二版";
            var next = Take(author.Api.SaveDraft(draft));
            var conflict = author.Api.SaveDraft(draft);
            Check(!conflict.IsSuccess && Take(author.Api.OpenDraft(WorkKind.Card, "alpha")).Content.Name == next.Content.Name,
                "过期修订写入失败且保留新稿");
            var tx = Take(author.Operations.BeginOperation(new OperationRequest(author.Runtime, "stage", author.Author, "Publish"))).Transaction!;
            var staged = Take(author.Api.PublishDraft(tx, next, Second));
            Take(author.Operations.Cancel(tx, CancelReason.PrerequisiteLost));
            Check(!author.Api.ReadRelease(staged).IsSuccess && Take(author.Api.ListAvailable(WorkKind.Card)).Single().Equals(first),
                "撤回暂存发布后仍只有旧版可见");
            second = Take(author.Api.PublishDraft(next, Second)).Reference;
            Check(Take(author.Api.ListAvailable(WorkKind.Card)).Single().Equals(second) &&
                Take(author.Api.ReadRelease(first)).Content.Name == "三次触发", "目录切到新版，旧引用仍解析原件");
            selected = Take(author.Exchange.InspectWorkFile(File.ReadAllBytes(Take(author.Exchange.ExportDraft(next)))));
            var imported = Take(author.Exchange.ImportWork(selected, 0, "beta"));
            var repeated = Take(author.Exchange.ImportWork(selected, 0, "beta"));
            var occupied = author.Exchange.ImportWork(inspected, 0, "beta");
            Check(imported.HasImportOriginal && repeated.Revision.Equals(imported.Revision) && !occupied.IsSuccess &&
                occupied.Error.Code == CoreErrorCode.Conflict && Take(author.Api.ListAvailable(WorkKind.Card)).Count == 1,
                "重复导入复用同一私稿，其他文件重名保留原作");
            var again = Take(author.Exchange.InspectWorkFile(File.ReadAllBytes(Take(author.Exchange.ExportDraft(imported)))));
            Check(Take(author.Exchange.ImportWork(again, 0, "gamma")).HasImportOriginal &&
                Take(author.Exchange.InspectWorkFile(File.ReadAllBytes(Take(author.Exchange.ExportImportedOriginal(imported))))).Sha256 == selected.Sha256,
                "连续转存后仍可恢复最初选择的文件");
            CheckEmoji(author);
        }
        using (var owner = new WorkshopContext(root))
        {
            Check(Take(owner.Api.ReadRelease(first)).Content.Name == "三次触发" &&
                Take(owner.Api.ReadRelease(second)).Content.Blueprint != null &&
                Take(owner.Api.ListAvailable(WorkKind.Card)).Single().Equals(second), "重开保留历史原件和当前蓝图版本");
            var editor = Take(owner.History.ResumeLastEditor(WorkKind.Card))!;
            Check(editor.SavedChanged && !owner.History.SaveEditor(editor, editor.View).IsSuccess, "独立写入的新稿与旧工作区相互保护");
        }
        using var other = new WorkshopContext(root, "B");
        Check(!other.Exchange.ImportWork(selected, 0, "copied").IsSuccess && Take(other.Api.ListDrafts(WorkKind.Card)).Count == 0 &&
            Take(other.Api.ListFavoriteEmojis()).Count == 0, "换档后文件选择、草稿和表情收藏按作者隔离");
    }

    private static void AddTrigger(WorkContent body, WorkTrigger trigger, WorkNodeKind effect, int amount)
    {
        string id = trigger.ToString();
        body.Nodes.Add(new WorkNode { Id = id, Kind = WorkNodeKind.Start, Trigger = trigger });
        body.Nodes.Add(new WorkNode { Id = id + "Effect", Kind = effect, Target = SimulationTarget.Self, Amount = amount });
        body.Edges.Add(new WorkEdge { From = id, To = id + "Effect" });
    }

    private static void Preview(IWorkshopApi api, WorkDraft draft)
    {
        BattleSnapshot Run(WorkTrigger trigger)
        {
            var step = Take(((IWorkshopTriggerPreview)api).PreviewTrigger(draft, trigger, null,
                trigger == WorkTrigger.Use ? "target" : null, Array.Empty<string>()));
            if (step.FirstGap != null) throw new InvalidOperationException("三入口预览出现未解析步骤 " + trigger);
            return step.Snapshot;
        }
        var use = Run(WorkTrigger.Use);
        var enemy = use.Units.Single(u => u.InstanceId == "target");
        var draw = Run(WorkTrigger.Draw);
        var discard = Run(WorkTrigger.Discard);
        Check(use.Power == 2 && enemy.Health == 8 && enemy.Shield == 0 &&
            draw.Power == 3 && draw.Units.Single(u => u.InstanceId == "author").Shield == 3 &&
            discard.Power == 3 && discard.Units.Single(u => u.InstanceId == "author").Health == 9,
            (draft.Content.Blueprint == null ? "简单图" : "蓝图") + "使用先扣费破盾，抽到和丢弃分别结算且免扣费");
    }

    private static void CheckEmoji(WorkshopContext context)
    {
        var draft = Take(context.Api.OpenDraft(WorkKind.PixelEmoji, "hello", true));
        var art = draft.Content.Art!;
        art.Frames[0].Rgba[3] = 255;
        art.Frames.Add(new PixelFrame { DurationMs = 300, Rgba = new byte[art.Width * art.Height * 4] });
        var saved = Take(context.Api.SaveDraft(draft));
        var emoji = Take(context.Api.PublishDraft(saved, First));
        Take(context.Api.SetFavoriteEmoji(emoji.Reference, true));
        var exported = Take(context.Exchange.ExportDraft(saved));
        var selected = Take(context.Exchange.InspectWorkFile(File.ReadAllBytes(exported)));
        var copy = Take(context.Exchange.ImportWork(selected, 0, "helloAgain"));
        Check(copy.Content.Art!.Frames[1].Rgba.All(b => b == 0) && copy.Content.Art.Frames[1].DurationMs == 300 &&
            Take(context.Api.ListFavoriteEmojis()).Single().Equals(emoji.Reference), "透明帧与时长往返，收藏指向精确发布版本");
    }
}
