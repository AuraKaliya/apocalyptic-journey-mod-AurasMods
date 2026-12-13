using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using static Aura.Careers.Tests.Program;
using static Aura.Careers.Tests.Turn;

namespace Aura.Careers.Tests;

internal static class Olimya
{
    private const string Paper=Row+"false_gold",Due1=Row+"debt_due_1",Due2=Row+"debt_due_2",Due3=Row+"debt_due_3";
    private const string Fortune=Row+"fortune_throw",Wager=Row+"wager";
    private static readonly string[] Dream={"黄金梦"};

    internal static void Run()
    {
        var r=new Registration("OlimyaGold");
        var injured=(DamageDividend)r.Reactions["Dreamweaver"];
        var gold=(DamageDividend)r.Reactions["GoldenIncome"];
        Equal((DamageReceiver.InjuredCareer,DamageMeasure.HealthLost,DamageBenefit.Shield),
            (injured.Receiver,injured.Measure,injured.Benefit),"织梦按受击者实际生命损失获盾");
        Equal((DamageReceiver.OwnerHittingMarkedTarget,DamageMeasure.Both,DamageBenefit.AdventureGold,Row+"olimya_goldenized"),
            (gold.Receiver,gold.Measure,gold.Benefit,gold.TargetMark),"黄金化按受击者实损生命与护盾发放金币");
        var rebates=r.Reactions.Values.OfType<WalletRebate>().OrderBy(v=>v.Direction).ToArray();
        Equal(2,rebates.Length,"收入与支出声明独立");
        Equal((WalletDirection.Income,1,2),(rebates[0].Direction,rebates[0].Numerator,rebates[0].Denominator),"每收入 2 返 1");
        Equal((WalletDirection.Spending,1,2),(rebates[1].Direction,rebates[1].Numerator,rebates[1].Denominator),"每支出 2 返 1");
        var owner=new Turn(r){Shield=23};
        owner.Send(CareerMoment.RoundOpening);
        Equal(0,owner.Shield,"开轮清除旧盾");
        Wagers(r);
        Throw(r);
        Debts(r);
        Tiers(r);
        var exchange=new Turn(r);
        exchange.AddCard("a",Wager);exchange.AddCard("b",Wager);exchange.AddCard("c",Wager,CardZone.Discard);
        exchange.Send(CareerMoment.Card,Row+"display_wealth");
        Equal(2,exchange.Hand.Count(c=>c.InstanceId.StartsWith("given")&&c.NativeId==Wager),"展示财力只替换原手牌中的实牌");
        Equal("c",exchange.Hand.Single(c=>c.Zone==CardZone.Discard).InstanceId,"弃牌堆不参与手牌替换");
    }

    private static void Wagers(Registration r)
    {
        // Handled below the wallet multiplier/rebate layer. Quote comes from the registered trade itself.
        var t=new Turn(r){AdventureGold=1000,CardTags=Dream};
        t.Send(CareerMoment.CardPrepared,Wager);
        Equal((150,true),(t.Preview,t.Usable),"押注预览");
        t.Send(CareerMoment.Card,Wager);
        t.Send(CareerMoment.Card,Wager);
        Equal("-150,-135",string.Join(",",t.Payments.Select(p=>p.Item2)),"两次押注按实时余额分别报价");
        Equal((715,285),(t.AdventureGold,t.Buff(Paper)),"额外生效期间不提前计息");
        t.Send(CareerMoment.ActionResolved,Wager);
        Equal(314,t.Buff(Paper),"整次结束后计息一次，向上取整");
        t.AdventureGold=54;
        t.Send(CareerMoment.CardPrepared,Wager);
        Equal((55,false),(t.Preview,t.Usable),"余额不足时禁用");
        t.Send(CareerMoment.Card,Wager);
        Equal("TradeRejected",t.Skipped.Single(),"额外生效支付被拒时报告反馈");
        Equal((54,314),(t.AdventureGold,t.Buff(Paper)),"拒付不制造伪金");
    }

