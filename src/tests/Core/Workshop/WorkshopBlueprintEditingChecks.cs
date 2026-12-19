using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop.Graph;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class WorkshopBlueprintEditingChecks
{
    private static WorkEdge Next(string from, string to, string output = "next") => new() { From = from, To = to, Output = output };
    private static WorkEdge Value(string from, string to, string input = "value") => new()
    { From = from, Output = "result", To = to, Input = input };
    private static WorkBlueprintNode Node(WorkshopContext world, string type, string id) =>
        Take(((IWorkshopBlueprintApi)world.Api).CreateNode(type, id));
    private static WorkDraft Draft(WorkshopContext world, string name, WorkBlueprint graph)
    {
        var draft = Take(world.Api.OpenDraft(WorkKind.Card, name, true));
        draft.Content.Nodes.Clear();
        draft.Content.Blueprint = graph;
        return draft;
    }
    private static string Snapshot(WorkBlueprint graph) => BlueprintFormat.Write(graph, false).ToString(Formatting.None);

    internal static void Run(string root)
    {
        using (var world = new WorkshopContext(Path.Combine(root, "Wires")))
        {
            Reconnect(world);
            EditExecution(world);
        }
        Fragments(Path.Combine(root, "Fragments"));
    }

    private static void Reconnect(WorkshopContext world)
    {
        var api = (IWorkshopBlueprintEditingApi)world.Api;
        var original = Value("amount", "hit");
        original.Waypoints.Add(new WorkWaypoint { X = 34, Y = -28 });
        var graph = new WorkBlueprint
        {
            Nodes =
            {
                Node(world, "entry.Use", "use"), Node(world, "entry.Draw", "draw"),
                Node(world, "effect.Damage", "hit"), Node(world, "effect.Shield", "shield"), Node(world, "effect.Heal", "heal"),
                Node(world, "value.Number", "amount"), Node(world, "value.Read.HealthPercent", "ratio"),
                Node(world, "value.Read.Shield", "defence"), Node(world, "object.Self", "self")
            },
            Edges = { Next("use", "hit"), Next("hit", "shield"), Next("shield", "heal"), original, Value("amount", "shield") }
        };
        var draft = Draft(world, "wires", graph);
        var before = Snapshot(graph);
        Check(!Take(api.ConnectNodes(draft, original)).Changed &&
            !api.ConnectNodes(draft, Value("ratio", "hit")).IsSuccess &&
            !api.ConnectNodes(draft, Value("self", "hit")).IsSuccess &&
            !api.ConnectNodes(draft, Next("shield", "hit")).IsSuccess &&
            !api.ConnectNodes(draft, Next("draw", "hit")).IsSuccess &&
            !api.ConnectNodes(draft, Value("amount", "heal"), Value("amount", "unknown")).IsSuccess &&
            !api.ConnectNodes(draft, Value("defence", "heal"), original).IsSuccess && Snapshot(graph) == before,
            "重连拒绝比例、错误端口、环、无目标的触发和过期原线，重复操作不占历史且保留原图");
        var moved = Take(api.ConnectNodes(draft, Value("amount", "heal"), original)).Graph;
        Check(moved.Edges.Count == 5 && moved.Edges.Any(e => e.From == "amount" && e.To == "shield") &&
            moved.Edges.Single(e => e.From == "amount" && e.To == "heal").Waypoints.Single().X == 34 &&
            !moved.Edges.Any(e => e.From == "amount" && e.To == "hit"), "多处使用同一来源时，只移动指定连线和转接点");
        var replaced = Take(api.ConnectNodes(draft, Value("defence", "hit"))).Graph;
        Check(replaced.Edges.Count == 5 && replaced.Edges.Single(e => e.To == "hit" && e.Input == "value").From == "defence" &&
            replaced.Edges.Any(e => e.From == "amount" && e.To == "shield"), "替换占用的数值输入不影响另一个读者");
        var removed = Take(api.DisconnectNodes(draft, original));
        Check(removed.Edges.Count == 4 && removed.Nodes.Single(n => n.Id == "hit").Numbers["a"].Value == 6 &&
            !removed.Edges.Any(e => e.Waypoints.Count != 0), "断线移除所属转接点，原有固定值保留");
        var fresh = Node(world, "value.Number", "fresh");
        var added = Take(api.AddConnectedNode(draft, fresh, Value("fresh", "hit")));
        fresh.Numbers["a"].Value = 999;
        Check(added.Nodes.Single(n => n.Id == "fresh").Numbers["a"].Value != 999 &&
            added.Edges.Single(e => e.To == "hit" && e.Input == "value").From == "fresh" &&
            !api.AddConnectedNode(draft, fresh, Value("defence", "hit")).IsSuccess &&
            !api.AddConnectedNode(draft, Node(world, "value.Read.HealthPercent", "bad"), Value("bad", "hit")).IsSuccess &&
            !api.AddConnectedNode(draft, Node(world, "entry.Use", "again"), Next("again", "hit")).IsSuccess &&
            Snapshot(graph) == before, "从端口新增节点和接线一次完成，重复入口、无关端口及非法数量均不留下孤立节点");

        graph.Edges.Add(Value("unavailable", "heal"));
        graph.Edges.Add(Value("ratio", "shield"));
        graph.Edges.RemoveAll(e => e.From == "amount" && e.To == "shield");
        Check(!api.ConnectNodes(draft, Next("draw", "hit")).IsSuccess &&
            !api.ConnectNodes(draft, Value("ratio", "hit")).IsSuccess &&
            api.ConnectNodes(draft, Value("defence", "shield")).IsSuccess,
            "损坏的其他来源和已有数值错误不能遮蔽新作用域错误，仍可逐处修复");
        graph.Edges.Add(Value("defence", "shield"));
        Check(!api.ConnectNodes(draft, Value("ratio", "hit")).IsSuccess && api.ConnectNodes(draft, Value("amount", "shield")).IsSuccess,
            "同一路径的重复输入不能绕过校验，直接修复重复输入仍可通过");
        draft.Content.Blueprint = new WorkBlueprint
        {
            Nodes = { Node(world, "entry.Draw", "draw"), Node(world, "effect.Damage", "hit"), Node(world, "object.Target", "target") },
            Edges = { Next("draw", "hit") }
        };
        Check(!api.ConnectNodes(draft, Value("target", "hit", "object")).IsSuccess &&
            api.AddConnectedNode(draft, Node(world, "object.Self", "self"), Value("self", "hit", "object")).IsSuccess,
            "抽到时不能将失效默认目标换成相同失效的目标线，改接使用者有效");
    }

    private static void EditExecution(WorkshopContext world)
    {
        var api = (IWorkshopBlueprintEditingApi)world.Api;
        var edge = Next("use", "hit");
        edge.Waypoints.Add(new WorkWaypoint { X = 25, Y = 0 });
        edge.Waypoints.Add(new WorkWaypoint { X = 175, Y = 0 });
        var hit = Node(world, "effect.Damage", "hit");
        hit.X = 200;
        var original = new WorkBlueprint
        {
            Nodes = { Node(world, "entry.Use", "use"), hit, Node(world, "effect.Heal", "heal") },
            Edges = { edge, Next("hit", "heal") }
        };
        var editor = Take(world.History.OpenEditor(Draft(world, "execution", original)));
        var draft = editor.Draft;
        var add = Node(world, "effect.Shield", "shield");
        add.X = 100;
        var inserted = Take(api.InsertNode(draft, edge, add));
        Check(inserted.Nodes.Count == 4 && inserted.Edges.Count == 3 &&
            inserted.Edges.Single(e => e.From == "use").Waypoints.Single().X == 25 &&
            inserted.Edges.Single(e => e.From == "shield" && e.To == "hit").Waypoints.Single().X == 175 &&
            !api.InsertNode(draft, edge, Node(world, "node.Stop", "stop")).IsSuccess &&
            !api.InsertNode(draft, edge, Node(world, "node.PickEnemy", "pick")).IsSuccess &&
            !api.InsertNode(draft, Next("use", "gone"), add).IsSuccess &&
            Snapshot(draft.Content.Blueprint!) == Snapshot(original), "插入步骤分配原转接点，缺少完成出口或原线失效时保持原件");
        draft.Content.Blueprint = inserted;
        var saved = Take(world.History.RecordEdit(editor, draft.Content, editor.View));
        var undo = Take(world.History.MoveHistory(saved, false, saved.View));
        var redo = Take(world.History.MoveHistory(undo, true, undo.View));
        Check(!undo.CanUndo && Snapshot(undo.Draft.Content.Blueprint!) == Snapshot(original) &&
            Snapshot(redo.Draft.Content.Blueprint!) == Snapshot(inserted), "一次撤销和重做包含节点及两条线");
        var disconnected = Take(api.DeleteNodes(draft, new[] { "shield" }));
        var bridged = Take(api.DeleteNodes(draft, new[] { "shield" }, true));
        var pair = Take(api.DeleteNodes(draft, new[] { "hit", "shield" }, true));
        Check(disconnected.Edges.Single().From == "hit" && bridged.Edges.Count == 2 &&
            bridged.Edges.Single(e => e.From == "use" && e.To == "hit").Waypoints.Select(p => p.X).SequenceEqual(new double[] { 25, 175 }) &&
            pair.Edges.Single() is { From: "use", To: "heal" } && !api.DeleteNodes(draft, new[] { "shield", "heal" }, true).IsSuccess &&
            !api.DeleteNodes(draft, new[] { "use" }, true).IsSuccess, "普通删除断开前后，仅连续且唯一的执行路径可衔接");
        var branch = Node(world, "node.Repeat", "repeat");
        var branched = Take(api.InsertNode(draft, Next("shield", "hit"), branch));
        branched.Nodes.Add(Node(world, "effect.Shield", "body"));
        branched.Edges.Add(Next("repeat", "body", "body"));
        draft.Content.Blueprint = branched;
        var snapshot = Snapshot(branched);
        Check(!api.DeleteNodes(draft, new[] { "repeat" }, true).IsSuccess &&
            api.DeleteNodes(draft, new[] { "repeat" }).IsSuccess && Snapshot(branched) == snapshot,
            "重复执行体和完成出口都连接时不能默认接通其中一路");
        var capture = Node(world, "node.CaptureNumber", "capture");
        draft.Content.Blueprint = Take(api.InsertNode(draft, Next("repeat", "hit"), capture));
        draft.Content.Blueprint.Edges.Add(Value("capture", "hit"));
        Check(!api.DeleteNodes(draft, new[] { "capture" }, true).IsSuccess &&
            !api.InsertNode(draft, Value("capture", "hit"), Node(world, "effect.Heal", "another")).IsSuccess,
            "保留仍被其他步骤读取的捕获节点，数值线上不能插入执行步骤");
    }

    private static void Fragments(string root)
    {
        WorkSavedFragment saved;
        string expected;
        using (var world = new WorkshopContext(root))
        {
            var api = (IWorkshopBlueprintEditingApi)world.Api;
            var shield = Node(world, "effect.Shield", "shield");
            var hit = Node(world, "effect.Damage", "hit");
            var graph = new WorkBlueprint
            {
                Nodes = { Node(world, "entry.Use", "use"), shield, hit },
                Edges = { Next("use", "shield"), Next("shield", "hit") }
            };
            var draft = Draft(world, "private", graph);
            var editor = Take(world.History.OpenEditor(draft));
            var script = BlueprintPalette.Compile(graph, _ => null).Scripts["UseScript"];
            // A valid user label must survive editor recovery verbatim, even if it resembles an ISO date.
            var group = new WorkBlueprintGroup { Id = "both", Name = "2026-12-18T08:20:30Z", Collapsed = true };
            shield.Group = hit.Group = group.Id;
            group.Exposed.Add(new WorkGroupParameter { NodeId = shield.Id, PortId = "value" });
            group.Exposed.Add(new WorkGroupParameter { NodeId = hit.Id, PortId = "object" });
            graph.Groups.Add(group);
            graph.Edges[1].Waypoints.Add(new WorkWaypoint { X = 999_900, Y = -140 });
            expected = Snapshot(graph);
            var edit = Take(world.History.RecordEdit(editor, draft.Content, editor.View));
            var prior = Take(world.History.MoveHistory(edit, false, edit.View));
            var current = Take(world.History.MoveHistory(prior, true, prior.View));
            var stored = Take(world.History.SaveEditor(current, current.View));
            Check(prior.Draft.Content.Blueprint!.Groups.Count == 0 && Snapshot(stored.Draft.Content.Blueprint!) == expected &&
                BlueprintPalette.Compile(graph, _ => null).Scripts["UseScript"] == script,
                "分组参数和手动转接点可撤销、重做并保存，不改变执行脚本");
            var selected = new[] { "shield", "hit" };
            saved = Take(api.SaveFragment(draft, selected, "  本人组合  "));
            Check(saved.Name == "本人组合" && saved.NodeCount == 2 && Take(api.SaveFragment(draft, selected, saved.Name)).Id == saved.Id &&
                !api.SaveFragment(draft, selected, " ").IsSuccess && !api.SaveFragment(draft, selected, "名\n称").IsSuccess &&
                !api.SaveFragment(draft, selected, new string('名', 65)).IsSuccess && Take(api.ListFragments()).Count == 1,
                "个人片段保存校验名称，重存相同快照不重复添加");
            var partial = Take(api.PasteNodes(draft, Take(api.CopyNodes(draft, new[] { "shield" })), 0, 0));
            Check(partial.Graph.Groups.Last().Exposed.Single().NodeId == partial.Inserted.Single() &&
                partial.Graph.Edges.Count == graph.Edges.Count, "复制部分组员只带走选区内部的参数和连线");
            var inserted = Take(api.PasteNodes(draft, saved.Fragment, 80, 60));
            var copy = inserted.Graph.Groups.Last();
            Check(copy.Id != group.Id && copy.Collapsed && copy.Exposed.Select(p => p.NodeId).SequenceEqual(inserted.Inserted) &&
                inserted.Graph.Edges.Last().Waypoints.Single() is { X: 999980, Y: -80 } &&
                !api.PasteNodes(draft, saved.Fragment, 110, 0).IsSuccess, "片段转接点与选区一起移动，组内引用重映射，越界整次拒绝");
            copy.Exposed.Clear();
            inserted.Graph.Edges.Last().Waypoints.Single().Y = 500;
            inserted.Graph.Nodes.Last().Numbers["a"].Value = 1;
            var again = Take(api.PasteNodes(draft, Take(api.ListFragments()).Single().Fragment, 0, 0));
            Check(!again.Inserted.Intersect(inserted.Inserted).Any() && again.Graph.Groups.Last().Exposed.Count == 2 &&
                again.Graph.Edges.Last().Waypoints.Single().Y == -140 && again.Graph.Nodes.Last().Numbers["a"].Value == 6 &&
                Snapshot(graph) == expected, "编辑插入副本后，原片段、下次插入和原草稿均保持独立");
            Check(Take(api.DeleteNodes(draft, new[] { "shield" })).Groups.Single().Exposed.Single().NodeId == "hit" &&
                Take(api.DeleteNodes(draft, selected)).Groups.Count == 0, "删除组员同步清理参数，最后一员移除时清理空组");
            void Reject(Action<JToken> breakGraph)
            {
                var json = JObject.Parse(saved.Fragment);
                breakGraph(json["Graph"]!);
                Check(!api.PasteNodes(draft, json.ToString(Formatting.None), 0, 0).IsSuccess && Snapshot(graph) == expected,
                    "损坏或越界的片段拒绝插入，且保持原图");
            }
            Reject(g => g["groups"]![0]!["exposed"]![0]!["node"] = "use");
            Reject(g => g["groups"]![0]!["exposed"]![0]!["port"] = "in");
            Reject(g => g["edges"]![0]!["waypoints"]![0]!["x"] = 1_000_001);
            Reject(g => g["edges"]![0]!["waypoints"] = new JArray(Enumerable.Range(0, 33).Select(i => new JObject { ["x"] = i, ["y"] = i })));
            Reject(g => g["nodes"]![0]!["version"] = 900);
            Reject(g => ((JArray)g["edges"]!).Add(g["edges"]![0]!.DeepClone()));
            graph.Edges[1].Waypoints[0].Y = double.NaN;
            stored.Draft.Content.Blueprint = graph;
            Check(!world.Api.SaveDraft(stored.Draft).IsSuccess &&
                !world.History.RecordEdit(stored, draft.Content, stored.View).IsSuccess && !api.SaveFragment(draft, selected, "无效").IsSuccess,
                "非有限转接点不能进入草稿、工作区或个人片段库");
        }
        using (var other = new WorkshopContext(root, "B"))
        {
            var api = (IWorkshopBlueprintEditingApi)other.Api;
            Check(Take(api.ListFragments()).Count == 0 && !api.DeleteFragment(saved.Id).IsSuccess, "另一位作者不能读取或删除本人的片段");
        }
        using (var other = new WorkshopContext(root, provider: "Terrias"))
        {
            var api = (IWorkshopBlueprintEditingApi)other.Api;
            Check(Take(api.ListFragments()).Count == 0 && !api.DeleteFragment(saved.Id).IsSuccess, "另一提供者不能访问相同作者的私有片段");
        }
        using var reopened = new WorkshopContext(root);
        var library = (IWorkshopBlueprintEditingApi)reopened.Api;
        var restored = Take(reopened.History.ResumeLastEditor(WorkKind.Card))!;
        Check(Take(library.ListFragments()).Single().Fragment == saved.Fragment && Snapshot(restored.Draft.Content.Blueprint!) == expected,
            "重开个人片段和历史恢复转接点、组参数及身份");
        Take(library.DeleteFragment(saved.Id));
        Check(!library.DeleteFragment(saved.Id).IsSuccess && Take(library.ListFragments()).Count == 0 &&
            Snapshot(Take(reopened.Api.OpenDraft(WorkKind.Card, "private")).Content.Blueprint!) == expected,
            "删除个人片段不删除已有作品或改变已保存内容");
    }
}
