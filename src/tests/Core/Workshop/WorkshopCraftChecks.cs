using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Aura.Core.Api.Workshop;
using Aura.Core.State.Files;
using Aura.Core.Workshop;
using Aura.Core.Workshop.Graph;
using Aura.Core.Networking.Commands;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class WorkshopCraftChecks
{
    private sealed class Account : IWorkshopWarehouse
    {
        internal readonly Dictionary<string, string> Receipts = new();
        internal readonly List<string> Cards = new();
        internal bool Fail;
        internal string Attempt = "";
        public IReadOnlyDictionary<string, string> Variables(string author) =>
            author == "A" ? Receipts : throw new InvalidOperationException("账号已更换");
        public void Deposit(string author, string nativeId, string receipt, string value)
        {
            Attempt = nativeId;
            if (Fail) throw new IOException("仓库写入中断");
            Receipts.Add(receipt, value);
            Cards.Add(nativeId);
        }
    }

    internal static void Run(string root)
    {
        CheckRedirectLifetime();
        var account = new Account();
        string card, icon;
        WorkDraft draft;
        using (var editor = new WorkshopContext(root))
        {
            editor.AttachWarehouse(account);
            var crafts = (IWorkshopCraftApi)editor.Api;
            var palette = (IWorkshopBlueprintApi)editor.Api;
            var copy = (IWorkshopDescriptionApi)editor.Api;
            draft = Take(editor.Api.OpenDraft(WorkKind.Card, "personal", true));
            var content = draft.Content;
            content.Name = "第一张卡";
            content.Cost = 1;
            content.Art = new PixelArt
            {
                Width = 1, Height = 1, Frames = { new PixelFrame { Rgba = new byte[]{ 2, 24, 100, 255 } } }
            };
            content.Nodes.Clear();
            content.Blueprint = new WorkBlueprint { Targeted = true };
            var entry = Take(palette.CreateNode("entry.Use", "start"));
            var damage = Take(palette.CreateNode("effect.Damage", "hit"));
            damage.Actor = "Target";
            damage.Numbers["a"] = new WorkOperand { Filled = true, Value = 6 };
            content.Blueprint.Nodes.Add(entry);
            content.Blueprint.Nodes.Add(damage);
            Check(!copy.DescribeCard(draft).IsSuccess && !crafts.CraftCard(draft, "one").IsSuccess &&
                account.Cards.Count == 0 && account.Receipts.Count == 0,
                "断开的蓝图不占用制作回执、不发牌");
            content.Blueprint.Edges.Add(new WorkEdge { From = entry.Id, To = damage.Id });
            string description = Take(copy.DescribeCard(draft));
            Check(description == "对目标造成 6 点普通伤害。" && content.Description == "",
                "自动说明来自实际执行流程，不污染草稿");
            damage.Numbers["a"].Value = 12;
            Check(Take(copy.DescribeCard(draft)).Contains("12 点"), "效果改动后预览重算");
            WorkshopDescriptionChecks.Run(editor);
            content.Description = "由玩家编写。";
            damage.Numbers["a"].Value = 6;
            Check(Take(copy.DescribeCard(draft)) == content.Description, "新数值不能覆盖手写说明");
            content.Description = "";
            account.Fail = true;
            Check(!crafts.CraftCard(draft, "one").IsSuccess && account.Attempt.Length != 0 &&
                !editor.Content.ResolveNative(ContentKind.Card, account.Attempt, editor.Runtime).IsSuccess,
                "账号写入失败撤下临时投影");
            account.Fail = false;
            card = Take(crafts.CraftCard(draft, "one"));
            var fields = Take(editor.Content.ResolveNative(ContentKind.Card, card, editor.Runtime)).Effective;
            icon = fields["Icon"];
            var face = WorkshopCardFace.Fields(content, true, card, icon);
            face["Description"] = description;
            Check(face.All(pair => pair.Value == fields[pair.Key]) && !face.Keys.Any(k => k.EndsWith("Script")) &&
                fields["PackBelong"] == WorkFormat.HistoryPack && fields["UseScript"].Contains("BlueprintExecution.Begin") &&
                fields["Type"] == "攻击牌" && fields["Expend"] == "1" && editor.HasWorkshopImage(icon),
                "成品与无执行能力的预览同源，正式原生脚本接入蓝图战斗入口");
            Check(account.Cards.Single() == card && Take(editor.Api.ListDrafts(WorkKind.Card)).Count == 0 &&
                Take(editor.Api.ListAvailable(WorkKind.Card)).Count == 0 &&
                !Take(editor.Content.GetCardTable(new ContentQuery(editor.Runtime))).Rows.Any(row => row.NativeId == card),
                "未保存作品可直接入库，制作不保存、不发布、不进常规卡池");
            Check(Take(crafts.CraftCard(draft, "one")) == card && account.Cards.Count == 1 &&
                Take(crafts.CraftCard(draft, "two")) == card && account.Cards.Count == 2,
                "相同制作只发一次，主动再制产生第二张物品牌");
            content.Name = "后来改名";
            var changed = crafts.CraftCard(draft, "one");
            Check(!changed.IsSuccess && changed.Error.Code == CoreErrorCode.Conflict && account.Cards.Count == 2 &&
                Take(editor.Content.ResolveNative(ContentKind.Card, card, editor.Runtime)).Effective["Name"] == "第一张卡",
                "编辑草稿不改已有成品，异载重发被拒绝");
            content.Name = "第一张卡";
            var drawing = content.Art;
            var originalIcon = content.GameIcon;
            content.Art = null;
            content.GameIcon = "Icon/Card/Example";
            var privateCard = Take(crafts.CraftCard(draft, "privateArt"));
            var hidden = Take(editor.Content.ResolveNative(ContentKind.Card, privateCard, editor.Runtime));
            Check(hidden.Effective["Icon"]==content.GameIcon &&
                ((IWorkshopArtworkApi)editor.Api).PreviewCardArt(new WorkshopArtworkItem(privateCard,content.GameIcon,
                    hidden.Name,ArtworkOrigin.Game,"游戏主体",new[]{hidden.Name},hidden.Revision+"/"),64).Error.Code ==
                CoreErrorCode.StaleRevision, "私有成品可按实例读取，但不能绕过普通目录取得素材");
            content.Art = drawing;
            content.GameIcon = originalIcon;
        }
        account.Cards.Clear();
        using (var restored = new WorkshopContext(root))
        {
            restored.AttachWarehouse(account);
            Check(Take(restored.Content.ResolveNative(ContentKind.Card, card, restored.Runtime)).Effective["Icon"] == icon &&
                restored.HasWorkshopImage(icon) && Take(restored.Api.ListAvailable(WorkKind.Card)).Count == 0 &&
                Take(((IWorkshopCraftApi)restored.Api).CraftCard(draft, "one")) == card && account.Cards.Count == 0,
                "重开恢复离开仓库的旧定义与卡图，已消费卡牌不重发");
            var saved = Take(restored.Api.SaveDraft(draft));
            var published = Take(restored.Api.PublishDraft(saved, new Version(2, 1, 0)));
            Check(saved.Content.Description.Length == 0 &&
                published.Content.Description == Take(restored.Content.ResolveNative(ContentKind.Card, card, restored.Runtime)).Effective["Description"] &&
                published.NativeCardId != card && account.Cards.Count == 0 &&
                Take(restored.Api.ListAvailable(WorkKind.Card)).Single().Equals(published.Reference),
                "发布和入库分别冻结同一张卡的说明，草稿保留自动模式，发布不制作实牌");
        }
        using (var peer = new WorkshopContext(root))
        {
            var shared = Take(peer.Api.ReadRelease(Take(peer.Api.ListAvailable(WorkKind.Card)).Single()));
            Check(peer.DeliverySource(card) == null, "作者索引中的同版发布不能自行取得房间共享资格");
            peer.SetRoom(new[] { Take(peer.Resources.ResolveResource(shared.Reference, peer.Runtime)) });
            Check(!peer.Content.ResolveNative(ContentKind.Card, card, peer.Runtime).IsSuccess &&
                peer.DeliverySource(card) == shared.NativeCardId && peer.DeliverySource(card + "other") == null,
                "未挂载个人仓库的一端只可从完全相同的已发布原件复核战斗步骤");
            CheckRemoteAdmission(peer, card);
            peer.SetRoom(null);
            Check(peer.DeliverySource(card) == null, "离开房间后即使本地仍生效同版发布也不可代验");
        }
        CheckDependencies(Path.Combine(root, "DependentCards"), draft);
        using var other = new WorkshopContext(root, "B");
        other.AttachWarehouse(account);
        Check(!other.Content.ResolveNative(ContentKind.Card, card, other.Runtime).IsSuccess &&
            !((IWorkshopCraftApi)other.Api).CraftCard(draft, "three").IsSuccess && account.Cards.Count == 0,
            "其他作者不能恢复或代制私有成品");
    }

    private static void CheckDependencies(string root, WorkDraft template)
    {
        var account = new Account();
        string independent, dependent, index;
        PublishedResource first, second, ingredient;
        using (var author = new WorkshopContext(root, initialWarehouse: account))
        {
            var emoji = Take(author.Api.OpenDraft(WorkKind.PixelEmoji, "art", true));
            emoji.Content.Art!.Frames[0].Rgba[3] = 255;
            var asset = Take(author.Api.PublishDraft(Take(author.Api.SaveDraft(emoji)), new Version(1, 0, 0)));
            ingredient = Take(author.Resources.ResolveResource(asset.Reference, author.Runtime));
            var draft = Take(author.Api.OpenDraft(WorkKind.Card, "dependent", true));
            draft.Content.Name = "带依赖的成品";
            draft.Content.Nodes.Clear();
            draft.Content.Blueprint = template.Content.Blueprint;
            draft.Content.Art = template.Content.Art;
            var crafts = (IWorkshopCraftApi)author.Api;
            independent = Take(crafts.CraftCard(draft, "independent"));
            draft.Content.Dependencies.Add(asset.Reference);
            dependent = Take(crafts.CraftCard(draft, "dependent"));
            var saved = Take(author.Api.SaveDraft(draft));
            var a = Take(author.Api.PublishDraft(saved, new Version(1, 0, 0)));
            var b = Take(author.Api.PublishDraft(saved, new Version(2, 0, 0)));
            first = Take(author.Resources.ResolveResource(a.Reference, author.Runtime));
            second = Take(author.Resources.ResolveResource(b.Reference, author.Runtime));
            index = Path.Combine(root, SystemFileStore.Relative("Core.Workshop",
                new SystemFileId(WorkshopFiles.Index, "library", author.Author)));
        }
        using (var restarted = new WorkshopContext(root, initialWarehouse: account))
        {
            Check(restarted.Content.ResolveNative(ContentKind.Card, dependent, restarted.Runtime).IsSuccess &&
                restarted.Content.ResolveNative(ContentKind.Card, independent, restarted.Runtime).IsSuccess &&
                account.Cards.Count == 2, "仓库先挂载，待包和作者发布索引恢复后重建含本人依赖的私有成品，不重复发牌");
        }
        using (var early = new WorkshopContext(root, initialWarehouse: account, earlyProfile: true))
        {
            Check(early.Content.ResolveNative(ContentKind.Card, dependent, early.Runtime).IsSuccess && account.Cards.Count==2,
                "作者先于提供者载入时，挂接仓库须恢复该作者的已发布依赖");
        }
        using (var peer = new WorkshopContext(root, "B"))
        {
            var archive = new[] { first, second, ingredient };
            Check(peer.DeliverySource(dependent) == null, "其他作者留存的历史原件不产生跨端资格");
            peer.SetRoom(archive, new[] { ingredient.Identity });
            Check(peer.DeliverySource(dependent) == null, "仅在房间依赖中存在的版本不授予共享根资格");
            peer.SetRoom(archive, new[] { first.Identity });
            Check(peer.DeliveryProgram(dependent)?.Item.Identity.Equals(first.Identity) == true,
                "同内容发布多版时只使用房间明确选择的第一版");
            peer.SetRoom(archive, new[] { second.Identity });
            Check(peer.DeliveryProgram(dependent)?.Item.Identity.Equals(second.Identity) == true,
                "房间更换同内容版本后按本次选中的版本复核");
            peer.SetRoom(new[] { second });
            Check(peer.DeliverySource(dependent) == null, "房间缺少原件依赖时不接受留存的同版缓存");
            peer.SetRoom(archive, new[] { first.Identity });
            Check(peer.DeliveryProgram(dependent)?.Item.Identity.Equals(first.Identity) == true,
                "恢复依赖后可重选已核验的原版");
            peer.SetRoom(Array.Empty<PublishedResource>());
            Check(peer.DeliverySource(dependent) == null, "当前房间撤回作品后不得借用旧资格");
        }
        Check(File.Exists(index), "独立测试目录中存在待检验的作者索引");
        File.WriteAllText(index, "{");
        using var damaged = new WorkshopContext(root, initialWarehouse: account);
        Check(damaged.Content.ResolveNative(ContentKind.Card, independent, damaged.Runtime).IsSuccess &&
            !damaged.Content.ResolveNative(ContentKind.Card, dependent, damaged.Runtime).IsSuccess &&
            account.Cards.Count == 2, "发布索引受损时恢复无依赖成品，有依赖的成品等待来源恢复");
    }

    private static void CheckRemoteAdmission(WorkshopContext peer, string card)
    {
        var room = new NetworkMembership("room", 6, "host", "host", new[]{ "host", "player", "target" }, true);
        var order = new BlueprintOrder
        {
            Generation = 6, Room = "room", Battle = "fight", Phase = "Player", Source = "player", Writer = "target",
            Target = "target", Card = card, Node = "hit", Trigger = "Use", Method = "OnlineDamage",
            Serial = 1, Activation = Guid.NewGuid().ToString("N"), SourceStamp = new string('a',64),
            TargetStamp = new string('b',64), Input = 6, Args = new[]{ "6", card, "player", "Normal" }
        };
        order.Id = order.Key();
        Check(BlueprintAdmission.Bound(order, room, "fight") && !BlueprintAdmission.Bound(order, room, "later") &&
            BlueprintAdmission.Refusal(order, true, peer.DeliveryProgram) == null, "跨端原节点先核对房间、战斗和实际程序");
        order.Generation++;
        Check(!BlueprintAdmission.Bound(order,room,"fight"), "原成员代次失效，不进入作品检查");
        order.Generation--;
        order.Card = card + "other";
        order.Args = new[]{ "6" };
        foreach (var method in new[]{ "ChangeHp", "ChangeDefence" })
        {
            order.Method = method;
            var rejection = BlueprintAdmission.Refusal(order, true, peer.DeliveryProgram);
            Check(BlueprintAdmission.Bound(order,room,"fight") && rejection?.State == "NeedsReconciliation" &&
                rejection.Reason.Contains("同版卡牌"), "异端未取得同版治疗或护盾卡，立即给出拒绝回执");
            Check(BlueprintAdmission.Refusal(order, false, _ => throw new Exception("过期阶段仍读取作品")) != null,
                "先拒绝失效角色和行动阶段再查卡牌来源");
        }
    }

    private static void CheckRedirectLifetime()
    {
        var loader = Assembly.Load("Witch.Core").GetType("ResourceLoader", true)!;
        var table = (IDictionary<string,string>)loader.GetField("redirectedPaths", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var resolve = (Func<string,string>)loader.GetMethod("GetRedirectedPath", BindingFlags.NonPublic | BindingFlags.Static)!
            .CreateDelegate(typeof(Func<string,string>));
        string path = "AuraWorkshop/" + Guid.NewGuid().ToString("N") + ".png";
        string adjacent = path + ".next";
        table.Add(adjacent, "Other/Sprite");
        try
        {
            using (var failed = new WorkshopImageRedirect(path, @"cache\image.png"))
                Check(failed.Current && resolve(path) == "Raw:cache/image.png", "宿主按当前精确地址读取工坊卡图");
            Check(resolve(path) == path && resolve(adjacent) == "Other/Sprite", "未提交的卡图释放时不影响其他重定向");
            using (var replaced = new WorkshopImageRedirect(path, "cache/image.png"))
            {
                table[path] = new string(table[path].ToCharArray());
                Check(!replaced.Current, "相同文本的后续注册仍归新持有者");
            }
            Check(resolve(path) == "Raw:cache/image.png", "原持有者退出不清除后来注册的图像");
            table.Remove(path);
            var retained = new WorkshopImageRedirect(path, "cache/other.png");
            retained.Dispose();
            retained.Dispose();
            Check(resolve(path) == path && resolve(adjacent) == "Other/Sprite", "最后一次释放只移除自己的精确地址");
        }
        finally { table.Remove(path); table.Remove(adjacent); }
    }
}
