using System;
using System.IO;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Tactics;
using Aura.Core.Simulation;
using Newtonsoft.Json.Linq;

namespace Aura.Combat.Tests;

internal static partial class TacticalChecks
{
    private static void DecisionChecks(string root,TacticalPlanner planner)
    {
        var frame=planner.Frame;
        string body="{\"strategy\":\"稳住护盾\",\"reason\":\""+new string('甲',90)+"\",\"risk\":\"<误导>\",\"detail\":\""+
            new string('乙',540)+"\",\"preference\":{\"kind\":\"hand\",\"ref\":\"H2\",\"direction\":\"hold\"}}";
        string read=TacticalService.FormatAnswer(body,false,false,frame,out string detail,out var offer);
        Require(read.Length<=80&&read.Contains("稳住护盾")&&read.Contains("＜误导＞")&&detail.Length>0&&read.Length+detail.Length<=150&&
            offer?.Instance=="hit"&&frame.Preference==null,"The reply was long, unsafe, or self-authorizing.");
        read=TacticalService.FormatAnswer(body,true,false,frame,out detail,out _);
        Require(detail.Length>150&&read.Length+detail.Length<=400,"Deep reply was not bounded.");
        read=TacticalService.FormatAnswer(body,false,true,frame,out detail,out var unsolicited);
        Require(read.Length+detail.Length<=80&&unsolicited==null,"An automatic message tried to change intent.");
        foreach(var invalid in new[]{"[1,2]","{","{\"strategy\":\"A\",\"strategy\":\"B\"}",body+"garbage"})
        {
            var fallback=TacticalService.FormatAnswer(invalid,false,false,frame,out _,out var unsafeOffer);
            Require(fallback.Contains("本地计划")&&unsafeOffer==null,"Ill-formed reply was accepted.");
        }
        Require(TacticalService.PartialAnswer("{\"strategy\"")==""&&TacticalService.PartialAnswer("建议留手")=="建议留手"&&
            TacticalService.PartialAnswer(new string('文',160)).Length<=80,"Partial text was leaked or hidden.");
        Require(BattlePreference.Parse(JObject.Parse("{kind:'hand',ref:'H02',direction:'hold'}"),frame)==null,"Noncanonical card id accepted.");
        var held=frame.With(frame.State,"");held.Preference=offer;
        var hand=held.State.Hand;
        foreach(var kind in new[]{AutoActionKind.PlayCard,AutoActionKind.CardChoice})
        {
            var first=TacticalEvaluation.Evaluate(held,new TacticalMove(held,new AutoCandidate("hit",kind,"wave")),planner.Rules);
            var twin=TacticalEvaluation.Evaluate(held,new TacticalMove(held,new AutoCandidate("sleep",kind,"wave")),planner.Rules);
            Require(first.Blocked!=""&&twin.Blocked=="","Hold was applied to a different physical copy.");
        }
        Require(planner.FollowPrefix("H1,H2@U2",out var current,out _)&&current[0].After!=null,"Missing verified test path.");
        Require(offer!.Describe(frame.With(current[0].After!,"")).Contains("第 1 张"),"Hand index did not follow the card.");
        Require(planner.FollowPrefix("H1,END",out var alternative,out _),"No alternative.");
        var pick=planner.ListOptions(current,"",new object(),alternative).Single(x=>x.Suggested);
        Require(!pick.Current&&pick.Token=="H1,END"&&planner.Compare(current,alternative).Difference.Contains("前 1 步相同"),
            "Same-first-step proposal was dropped.");
        var step=current[0];
        Require(PilotOrder.Beneficial(frame.State,step.After!)&&!PilotOrder.Beneficial(frame.State,frame.State),"Empty pilot loop accepted.");
        CardPlayReceipt Event(CardSettlement phase,int debit=0,string id="p")=>
            new(default,id,"charge",CardPlayStatus.Accepted,0,0,debit,Array.Empty<string>(),""){Settlement=phase};
        var order=new PilotOrder(step,1,"t",5);
        Require(!order.Receipt(Event(CardSettlement.Settled),"wake",null)&&
            !order.Receipt(Event(CardSettlement.Pending,1),"wake",null)&&!order.Receipt(Event(CardSettlement.Pending),"another",null)&&
            order.Receipt(Event(CardSettlement.Pending),"wake",null)&&!order.Receipt(Event(CardSettlement.Pending),"wake",null)&&
            !order.Receipt(Event(CardSettlement.Settled,0,"another"),"wake",null)&&
            order.Receipt(Event(CardSettlement.Settled),"wake",null)&&!order.Receipt(Event(CardSettlement.Settled),"wake",null),
            "Duplicate or mismatched payment accepted.");
        Require(!new PilotOrder(current[1],1,"t",0).Receipt(new CardPlayReceipt(default,"a","hit",CardPlayStatus.Accepted,2,0,2,
            Array.Empty<string>(),""){Settlement=CardSettlement.Pending},"wave","other"),"Wrong target was accepted.");
        string search="SetStatus(\"Self\");AddCardByCardList(\"2\",\"all\");";
        Require(NativeCombatCards.IsRetrieval(search)&&NativeCombatCards.RetrievalLimit("timekeeper_18",search)==2&&
            NativeCombatCards.RetrievalLimit("timekeeper_18",search+"DrawCount(\"1\");")==0&&
            NativeCombatCards.RetrievalLimit("other",search)==0&&!NativeCombatCards.IsRetrieval("BurnCard(\"1\");")&&
            NativeCombatCards.UnsafeDisposition(new[]{"Annihilation"}),"Unrelated picker or permanent removal was authorized.");
        Require(TacticalService.NativeHandEffect("SetStatus(\"Self\");ThrowCard(\"1\",\"0\");")==TacticalEffect.DiscardOne&&
            TacticalService.NativeHandEffect("BurnCard(\"1\",\"2\");")==TacticalEffect.BurnOne&&
            TacticalService.NativeHandEffect("ThrowCard(\"2\");")==TacticalEffect.None&&
            TacticalService.NativeHandEffect("ThrowCard(\"1\");ThrowCard(\"1\");")==TacticalEffect.None,"Invalid hand selection classification.");
        Require(TacticalService.MaySkipHandPick("BurnCard(\"1\",\"2\");")&&
            !TacticalService.MaySkipHandPick("ThrowCard(\"1\",\"0\");"),"Optional cost was treated as a mandatory sacrifice.");
        var sample=frame.State;
        var blood=new BattleSnapshot(sample.Battle,sample.Player,sample.Revision,sample.ActorUnitId,true,sample.Power+1,
            sample.DrawCount,sample.DiscardCount,sample.Hand,sample.Units.Select(x=>x.InstanceId!=sample.ActorUnitId?x:
                new VisibleUnit(x.InstanceId,x.Name,x.Side,x.Health-1,x.MaxHealth,x.Shield,true)).ToArray(),sample.Boundary);
        Require(!PilotOrder.Beneficial(sample,blood),"A repeatable self-harm cost was authorized.");
        DeckCandidate Card(int i,int cost,string command)=>new(i,"physical"+i,"同名","d"+i,cost,SimulationTarget.Self,
            CardRule.Read("SetStatus(\"Self\");"+command,SimulationTarget.Self,false,1,null),true);
        var candidates=new[]{Card(0,3,"ChangeDefence(\"10\");"),Card(1,0,"ChangeDefence(\"8\");"),Card(2,0,"ChangeDefence(\"1\");")};
        var top=DeckPick.Rank(planner,candidates,Array.Empty<int>(),default);
        Require(top.Length==3&&top.First().Card.Index==1&&top.First().Verified&&!top.Last().Verified,"Picker ignored price, identity, or verified outcome.");
        var rest=DeckPick.Rank(planner,candidates,new[]{1},default);
        Require(rest.Length==2&&rest.First().Card.Index==2&&!rest.Any(p=>p.Card.Index==1)&&frame.State.Hand.Count==3,"Selected card was offered again.");
        Require(DeckPick.Rank(planner,candidates,new[]{99},default).Length==0&&
            DeckPick.Rank(planner,candidates,Array.Empty<int>(),new CancellationToken(true)).Length==0,"Stale picker ranking leaked.");
        foreach(bool full in new[]{false,true})
        {
            string folder=Path.Combine(root,"journal-"+full);
            using var trace=new DecisionJournal(folder,"test",full);
            trace.Record("inquiry",2,new{calls=2},new{question="私有内容",input="{\"api_key\":\"sample-secret\"}",
                password="another-secret",note="Authorization: Bearer third-secret",row="sk-fourth-secret"},8);
            trace.Plan(planner,2,current,"本地","测试");
            trace.Dispose();trace.Completion.GetAwaiter().GetResult();
            var text=File.ReadAllText(Directory.GetFiles(folder).Single());
            var events=File.ReadAllLines(Directory.GetFiles(folder).Single()).Select(JObject.Parse).ToArray();
            Require(events.Length==4&&(string?)events.Last()["kind"]=="close"&&(int?)events[1]["request"]==8&&
                text.Contains("私有内容")==full&&!text.Contains("-secret")&&(full||!text.Contains("潮声")),"Journal mixed audience or disclosed secrets.");
        }
        var file=Path.Combine(root,"blocked-log");File.WriteAllText(file,"busy");
        using var blocked=new DecisionJournal(file,"blocked",false);blocked.Dispose();blocked.Completion.GetAwaiter().GetResult();
        Require(blocked.Status.Length!=0&&File.ReadAllText(file)=="busy","Unavailable log destination not reported.");
    }
}
