using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using static Aura.Careers.Tests.Program;
using static Aura.Careers.Tests.Turn;

namespace Aura.Careers.Tests;

internal static class Columbina
{
    private const string Career="Terrias_columbina_columbina",Home=Career+"_homesickness",Tide=Career+"_eternal_tide";
    private const string Story=Row+"moon_chronicle_",Returning=Row+"moon_homecoming_night",Offering=Row+"moon_offering";
    private const string Ripple=Row+"gravity_ripple",Gravity=Row+"gravity_value",Marrow=Row+"frostmoon_marrow";

    internal static void Run(ReactionEngine engine)
    {
        var r=new Registration("ColumbinaMoon");
        Equal(true,r.Rule.HandlesSeatEntry,"投影接收新入手机会");
        foreach(bool projected in new[]{false,true})
        {
            var t=new Turn(r){Projected=projected};
            t.Send(CareerMoment.Skill,Home);t.Send(CareerMoment.Skill,Tide);
            Equal((7,3),(t.Cooldown(Home),t.Cooldown(Tide)),"原生技能冷却");
            t.Send(CareerMoment.CardObtained,Story+"ii");
            Equal((6,100),(t.Cooldown(Home),t.MaxHealth),"满手时新牌进入牌堆只减乡愁冷却");
            t.Send(CareerMoment.CardObtained,Story+"ii");
            t.Send(CareerMoment.HandEntered,Story+"ii");
            Equal((5,105),(t.Cooldown(Home),t.MaxHealth),"之后取得并真正入手才增加上限");
            t.Send(CareerMoment.HandEntered,Story+"i");t.Send(CareerMoment.HandEntered,Story+"iii");
            Equal((1,10),(t.Capacity,t.Shield),"纪闻其一和其三入手时分别结算");
            t.Send(CareerMoment.RoundStarted);
            Equal((4,2),(t.Cooldown(Home),t.Cooldown(Tide)),"个人回合开始再分别减一");
        }
        var hand=new Turn(r);
        hand.AddCard("a",Story+"i");hand.AddCard("b",Story+"i");hand.AddCard("c",Story+"iii");
        hand.Send(CareerMoment.ActionStarted,Returning);
        hand.Hand.Clear();
        hand.Send(CareerMoment.Card,Returning);
        Equal((2,1,1),(hand.Energy,hand.Drawn,hand.Repeats),"月亮回家的夜晚按出牌时手牌快照，每种纪闻只算一次");
        var pay=new Turn(r){MaxHealth=95,Health=20,OfferedCost=3};
        pay.AddCard("card",Offering);
        pay.AddCard("old",Story+"i",CardZone.Discard);
        pay.Send(CareerMoment.CardPrepared,Offering);
        Equal(false,pay.Usable,"供奉需要另一张实手牌");
        pay.AddCard("second",Offering);
        pay.Send(CareerMoment.CardPrepared,Offering);
        Equal(true,pay.Usable,"同名不同实例可以供奉");
        pay.Offering=pay.Hand.Last();
        pay.CanBurn=false;
        pay.Send(CareerMoment.Card,Offering);
        Equal(20,pay.Health,"焚毁失败没有治疗");
        pay.CanBurn=true;
        pay.Send(CareerMoment.Card,Offering);
        Equal((48,2),(pay.Health,pay.Hand.Count),"按最终三费报价与生命上限计算供奉收益");

        var dove=r.Track.Branches.Single(b=>b.Career==Career).Effects;
        var rank=dove.Single(e=>e.Threshold==6&&e.Moment==RankMoment.PlayerAction);
        Equal((RankRecipient.Actor,RankBenefit.Buff,"buff_extraordinary",80,Row+"moon_domain"),
            (rank.Recipient,rank.Benefit,rank.Buff,rank.Amount,rank.RequiredField),"六阶御月鸽在月之领域向行动者提供每来源 80 超凡");
        Equal(3,r.Track.Branches.Single(b=>b.Career=="").Effects.Count(e=>e.Threshold==6&&
            e.Moment==RankMoment.TeamTurn&&e.Recipient==RankRecipient.Party),"六阶旅人队伍回合三份效果");

        GravitySteps(engine,r);
        Lunar(engine,r);
        var next=new NextBuff();
        r.Next[Row+"dendro_core"](next);
        Equal((30,"True",true),(next.Hit,next.Kind,next.Removed),"原核按层数造成真实伤害并移除");
        var frozen=new NextBuff();
        r.Next[Row+"frozen"](frozen);
        Equal((true,true),(frozen.Skipped,frozen.Removed),"冻结跳过持有者行动并移除");
    }

