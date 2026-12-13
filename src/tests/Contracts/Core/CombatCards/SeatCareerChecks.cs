#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Combat.Careers;

namespace Aura.Stage06.Tests;

public static partial class CombatCardContractChecks
{
    private static void SeatCareerChecks()
    {
        var declaration=new CareerRule("solar","1",new[]{"prayer","requiem"},new[]{"offering"},new[]{"ember"},Array.Empty<string>());
        var rule=declaration.WithSkillCondition("requiem","ember",31).WithOtherHandCard("offering");
        Assert(declaration.SkillConditions.Count==0&&declaration.RequiresOtherHandCard.Count==0&&rule.RequiresOtherHandCard.Contains("offering"),
            "Registering automatic prerequisites modified the previous declaration.");
        var clocks=new Dictionary<string,int>{{"prayer",2}};
        bool Ready(string skill,int ember)=>CareerRuleService.MeetsSeatSkillCondition(rule,skill,clocks,b=>b=="ember"?ember:0);
        Assert(!Ready("requiem",31),"A missing live skill clock was assumed ready.");
        CareerRuleService.InitializeSeatClocks(rule,clocks);
        Assert(clocks["prayer"]==2&&!Ready("prayer",31)&&!Ready("requiem",30)&&Ready("requiem",31),
            "Copying the actor reset a cooldown or ignored the strict ember threshold.");
        clocks["requiem"]=4;
        Assert(!Ready("requiem",100),"An active cooldown was bypassed when the resource changed.");

        var rebate=new WalletRebate("gold","spending","1",WalletDirection.Spending,1,2);
        var first=CareerRuleService.Rebate(rebate,49,-51,0);
        var second=CareerRuleService.Rebate(rebate,23,-51,first.Remainder);
        Assert(first==(25,1)&&second==(26,0)&&CareerRuleService.Rebate(rebate,2147483645,51,1)==(1,0),
            "Seat spending rebate lost the half-coin remainder or overflowed the wallet.");

        var player=new OwnerRef(OwnerKind.Player,"seat");
        CombatCardView Card(string id,string kind="card")=>new CombatCardView(id,kind,player,CardZone.Hand,null);
        var live=new[]{Card("one"),Card("two"),Card("ball","restricted-play")};
        int calls=0;
        IEnumerable<string> Pick(IReadOnlyList<CombatCardView> pool,int min,int max)
        {
            if(++calls==1)
            {
                Assert(min==2&&max==2,"Wrong initial multi-choice bounds.");
                live=new[]{Card("one"),Card("two","replacement"),Card("ball","restricted-play")};
                return new[]{"one","two"};
            }
            Assert(min==1&&max==1&&pool.Count==1&&pool[0].InstanceId=="ball",
                "Reselection replayed the first choice or accepted a changed card.");
            return new[]{"ball"};
        }
        var outcome=CareerRuleService.ChooseSeatCards(()=>live,Pick,new CardSelectionRequest("Discard",2,2),
            c=>c.Zone==CardZone.Hand,null,()=>true);
        Assert(calls==2&&outcome!=null&&outcome.Selected.Select(c=>c.InstanceId).SequenceEqual(new[]{"one","ball"}),
            "A valid answer was lost, a stale card was substituted or a non-playable discard was excluded.");

        var empty=CareerRuleService.ChooseSeatCards(()=>live,Pick,new CardSelectionRequest("Guide",1,1,refreshPool:true),
            c=>c.Zone==CardZone.Discard,null,()=>true);
        Assert(empty!=null&&!empty.Cancelled&&empty.Candidates.Count==0&&empty.Selected.Count==0&&calls==2,
            "An empty guidance pool did not complete normally.");
        var optional=CareerRuleService.ChooseSeatCards(()=>live,(_,_,_)=>Array.Empty<string>(),new CardSelectionRequest("Optional",0,2),
            _=>true,null,()=>true);
        Assert(optional!=null&&optional.Selected.Count==0&&!optional.Cancelled,"An optional choice was forced to select a card.");
        bool alive=true;
        var interrupted=CareerRuleService.ChooseSeatCards(()=>live,(_,_,_)=>{alive=false;return new[]{"one"};},
            new CardSelectionRequest("Interrupted",1,1),_=>true,null,()=>alive);
        Assert(interrupted==null,"An expired actor returned a choice.");
        bool rejected=false;
        try
        {
            CareerRuleService.ChooseSeatCards(()=>live,(_,_,_)=>new[]{"missing"},new CardSelectionRequest("Required",1,1),
                _=>true,null,()=>true);
        }
        catch(InvalidOperationException){rejected=true;}
        Assert(rejected,"An invalid mandatory choice was silently replaced with the first card.");
    }
}
