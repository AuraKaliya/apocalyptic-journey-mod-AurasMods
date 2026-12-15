using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation
{
    internal sealed partial class WorkshopPanel
    {
        private string selectedNode = "", previewTarget = "", knownTargets = "";
        private WorkTrigger previewTrigger = WorkTrigger.Use;
        private readonly List<VisibleUnit> previewUnits = new List<VisibleUnit>();
        private static string TriggerName(WorkTrigger trigger) => trigger switch
        { WorkTrigger.Use => "使用时", WorkTrigger.Draw => "抽到时", _ => "丢弃时" };
        private void DrawPreview(List<ViewComponent> rows)
        {
            var graph = draft!.Content.Blueprint!;
            string Subject(string id)=>previewUnits.FirstOrDefault(u=>u.InstanceId==id)?.Name??(id switch
                {"target"=>"练习敌人","ally"=>"练习伙伴","author"=>"自己",""=>"未选择",_=>"目标已变化"});
            var available = Enum.GetValues(typeof(WorkTrigger)).Cast<WorkTrigger>().Where(t =>
                graph.Nodes.Any(n=>n.TypeId=="entry."+t)).ToArray();
            if (available.Length==0)
            {
                rows.Add(Label("PreviewMissing","先从节点库添加触发入口。"));
                return;
            }
            if(!available.Contains(previewTrigger))previewTrigger=available[0];
            if(available.Length==1)rows.Add(Label("PreviewTiming",TriggerName(previewTrigger)));
            else rows.Add(GuiControls.Segments("PreviewTiming", available.Select(t =>
                GuiControls.Choice("Timing/" + t,TriggerName(t),previewTrigger==t)).ToArray()));
            rows.Add(Label("PreviewTarget","目标 · "+Subject(previewTarget)));
            rows.Add(GuiControls.TableRow("Samples",GraphAction("SampleEnemy","练习敌人"),GraphAction("SampleAlly","练习伙伴")));
            rows.Add(GuiControls.TableRow("LiveTargets",GraphAction("LoadTargets","本场目标"),GraphAction("ClearTarget","取消选择",previewTarget.Length>0)));
            for (int i = 0; i < previewUnits.Count; i++)
                rows.Add(GuiControls.TableRow("Target." + i, GraphAction("Pick/" + i,previewUnits[i].Name,previewUnits[i].SelectableByCard==true,selected:previewUnits[i].InstanceId==previewTarget),
                    GraphAction("Random/" + i, "加入序列",previewUnits[i].Active)));
            string sequence=string.Join(" → ",knownTargets.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries).Select(Subject));
            rows.Add(Label("KnownRandom","随机目标 · "+(sequence.Length==0?"未指定":sequence)));
            rows.Add(GuiControls.TableRow("RandomSettings",GraphAction("SampleRandom","加练习敌人"),GraphAction("SampleFriend","加练习伙伴")));
            rows.Add(GuiControls.TableRow("RandomSelf",GraphAction("SampleSelf","加入自己"),GraphAction("ClearRandom","清空序列",knownTargets.Length>0)));
            rows.Add(GuiControls.Primary("PreviewExample","试算练习目标"));
            rows.Add(GraphAction("PreviewBattle","试算当前战斗"));
        }

        private Result<Unit> EditGraph(string key, string value)
        {
            if (page!=Page.Graph || draft?.Content.Blueprint is not {} activeGraph) return Message("这张蓝图已关闭。");
            if (key.StartsWith("B/",StringComparison.Ordinal)) return EditBlueprint(key,value);
            if (key.StartsWith("Timing/",StringComparison.Ordinal))
            {
                if (!Enum.TryParse<WorkTrigger>(key.Substring(7),out var trigger) || !activeGraph.Nodes.Any(n=>n.TypeId=="entry."+trigger))
                    return Message("该入口已失效。");
                previewTrigger = trigger;
                return Refresh();
            }
            if(key=="ClearTarget"){previewTarget="";return Refresh();}
            if(key=="ClearRandom"){knownTargets="";return Refresh();}
            if(key is "SampleRandom" or "SampleFriend" or "SampleSelf")
            {
                knownTargets+=(knownTargets.Length==0?"":",")+(key=="SampleSelf"?"author":key=="SampleFriend"?"ally":"target");
                return Refresh();
            }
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
                previewUnits.Clear(); previewUnits.AddRange(captured.Value.Units.Where(u => u.Active));
                return Refresh();
            }
            if (key == "PreviewExample" || key == "PreviewBattle")
            {
                var diagnostic=workshop.ValidateDraft(draft);
                if(!diagnostic.IsSuccess)return Fault(diagnostic.Error);
                if(diagnostic.Value.Count!=0)return Review();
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
                string? target = previewTarget.Length == 0 || previewTrigger != WorkTrigger.Use || !activeGraph.Targeted ? null : previewTarget;
                var step = workshop is IWorkshopTriggerPreview graph ?
                    graph.PreviewTrigger(draft, previewTrigger, snapshot, target, randomInputs) :
                    workshop.PreviewCard(draft, snapshot, target, randomInputs);
                if (!step.IsSuccess) return Fault(step.Error);
                if (step.Value.FirstGap != null) return Message("试算在此停止　" + step.Value.FirstGap.Reason);
                var changes = step.Value.Changes.Where(d => d.Field == "Health" || d.Field == "Power" || d.Field == "Shield")
                    .Select(d => (step.Value.Snapshot.Units.FirstOrDefault(u=>u.InstanceId==d.ObjectId)?.Name??snapshot?.Units.FirstOrDefault(u=>u.InstanceId==d.ObjectId)?.Name??"战局") + "　" + (d.Field == "Health" ? "生命" : d.Field == "Power" ? "能量" : "护盾") + " " + d.Before + " → " + d.After);
                return Message(TriggerName(previewTrigger) + "试算　" + (changes.Any() ? string.Join("，", changes) : "生命、能量与护盾没有变化。"));
            }
            return Message("该蓝图操作已失效。");
        }
    }
}
