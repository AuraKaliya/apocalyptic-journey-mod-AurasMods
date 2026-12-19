using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;
using static Aura.Careers.Tests.Program;
using static Aura.Careers.Tests.Turn;

namespace Aura.Careers.Tests;

internal static class Wuna
{
    private const string Burn="buff_burn",Body=Row+"body_burn",Ward=Row+"ember_cloak",Flame=Row+"gathered_flame";
    private const string Ember=Row+"ember",Sun=Row+"solar_radiance",Song="Terrias_wuna_wuna_grave_song";
    internal static void Run()
    {
        var rules=new Registration("WunaSolar");
        Equal((Burn,Ember,Ward),(rules.Rule.OffsetStatus,rules.Rule.OffsetResource,rules.Rule.OpeningWard),"灼烧抵消的状态、消耗及保护");
        Equal(31,rules.Rule.SkillConditions.Single(x=>x.Skill==Song&&x.Buff==Ember).Minimum,"投影发起墓曲也须满足门槛");
        Prayer(rules);
        Opening(rules);
        Consumption(rules);
        Radiance(rules);
        BurnAfterLethalHit(rules);
        Persistence(rules);
    }

    private static void Prayer(Registration rules)
    {
        const string skill="Terrias_wuna_wuna_white_sun_prayer",card="Terrias_wuna_wuna_coronation_token";
        Equal(skill,rules.Rule.PartyHandSkill,"白曜圣祷的原行动");
        Equal("Burnout,白曜",string.Join(",",rules.Rule.PartyHandTags),"全体手牌附加焚毁和白曜，凝滞只属于授冕");
        Equal("白曜",rules.Rule.OnceHandTags.Single(),"一次性白曜");
        var t=new Turn(rules);
        t.Send(CareerMoment.Skill,skill);
        Equal((0,0),(t.Grants.Count,t.Cooldown(skill)),"等待主机期间不发牌、不扣冷却");
        var committed=t.PendingParty!;t.PendingParty=null;committed(t);
        Equal((card,true),t.Grants.Single(),"授冕必须跟随本次手牌附加");
        Equal(5,t.Cooldown(skill),"授冕冷却");
        t.Send(CareerMoment.Skill,skill);
        Equal(true,t.PendingParty==null&&t.Grants.Count==1,"冷却中不能重复施放");
        t.CardTags=new[]{"Burnout","白曜"};
        t.Send(CareerMoment.ActionResolved,"sample",2);
        Equal(2,t.Buff(Sun),"未授冕时白曜按实付费用增加日耀");
        t.CardTags=new[]{"Burnout","Froze","白曜"};
        t.Send(CareerMoment.Card,card);
        Equal((4,2),(t.Buff(Sun),t.Buff(Row+"solar_crown")),"衍生授冕与同名牌分开结算");
    }

    private static void Opening(Registration rules)
    {
        var turn=new Turn(rules);
        turn.AddBuff(Burn,2);
        turn.ChangeUnitBuff("ally",Burn,3);
        turn.AddBuff(Burn,4,CareerTargets.Enemies);
        turn.AddBuff(Flame,4);
        turn.Send(CareerMoment.RoundOpening);
        turn.Send(CareerMoment.RoundAfterField);
        turn.Send(CareerMoment.RoundSnapshot);
        turn.AddBuff(Burn,9,CareerTargets.Enemies);
        turn.Send(CareerMoment.RoundResources);
        Equal(4,turn.Buff(Ember),"本人 2、友方 3、敌人 4，按快照向下取整，后续变化不计");
        Equal(6,turn.Buff(Burn),"聚焰在余烬快照之后增加自身灼烧");
        Equal(40,turn.Buff("buff_extraordinary"),"聚焰给予超凡");
        turn.AddBuff(Ward,1);
        turn.AddBuff(Body,3);
        turn.Send(CareerMoment.RoundOpening);
        turn.Send(CareerMoment.RoundAfterField);
        Equal((0,0,0),(turn.Buff(Burn),turn.Buff(Body),turn.Buff(Ward)),"烬衣先清理灼烧与焚身后失效");
        turn.Send(CareerMoment.RoundSnapshot);
        turn.Send(CareerMoment.RoundResources);
        Equal(12,turn.Buff(Ember),"烬衣清理后只计其余 16 层灼烧");
        Equal(0,turn.Buff(Burn),"开轮保护延续至本次聚焰");
        Equal(80,turn.Buff("buff_extraordinary"),"保护不影响超凡");
        turn.Send(CareerMoment.RoundAfterField);
        turn.Send(CareerMoment.RoundSnapshot);
        turn.Send(CareerMoment.RoundResources);
        Equal(4,turn.Buff(Burn),"次轮保护结束");
    }

