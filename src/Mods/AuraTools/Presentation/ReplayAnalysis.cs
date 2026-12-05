using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;

namespace AuraTools.Presentation
{
    internal sealed class ReplayAnalysis : IDisposable
    {
        private readonly IReplayApi replay;
        private readonly ISimulationApi simulations;
        private SimulationHandle? model;
        private BattleSnapshot? current;
        private RecordCheckpoint? start;
        private PlaybackSession? playback;
        private ReplayRecordedPlay? original;
        private readonly List<string> input=new List<string>();
        private readonly List<(string Text,string[] Targets)> choices=new List<(string,string[])>();
        private readonly List<string> history=new List<string>();
        private string note="";
        internal bool Active=>model!=null;
        internal ReplayAnalysis(IReplayApi replay,ISimulationApi simulations){this.replay=replay;this.simulations=simulations;}
        internal string Open(PlaybackSession session,ReplayFrame frame)
        {
            Dispose();
            var evidence=replay.GetAnalysisPoint(session,frame.Sequence);
            if(!evidence.IsSuccess)return evidence.Error.Message;
            var cp=evidence.Value.Checkpoint;
            var create=simulations.CreateSimulation(cp.Simulation!);
            if(!create.IsSuccess)return create.Error.Message;
            playback=session;start=cp;current=start.Simulation;model=create.Value;original=evidence.Value.OriginalPlay;
            if(start.Gaps.Contains(RecordGapKind.Rules))note="历史规则存在缺项。遇到首个缺项时试算会停住并显示原因。";
            SetRandomEvidence(evidence.Value,current!);
            return "";
        }
        private void SetRandomEvidence(ReplayAnalysisPoint point,BattleSnapshot snapshot)
        {
            choices.Clear();
            var known=new HashSet<string>(snapshot.Units.Select(u=>u.InstanceId),StringComparer.Ordinal);
            foreach(var row in point.Random)
            {
                var draw=row.Draw;var selected=draw.Selected.ToArray();
                string text=(row.Personal?"本机 #":"#")+row.Sequence+" "+row.Operation+"　"+draw.Stream+"　"+
                    (selected.Length>0?string.Join("、",selected):"未选中")+"　游标 "+draw.CursorBefore+"→"+draw.CursorAfter;
                choices.Add((text,selected.Length>0&&selected.All(known.Contains)?selected:Array.Empty<string>()));
            }
        }
        internal void Render(Action<string> label,Action<string,string,Action> button,Action<string,string,Action<string>> field)
        {
            if(start==null||current==null||model==null)return;
            label("隔离检查点 #"+start.Sequence+"　能量 "+current.Power+"　手牌 "+current.Hand.Count+"　抽牌堆 "+current.DrawCount+"　弃牌堆 "+current.DiscardCount);
            if(note.Length>0)label(note);
            if(original!=null)
                label("可对照的实战动作 #"+original.Payment.Sequence+"　"+original.Payment.Source+"　原行动 "+original.Payment.ActionId+
                    (original.PhysicalCard==null?"":"　物理牌 "+original.PhysicalCard)+(original.Gap==null?"":"　"+original.Gap));
            foreach(string line in history)label(line);
            foreach(var unit in current.Units)label(unit.Name+"　"+unit.InstanceId+"　生命 "+unit.Health+"/"+unit.MaxHealth+"　盾 "+unit.Shield);
            for(int i=0;i<choices.Count;i++)
            {
                var observed=choices[i];
                if(observed.Targets.Length>0)button("Evidence"+i,"采用记录的目标 "+observed.Text,()=>input.AddRange(observed.Targets));
                else label(observed.Text);
            }
            if(choices.Count==0)label("这两个检查点间没有获准读取的随机结果。");
            label("试算的目标输入按顺序消耗，可以选择已记录的目标，也可以填写本次假设的单位 ID。");
            field("RandomInput",string.Join(",",input),value=>{input.Clear();input.AddRange(value.Split(new[]{',','，'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()));});
            var actions=simulations.ListCandidates(model);
            if(!actions.IsSuccess){label(actions.Error.Message);return;}
            foreach(var card in current.Hand.Where(h=>h.UnavailableReason!=null))label(card.Name+"　"+card.UnavailableReason);
            if(actions.Value.Count==0)label("当前视角没有合法出牌动作。");
            for(int i=0;i<actions.Value.Count;i++)
            {
                var play=actions.Value[i];var card=current.Hand.First(h=>h.InstanceId==play.CardInstance);
                string target=current.Units.FirstOrDefault(u=>u.InstanceId==play.TargetInstance)?.Name??"根据规则选取目标";
                button("Sim"+i,card.Name+" → "+target,()=>Step(play,card.Name));
            }
        }
        private void Step(SimulationAction play,string name)
        {
            if(model==null||current==null)return;
            var before=current;
            var outcome=simulations.StepSimulation(model,play,input.ToArray());
            if(!outcome.IsSuccess){note=outcome.Error.Message;return;}
            var step=outcome.Value;
            if(step.FirstGap!=null){note="第一个规则或输入缺口　"+step.FirstGap.Operation+"　"+step.FirstGap.Reason;return;}
            history.Add("#"+step.Index+" "+name+"　"+string.Join("，",step.Changes.Select(d=>d.ObjectId+" "+d.Field+" "+
                (d.IsText?(d.BeforeText??"—")+"→"+(d.AfterText??"—"):d.Before+"→"+d.After))));
            if(step.UsedRandomInputs.Count>0)history.Add("本步随机输入　"+string.Join("、",step.UsedRandomInputs));
            input.RemoveRange(0,step.UsedRandomInputs.Count);current=step.Snapshot;
            CompareOriginal(before,step,play);
        }
        private static string FieldValue(SimulationDelta delta,bool expected)=>delta.IsText?
            (expected?delta.BeforeText:delta.AfterText)??"—":(expected?delta.Before:delta.After).ToString();
        private static string State(RecordedUnit unit)=>unit.Health+"/"+unit.MaximumHealth+"　盾 "+unit.Shield+"　"+
            (unit.Dead?"倒下":"存活")+"　状态 "+string.Join("、",unit.Buffs.OrderBy(b=>b.Id,StringComparer.Ordinal).Select(b=>b.Id+"×"+b.Level));
        private static string State(VisibleUnit unit)=>unit.Health+"/"+unit.MaxHealth+"　盾 "+unit.Shield+"　"+
            (unit.Active?"存活":"倒下")+"　状态 "+string.Join("、",unit.Buffs.OrderBy(b=>b.Id,StringComparer.Ordinal).Select(b=>b.Id+"×"+b.Stacks));
        private void CompareOriginal(BattleSnapshot before,SimulationStep step,SimulationAction play)
        {
            var witness=original;original=null;
            if(witness==null){note="这一步从当前试算状态继续，没有连续的实战动作可对照。";return;}
            var fact=witness.Payment;
            var card=before.Hand.FirstOrDefault(c=>c.InstanceId==play.CardInstance);
            if(witness.PhysicalCard!=play.CardInstance||card==null||card.DefinitionId!=fact.Source||
                card.Target==SimulationTarget.Selected&&play.TargetInstance!=fact.TargetId)
            {
                note=witness.PhysicalCard==null?witness.Gap??"缺少原物理牌。":"本次选择的物理牌或目标与实战不同，已进入假设分支。";
                return;
            }
            history.Add("实战 #"+fact.Sequence+"　"+fact.OperationId+"　实付 "+fact.Paid+"　试算扣费 "+card.ChargedPower+
                "　步前后能量 "+before.Power+"→"+step.Snapshot.Power);
            if(witness.Gap!=null)history.Add(witness.Gap);
            foreach(var group in witness.Settlements.Where(f=>f.Before!=null&&f.After!=null).GroupBy(f=>(f.Before!.Id,f.Before.Generation)))
            {
                var first=group.First();var last=group.Last();
                var source=before.Units.FirstOrDefault(u=>u.InstanceId==group.Key.Id);
                var result=step.Snapshot.Units.FirstOrDefault(u=>u.InstanceId==group.Key.Id);
                bool sameGeneration=start?.Units.Any(u=>u.Id==group.Key.Id&&u.Generation==group.Key.Generation)==true;
                if(!sameGeneration||source==null)
                {history.Add(group.Key.Id+"　实战单位代次 "+group.Key.Generation+" 与起始试算单位无法对应。");continue;}
                string prior=State(first.Before!);string simulatedPrior=State(source);
                history.Add("#"+first.Sequence+"–"+last.Sequence+"　"+group.Key.Id+"　实战 "+prior+" → "+State(last.After!));
                history.Add("试算 "+simulatedPrior+" → "+(result==null?"已离场":State(result))+
                    (prior!=simulatedPrior?"　该单位在本动作开始前已经存在差异。":""));
            }
            var closing=witness.ClosingCheckpoint;
            if(closing?.Simulation==null||playback==null){note="对照止于这一步有原始见证的字段。";return;}
            var compared=simulations.CompareStep(closing.Simulation,step.Snapshot);
            if(!compared.IsSuccess){note=compared.Error.Message;return;}
            history.Add("实战结束检查点 #"+closing.Sequence+"　完整可见字段差异 "+compared.Value.Count+" 项");
            foreach(var diff in compared.Value)
                history.Add(diff.ObjectId+"　"+diff.Field+"　实战 "+FieldValue(diff,true)+"　试算 "+FieldValue(diff,false));
            if(compared.Value.Count>0){note="后续动作沿本次假设继续。可从下一个实战检查点重新对照。";return;}
            var next=replay.GetAnalysisPoint(playback,closing.Sequence);
            if(next.IsSuccess&&next.Value.Checkpoint.Sequence==closing.Sequence)
            {
                start=closing;original=next.Value.OriginalPlay;
                SetRandomEvidence(next.Value,step.Snapshot);
            }
            note=original==null?"已对齐实战结束检查点，本段后续缺少可对照的出牌。":"当前可见状态已对齐，可继续对照下一次原行动。";
        }
        public void Dispose()
        {if(model!=null)simulations.CloseSimulation(model);model=null;current=null;start=null;playback=null;original=null;input.Clear();choices.Clear();history.Clear();note="";}
    }
}