    private static void GravitySteps(ReactionEngine engine,Registration r)
    {
        FieldTurn Start(int value)
        {
            var f=new FieldTurn(engine){Moment=CareerAuthorityMoment.AfterAction};
            f.AddBuff(f.Self,Ripple,2);f.AddBuff(f.Self,Gravity,value);
            return f;
        }
        var vapor=Start(48);
        vapor.AddBuff(vapor.First,Elements.Aura("pyro"),1);
        r.Authority(vapor);
        Equal(("first",12,"Normal"),vapor.DamageLog.Single(),"200 生命的涟漪蒸发使 6 点主伤变成 12");
        Equal((50,1),(vapor.OwnerStatus(Gravity),vapor.OwnerStatus(Ripple)),"取主伤个位而非基础伤害并消耗一层涟漪");
        Equal(CareerOwnerBenefit.Power,vapor.Benefits.Single().Benefit,"跨 50 回能");
        r.Authority(vapor);
        Equal((56,1),(vapor.OwnerStatus(Gravity),vapor.Benefits.Count),"越过同一阈值后不重复回能");
        r.Authority(vapor);
        Equal(2,vapor.DamageLog.Count,"没有涟漪时不再攻击");
        var high=Start(70);r.Authority(high);
        Equal(CareerOwnerBenefit.Draw,high.Benefits.Single().Benefit,"跨 75 抽牌");
        var early=Start(44);early.Rank=2;r.Authority(early);
        Equal("GravityInterference",early.Signals.Single(),"二阶御月鸽在 50 提前触发干涉");
        foreach(var (element,hits) in new[]{("dendro",5),("geo",1),("electro",2)})
        {
            var full=Start(98);full.Interference=element;
            r.Authority(full);
            Equal(0,full.OwnerStatus(Gravity),"达到 100 后引力清空 "+element);
            Equal(hits+1,full.DamageLog.Count,"涟漪加独立干涉命中 "+element);
        }
    }

    private static void Lunar(ReactionEngine engine,Registration r)
    {
        var moon=new FieldTurn(engine){Definition=Row+"flower_sea_moon_night",ProjectedMaximumHealth=99};
        moon.Domain();
        moon.AddBuff(moon.Self,Marrow,1);
        moon.AddBuff(moon.First,Elements.Aura("hydro"),1);
        moon.AddBuff(moon.Other,Elements.Aura("hydro"),1);
        r.Authority(moon);
        Equal((2,2),(moon.Stacks(moon.First,Row+"dendro_core"),moon.Stacks(moon.Other,Row+"dendro_core")),"月绽放逐目标多一颗原核");
        Equal("1,2",string.Join(",",moon.Benefits.Where(b=>b.Benefit==CareerOwnerBenefit.AdventureHealth).Select(b=>b.Amount)),
            "月髓第二个目标读取第一个目标处理后的上限");
        Equal(4,moon.Benefits.Where(b=>b.Benefit==CareerOwnerBenefit.Power).Sum(b=>b.Amount),"月绽放逐目标回能");
        Equal(20,moon.Benefits.Single(b=>b.Benefit==CareerOwnerBenefit.Shield).Amount,"花海在逐目标结算结束后按最新上限给盾");

        var charged=new FieldTurn(engine){Moment=CareerAuthorityMoment.AfterAction};
        charged.Domain();charged.AddBuff(charged.Self,Ripple,1);charged.AddBuff(charged.First,Elements.Aura("electro"),1);
        r.Authority(charged);
        Equal(4,charged.DamageLog.Count(h=>h.Kind=="True"&&h.Amount==2),"月感电向两个敌人各追加两次真实伤害");
        Equal(6,charged.OwnerStatus(Gravity),"月感电与连带伤害不参与引力");
        var home=new FieldTurn(engine){Definition=Home};
        home.AddBuff(home.First,Elements.Aura("electro"),1);r.Authority(home);
        Equal("60,60",string.Join(",",home.DamageLog.Select(hit=>hit.Amount)),"乡愁使用施放前场地，群伤不重复投递");
        Equal(0,home.Signals.Count,"进入领域之前不触发月反应");
    }

    private sealed class NextBuff : ICareerNextTurnBuff
    {
        public int Stacks=>3;
        public int MaximumHealth=>100;
        internal int Hit;
        internal string Kind="";
        internal bool Removed,Skipped;
        public void Damage(int amount,string damageType){Hit+=amount;Kind=damageType;}
        public void SkipTurn()=>Skipped=true;
        public void Remove()=>Removed=true;
    }
}
