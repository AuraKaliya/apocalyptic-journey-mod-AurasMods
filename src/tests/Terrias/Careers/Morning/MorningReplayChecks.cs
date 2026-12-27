using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;

namespace Aura.Content.Tests;

internal static partial class MorningFlowChecks
{
    private const string ScoreBuff="Terrias_terrias_star_score",EchoCard="Terrias_terrias_star_score_echo";
    private sealed class ReplayTurn:Turn,ICareerPartySequenceTurn
    {
        internal CareerRuleService.PartySequence Party=null!;
        internal CareerRuleService.SequenceCursor Cursor=null!;
        private Action<ICareerBoardTurn,int> effect=null!;
        private Action<ICareerBoardTurn>? complete;
        internal readonly List<int> Started=new();
        internal ReplayTurn(Action<ICareerTurn> respond):base(respond){}
        public override IReadOnlyList<CareerCardDefinition> Definitions(string? tag)=>Array.Empty<CareerCardDefinition>();
        public void RunPartySequence(IReadOnlyList<int> draws,Action<ICareerBoardTurn,int> run,Action<ICareerBoardTurn>? completed=null)
        {
            var frozen=draws.ToArray();
            Party=new CareerRuleService.PartySequence{Draws=frozen,Members=new[]{"payer","ally"},View=new CareerRuleService.SequenceView()};
            Party.Seek(0);
            Cursor=new CareerRuleService.SequenceCursor(frozen);
            effect=run;complete=completed;
        }
        internal bool Pump()=>Cursor.Advance(Party.View.Gate,i=>{Started.Add(i);effect(this,i);},
            i=>Require(Party.BeginDraw(i),"draw was admitted twice"),()=>complete?.Invoke(this));
    }
    private static void ReplayChecks(Type role,Action<ICareerTurn> respond)
    {
        var resolve=(Func<CareerPartyCard,CareerPartyResult>)role.GetMethod("PartyScore",BindingFlags.Static|BindingFlags.NonPublic)!
            .CreateDelegate(typeof(Func<CareerPartyCard,CareerPartyResult>));
        var action=typeof(CareerPartyCard).GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic).Single();
        CareerPartyResult Apply(string previous,string card)=>resolve((CareerPartyCard)action.Invoke(new object[]{"Terrias_terrias_"+card,"play",1,previous}));
        string state="";
        var notes=new Dictionary<char,string>{{'S',"start"},{'U',"sustain"},{'T',"turn"},{'C',"close"}};
        foreach(char note in "SSSSSUTCS")state=Apply(state,"stellar_overture_"+notes[note]).State;
        var cleared=Apply(state,"blank_star_score");
        foreach(string clearedState in new[]{cleared.State,cleared.StateAfterBuffRemoved!})
        {
            var replay=Apply(clearedState,"witch_star_score");
            Require(replay.DrawEach==0&&replay.OrderedDraws!.SequenceEqual(new[]{2,2,0,1})&&
                Apply(clearedState,"star_score_echo").OrderedDraws!.SequenceEqual(new[]{1}),"clearing or removing the score lost ordered host history");
        }
        Require(Apply("","witch_star_score").OrderedDraws!.Count==0,"a new battle inherited public history");
        Require(Apply("SU","stellar_overture_turn").State.StartsWith("T|",StringComparison.Ordinal)&&
            Apply("SC","meter_rewrite").State.StartsWith("SS|",StringComparison.Ordinal),"third note carries over and rewrite wraps");
        foreach(var invalid in new[]{"SX","S|2|2|1","S|1|3|1","S|1|1|x"})
        {
            bool refused=false;
            try{Apply(invalid,"witch_star_score");}catch(FormatException){refused=true;}
            Require(refused,"invalid score must not produce a party draw");
        }

        var t=new ReplayTurn(respond);
        const string resonance="Terrias_terrias_resonance";
        t.WriteText("星谱","SU");t.WriteText("谱句","SSS,SUT,SSS");t.Send(CareerMoment.BuffCleared,ScoreBuff);
        Require(t.ReadText("星谱")==""&&t.ReadText("谱句")=="SSS,SUT,SSS","a native removal erased private history");
        t.Send(CareerMoment.Card,Score);
        t.WriteText("谱句","SUT");
        Require(!t.Pump()&&t.Buff(resonance)==1&&t.Started.SequenceEqual(new[]{0}),"first phrase or frozen replay was lost");
        t.Party.Returned(0,"another");t.Party.Returned(0,"ally");t.Party.Returned(0,"ally");
        Require(!t.Pump()&&t.Buff(resonance)==1,"one recipient released the other recipient's draw");
        t.Party.Returned(0,"payer");
        Require(!t.Pump()&&t.Started.SequenceEqual(new[]{0,1,2})&&t.Buff(resonance)==4,"ordinary chronology or duplicate phrase lost");
        t.Party.Returned(0,"payer");t.Party.Returned(2,"payer");
        Require(!t.Pump(),"a receipt for the previous draw released the repeat");
        t.Party.Returned(2,"ally");
        Require(t.Pump()&&t.Pump()&&t.Buff(resonance)==4,"duplicate completion replayed the final effect");

        var echo=new ReplayTurn(respond);
        echo.WriteText("谱句","SUT,SSS");echo.Send(CareerMoment.Card,EchoCard);
        Require(!echo.Pump()&&echo.Buff(Bless)==0,"composition ran before the original team draw");
        echo.Party.Returned(0,"payer");Require(!echo.Pump()&&echo.Buff(Bless)==0,"composition ran while the ally was drawing");
        echo.Party.Returned(0,"ally");
        Require(echo.Pump()&&echo.Pump()&&echo.Buff(Bless)==1,"composition did not resume exactly once");
        var empty=new ReplayTurn(respond);
        empty.Send(CareerMoment.Card,EchoCard);
        Require(empty.Pump()&&empty.Grants.Count==3,"empty owner borrowed another player's history");
    }
}