    private static void Consumption(Registration rules)
    {
        var turn=new Turn(rules){MaxHealth=131};
        turn.AddBuff(Ember,7);
        turn.Send(CareerMoment.BuffChanged,Ember);
        turn.Send(CareerMoment.EquipmentOffsetConsumed,Ember,3);
        Equal("heal 3,max 3",string.Join(",",turn.HealthChanges),"抵消只按实耗 3 层恢复一次，先治疗后增加上限");
        turn.Send(CareerMoment.EquipmentOffsetConsumed,Ember,0);
        turn.RemoveBuff(Ember);
        turn.Send(CareerMoment.BuffCleared,Ember);
        Equal(0,turn.Bonus,"余烬清空时撤销增伤");
        Equal(2,turn.HealthChanges.Count,"零抵消和清除不触发恢复");
        turn.AddBuff(Ember,6);
        turn.AddBuff(Burn,4);
        turn.Send(CareerMoment.Card,Row+"ember_tower");
        Equal((10,2,2),(turn.Buff(Flame),turn.Drawn,turn.HealthChanges.Count),"凝烬成塔仅转换和抽牌");

        var bath=new Turn(rules);
        bath.AddBuff(Burn,5);
        bath.OnTrigger=(unit,id)=>bath.RemoveUnitBuff(unit,id);
        bath.Send(CareerMoment.Card,Row+"solar_scorching_light");
        Equal((CareerTargets.Self,Burn+"/StartRound"),bath.Triggers.Single(),"浴火主动引燃本人");
        Equal(10,bath.Buff(Burn,CareerTargets.Enemies),"浴火按抵消前灼烧计算");
        var song=new Turn(rules){MaxHealth=80};
        song.AddBuff(Ember,30);
        song.Send(CareerMoment.Skill,Song);
        Equal((30,0,0),(song.Buff(Ember),song.Cooldown(Song),song.HealthChanges.Count),"墓曲在 30 层拒绝且不消耗");
        song.AddBuff(Ember,1);
        song.Send(CareerMoment.Skill,Song);
        Equal("heal 24,max 31",string.Join(",",song.HealthChanges),"墓曲按扣除前最大生命计算恢复量");
        Equal((0,4,1),(song.Buff(Ember),song.Cooldown(Song),song.Buff(Ward)),"墓曲清空余烬并获得烬衣");
        Equal((15,15,15),(song.GetStacks("self",Burn),song.GetStacks("ally",Burn),song.GetStacks("foe",Burn)),"墓曲给予全体相同灼烧");
        Equal((CareerTargets.All,Burn+"/StartRound"),song.Triggers.Single(),"全体引燃一次");
    }

    private static void Radiance(Registration rules)
    {
        var owner=new Turn(rules);
        var seat=new Turn(rules){Projected=true};
        foreach(var actor in new[]{owner,seat})
        {
            actor.Send(CareerMoment.RoundOpening);
            actor.Send(CareerMoment.EnemyStatusIncreased,Burn,0);
            actor.Send(CareerMoment.EnemyStatusIncreased,Body,5);
            Equal(0,actor.Buff(Sun),"无增量或焚身不触发日耀");
            actor.Send(CareerMoment.EnemyStatusIncreased,Burn,3);
            actor.Send(CareerMoment.EnemyStatusIncreased,Burn,2);
            Equal(1,actor.Buff(Sun),"各行动者独立且每回合至多一次");
        }
        owner.Send(CareerMoment.RoundOpening);
        owner.Send(CareerMoment.EnemyStatusIncreased,Burn,1);
        owner.Send(CareerMoment.ActionStarted);
        Equal((2,10),(owner.Buff(Sun),owner.Buff("buff_extraordinary")),"新回合恢复日耀资格，行动开始转化超凡");
        Equal(1,seat.Buff(Sun),"投影和玩家互不修改个人状态");
        owner.Send(CareerMoment.BuffApplied,Sun);
        owner.AddBuff(Sun,40);
        Equal(15,owner.Buff(Sun),"日耀上限");
    }

