using System;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using static Aura.Careers.Tests.Program;
using static Aura.Careers.Tests.Turn;

namespace Aura.Careers.Tests;

internal static class Elements
{
    private const string Core=Row+"dendro_core",Frozen=Row+"frozen",Vulnerable="buff_vulnerability";
    internal static string Aura(string id)=>id switch {"core"=>Core,"frozen"=>Frozen,_=>Row+"element_"+id};

    internal static void Run(ReactionEngine engine)
    {
        foreach(string input in new[]{"pyro","electro","cryo","hydro","dendro","anemo","geo"})
        {
            var f=new FieldTurn(engine);
            Equal(11,f.Hit(input),"无反应的主伤害 "+input);
            f.Hit(input);
            Equal(input is "anemo" or "geo"?0:1,f.Stacks(f.First,Aura(input)),"普通元素重复命中的附着上限 "+input);
            Equal(0,f.Reactions.Count,"同元素不发生反应 "+input);
        }

        // Fixed observations for all directed pairs of the thirteen recipes. A table edit
        // must not silently change both the input and the expected results.
        void Pair(string recipe,string existing,string incoming,int main=11,bool side=false,
            string status="",int stacks=0,string fieldEffect="")
        {
            string context=recipe+" "+existing+"/"+incoming;
            var f=new FieldTurn(engine);
            f.AddBuff(f.First,Aura(existing),1);
            Equal(main,f.Hit(incoming),context+" 仅返回主伤害");
            Equal(0,f.Stacks(f.First,Aura(existing)),context+" 消耗旧附着");
            Equal(("first",fieldEffect,false),f.Reactions.Single(),context+" 场外回调");
            Equal(side?2:1,f.DamageLog.Count,context+" 命中人数");
            Equal(("first",main,"Normal"),f.DamageLog[0],context+" 主目标");
            if(side)Equal(("other",main,"Normal"),f.DamageLog[1],context+" 同阵营目标");
            if(status.Length>0)
            {
                Equal(stacks,f.Stacks(f.First,status),context+" 后效");
                Equal(side?stacks:0,f.Stacks(f.Other,status),context+" 后效范围");
            }
            if(fieldEffect.Length>0)
            {
                var moon=new FieldTurn(engine);
                moon.Domain();moon.AddBuff(moon.First,Aura(existing),1);moon.Hit(incoming);
                Equal(("first",fieldEffect,true),moon.Reactions.Single(),context+" 月之领域");
            }
        }

        void Both(string id,string a,string b,int main=11,bool side=false,string status="",int stacks=0,string fieldEffect="")
        {
            Pair(id,a,b,main,side,status,stacks,fieldEffect);
            Pair(id,b,a,main,side,status,stacks,fieldEffect);
        }
        Both("融化","cryo","pyro",22);
        Pair("融化","frozen","pyro",22);
        Both("蒸发","hydro","pyro",22);
        Both("超载","electro","pyro",22);
        Both("超导","electro","cryo",side:true);
        Pair("超导","frozen","electro",side:true);
        Both("感电","electro","hydro",11,true,Vulnerable,1,"charged");
        Both("冻结","cryo","hydro",status:Frozen,stacks:1);
        Both("燃烧","dendro","pyro",status:"buff_burn",stacks:4);
        Both("绽放","dendro","hydro",status:Core,stacks:1,fieldEffect:"bloom");
        Both("激化","dendro","electro",22,false,Vulnerable,1);
        foreach(var input in new[]{"pyro","electro","cryo","hydro"})
        {
            var swirl=new FieldTurn(engine);
            swirl.AddBuff(swirl.First,Aura(input),1);swirl.Hit("anemo");
            Equal((0,1),(swirl.Stacks(swirl.First,Aura(input)),swirl.Stacks(swirl.Other,Aura(input))),"扩散到其他同阵营个体 "+input);
            var crystal=new FieldTurn(engine);
            crystal.Domain();crystal.AddBuff(crystal.First,Aura(input),1);crystal.Hit("geo");
            Equal(("first",20,4,8),crystal.Crystals.Single(),"结晶受益目标、护盾比例、领取时限及容量 "+input);
            Equal(("first","crystal",true),crystal.Reactions.Single(),"月结晶 "+input);
            Equal(0,crystal.Stacks(crystal.First,Aura(input)),"结晶消耗附着 "+input);
        }
        var burn=new FieldTurn(engine);
        burn.AddBuff(burn.First,Aura("pyro"),1);burn.AddBuff(burn.Other,Aura("dendro"),1);burn.Hit("anemo");
        Equal((4,0),(burn.Stacks(burn.Other,"buff_burn"),burn.Stacks(burn.Other,Aura("dendro"))),"扩散触发其他个体燃烧且消耗草附着");
        var burgeon=new FieldTurn(engine);
        burgeon.AddBuff(burgeon.First,Core,3);
        Equal(11,burgeon.Hit("pyro"),"烈绽放追加伤害不回流主伤害");
        Equal("first/11,first/13,other/13",Log(burgeon),"烈绽放按 9 魔力乘 3 颗草原核再除二，向下取整");
        Equal(0,burgeon.Stacks(burgeon.First,Core),"烈绽放消耗全部原核");
        var hyper=new FieldTurn(engine);
        hyper.AddBuff(hyper.First,Core,3);hyper.Hit("electro");
        Equal("first/11,first/27",Log(hyper),"超绽放只追击原目标");
        Equal(0,hyper.Stacks(hyper.First,Core),"超绽放消耗全部原核");

        var group=new FieldTurn(engine);
        group.AddBuff(group.First,Aura("electro"),1);group.Hit("hydro",wholeSide:true);
        Equal("first/11",Log(group),"原伤已向全体投递时感电不重发同阵营主伤");
        Equal(1,group.Stacks(group.Other,Vulnerable),"原伤已覆盖全体仍保留感电的群体后效");
        var priority=new FieldTurn(engine);
        priority.AddBuff(priority.First,Aura("pyro"),1);priority.AddBuff(priority.First,Aura("electro"),1);
        Equal(22,priority.Hit("hydro"),"水先蒸发再感电");
        Equal(1,priority.Stacks(priority.First,Aura("electro")),"第一次只消耗配方顺序最先命中的附着");
        Equal(11,priority.Hit("hydro"),"下次重读附着");
        Equal(1,priority.Stacks(priority.Other,Vulnerable),"下次命中触发感电");
        var stale=new FieldTurn(engine);
        var retired=new CombatUnitRef(engine.Battle,stale.First.InstanceId,99);
        Equal(0,stale.Hit("hydro",victim:retired),"旧目标代次失效");
        Equal(0,stale.Hit("hydro",victim:stale.Self),"不能把施术者当作敌人");
        stale.FirstDead=true;
        Equal(0,stale.Hit("hydro"),"退场对象不再响应");
        Equal((0,0),(stale.DamageLog.Count,stale.Stacks(stale.First,Aura("hydro"))),"失效目标不扣血不附着");
    }
    private static string Log(FieldTurn turn)=>string.Join(",",turn.DamageLog.Select(hit=>hit.Target+"/"+hit.Amount));
}
