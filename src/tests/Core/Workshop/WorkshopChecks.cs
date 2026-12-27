using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class WorkshopChecks
{
    private static readonly Version First = new(1, 0, 0);
    private static readonly Version Second = new(2, 0, 0);

    internal static void Run(string root)
    {
        WorkshopTrialChecks.Run(Path.Combine(root,"Trials"));
        CardCollectionChecks.Run(Path.Combine(root,"AuthorCollection"));
        WorkshopArtworkChecks.Run(Path.Combine(root, "CardArtwork"));
        WorkshopBlueprintImportChecks.Run(Path.Combine(root, "BlueprintImport"));
        WorkshopBlueprintEditingChecks.Run(Path.Combine(root, "BlueprintEditing"));
        WorkshopCraftChecks.Run(Path.Combine(root, "CardCraft"));
        using (var author = new WorkshopContext(root))
        {
            var draft = Take(author.Api.OpenDraft(WorkKind.Card, "alpha", true));
            var open = Take(author.History.OpenEditor(draft));
            var content = open.Draft.Content;
            content.Name = "三次触发";
            content.Description = "使用造成六点伤害，抽到获得三点护盾，丢弃恢复一点生命。";
            content.Burnout = content.Retain = true;
            content.Note = "原生标签";
            content.Art = new PixelArt { Width = 1, Height = 1,
                Frames = { new PixelFrame { Rgba = new byte[] { 24, 78, 126, 255 } } } };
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
        static string Image(PublishedResourceRef item) => "AuraWorkshop/" + item.Sha256 + ".png";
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
            var persisted = WorkFormat.ReadContent(WorkFormat.WriteContent(draft.Content), WorkKind.Card);
            Check(persisted.Rarity == draft.Content.Rarity && persisted.Retain && persisted.Burnout,
                "当前草稿往返保留稀有度与原生标签");

            var release = Take(author.Api.PublishDraft(draft, First));
            first = release.Reference;
            Check(Take(author.Api.PublishDraft(draft, First)).Reference.Equals(first) &&
                Take(author.Resources.ResolveResource(first, author.Runtime)).Descriptor.Policy == ResourceSyncPolicy.SyncFromAllMembers,
                "重复发布复用同一原件，资源按同步所有登记");
            var published = Take(author.Content.ResolveNative(ContentKind.Card, release.NativeCardId!, author.Runtime));
            Check(published.Source==ContentSource.Workshop&&published.Id.Provider.Equals(release.Reference.Id.Provider),
                "Workshop card category must be independent of its authoring provider");
            var fields = published.Effective;
            var recorded=author.RecordWorkImage(fields["Icon"],release.NativeCardId!)!;
            Check(author.MatchesWorkImage(fields["Icon"],recorded)&&author.RecordWorkImage(fields["Icon"],"card_1")==null,
                "创作卡录制只接受该实牌身份对应的作品图");
            recorded.Version="0.0";
            Check(!author.MatchesWorkImage(fields["Icon"],recorded),"回放不能凭相同路径借用不同版本的创作卡图");
            Check(fields["Icon"] == Image(first) && author.HasWorkshopImage(fields["Icon"]) &&
                !author.HasWorkshopImage("Raw:" + fields["Icon"]) && !author.HasWorkshopImage("Mods/AuraTools/" + fields["Icon"]) &&
                !author.HasWorkshopImage("AuraWorkshop/" + first.Sha256 + ".jpg"),
                "只有正式发布的投影图像可按原身份加载，拒绝路径替换");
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
            draft.Content.Art!.Frames[0].Rgba[0] = 190;
            var next = Take(author.Api.SaveDraft(draft));
            var conflict = author.Api.SaveDraft(draft);
            Check(Take(author.Api.ListDrafts(WorkKind.Card)).Single(s=>s.LocalId=="alpha").Name==next.Content.Name,
                "草稿改名和索引同时生效，过期写入不能改回旧标题");
            var sameTitle=Take(author.Api.OpenDraft(WorkKind.Card,"otherTitle",true));
            sameTitle.Content.Name=next.Content.Name;
            Take(author.Api.SaveDraft(sameTitle));
            Check(Take(author.Api.ListDrafts(WorkKind.Card)).Where(s=>s.Name==next.Content.Name)
                .Select(s=>s.LocalId).SequenceEqual(new[]{"alpha","otherTitle"}),"同名草稿保持独立身份和稳定次序");
            Check(!conflict.IsSuccess && Take(author.Api.OpenDraft(WorkKind.Card, "alpha")).Content.Name == next.Content.Name,
                "过期修订写入失败且保留新稿");
            Check(!author.Api.PublishDraft(next,Second).IsSuccess,"转成蓝图后的手稿须重新核对，普通发布不能绕过确认");
            next.Content.ReviewedEffects=Take(((IWorkshopDescriptionApi)author.Api).InspectCardText(next)).Effects;
            next=Take(author.Api.SaveDraft(next));
            var tx = Take(author.Operations.BeginOperation(new OperationRequest(author.Runtime, "stage", author.Author, "Publish"))).Transaction!;
            var staged = Take(author.Api.PublishDraft(tx, next, Second));
            Check(!author.HasWorkshopImage(Image(staged)), "暂存作品没有发放可见卡图");
            Take(author.Operations.Cancel(tx, CancelReason.PrerequisiteLost));
            Check(!author.Api.ReadRelease(staged).IsSuccess && Take(author.Api.ListAvailable(WorkKind.Card)).Single().Equals(first),
                "撤回暂存发布后仍只有旧版可见");
            second = Take(author.Api.PublishDraft(next, Second)).Reference;
            Check(author.HasWorkshopImage(Image(first)) && author.HasWorkshopImage(Image(second)) && Image(first) != Image(second),
                "切换版本保留历史实牌与当前实牌的独立图像");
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
            CheckBlueprintBranches(author.Api);
            CheckEmoji(author);
        }
        var owner = new WorkshopContext(root);
        using (owner)
        {
            Check(owner.HasWorkshopImage(Image(first)) && owner.HasWorkshopImage(Image(second)),
                "重新打开时历史卡图与当前卡图均可按原件回放");
            Check(Take(owner.Api.ReadRelease(first)).Content.Name == "三次触发" &&
                Take(owner.Api.ReadRelease(second)).Content.Blueprint != null &&
                Take(owner.Api.ListAvailable(WorkKind.Card)).Single().Equals(second), "重开保留历史原件和当前蓝图版本");
            var editor = Take(owner.History.ResumeLastEditor(WorkKind.Card))!;
            Check(editor.SavedChanged && !owner.History.SaveEditor(editor, editor.View).IsSuccess, "独立写入的新稿与旧工作区相互保护");
        }
        Check(!owner.HasWorkshopImage(Image(first)) && !owner.HasWorkshopImage(Image(second)), "结束时释放整批作品图像索引");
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

    private static void CheckBlueprintBranches(IWorkshopApi api)
    {
        var palette = (IWorkshopBlueprintApi)api;
        WorkBlueprintNode Node(string type, string id, int? amount = null)
        {
            var node = Take(palette.CreateNode(type, id));
            if (amount.HasValue) node.Numbers["a"] = new WorkOperand { Filled = true, Value = amount.Value };
            return node;
        }
        WorkDraft Card(string id, string description, WorkBlueprint graph)
        {
            var draft = Take(api.OpenDraft(WorkKind.Card, id, true));
            draft.Content.Name = id;
            draft.Content.Description = description;
            draft.Content.Cost = 1;
            draft.Content.Nodes.Clear();
            draft.Content.Edges.Clear();
            draft.Content.Blueprint = graph;
            Check(Take(api.ValidateDraft(draft)).Count == 0, id + " 蓝图通过编译");
            return draft;
        }

        var pick = Node("effect.SelectFromDeck", "pick", 1);
        var guard = Node("effect.Shield", "guard", 3);
        pick.Group = guard.Group = "post";
        pick.X = 100;
        guard.X = 300;
        pick.Y = guard.Y = 25;
        var choice = Card("drawGuard", "从抽牌堆选一张牌加入手牌，随后获得三点护盾。", new WorkBlueprint
        {
            Targeted = false,
            Nodes = { Node("entry.Use", "use"), pick, guard },
            Groups = { new WorkBlueprintGroup { Id = "post", Name = "选择与护盾", Collapsed = true } },
            Edges = { new WorkEdge { From = "use", To = "pick" }, new WorkEdge { From = "pick", To = "guard" } }
        });
        CheckClipboard((IWorkshopBlueprintEditingApi)api, choice);
        var empty = Take(api.PreviewCard(choice, null, null, Array.Empty<string>()));
        var snapshot = empty.Snapshot;
        Check(empty.FirstGap == null && snapshot.DrawCount == 0 && snapshot.Power == 2 && snapshot.DiscardCount == 1 &&
            snapshot.Units.Single(u => u.InstanceId == "author").Shield == 3, "空牌堆跳过选牌，扣费后获得护盾并归弃");
        var occupied = new BattleSnapshot(snapshot.Battle, snapshot.Player, snapshot.Revision, snapshot.ActorUnitId,
            true, 3, 1, 0, snapshot.Hand, snapshot.Units, snapshot.Boundary);
        var wait = Take(api.PreviewCard(choice, occupied, null, Array.Empty<string>()));
        Check(wait.FirstGap?.Operation == "pick" && wait.Snapshot.DrawCount == 1 && wait.Snapshot.Hand.Count == 0 &&
            wait.Snapshot.DiscardCount == 0 && wait.Snapshot.Units.Single(u => u.InstanceId == "author").Shield == 3,
            "有牌但缺选择时停在选牌节点，保留牌堆和原护盾，不执行后续步骤");

        var random = Card("randomGuard", "对随机敌人造成六点伤害，无敌人时获得三点护盾。", new WorkBlueprint
        {
            Targeted = false,
            Nodes = { Node("entry.Use", "use"), Node("node.PickEnemy", "sample"),
                Node("effect.Damage", "hit", 6), Node("effect.Shield", "guard", 3) },
            Edges =
            {
                new WorkEdge { From = "use", To = "sample" },
                new WorkEdge { From = "sample", Output = "then", To = "hit" },
                new WorkEdge { From = "sample", Output = "result", To = "hit", Input = "object" },
                new WorkEdge { From = "sample", Output = "else", To = "guard" }
            }
        });
        var missing = Take(api.PreviewCard(random, null, null, Array.Empty<string>()));
        Check(missing.FirstGap?.Operation == "sample" && missing.UsedRandomInputs.Count == 0 &&
            missing.Snapshot.Units.Single(u => u.InstanceId == "target") is { Health: 12, Shield: 2 },
            "有候选却缺随机输入时停在抽样节点，不执行伤害");
        var hit = Take(api.PreviewCard(random, null, null, new[] { "target" }));
        Check(hit.FirstGap == null && hit.UsedRandomInputs.SequenceEqual(new[] { "target" }) &&
            hit.Snapshot.Units.Single(u => u.InstanceId == "target") is { Health: 8, Shield: 0 } &&
            hit.Snapshot.Units.Single(u => u.InstanceId == "author").Shield == 0, "使用一次指定抽样，先破盾再扣血");
        var noEnemy = new BattleSnapshot(snapshot.Battle, snapshot.Player, snapshot.Revision, snapshot.ActorUnitId,
            true, 3, 0, 0, snapshot.Hand, snapshot.Units.Where(u => u.InstanceId != "target"), snapshot.Boundary);
        var fallback = Take(api.PreviewCard(random, noEnemy, null, Array.Empty<string>()));
        Check(fallback.FirstGap == null && fallback.UsedRandomInputs.Count == 0 &&
            fallback.Snapshot.Units.Single(u => u.InstanceId == "author").Shield == 6,
            "无敌人时直接走空分支，原有三点护盾再增加三点，不消耗抽样");
    }

    private static void CheckClipboard(IWorkshopBlueprintEditingApi api, WorkDraft draft)
    {
        var ids = new[] { "use", "pick", "guard" };
        var before = Take(api.CopyNodes(draft, ids));
        var fragment = Take(api.CopyNodes(draft, new[] { "pick", "guard" }));
        var seen = ids.ToHashSet(StringComparer.Ordinal);
        var groups = new[] { "post" }.ToHashSet(StringComparer.Ordinal);
        for (int i = 0; i < 2; i++)
        {
            var paste = Take(api.PasteNodes(draft, fragment, 30, -5));
            var added = paste.Graph.Nodes.Where(n => paste.Inserted.Contains(n.Id)).ToArray();
            var pick = added.Single(n => n.TypeId == "effect.SelectFromDeck");
            var guard = added.Single(n => n.TypeId == "effect.Shield");
            Check(paste.Inserted.Count == 2 && paste.Inserted.All(seen.Add) && added.Length == 2 &&
                pick.X == 130 && guard.X == 330 && pick.Y == 20 && guard.Y == 20 &&
                pick.Group == guard.Group && groups.Add(pick.Group) && paste.Graph.Groups.Count == 2 &&
                paste.Graph.Groups.Single(g => g.Id == pick.Group) is { Name: "选择与护盾", Collapsed: true } &&
                guard.Numbers["a"].Value == 3, "每次粘贴均换新节点和分组身份，保留偏移、折叠态与效果数值");
            Check(paste.Graph.Edges.Count == 3 &&
                paste.Graph.Edges.Any(e => e.From == pick.Id && e.To == guard.Id && e.Output == "next" && e.Input == "in") &&
                paste.Graph.Edges.All(e => paste.Inserted.Contains(e.From) == paste.Inserted.Contains(e.To)),
                "内部连线改用新节点和原端口，不跨接原图");
        }
        Check(!api.PasteNodes(draft, before, 0, 0).IsSuccess, "已有使用入口时拒绝重复入口");
        Check(!api.PasteNodes(draft, fragment.Replace("effect.SelectFromDeck", "effect.Unknown"), 0, 0).IsSuccess &&
            !api.PasteNodes(draft, fragment.Replace("\"Version\":2", "\"Version\":99"), 0, 0).IsSuccess,
            "拒绝未知节点和不支持的剪贴片段版本");
        Check(!api.PasteNodes(draft, fragment, double.NaN, 0).IsSuccess &&
            !api.PasteNodes(draft, fragment, 0, double.PositiveInfinity).IsSuccess &&
            !api.PasteNodes(draft, fragment, 1000000, 0).IsSuccess, "拒绝非有限坐标和偏移后越界的节点");
        Check(Take(api.CopyNodes(draft, ids)) == before && draft.Content.Blueprint!.Nodes.Count == 3 &&
            draft.Content.Blueprint.Groups.Count == 1 && draft.Content.Blueprint.Edges.Count == 2,
            "成功与失败的粘贴均不修改原草稿");
    }

    private static void CheckEmoji(WorkshopContext context)
    {
        var draft = Take(context.Api.OpenDraft(WorkKind.PixelEmoji, "hello", true));
        var art = draft.Content.Art!;
        Check(art.Width==24&&art.Height==24&&art.Frames.Count==1,"新建表情从单帧 24×24 透明画布开始");
        art.Frames[0].Rgba[3] = 255;
        art.Frames.Add(new PixelFrame { DurationMs = 300, Rgba = new byte[art.Width * art.Height * 4] });
        var saved = Take(context.Api.SaveDraft(draft));
        var emoji = Take(context.Api.PublishDraft(saved, First));
        Check(!context.HasWorkshopImage("AuraWorkshop/" + emoji.Reference.Sha256 + ".png"), "表情原件不得冒用卡图身份");
        Take(context.Api.SetFavoriteEmoji(emoji.Reference, true));
        var exported = Take(context.Exchange.ExportDraft(saved));
        var selected = Take(context.Exchange.InspectWorkFile(File.ReadAllBytes(exported)));
        var copy = Take(context.Exchange.ImportWork(selected, 0, "helloAgain"));
        Check(copy.Content.Art!.Frames[1].Rgba.All(b => b == 0) && copy.Content.Art.Frames[1].DurationMs == 300 &&
            Take(context.Api.ListFavoriteEmojis()).Single().Equals(emoji.Reference), "透明帧与时长往返，收藏指向精确发布版本");
    }
}
