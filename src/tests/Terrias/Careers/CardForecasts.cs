using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Tactics;
using Aura.Core.Hosting.Modules;
using Aura.Core.Simulation;
using static Aura.Careers.Tests.Program;

namespace Aura.Careers.Tests;

internal static class CardForecasts
{
    internal static void Run(string root)
    {
        const string common="Terrias_terrias_";
        var rows=File.ReadAllLines(Path.Combine(root,"Terrias.tsv")).Select(line=>line.Split('\t')).ToDictionary(v=>v[0]);
        var scopes=new ScopeCatalog("forecast",1,Console.WriteLine);
        var battle=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"sample");
        var owner=new SessionAccess(scopes,"Terrias","Runtime",Console.WriteLine);
        using var service=new TacticalService(root,scopes,new SimulationService(scopes),()=>null);
        var knowledge=service.Knowledge;
        var book=new CardForecastBook();
        var publisher=book.Bind(owner);
        _=new Registration(knowledge.Bind(owner),publisher);
        _=new Registration(knowledge.Bind(owner),publisher);
        Equal(1,book.Revision,"相同声明幂等");
        Equal(true,typeof(ITacticalKnowledgeApi).GetMethod("RegisterGuides")==null&&
            typeof(ITacticalApi).GetMethod("SwitchGuide")==null&&typeof(ITacticalApi).GetMethod("Guides")==null&&
            typeof(TacticalOptions).GetProperty("Guide")==null&&typeof(TacticalReport).GetProperty("Guide")==null&&
            typeof(ITacticalApi).Assembly.GetType("Aura.Core.Api.Combat.TacticalGuide")==null,"顾问公开接口仍有角色入口");
        Equal(2,knowledge.Revision,"机制与资料包各注册一次");
        var entries=rows.Keys.Select(knowledge.Lookup).OfType<TacticalKnowledge>().ToArray();
        Console.WriteLine($"Terrias authored entries matched {entries.Length}");
        Equal(66,entries.Length,"职业规则和知识应命中实际资源");
        foreach(var entry in entries)
        {
            Equal(rows[entry.Definition][1],entry.Title,"玩家译名 "+entry.Definition);
            if(entry.Resource.StartsWith("Terrias_",StringComparison.Ordinal))Equal(true,rows.ContainsKey(entry.Resource),"缺少关联状态");
        }
        var user=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        var api=service.Bind(user);
        var workshop=(IKnowledgeWorkshop)api;
        Equal(true,workshop.Libraries(api.Load().Value).Value.Any(v=>v.Key=="Terrias/Wiki"&&v.Count>0&&!v.Enabled),"攻略按需选择");
        foreach(var rule in entries)
        {
            var matches=workshop.Search(rule.Title,"Terrias/Rules").Value;
            var hit=matches.Single(x=>x.Objects.First().Split(':')[1]==rule.Definition);
            var actual=workshop.ReadArticle(hit.Key,hit.Article).Value;
            Equal(rule.Detail,actual.Body,"机制与关联对象正文隔离 "+rule.Definition);
            Equal(KnowledgeKind.Mechanism,actual.Kind,"实装声明 "+rule.Definition);
        }
        Equal(31,knowledge.Lookup("Terrias_wuna_wuna_grave_song")!.Minimum,"余烬门槛");
        Equal(true,knowledge.Lookup("Terrias_olimya_olimya_golden_touch")!.Effects.HasFlag(TacticalEffect.SelectEnemy),"点金需要选择敌人");
        var units=new[]{
            new VisibleUnit("me","自己",VisibleSide.LocalPlayer,18,50,1,true,new[]{
                new VisibleBuff(common+"gathered_flame",7),new VisibleBuff("buff_burn",3),new VisibleBuff(common+"body_burn",4)}),
            new VisibleUnit("foe","敌人",VisibleSide.Enemy,40,60,0,true,new[]{new VisibleBuff("buff_burn",5)})};
        var empty=new Dictionary<string,float>();
        var factors=units.ToDictionary(u=>u.InstanceId,u=>new UnitRule(u.InstanceId=="me",empty,empty,"需真实结算"));
        BattleSnapshot Snapshot(string definition,string? replace=null)
        {
            string id=definition.StartsWith("Terrias_",StringComparison.Ordinal)?definition:common+definition;
            var target=definition is "spark" or "draw_flame"?SimulationTarget.Selected:SimulationTarget.Self;
            var cards=new[]{new VisibleHandCard("one",id,rows[id][1],1,1,true,target)};
            var rule=CardRule.Read(replace??rows[id][2],target,false,1,null);
            var rules=new BattleRules(book,0,0,1,new Dictionary<string,CardRule>{{"one",rule}},factors);
            return new BattleSnapshot(battle,scopes.LocalPlayer,new Revision(3),"me",true,1,9,3,cards,units,book.Freeze(cards,rules));
        }
        SimulationStep Step(BattleSnapshot snapshot)
        {
            var session=new IsolatedBattle(snapshot);
            var result=session.Step(session.Candidates().Single(),Array.Empty<string>()).Value;
            Equal(true,result.FirstGap!=null&&result.Changes.Count==0&&ReferenceEquals(snapshot,result.Snapshot),"估算禁止推进");
            Equal(1,session.Candidates().Count,"不得消耗费用或实牌");
            return result;
        }
        int After(string card,string field,string unit="me")
        {
            var estimate=Step(Snapshot(card)).Estimate??throw new InvalidOperationException("缺少估算 "+card);
            return estimate.Changes.Single(x=>x.ObjectId==unit&&x.Field==field).After;
        }
        Equal(14,After("gathered_flame_shield","Shield"),"消耗七层聚焰");
        Equal(0,After("gathered_flame_shield","Buff/"+common+"gathered_flame"),"清除聚焰");
        Equal(4,After("ember_cloak_card","Shield"),"先合计灼烧与焚身再取整");
        Equal(0,After("ember_cloak_card","Buff/buff_burn"),"清除灼烧");
        Equal(0,After("ember_cloak_card","Buff/"+common+"body_burn"),"清除焚身");
        Equal(12,After("draw_flame","Buff/"+common+"gathered_flame"),"读取所选对象层数");
        Equal(0,After("draw_flame","Buff/buff_burn","foe"),"只清除目标状态");
        Equal(35,After("spark","Health","foe"),"星火伤害");
        Equal(7,After("solar_ignition","Buff/buff_burn","foe"),"只计入引燃施加量");
        Equal(3,After("solar_coronation","Buff/"+common+"solar_radiance"),"常规授冕");
        Equal(2,After("Terrias_wuna_wuna_coronation_token","Buff/"+common+"solar_radiance"),"衍生授冕");
        Equal(1,After("solar_return","Buff/"+common+"solar_radiance"),"回转不读取抽牌");
        Equal(3,After("kuutar_morning_mist","Buff/"+common+"gravity_ripple"),"晨雾中的库塔尔");
        var frozen=Snapshot("spark");
        Equal(true,Step(Snapshot("spark","Other();")).Estimate==null,"不同脚本不得冒用规则");
        CardForecast Entry(string id)=>new(id,"测试",new ForecastInstruction(ForecastEffect.Shield,ForecastTarget.Self,3));
        Equal(false,publisher.Register("version",new[]{Entry("Other_spark")}).IsSuccess,"拒绝越权");
        Equal(false,publisher.Register("version",new[]{Entry(common+"spark")}).IsSuccess,"拒绝覆盖");
        var shortName=new SessionAccess(scopes,"Root","Cards",Console.WriteLine);
        var exactOwner=new SessionAccess(scopes,"Root_Sub","Cards",Console.WriteLine);
        var tool=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        book.OwnsDefinition=(source,id,status)=>id=="Root_Sub_card"&&source=="Root_Sub"||source=="AuraTools";
        Equal(false,book.Bind(shortName).Register("1",new[]{Entry("Root_Sub_card")}).IsSuccess,"相同前缀不能代替真实所有权");
        Equal(false,book.Bind(tool).Register("1",new[]{Entry("AuraTools_sample")}).IsSuccess,"工具不可登记试算");
        Equal(true,book.Bind(exactOwner).Register("1",new[]{Entry("Root_Sub_card")}).IsSuccess,"精确来源可以登记");
        Equal(true,Step(Snapshot("spark")).Estimate==null&&Step(frozen).Estimate!=null,"归属变化仅影响新捕获");
        shortName.Close();exactOwner.Close();tool.Close();
        owner.Close();
        Equal(0,knowledge.Skills("Terrias_wuna_wuna").Count(),"模块退出撤回职业技能知识");
        Equal(true,knowledge.Lookup(common+"spark")==null&&Step(Snapshot("spark")).Estimate==null,"撤回后重新捕获");
        Equal(true,Step(frozen).Estimate!=null,"已捕获快照继续使用冻结数据");
        Equal(false,publisher.Register("version",new[]{Entry(common+"spark")}).IsSuccess,"拒绝失效会话");
        scopes.Close(battle);
    }
}
