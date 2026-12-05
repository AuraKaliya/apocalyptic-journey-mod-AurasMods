using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation
{
    internal sealed partial class WorkshopPanel
    {
        private string selectedNode = "", linkTo = "", previewTarget = "", knownTargets = "";
        private readonly List<VisibleUnit> previewUnits = new List<VisibleUnit>();
        private void DrawGraph(List<ViewComponent> rows)
        {
            var content = draft!.Content;
            var selected = content.Nodes.FirstOrDefault(n => n.Id == selectedNode);
            foreach (var node in content.Nodes)
            {
                string outgoing = string.Join("、", content.Edges.Where(e => e.From == node.Id).Select(e => e.To));
                rows.Add(Button("Select/" + node.Id, node.Id + "　" + NodeName(node.Kind) + (outgoing.Length == 0 ? "" : "　→　" + outgoing),
                    node.Id != selectedNode));
            }
            rows.Add(Row("AddNodes", Button("AddDamage", "加伤害"), Button("AddShield", "加护盾"),
                Button("AddHeal", "加治疗"), Button("AddNamed", "加具名方案")));
            if (selected != null)
            {
                if (selected.Kind == WorkNodeKind.Named)
                {
                    rows.Add(Input("Scheme", selected.Scheme, "提供者/方案 ID")); rows.Add(Input("SchemeVersion", selected.SchemeVersion, "方案版本"));
                }
                else if (selected.Kind != WorkNodeKind.Start)
                {
                    rows.Add(Input("Amount", selected.Amount.ToString(), "效果数值"));
                    rows.Add(Row("Targets", Button("Self", "自己", selected.Target != SimulationTarget.Self),
                        Button("Selected", "选定单位", selected.Target != SimulationTarget.Selected),
                        Button("RandomEnemy", "随机敌人", selected.Target != SimulationTarget.RandomEnemy)));
                }
                rows.Add(Input("LinkTo", linkTo, "next 连到节点 ID"));
                rows.Add(Row("Links", Button("Connect", "连接到 in"), Button("Disconnect", "断开 next"),
                    Button("DeleteNode", "删除节点", selected.Kind != WorkNodeKind.Start)));
            }
            rows.Add(Input("PreviewTarget", previewTarget, "试算目标 ID"));
            rows.Add(Input("KnownRandom", knownTargets, "已知随机目标 ID，依次用逗号隔开"));
            rows.Add(Row("TargetSource", Button("SampleEnemy", "练习敌人"), Button("SampleAlly", "练习伙伴"), Button("LoadTargets", "读取本场目标")));
            for (int i = 0; i < previewUnits.Count; i++)
                rows.Add(Row("Target." + i, Button("Pick/" + i, "选定 " + previewUnits[i].Name),
                    Button("Random/" + i, "加入随机序列", previewUnits[i].Side == VisibleSide.Enemy && previewUnits[i].Active)));
            rows.Add(Row("Preview", Button("PreviewExample", "练习目标试算"), Button("PreviewBattle", "当前战斗试算")));
        }

        private static string NodeName(WorkNodeKind kind) => kind switch
        { WorkNodeKind.Start => "开始", WorkNodeKind.Damage => "伤害", WorkNodeKind.Shield => "护盾", WorkNodeKind.Heal => "治疗", _ => "具名方案" };

        private Result<Unit> EditGraph(string key, string value)
        {
            var c = draft!.Content;
            var selected = c.Nodes.FirstOrDefault(n => n.Id == selectedNode);
            if (key.StartsWith("Select/", StringComparison.Ordinal))
            { selectedNode = key.Substring(7); linkTo = c.Edges.FirstOrDefault(e => e.From == selectedNode)?.To ?? ""; return Refresh(); }
            if (key.StartsWith("Add", StringComparison.Ordinal) && Enum.TryParse<WorkNodeKind>(key.Substring(3), out var kind) && kind != WorkNodeKind.Start)
            {
                if (c.Nodes.Count >= 128) return Message("已达到节点上限。");
                int number = 1; while (c.Nodes.Any(n => n.Id == "e" + number)) number++;
                var node = new WorkNode { Id = "e" + number, Kind = kind, Target = kind == WorkNodeKind.Damage ? SimulationTarget.Selected : SimulationTarget.Self };
                var old = c.Edges.FirstOrDefault(e => e.From == selectedNode);
                if (old != null) old.From = node.Id;
                if (selected != null) c.Edges.Add(new WorkEdge { From = selected.Id, To = node.Id });
                c.Nodes.Add(node); selectedNode = node.Id; linkTo = old?.To ?? ""; return Edited();
            }
            if (key == "PreviewTarget") { previewTarget = value.Trim(); return Refresh(); }
            if (key == "KnownRandom") { knownTargets = value.Trim(); return Refresh(); }
            if (key == "SampleEnemy" || key == "SampleAlly") { previewTarget = key == "SampleEnemy" ? "target" : "ally"; return Refresh(); }
            if (Index(key, "Pick/", previewUnits.Count, out int pick)) { previewTarget = previewUnits[pick].InstanceId; return Refresh(); }
            if (Index(key, "Random/", previewUnits.Count, out int random))
            { knownTargets = (knownTargets.Length == 0 ? "" : knownTargets + ",") + previewUnits[random].InstanceId; return Refresh(); }
            if (key == "LoadTargets")
            {
                var active = scopes.Find(ScopeKind.Battle, null, OwnerRef.System);
                if (!active.IsSuccess || active.Value.Count != 1) return Message("当前没有唯一的可试算战斗。");
                var captured = simulation.CaptureBattle(active.Value[0], scopes.LocalPlayer);
                if (!captured.IsSuccess) return Fault(captured.Error);
                previewUnits.Clear(); previewUnits.AddRange(captured.Value.Units.Where(u => u.InstanceId != captured.Value.ActorUnitId && u.SelectableByCard == true));
                return Refresh();
            }
            if (key == "PreviewExample" || key == "PreviewBattle")
            {
                BattleSnapshot? snapshot = null;
                if (key == "PreviewBattle")
                {
                    var active = scopes.Find(ScopeKind.Battle, null, OwnerRef.System);
                    if (!active.IsSuccess) return Fault(active.Error);
                    if (active.Value.Count != 1) return Message("当前没有唯一的可试算战斗。");
                    var captured = simulation.CaptureBattle(active.Value[0], scopes.LocalPlayer);
                    if (!captured.IsSuccess) return Fault(captured.Error);
                    snapshot = captured.Value;
                }
                var step = workshop.PreviewCard(draft, snapshot, previewTarget.Length == 0 ? null : previewTarget,
                    knownTargets.Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray());
                if (!step.IsSuccess) return Fault(step.Error);
                if (step.Value.FirstGap != null) return Message("未覆盖的步骤 " + step.Value.FirstGap.Operation + "　" + step.Value.FirstGap.Reason);
                var changes = step.Value.Changes.Where(d => d.Field == "Health" || d.Field == "Power" || d.Field == "Shield")
                    .Select(d => d.ObjectId + "　" + (d.Field == "Health" ? "生命" : d.Field == "Power" ? "能量" : "护盾") + " " + d.Before + " → " + d.After);
                return Message("隔离试算　" + string.Join("，", changes));
            }
            if (selected == null) return Message("请先选择效果节点。");
            if (key == "LinkTo") { linkTo = value.Trim(); return Refresh(); }
            switch (key)
            {
                case "Amount":
                    if (!int.TryParse(value, out int n)) return Message("请输入整数效果值。");
                    selected.Amount = n; break;
                case "Scheme": selected.Scheme = value.Trim(); break;
                case "SchemeVersion": selected.SchemeVersion = value.Trim(); break;
                case "Self": case "Selected": case "RandomEnemy": selected.Target = Enum.Parse<SimulationTarget>(key); break;
                case "Connect":
                    if (!c.Nodes.Any(n => n.Id == linkTo)) return Message("目标节点不存在。");
                    c.Edges.RemoveAll(e => e.From == selected.Id); c.Edges.Add(new WorkEdge { From = selected.Id, To = linkTo }); break;
                case "Disconnect": c.Edges.RemoveAll(e => e.From == selected.Id); linkTo = ""; break;
                case "DeleteNode":
                    if (selected.Kind == WorkNodeKind.Start) return Message("开始节点必须保留。");
                    var from = c.Edges.FirstOrDefault(e => e.To == selected.Id)?.From;
                    var to = c.Edges.FirstOrDefault(e => e.From == selected.Id)?.To;
                    c.Nodes.Remove(selected); c.Edges.RemoveAll(e => e.To == selected.Id || e.From == selected.Id);
                    if (from != null && to != null && from != to) c.Edges.Add(new WorkEdge { From = from, To = to });
                    selectedNode = from ?? c.Nodes.First().Id; linkTo = to ?? ""; break;
                default: return Message("该节点操作已失效。");
            }
            return Edited();
        }
    }
}
