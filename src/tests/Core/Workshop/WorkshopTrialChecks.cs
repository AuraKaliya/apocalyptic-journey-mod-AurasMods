using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Aura.Core.Api.Simulation;
using Aura.Core.Records;
using Aura.Core.Simulation;
using Aura.Core.Api.Workshop;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class WorkshopTrialChecks
{
    private static void Measure(string operation,int scale,int count,Action work)
    {
        var timer=new Stopwatch();long first=0,peak=0;
        int collections=GC.CollectionCount(0);
        long bytes=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<count;i++)
        {
            long start=timer.ElapsedTicks;
            timer.Start();work();timer.Stop();
            long cost=timer.ElapsedTicks-start;if(i==0)first=cost;
            peak=Math.Max(peak,cost);
        }
        long alloc=GC.GetAllocatedBytesForCurrentThread()-bytes;
        Console.WriteLine(FormattableString.Invariant($"STUDIO_BENCH {operation} n={scale} runs={count} first_ms={1000d*first/Stopwatch.Frequency:F3} avg_ms={timer.Elapsed.TotalMilliseconds/count:F3} max_ms={1000d*peak/Stopwatch.Frequency:F3} B_per_run={alloc/count} gc0={GC.CollectionCount(0)-collections}"));
    }
    internal static void Run(string root)
    {
        using var ctx=new WorkshopContext(root);
        var api=ctx.Api;var tools=(IWorkshopBlueprintApi)api;var trials=(IWorkshopTrialApi)api;
        WorkDraft Card(string id,string effect,int amount=1)
        {
            var card=Take(api.OpenDraft(WorkKind.Card,id,true));
            var c=card.Content;c.Name="练习"+id;c.Cost=0;c.Nodes.Clear();
            var graph=c.Blueprint=new WorkBlueprint{Targeted=false};
            graph.Nodes.Add(Take(tools.CreateNode("entry.Use","start")));
            var action=Take(tools.CreateNode("effect."+effect,"action"));
            action.Numbers["a"]=new WorkOperand{Filled=true,Value=amount};
            graph.Nodes.Add(action);graph.Edges.Add(new WorkEdge{From="start",To="action"});
            return card;
        }
        TrialReport RunCard(TrialPosition start,WorkDraft card,TrialChoice? pick=null,string? held=null)=>
            Take(trials.TryCard(start,card,WorkTrigger.Use,null,pick==null?Array.Empty<TrialChoice>():new[]{pick},handInstance:held));
        var scene=new PracticeScene{Actors={new PracticeActor{Name="使用者",Side=VisibleSide.LocalPlayer},
            new PracticeActor{Name="目标",Side=VisibleSide.Enemy}}};
        var first=Take(trials.CreatePractice(scene));
        Check(!trials.Freeze(first.Snapshot).IsSuccess,"练习快照不能伪装成战斗快照");
        var capture=RecordedSimulation.Save(first.Snapshot);
        capture["work"]!["LateThrow"]=false;capture["work"]!["HasTransforms"]=true;
        var restored=RecordedSimulation.Restore(capture,ctx.Author.Id,new object());
        var written=RecordedSimulation.Save(restored);
        Check((bool?)written["work"]?["LateThrow"]==false&&(bool?)written["work"]?["HasTransforms"]==true,"回放保留出牌时点和额外战斗规则");
        var a=Card("A","Shield",4);var b=Card("B","SelectFromDiscard");b.Content.Burnout=true;
        var one=RunCard(first,a);
        Check(one.Outcome==TrialOutcome.Complete&&one.Position.Discard.Count==1&&first.Discard.Count==0,"试算只修改派生快照");
        a.Content.Name="已经改名";a.Content.Blueprint!.Nodes.Last().Numbers["a"].Value=37;
        var two=RunCard(one.Position,b);
        Check(two.Outcome==TrialOutcome.Waiting&&two.Position.Discard.Count==1&&two.Pending!=null,"从弃牌堆取回刚打出的练习牌");
        var id=one.Position.Discard.Single().InstanceId;
        var done=RunCard(one.Position,b,two.Pending!.Choose(id));
        var frozen=Take(trials.PracticeCard(done.Position,id));
        frozen.Content.Blueprint!.Nodes.Last().Numbers["a"].Value=99;
        var again=RunCard(done.Position,frozen,null,id);
        Check(again.Outcome==TrialOutcome.Complete&&again.Position.Snapshot.Units[0].Shield==8&&again.Position.Discard.Single().Name=="练习A"&&
            done.Position.Snapshot.Hand.Count==1,"继续使用冻结的试算牌，后续修改不改变旧版本");
        var alt=Card("Alt","Shield");var firstOrder=RunCard(one.Position,alt);
        var reorder=RunCard(RunCard(first,alt).Position,a);
        var selection=RunCard(firstOrder.Position,b).Pending!;
        Check(RunCard(reorder.Position,b,selection.Choose(selection.Candidates[0])).Outcome==TrialOutcome.Waiting,"交换续打顺序后仍需确认具体实牌");
        var dead=Card("dead","Shield");dead.Content.Blueprint!.Nodes[0]=Take(tools.CreateNode("entry.Draw","start"));
        scene.Actors[0].Health=0;
        var unavailable=Take(trials.TryCard(Take(trials.CreatePractice(scene)),dead,WorkTrigger.Draw,null,Array.Empty<TrialChoice>()));
        Check(unavailable.Outcome==TrialOutcome.Blocked&&unavailable.Position.Snapshot.Units[0].Shield==0,"失去行动身体不可在抽到时生效");
        scene.Actors[0].Health=10;
        var normal=Take(api.SaveDraft(Card("normal","Shield")));
        var fire=Card("burnout","Shield");fire.Content.Burnout=true;fire=Take(api.SaveDraft(fire));
        var sequence=Card("scheduled","Discard");
        var fetch=Take(tools.CreateNode("effect.SelectFromDiscard","fetch"));fetch.Numbers["a"]=new WorkOperand{Filled=true,Value=1};
        sequence.Content.Blueprint!.Nodes.Add(fetch);sequence.Content.Blueprint.Edges.Add(new WorkEdge{From="action",To="fetch"});
        scene.Hand.Add(normal.LocalId);
        var origin=Take(trials.CreatePractice(scene));var paused=RunCard(origin,sequence);
        var second=RunCard(origin,sequence,paused.Pending!.Choose(origin.Snapshot.Hand[0].InstanceId));
        Check(second.Pending?.Candidates.Count==2&&second.Position.Discard.Count==2,"首次主动选牌后，延后丢弃的本牌和选定牌都在弃牌堆");
        scene.Hand.Clear();
        scene.Deck.Add(normal.LocalId);
        var drawThenTake=Card("drawThenTake","Draw");
        drawThenTake.Content.Blueprint!.Nodes.Add(fetch);drawThenTake.Content.Blueprint.Edges.Add(new WorkEdge{From="action",To="fetch"});
        var afterDraw=RunCard(Take(trials.CreatePractice(scene)),drawThenTake);
        Check(afterDraw.Pending?.Candidates.Count==1&&afterDraw.Position.Snapshot.Hand.Count==1,"实际入手的抽牌等待续步前完成本牌延后丢弃");
        scene.Deck.Clear();
        var drop=Card("drop","Discard");drop.Content.Burnout=true;
        scene.Hand.AddRange(new[]{fire.LocalId,normal.LocalId});
        var start=Take(trials.CreatePractice(scene));
        var wait=RunCard(start,drop);
        var discard=wait.Pending!.Choose(start.Snapshot.Hand[0].InstanceId);
        var settled=RunCard(start,drop,discard);
        Check(settled.Position.Discard.Single().DefinitionId==fire.LocalId&&settled.Position.Snapshot.Hand.Count==1,"主动丢弃不触发使用后焚毁");
        scene.Hand.Reverse();
        Check(RunCard(Take(trials.CreatePractice(scene)),drop,discard).Outcome==TrialOutcome.Waiting,"牌序改变不得沿用旧选择");
        scene.Hand.AddRange(Enumerable.Repeat(normal.LocalId,8));scene.Deck.Add(normal.LocalId);scene.Discard.Add(fire.LocalId);
        var full=Take(trials.CreatePractice(scene));
        var draw=Card("draw","Draw");draw.Content.Burnout=true;
        var blocked=RunCard(full,draw);
        Check(blocked.Outcome==TrialOutcome.Complete&&blocked.Position.Deck.Count==1&&blocked.Position.Discard.Count==1,"满手时普通抽牌不移区");
        var chosen=RunCard(full,b,RunCard(full,b).Pending!.Choose(full.Discard[0].InstanceId));
        Check(chosen.Position.Deck.Count==2&&chosen.Position.Deck[0].DefinitionId==fire.LocalId&&chosen.Position.Discard.Count==0,"满手时取回的指定牌移至牌堆顶");
        scene.Hand.RemoveAt(9);
        draw.Content.Blueprint!.Nodes.Last().Numbers["a"].Value=2;
        var reshuffle=RunCard(Take(trials.CreatePractice(scene)),draw);
        Check(reshuffle.Outcome==TrialOutcome.Partial&&reshuffle.Position.Snapshot.Hand.Count==9&&reshuffle.Position.Deck.Count==1,
            "原始抽牌数触发重洗时，先停止再考虑手牌余量");
        scene.Hand.Add(normal.LocalId);
        Take(trials.SavePractice(scene,false));
        Check(!trials.SavePractice(scene,false).IsSuccess&&Take(trials.ListPractices()).Single().Hand.Count==10,"覆盖个人场景需要确认");
        Take(trials.DeletePractice(scene.Name));
        Check(Take(trials.ListPractices()).Count==0,"场景可单独删除");
        foreach(var size in new[]{10,50,128,256})
        {
            var work=Card("graph"+size,"Shield");var graph=work.Content.Blueprint!;
            while(graph.Nodes.Count<size)
            {
                int i=graph.Nodes.Count;
                var node=Take(tools.CreateNode(i<128?"effect.Shield":"node.Note","n"+i));
                node.X=i%16*370;node.Y=i/16*288;
                if(i<128)
                {
                    node.Numbers["a"]=new WorkOperand{Filled=true,Value=1};
                    graph.Edges.Add(new WorkEdge{From=graph.Nodes.Last().Id,To=node.Id});
                }
                else node.Label="批注 "+i;
                graph.Nodes.Add(node);
            }
            Measure("inspect",size,5,()=>Check(Take(trials.InspectBlueprint(work)).Errors.Count==0,"有效草稿检查"));
            Measure("execute",size,8,()=>Check(RunCard(first,work).Position.Snapshot.Units[0].Shield==Math.Min(size,128)-1,"轨迹与实际累加一致"));
        }
        // The volume sweep is opt-in. Ordinary workshop checks do not need hundreds of file commits.
        if(Environment.GetEnvironmentVariable("AURA_STUDIO_VOLUME")!="1")return;
        int saved=2;
        foreach(int size in new[]{10,100,500})
        {
            while(saved<size)Take(api.SaveDraft(Card("item"+(++saved),"Shield")));
            Measure("shelf",size,6,()=>Check(Take(api.ListDrafts(WorkKind.Card)).Count==size,"作品数不符"));
        }
        var queue=new List<WorkImportFile>();var cards=(ICardCollection)api;
        foreach(int size in new[]{1,10,50})
        {
            while(queue.Count<size)
            {
                var source=Card("file"+queue.Count,"Shield");
                queue.Add(Take(ctx.Exchange.InspectWorkFile(File.ReadAllBytes(Take(ctx.Exchange.ExportDraft(source))))));
            }
            var inputs=queue.Select(file=>(file,0)).ToArray();
            Measure("imports",size,3,()=>{var result=Take(cards.InspectCards(inputs));Check(result.Count==size&&result.All(r=>r.IsSuccess&&r.Value.Allowed),"导入预览");});
        }
    }
}