    private static void BurnAfterLethalHit(Registration rules)
    {
        Turn Crowned(params string[] enemies)
        {
            var turn=new Turn(rules){Enemies=enemies,CardTags=new[]{"白曜"},NegativeStatuses=Array.Empty<string>()};
            turn.AddBuff(Row+"solar_crown",2);
            turn.AddBuff(Row+"solar_crown_tier",5);
            return turn;
        }

        // 27493125 的灼烧读取本地生命，主机只对单次扣血增量设下限。
        static int Delta(int hp,int stacks)=>(int)((-1-hp/100f)*stacks);
        foreach(var (card,before,damage,stacks,healing) in new[]{
            ("radiant_flame_slash",11,1666,10,233),("burning_star_hex",44,2247,22,567)})
        foreach(var order in new[]{new[]{"foe","other"},new[]{"other","foe"}})
        {
            const int maximum=110;
            int hp=before-damage,host=before-Math.Min(damage,maximum);
            var turn=Crowned(order);
            turn.AddBuff(Burn,stacks,CareerTargets.Selected);
            int other=110;
            turn.OnTrigger=(unit,id)=>
            {
                int count=turn.GetStacks(unit,id);
                Equal(unit=="foe"?stacks+5:5,count,"五阶圣冕在原有层数上追加灼烧");
                int current=unit=="foe"?hp:other;
                if(!CareerRuleService.AllowRoundStatus(id,current,false))return;
                int delta=Delta(current,count);
                if(unit=="foe")host+=delta;else other+=delta;
            };
            turn.Send(CareerMoment.ActionResolved,Row+card);
            Equal(healing,Delta(hp,turn.GetStacks("foe",Burn)),"负生命代入原生公式会产生治疗");
            Equal(maximum,Math.Min(maximum,before-maximum+healing),"旧的同步结果会回满生命");
            Equal((1,1),(turn.Drawn,turn.Energy),"不能吞掉圣冕的抽牌和回能");
            Equal((CareerTargets.Enemies,Burn+"/StartRound"),turn.Triggers.Single(),"白曜仍然触发全体灼烧");
            Equal(before-maximum,host,"正式死亡判定之前不产生额外治疗");
            Equal(100,other,"同一批存活目标正常引燃");
        }

        var ignition=Crowned("foe");
        ignition.AddBuff(Burn,32,CareerTargets.Enemies);
        int victim=43;
        ignition.OnTrigger=(unit,id)=>
        {
            if(CareerRuleService.AllowRoundStatus(id,victim,false))victim+=Delta(victim,ignition.GetStacks(unit,id));
        };
        ignition.Send(CareerMoment.Card,Row+"solar_ignition");
        Equal((34,-5),(ignition.GetStacks("foe",Burn),victim),"日耀引燃的第一段仍能击杀");
        ignition.Send(CareerMoment.ActionResolved,Row+"solar_ignition");
        Equal((2,39,-5),(ignition.Triggers.Count,ignition.GetStacks("foe",Burn),victim),"圣冕保留加层，首段致死后不再追打");
        Equal(false,CareerRuleService.AllowRoundStatus(Burn,0,false),"刚好零血也不再引燃");
        Equal(false,CareerRuleService.AllowRoundStatus(Burn,12,true),"死亡状态尚未解除");
        Equal(true,CareerRuleService.AllowRoundStatus(Burn,1,false),"合法复活后可再次引燃");
        Equal(true,CareerRuleService.AllowRoundStatus("buff_rebirth",-1,true),"不能阻止原生重生");
        Equal(true,CareerRuleService.AllowRoundStatus("buff_evergreen",0,false),"普通治疗不受影响");
    }

    private static void Persistence(Registration rules)
    {
        foreach(var outcome in new[]{CareerMoment.Victory,CareerMoment.Escape})
        {
            var actor=new Turn(rules);
            actor.AddBuff(Ember,120);
            actor.Send(outcome);
            foreach(var limit in new[]{99,150})
            {
                var next=new Turn(rules,actor.Adventure);
                next.SetBuffCap(Ember,limit);
                next.Send(CareerMoment.BattleOpened);
                next.Send(CareerMoment.FormFirstEntered);
                Equal(limit==99?99:120,next.Buff(Ember),outcome+" 跨战按有效上限恢复且切换职业不重复发放");
            }
        }
    }
}
