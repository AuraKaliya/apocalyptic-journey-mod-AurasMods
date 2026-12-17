using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;

namespace AuraTools.Presentation
{
    internal sealed class ReplayAnalysis : IDisposable
    {
        private sealed class RandomEvidenceItem
        {
            internal readonly string ReadableText,TechnicalText;
            internal readonly string[] Targets;
            internal RandomEvidenceItem(string readable,string technical,string[] targets)
            {ReadableText=readable;TechnicalText=technical;Targets=targets;}
        }
        private sealed class AnalysisLogItem
        {
            internal readonly string Readable;
            internal readonly string? Technical;
            internal AnalysisLogItem(string readable,string? technical=null){Readable=readable;Technical=technical;}
        }

        private readonly IReplayApi replay;
        private readonly ISimulationApi simulations;
        private SimulationHandle? model;
        private BattleSnapshot? current;
        private RecordCheckpoint? start;
        private PlaybackSession? playback;
        private ReplayRecordedPlay? original;
        private readonly List<string> input=new List<string>();
        private readonly List<RandomEvidenceItem> choices=new List<RandomEvidenceItem>();
        private readonly List<AnalysisLogItem> history=new List<AnalysisLogItem>();
        private string note="";
        private bool showTech;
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
            var names=snapshot.Units.ToDictionary(u=>u.InstanceId,u=>SafeText(u.Name,"未命名单位"),StringComparer.Ordinal);
            foreach(var row in point.Random)
            {
                var draw=row.Draw;var selected=draw.Selected.ToArray();
                string readable=selected.Length>0?string.Join("、",selected.Select(id=>names.TryGetValue(id,out string? unitName)?unitName:"未知目标")):"未选中";
                string technical=(row.Personal?"本机 #":"#")+row.Sequence+" "+row.Operation+"　"+draw.Stream+"　"+
                    (selected.Length>0?string.Join("、",selected):"未选中")+"　游标 "+draw.CursorBefore+"→"+draw.CursorAfter;
                choices.Add(new RandomEvidenceItem(readable,technical,selected.Length>0&&selected.All(names.ContainsKey)?selected:Array.Empty<string>()));
            }
        }
        internal ViewComponent RenderWorkspace(Action<string,Action> registerButton,ViewComponent leaveButton,ViewComponent backButton,IEnumerable<ViewComponent>? extraFooter=null)
        {
            if(start==null||current==null||model==null)return new ViewComponent("Hidden",ComponentKind.Hidden);
            int keySeq=0;
            string NextKey(string prefix)=>prefix+(keySeq++);
            ViewComponent Text(string text)=>GuiControls.Label(NextKey("Text"),text);
            ViewComponent Btn(string key,string label,Action action,GuiActionRole role=GuiActionRole.Standard,bool selectedFlag=false,bool enabled=true)
            {
                registerButton(key,action);
                return role switch
                {
                    GuiActionRole.Primary=>GuiControls.Primary(key,label,enabled),
                    GuiActionRole.Danger=>GuiControls.Danger(key,label,enabled),
                    GuiActionRole.Choice=>GuiControls.Choice(key,label,selectedFlag,enabled),
                    GuiActionRole.Switch=>GuiControls.Switch(key,label,selectedFlag,enabled),
                    _=>GuiControls.Action(key,label,enabled)
                };
            }

            var headerLines=new List<ViewComponent>{
                GuiControls.Heading("AnalysisTitle","隔离试算与实战对照"),
                GuiControls.Row("AnalysisSummary",
                    Text("能量 "+current.Power+" · 手牌 "+current.Hand.Count+" · 抽牌堆 "+current.DrawCount+" · 弃牌堆 "+current.DiscardCount),
                    Btn("ToggleAnalysisTech",showTech?"收起技术详情":"展开技术详情",()=>showTech=!showTech,GuiActionRole.Switch,showTech))};
            if(note.Length>0)headerLines.Add(Text(note));
            var header=new ViewComponent("AnalysisHeader",ComponentKind.Column,children:headerLines);

            var leftItems=new List<ViewComponent>{
                GuiControls.Section("UnitsHeading","当前战况与单位"),
                GuiControls.TableRow("AnalysisUnitsHeader",Text("单位"),Text("阵营"),Text("生命"),Text("护盾"),Text("状态"))};
            foreach(var unit in current.Units)
            {
                string unitStatus=(unit.Active?"存活":"倒下")+(unit.Buffs.Count==0?"":" · "+(showTech?string.Join("、",unit.Buffs.Select(b=>b.Id+"×"+b.Stacks)):unit.Buffs.Count+" 种状态"));
                leftItems.Add(GuiControls.TableRow(NextKey("UnitRow"),
                    Text(SafeText(unit.Name,"未命名单位")),
                    Text(SideName(unit.Side)),
                    Text(unit.Health+"/"+unit.MaxHealth),
                    Text(unit.Shield.ToString()),
                    Text(unitStatus)));
            }

            leftItems.Add(GuiControls.Section("TargetQueueHeading","假设目标（按消耗顺序点选）"));
            leftItems.Add(Text("点选下方当前单位可按顺序追加假设目标，试算时将按排列顺序依次消耗。"));
            if(input.Count==0)leftItems.Add(Text("当前未指定假设目标。"));
            else
            {
                for(int i=0;i<input.Count;i++)
                {
                    string targetId=input[i];
                    leftItems.Add(Text((i+1)+". "+ResolveUnitName(current,targetId)));
                }
            }
            leftItems.Add(GuiControls.Row("TargetQueueActions",
                Btn("UndoTarget","移除末位目标",()=>{if(input.Count>0)input.RemoveAt(input.Count-1);},enabled:input.Count>0),
                Btn("ClearTargets","清空假设目标",()=>input.Clear(),enabled:input.Count>0)));

            bool anyUnitButton=false;
            for(int i=0;i<current.Units.Count;i++)
            {
                var unit=current.Units[i];
                if(!unit.Active)continue;
                anyUnitButton=true;
                string unitId=unit.InstanceId;
                leftItems.Add(Btn("PickTarget"+i,"追加目标 · "+SafeText(unit.Name,"未命名单位")+"（"+SideName(unit.Side)+"）",()=>input.Add(unitId)));
            }
            if(!anyUnitButton)leftItems.Add(Text("当前没有可点选的存活单位。"));

            if(choices.Count==0)leftItems.Add(Text("这两个检查点间没有获准读取的随机结果。"));
            else
            {
                for(int i=0;i<choices.Count;i++)
                {
                    var observed=choices[i];
                    if(observed.Targets.Length>0)
                        leftItems.Add(Btn("Evidence"+i,"按顺序采用记录目标 · "+observed.ReadableText,()=>input.AddRange(observed.Targets)));
                    else
                        leftItems.Add(Text("记录随机结果："+observed.ReadableText));
                }
            }

            leftItems.Add(GuiControls.Section("HandHeading","手牌与合法出牌动作"));
            var actions=simulations.ListCandidates(model);
            if(!actions.IsSuccess)leftItems.Add(Text(actions.Error.Message));
            else
            {
                if(actions.Value.Count==0)leftItems.Add(Text("当前视角没有合法出牌动作。"));
                for(int i=0;i<actions.Value.Count;i++)
                {
                    var play=actions.Value[i];
                    var card=current.Hand.First(h=>h.InstanceId==play.CardInstance);
                    string cardName=SafeText(card.Name,"未命名卡牌");
                    string target=play.TargetInstance==null?"根据规则选取目标":ResolveUnitName(current,play.TargetInstance);
                    leftItems.Add(Btn("Sim"+i,cardName+" → "+target+"（门槛 "+card.RequiredPower+" · 实扣 "+card.ChargedPower+"）",()=>Step(play,cardName),GuiActionRole.Primary));
                }
            }
            foreach(var card in current.Hand.Where(h=>h.UnavailableReason!=null))
                leftItems.Add(Text(SafeText(card.Name,"未命名卡牌")+"（门槛 "+card.RequiredPower+"）· 不可用："+card.UnavailableReason));

            var rightItems=new List<ViewComponent>{GuiControls.Section("CompareHeading","可对照的实战与结果")};
            if(original!=null)
            {
                string origCard=SafeText(current.Hand.FirstOrDefault(c=>c.InstanceId==original.PhysicalCard)?.Name,"已打出的卡牌");
                string origTarget=original.Payment.TargetId==null?"按规则目标":ResolveUnitName(current,original.Payment.TargetId);
                rightItems.Add(Text("待对照实战出牌："+origCard+" → "+origTarget+" · 实付能量 "+original.Payment.Paid));
                if(original.Gap!=null)rightItems.Add(Text("原记录缺项："+original.Gap));
            }
            else rightItems.Add(Text("当前起点无连续可对照的实战出牌，可继续假设试算。"));

            if(history.Count==0)rightItems.Add(Text("尚未执行试算步骤，请在左侧选择合法出牌动作。"));
            else foreach(var item in history)rightItems.Add(Text(item.Readable));

            if(showTech)
            {
                rightItems.Add(GuiControls.Section("TechHeading","技术详情"));
                rightItems.Add(Text("检查点序号 #"+start.Sequence));
                if(original!=null)
                    rightItems.Add(Text("实战动作 #"+original.Payment.Sequence+"　"+original.Payment.Source+"　原行动 "+original.Payment.ActionId+
                        (original.PhysicalCard==null?"":"　物理牌 "+original.PhysicalCard)));
                foreach(var unit in current.Units)
                    rightItems.Add(Text("单位 ID："+SafeText(unit.Name,"未命名单位")+" = "+unit.InstanceId));
                if(input.Count>0)rightItems.Add(Text("目标队列 ID："+string.Join(" → ",input)));
                foreach(var observed in choices)rightItems.Add(Text("随机证据："+observed.TechnicalText));
                foreach(var item in history)if(!string.IsNullOrEmpty(item.Technical))rightItems.Add(Text(item.Technical!));
            }

            var body=GuiControls.DetailSplit("AnalysisSplit",
                GuiControls.List("AnalysisLeft",leftItems),
                GuiControls.List("AnalysisRight",rightItems));
            var footerItems=new List<ViewComponent>{leaveButton,backButton};
            if(extraFooter!=null)footerItems.AddRange(extraFooter);
            return GuiControls.Detail("AnalysisWorkspace",GuiDetailLayout.Editor,header,body,GuiControls.Row("AnalysisFooter",footerItems.ToArray()),leaveButton.Key);
        }
        private void Step(SimulationAction play,string name)
        {
            if(model==null||current==null)return;
            var before=current;
            var outcome=simulations.StepSimulation(model,play,input.ToArray());
            if(!outcome.IsSuccess){note=outcome.Error.Message;return;}
            var step=outcome.Value;
            if(step.FirstGap!=null){note="第一个规则或输入缺口　"+step.FirstGap.Operation+"　"+step.FirstGap.Reason;return;}
            string readableChanges=step.Changes.Count==0?"无可见数值变化":string.Join("，",step.Changes.Select(d=>
                ResolveObjectName(before,step.Snapshot,d.ObjectId)+" "+FieldLabel(d.Field)+" "+
                (d.IsText?(d.BeforeText??"—")+"→"+(d.AfterText??"—"):d.Before+"→"+d.After)));
            string technicalChanges=string.Join("，",step.Changes.Select(d=>d.ObjectId+" "+d.Field+" "+
                (d.IsText?(d.BeforeText??"—")+"→"+(d.AfterText??"—"):d.Before+"→"+d.After)));
            history.Add(new AnalysisLogItem("试算步骤 "+step.Index+" · "+name+"："+readableChanges,"#"+step.Index+" "+name+"　"+technicalChanges));
            if(step.UsedRandomInputs.Count>0)
                history.Add(new AnalysisLogItem("本步消耗假设目标："+string.Join("、",step.UsedRandomInputs.Select(id=>ResolveObjectName(before,step.Snapshot,id))),
                    "本步随机输入　"+string.Join("、",step.UsedRandomInputs)));
            input.RemoveRange(0,step.UsedRandomInputs.Count);current=step.Snapshot;
            CompareOriginal(before,step,play);
        }
        private static string SafeText(string? value,string fallback)=>string.IsNullOrWhiteSpace(value)?fallback:value!;
        private static string SideName(VisibleSide side)=>side==VisibleSide.Enemy?"敌方":"我方";
        private static string ResolveUnitName(BattleSnapshot snapshot,string id)=>
            SafeText(snapshot.Units.FirstOrDefault(u=>u.InstanceId==id)?.Name,"已离场/未知单位");
        private static string ResolveObjectName(BattleSnapshot before,BattleSnapshot after,string objectId)
        {
            var unit=before.Units.FirstOrDefault(u=>u.InstanceId==objectId)??after.Units.FirstOrDefault(u=>u.InstanceId==objectId);
            if(unit!=null)return SafeText(unit.Name,"未命名单位");
            var card=before.Hand.FirstOrDefault(c=>c.InstanceId==objectId)??after.Hand.FirstOrDefault(c=>c.InstanceId==objectId);
            if(card!=null)return SafeText(card.Name,"未命名卡牌");
            return "战局";
        }
        private static string FieldLabel(string field)=>field switch{"Power"=>"能量","Health"=>"生命","Shield"=>"护盾",_=>field};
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
            string cardName=SafeText(card.Name,"未命名卡牌");
            history.Add(new AnalysisLogItem(
                "对照实战出牌（"+cardName+"）：实付能量 "+fact.Paid+"，试算扣费 "+card.ChargedPower+"；能量 "+before.Power+"→"+step.Snapshot.Power,
                "实战 #"+fact.Sequence+"　"+fact.OperationId+"　实付 "+fact.Paid+"　试算扣费 "+card.ChargedPower+"　步前后能量 "+before.Power+"→"+step.Snapshot.Power));
            if(witness.Gap!=null)history.Add(new AnalysisLogItem("实战缺项："+witness.Gap));
            foreach(var group in witness.Settlements.Where(f=>f.Before!=null&&f.After!=null).GroupBy(f=>(f.Before!.Id,f.Before.Generation)))
            {
                var first=group.First();var last=group.Last();
                var source=before.Units.FirstOrDefault(u=>u.InstanceId==group.Key.Id);
                var result=step.Snapshot.Units.FirstOrDefault(u=>u.InstanceId==group.Key.Id);
                string unitName=SafeText(source?.Name??result?.Name??first.Before?.Name,"未命名单位");
                bool sameGeneration=start?.Units.Any(u=>u.Id==group.Key.Id&&u.Generation==group.Key.Generation)==true;
                if(!sameGeneration||source==null)
                {
                    history.Add(new AnalysisLogItem(unitName+" 的实战单位代次与起始试算单位无法对应。",
                        group.Key.Id+"　实战单位代次 "+group.Key.Generation+" 与起始试算单位无法对应。"));
                    continue;
                }
                string prior=State(first.Before!);string simulatedPrior=State(source);
                history.Add(new AnalysisLogItem(
                    unitName+" 结算对照 · 实战 "+prior+" → "+State(last.After!),
                    "#"+first.Sequence+"–"+last.Sequence+"　"+group.Key.Id+"　实战 "+prior+" → "+State(last.After!)));
                history.Add(new AnalysisLogItem(
                    unitName+" 试算结果 · "+simulatedPrior+" → "+(result==null?"已离场":State(result))+(prior!=simulatedPrior?"（本动作开始前已存在差异）":""),
                    "试算 "+simulatedPrior+" → "+(result==null?"已离场":State(result))+(prior!=simulatedPrior?"　该单位在本动作开始前已经存在差异。":"")));
            }
            var closing=witness.ClosingCheckpoint;
            if(closing?.Simulation==null||playback==null){note="对照止于这一步有原始见证的字段。";return;}
            var compared=simulations.CompareStep(closing.Simulation,step.Snapshot);
            if(!compared.IsSuccess){note=compared.Error.Message;return;}
            history.Add(new AnalysisLogItem("实战结束检查点对照：完整可见字段差异 "+compared.Value.Count+" 项",
                "实战结束检查点 #"+closing.Sequence+"　完整可见字段差异 "+compared.Value.Count+" 项"));
            foreach(var diff in compared.Value)
            {
                string objName=ResolveObjectName(before,step.Snapshot,diff.ObjectId);
                history.Add(new AnalysisLogItem(
                    objName+" · "+FieldLabel(diff.Field)+"：实战 "+FieldValue(diff,true)+"，试算 "+FieldValue(diff,false),
                    diff.ObjectId+"　"+diff.Field+"　实战 "+FieldValue(diff,true)+"　试算 "+FieldValue(diff,false)));
            }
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
        {if(model!=null)simulations.CloseSimulation(model);model=null;current=null;start=null;playback=null;original=null;input.Clear();choices.Clear();history.Clear();note="";showTech=false;}
    }
}