    private static void Throw(Registration r)
    {
        var t=new Turn(r){AdventureGold=400,Projected=true};
        t.AddBuff(Paper,1599);
        t.Send(CareerMoment.CardPrepared,Fortune);
        Equal(true,t.Usable,"足够支付一次豪掷千金");
        foreach(int roll in new[]{9,10,29,30,41,56})t.Rolls.Enqueue(roll);
        t.Send(CareerMoment.Card,Fortune);
        Equal((400,599),(t.AdventureGold,t.Buff(Paper)),"优先扣伪金");
        Equal(0,t.Rolls.Count,"六次独立检定");
        Equal("1,2,3,4,5",string.Join(",",t.Hits.Select(h=>h.Item2)),"按每次检定个位截断，零伤害跳过");
        Equal(true,t.Hits.All(h=>h.Item1=="foe"&&h.Item3=="True"),"每次只向原目标投递真实伤害");
        t.Send(CareerMoment.Card,Fortune);
        Equal(("FortuneUnavailable",1),(t.Skipped.Single(),t.Payments.Count),"剩余 999 时额外牌效跳过");
        Equal(0,t.ReadOriginalCardValue("FortuneThrow"),"整次结束前不飞升");
        t.Send(CareerMoment.ActionResolved,Fortune);
        Equal(1,t.ReadOriginalCardValue("FortuneThrow"),"投影实牌飞升一次");
        t.AdventureGold=401;
        foreach(int roll in Enumerable.Repeat(27,6))t.Rolls.Enqueue(roll);
        t.Send(CareerMoment.Card,Fortune);
        Equal((0,0),(t.AdventureGold,t.Buff(Paper)),"恰好 1000 时真金补差");
        Equal("4,4,4,4,4,4",string.Join(",",t.Hits.Skip(5).Select(h=>h.Item2)),"下次使用享受飞升");
        t.OriginalCard="other";
        Equal(0,t.ReadOriginalCardValue("FortuneThrow"),"同定义不同实牌不共享成长");
    }

    private static void Debts(Registration r)
    {
        var t=new Turn(r){CardTags=Dream};
        t.AddBuff(Paper,27);t.AddBuff(Due1,1);t.AddBuff(Due2,9);t.AddBuff(Due3,11);
        t.Send(CareerMoment.Card,Row+"golden_dreamland");
        Equal((13,0),(t.AdventureGold,t.Buff(Paper)),"黄金梦乡消耗全部伪金，兑现向下取整");
        Equal((21,0,0),(t.Buff(Due1),t.Buff(Due2),t.Buff(Due3)),"旧债全部提前到期");
        t.Send(CareerMoment.ActionResolved,Row+"golden_dreamland");
        Equal((21,0,3),(t.Buff(Due1),t.Buff(Due2),t.Buff(Due3)),"整次出牌后的新增利息仍有三回合");
        foreach(bool live in new[]{true,false})
        {
            var debt=new Turn(r){AdventureGold=5,Energy=4,IsOriginalPlayerTurn=live};
            debt.AddCard("other",Wager);debt.AddBuff(Paper,4);debt.AddBuff(Due1,10);debt.AddBuff(Due2,2);debt.AddBuff(Due3,7);
            debt.Send(CareerMoment.RoundDrawn);
            Equal((0,0,2,7,0),(debt.AdventureGold,debt.Buff(Paper),debt.Buff(Due1),debt.Buff(Due2),debt.Buff(Due3)),"先清偿到期债务后移动剩余到期栏");
            Equal(live?(0,0):(1,4),(debt.Hand.Count,debt.Energy),"欠付罚没只针对原回合");
        }
        var paid=new Turn(r){AdventureGold=6,Energy=4};
        paid.AddCard("a",Wager);paid.AddBuff(Paper,4);paid.AddBuff(Due1,10);
        paid.Send(CareerMoment.RoundDrawn);
        Equal((0,0,1,4),(paid.AdventureGold,paid.Buff(Paper),paid.Hand.Count,paid.Energy),"恰好还清不会弃牌清能量");
    }

    private static void Tiers(Registration r)
    {
        foreach(var (gold,buff,draw,shield) in new[]{(999,"zero",0,0),(1000,"k",3,0),(999999,"k",3,0),
            (1000000,"m",0,1000000),(999999999,"m",0,1000000),(1000000000,"b",0,0)})
        {
            var t=new Turn(r){AdventureGold=gold-1};
            t.AddBuff(Paper,1);
            t.Send(CareerMoment.Card,Row+"blank_check");
            Equal((1,draw,shield),(t.Buff(Row+"golden_potential_"+buff),t.Drawn,t.Shield),"按验资前真实与伪金币合计选择单档 "+gold);
            Equal((1001,2000),(t.Buff(Paper),t.Buff(Due3)),"验资后才新增金币与债务 "+gold);
        }
    }
}
