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
        private WorkTrigger previewTrigger = WorkTrigger.Use;
        private readonly List<VisibleUnit> previewUnits = new List<VisibleUnit>();
        private static string TriggerName(WorkTrigger trigger) => trigger switch
        { WorkTrigger.Use => "使用时", WorkTrigger.Draw => "抽到时", _ => "丢弃时" };
        private void DrawGraph(List<ViewComponent> rows)
        {
            var content = draft!.Content;
            if (content.Blueprint != null)
            {
                DrawBlueprint(rows);
                DrawPreview(rows);
                return;
            }
            if (workshop is IWorkshopBlueprintApi) rows.Add(Button("Blueprint", "用完整节点库编辑"));
            var selected = content.Nodes.FirstOrDefault(n => n.Id == selectedNode);
            string NodeTitle(string id)
            {
                var match=content.Nodes.FirstOrDefault(n=>n.Id==id);
                return match==null?"失效节点":(content.Nodes.IndexOf(match)+1)+"　"+
                    (match.Kind==WorkNodeKind.Start?TriggerName(match.Trigger):NodeName(match.Kind));
            }
            foreach (var node in content.Nodes)
            {
                string outgoing = string.Join("、", content.Edges.Where(e => e.From == node.Id).Select(e => NodeTitle(e.To)));
                rows.Add(Button("Select/" + node.Id, NodeTitle(node.Id) + (outgoing.Length == 0 ? "" : "　→　" + outgoing),
                    node.Id != selectedNode));
            }
            rows.Add(Row("Entries", Enum.GetValues(typeof(WorkTrigger)).Cast<WorkTrigger>().Select(t =>
                Button("Entry/" + t, "加" + TriggerName(t) + "入口", !content.Nodes.Any(n => n.Kind == WorkNodeKind.Start && n.Trigger == t))).ToArray()));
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
                rows.Add(Label("ToTitle","连接到"));
                for(int i=0;i<content.Nodes.Count;i++)
                {
                    var candidate=content.Nodes[i];
                    if(candidate.Id!=selected.Id)rows.Add(Aura.Core.Api.GUI.GuiControls.Choice("Wire/"+i,
                        NodeTitle(candidate.Id),linkTo==candidate.Id));
                }
                rows.Add(Row("Links",Button("Connect","连接",linkTo.Length>0),Button("Disconnect","断开"),
                    Aura.Core.Api.GUI.GuiControls.Danger("DeleteNode","删除节点")));
            }
            DrawPreview(rows);
        }
        private void DrawPreview(List<ViewComponent> rows)
        {
            var content = draft!.Content;
            string Subject(string id)=>previewUnits.FirstOrDefault(u=>u.InstanceId==id)?.Name??(id switch
                {"target"=>"练习敌人","ally"=>"练习伙伴",""=>"未选择",_=>"目标已变化"});
            rows.Add(Label("PreviewTarget","试算目标　"+Subject(previewTarget)));
            string sequence=string.Join(" → ",knownTargets.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries).Select(Subject));
            rows.Add(Label("KnownRandom","随机目标顺序　"+(sequence.Length==0?"未指定":sequence)));
            rows.Add(Row("ResetTargets",Button("ClearTarget","取消目标",previewTarget.Length>0),
                Button("SampleRandom","加入练习敌人"),Button("ClearRandom","清空顺序",knownTargets.Length>0)));
            rows.Add(Row("TargetSource", Button("SampleEnemy", "练习敌人"), Button("SampleAlly", "练习伙伴"), Button("LoadTargets", "读取本场目标")));
            for (int i = 0; i < previewUnits.Count; i++)
                rows.Add(Row("Target." + i, Button("Pick/" + i, "选定 " + previewUnits[i].Name),
                    Button("Random/" + i, "加入随机序列", previewUnits[i].Side == VisibleSide.Enemy && previewUnits[i].Active)));
            rows.Add(Row("Preview", Button("PreviewExample", "练习目标试算"), Button("PreviewBattle", "当前战斗试算")));
            rows.Add(Row("PreviewTiming", Enum.GetValues(typeof(WorkTrigger)).Cast<WorkTrigger>().Select(t =>
                Button("Timing/" + t, "试算" + TriggerName(t), previewTrigger != t && (content.Blueprint != null ?
                    content.Blueprint.Nodes.Any(n => n.TypeId == "entry." + t) : content.Nodes.Any(n => n.Kind == WorkNodeKind.Start && n.Trigger == t)))).ToArray()));
        }

        private static string NodeName(WorkNodeKind kind) => kind switch
        { WorkNodeKind.Start => "开始", WorkNodeKind.Damage => "伤害", WorkNodeKind.Shield => "护盾", WorkNodeKind.Heal => "治疗", _ => "具名方案" };

        private Result<Unit> EditGraph(string key, string value)
        {
            var c = draft!.Content;
            if (key == "Blueprint" || key.StartsWith("B/", StringComparison.Ordinal)) return EditBlueprint(key, value);
            var selected = c.Nodes.FirstOrDefault(n => n.Id == selectedNode);
            if (key.StartsWith("Entry/", StringComparison.Ordinal) || key.StartsWith("Timing/", StringComparison.Ordinal))
            {
                bool create = key.StartsWith("Entry/", StringComparison.Ordinal);
                if (!Enum.TryParse<WorkTrigger>(key.Substring(create ? 6 : 7), out var trigger) || !Enum.IsDefined(typeof(WorkTrigger), trigger))
                    return Message("该入口已失效。");
                if (!create) { previewTrigger = trigger; return Refresh(); }
                if (c.Nodes.Count >= 128 || c.Nodes.Any(n => n.Kind == WorkNodeKind.Start && n.Trigger == trigger))
                    return Message("该入口已存在或达到节点数上限。");
                string id = "entry" + trigger;
                for (int i = 1; c.Nodes.Any(n => n.Id == id); i++) id = "entry" + trigger + i;
                c.Nodes.Add(new WorkNode { Id = id, Kind = WorkNodeKind.Start, Trigger = trigger });
                selectedNode = id; linkTo = ""; previewTrigger = trigger; return Edited();
            }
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
            if(key=="ClearTarget"){previewTarget="";return Refresh();}
            if(key=="ClearRandom"){knownTargets="";return Refresh();}
            if(key=="SampleRandom"){knownTargets+=(knownTargets.Length==0?"":",")+"target";return Refresh();}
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
                var randomInputs = knownTargets.Split(new[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToArray();
                string? target = previewTarget.Length == 0 || previewTrigger != WorkTrigger.Use ? null : previewTarget;
                var step = workshop is IWorkshopTriggerPreview graph ?
                    graph.PreviewTrigger(draft, previewTrigger, snapshot, target, randomInputs) :
                    workshop.PreviewCard(draft, snapshot, target, randomInputs);
                if (!step.IsSuccess) return Fault(step.Error);
                if (step.Value.FirstGap != null) return Message("试算在此停止　" + step.Value.FirstGap.Reason);
                var changes = step.Value.Changes.Where(d => d.Field == "Health" || d.Field == "Power" || d.Field == "Shield")
                    .Select(d => (step.Value.Snapshot.Units.FirstOrDefault(u=>u.InstanceId==d.ObjectId)?.Name??snapshot?.Units.FirstOrDefault(u=>u.InstanceId==d.ObjectId)?.Name??"战局") + "　" + (d.Field == "Health" ? "生命" : d.Field == "Power" ? "能量" : "护盾") + " " + d.Before + " → " + d.After);
                return Message(TriggerName(previewTrigger) + "隔离试算　" + string.Join("，", changes));
            }
            if (selected == null) return Message("请先选择效果节点。");
            if(Index(key,"Wire/",c.Nodes.Count,out int nextNode)){linkTo=c.Nodes[nextNode].Id;return Refresh();}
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
                    var from = c.Edges.FirstOrDefault(e => e.To == selected.Id)?.From;
                    var to = c.Edges.FirstOrDefault(e => e.From == selected.Id)?.To;
                    c.Nodes.Remove(selected); c.Edges.RemoveAll(e => e.To == selected.Id || e.From == selected.Id);
                    if (from != null && to != null && from != to) c.Edges.Add(new WorkEdge { From = from, To = to });
                    selectedNode = from ?? c.Nodes.FirstOrDefault()?.Id ?? "";
                    if (!c.Nodes.Any(n => n.Kind == WorkNodeKind.Start && n.Trigger == previewTrigger))
                        previewTrigger = c.Nodes.FirstOrDefault(n => n.Kind == WorkNodeKind.Start)?.Trigger ?? WorkTrigger.Use;
                    linkTo = to ?? ""; break;
                default: return Message("该节点操作已失效。");
            }
            return Edited();
        }
    }
}
