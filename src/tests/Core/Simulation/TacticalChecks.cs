using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Tactics;
using Aura.Core.Hosting.Modules;
using Aura.Core.Simulation;

namespace Aura.Combat.Tests;

internal static partial class TacticalChecks
{
    private static void Require(bool value,string message)
    {if(!value)throw new InvalidOperationException(message);}
    private static T Ok<T>(Result<T> result)=>result.IsSuccess?result.Value:throw new InvalidOperationException(result.Error.Message);
    private sealed class Source:ISimulationSource
    {
        internal int Health=15;
        internal string WardId="ward";
        internal bool Unlocked;
        internal int Reads;
        public Result<SimulationCapture> Read(ScopeRef battle,OwnerRef owner,object issuer)
        {
            Reads++;
            var units=new[]{
                new VisibleUnit("p","私有姓名",VisibleSide.LocalPlayer,Health,70,0,true,new[]{new VisibleBuff("ember",31)}),
                new VisibleUnit("friend","真实队友",VisibleSide.Ally,6,60,0,true),
                new VisibleUnit("a","甲",VisibleSide.Enemy,4,40,0,true),
                new VisibleUnit("b","乙",VisibleSide.Enemy,36,40,0,true)};
            var hand=new[]{
                new VisibleHandCard("first","spark","星火",0,0,true,SimulationTarget.Selected,legalTargets:new[]{"a","b"}),
                new VisibleHandCard("second",WardId,"聚炎护盾",1,1,true,SimulationTarget.Self),
                new VisibleHandCard("locked","ball","精灵球",0,0,Unlocked,SimulationTarget.Self)};
            var empty=new Dictionary<string,float>();
            var rules=new BattleRules(issuer,0,0,1,hand.ToDictionary(c=>c.InstanceId,c=>
                CardRule.Read(c.DefinitionId=="spark"?"Damage(\"5\");":"ChangeDefence(\"6\");",c.Target,false,1,null)),
                units.ToDictionary(u=>u.InstanceId,u=>new UnitRule(u.Side!=VisibleSide.Enemy,empty,empty,null)));
            return Result<SimulationCapture>.Success(new SimulationCapture("p",true,1,10,3,hand,units,rules));
        }
    }

    private static void PublishProjection(TacticalService service,SessionAccess session)
    {
        var handle=new CompanionCollectionRegistration(session.Provider.Value+"/Spirits",10,3);
        service.Knowledge.Holds=(actor,value)=>actor==session&&value==handle;
        Ok(service.Knowledge.Bind(session).RegisterProjection(handle));
    }

    internal static void Bridge(string root,string endpoint,string agent)
    {
        static void Wait(Func<bool> done)
        {
            var time=System.Diagnostics.Stopwatch.StartNew();
            while(!done())
            {
                if(time.Elapsed.TotalSeconds>20)throw new TimeoutException("Model request failed to complete.");
                System.Threading.Thread.Sleep(40);
            }
        }
        var scopes=new ScopeCatalog("test-agent",4,Console.WriteLine);
        var battle=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"battle");
        var owner=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        var live=new Source();
        var sim=new SimulationService(scopes,live);
        using var stream=System.IO.File.OpenRead(agent);
        var package=new PublishedFile(agent,"resource",stream.Length,Aura.Foundation.Storage.FileFingerprint.Sha256(stream));
        using var service=new TacticalService(root,scopes,sim,()=>package);
        service.ReadSkillBar=f=>{TacticalService.AddSkill(f,"careercard_1","神选","可从抽牌堆中选一张牌",0,search:true);
            TacticalService.AddSkill(f,"other","回旋","仅供本人查看",3,targeted:true);};
        var api=service.Bind(owner);
        var config=Ok(api.Load());
        config.Advisor=true;
        config.Models.Add(new TacticalModel{Name="本地",Endpoint=endpoint,Model="local",KeyVariable="AURA_TACTICS_TEST",Context=16384,InputTokens=14336,Tokens=1024,Seconds=20});
        var published=new SessionAccess(scopes,"Terrias","Runtime",Console.WriteLine);
        config.Preference="希望保全队伍";config.PromptLimit=1;
        config.AdviceModel=0;
        PublishProjection(service,published);
        var strategy=Ok(api.LoadProjection());
        strategy.Projection=true;strategy.Models.Add(config.Models.Single());strategy.AutoModel=0;
        strategy.Mode=TacticalMode.EachAction;strategy.AutoSeconds=15;
        Ok(api.ApplyProjection(strategy));
        var workshop=(IKnowledgeWorkshop)api;
        var study=Ok(workshop.Create());
        study.Library.Title="已选研究";study.Library.Entries[0].Title="复合物甲";
        study.Library.Entries[0].Body="查阅以后才出现的正文";
        study.Library.Entries[0].Aliases.Add("试验别名");
        study.Library.Entries[0].Related.Add("Related");
        study.Library.Entries.Add(new KnowledgeArticle{Id="Related",Title="关联机制乙",Chapter="机制",Body="不应提前送出全文"});
        var publishedBook=Ok(workshop.SaveLibrary(study,LibrarySave.Create));
        config.Libraries.Add(publishedBook.Select(true));
        var secret=Ok(workshop.Create());secret.Library.Title="未授权秘密";
        secret.Library.Entries[0].Body="没有许可的正文";
        Ok(workshop.SaveLibrary(secret,LibrarySave.Create));
        Ok(api.Apply(config));
        Ok(api.Ask(battle,"本人专用问题"));
        var unrelated=Ok(workshop.Create());unrelated.Library.Entries[0].Body="无关更新";
        Ok(workshop.SaveLibrary(unrelated,LibrarySave.Create));
        var saving=Ok(workshop.OpenLibrary(publishedBook.Key));saving.Library.Title="在途更改";
        var stopped=workshop.SaveLibrary(saving,LibrarySave.Replace);
        Require(!stopped.IsSuccess&&stopped.Error.Code==CoreErrorCode.Conflict&&Ok(api.Inspect(battle)).Pending,"Background edits cancelled a paid request.");
        var changing=api.Apply(Ok(api.Load()));
        Require(!changing.IsSuccess&&changing.Error.Code==CoreErrorCode.Conflict&&changing.Error.Message.Contains("计费"),"In-flight consultation was cleared without confirmation.");
        Require(!api.Ask(battle,"重复点击").IsSuccess,"An in-flight consultation was duplicated.");
        var state=Ok(sim.Bind(owner).CaptureBattle(battle,scopes.LocalPlayer));
        BattleSnapshot Seat(bool lost)=>new(battle,state.Player,new Revision(lost?2:1),"friend",true,1,1,1,
            new[]{new VisibleHandCard("first","seat","投影专用手牌",0,0,true,SimulationTarget.Selected,legalTargets:new[]{"a","b"})},
            state.Units.Select(u=>lost&&u.InstanceId=="a"?u.With(0,0):u),state.Boundary);
        Console.WriteLine("Projection and advisor active");
        var seat=new TacticalFrame{State=Seat(false),Round=2};
        var legal=new List<AutoCandidate>{new("first",AutoActionKind.PlayCard,"seat"),new("end",AutoActionKind.EndTurn,"")};
        Require(!service.Decide(seat,legal,out _,out var pending)&&pending==null,"A waiting plan exposed an executable action.");
        var inFlight=Ok(api.LoadProjection());inFlight.Notes="测试在途保护";
        var conflict=api.ApplyProjection(inFlight);
        Require(!conflict.IsSuccess&&conflict.Error.Code==CoreErrorCode.Conflict&&Ok(api.LoadProjection()).Notes!=inFlight.Notes,
            "A settings change silently cancelled an in-flight projection request.");
        Wait(()=>!service.Waiting(battle,"friend",2));
        seat.State=Seat(true);
        Require(service.Decide(seat,legal,out _,out var choice)&&choice?.Target?.InstanceId!="a","A defeated unit remained selected.");
        Wait(()=>{service.Tick();return !Ok(api.Inspect(battle)).Pending;});
        Console.WriteLine("Initial requests settled");
        var report=Ok(api.Inspect(battle));
        Require(report.Conversation.Any(m=>m.FromModel&&!m.Player&&m.Text.Contains("建议留手"))&&
            report.Conversation.All(m=>!m.Player||!m.FromModel),"Model source was inferred incorrectly.");
        Require(report.Messages.Any(m=>m.Contains("建议留手"))&&!report.Usage.Contains("自动")&&Ok(api.ProjectionStatus(battle)).Contains("模型调用 1/")&&Ok(api.ProjectionStatus(battle)).Contains("局面变化"),
            "Expected stale-answer handling and an independent reply. "+Ok(api.ProjectionStatus(battle))+" "+string.Join(" ",report.Messages));
        Require(report.Usage.Contains("主动提醒 1/1"),"Opted-in comment did not use its own allowance.");
        Ok(api.Ask(battle,"回到刚才的讨论"));
        Wait(()=>{service.Tick();return !Ok(api.Inspect(battle)).Pending;});
        Require(Ok(api.Inspect(battle)).Messages.Any(m=>m.Contains("本人专用问题")),"The same battle lost its question.");
        string charged=Ok(api.Inspect(battle)).Usage;
        Ok(api.Cancel(battle,true));
        Require(Ok(api.Inspect(battle)).Usage==charged&&charged.Contains("主动提醒 1/1"),"Clearing chat restored model allowances.");
        Ok(api.Ask(battle,"清空后的新问题"));
        Wait(()=>{service.Tick();return !Ok(api.Inspect(battle)).Pending;});
        Require(!Ok(api.Inspect(battle)).Messages.Any(m=>m.Contains("本人专用问题")),"Cleared chat was restored.");
        Console.WriteLine("Knowledge requests settled");
        var trail=Ok(api.Inspect(battle)).Conversation.Last().Basis;
        Require(trail.Contains("查阅以后才出现的正文")&&trail.Contains("展开关联")&&trail.Contains("当前快照试算"),"No live investigation: "+trail);
        var next=Ok(api.Load());next.ManualLimit=5;
        var seatChange=Ok(api.LoadProjection());seatChange.Mode=TacticalMode.TurnPlan;
        Ok(api.Ask(battle,"队友现在的状态如何？"));
        Ok(api.ApplyProjection(seatChange));
        Require(!api.Apply(next).IsSuccess&&!api.SetTemporary(battle,new TacticalPlan{Name="临时"}).IsSuccess&&Ok(api.Inspect(battle)).Pending,
            "Applying projection settings stopped an advisor conversation.");
        Wait(()=>{service.Tick();return !Ok(api.Inspect(battle)).Pending;});
        Ok(api.Apply(next));
        Result<string>? ping=null;
        using(var job=Ok(api.TestConnection(Ok(api.Load()),next.Models[0],done=>ping=done)))
        {
            Require(!api.TestConnection(Ok(api.Load()),next.Models[0],_=>{}).IsSuccess,"Overlapping probes ran.");
            Wait(()=>{service.Tick();return ping!=null;});
            Require(ping!.IsSuccess&&ping.Value=="连接成功","The probe did not verify a reply.");
        }
        Result<string>? written=null;
        using(var job=Ok(workshop.PrepareText("只整理这一条原文",done=>written=done)))
        {
            Wait(()=>{service.Tick();return written!=null;});
            Require(written!.IsSuccess&&written.Value=="建议留手","Private workshop reply failed.");
        }
        seat.State=Seat(false);seat.Round=3;
        Require(!service.Decide(seat,legal,out _,out _),"Turn planning did not start.");
        Wait(()=>!service.Waiting(battle,"friend",3));
        Require(service.Decide(seat,legal,out _,out var first)&&first?.Action.Kind==AutoActionKind.PlayCard&&
            Ok(api.ProjectionStatus(battle)).Contains("模型计划"),"A valid plan was not consumed.");
        seat.LastOutcome=AutoOutcome.EffectSkipped;
        Require(service.Decide(seat,legal,out _,out var replanned)&&replanned?.Action.Kind==AutoActionKind.PlayCard&&
            Ok(api.ProjectionStatus(battle)).Contains("前一步未完整生效"),"A skipped action left a dependent turn plan alive.");
        var change=Ok(api.LoadProjection());change.Mode=TacticalMode.EachAction;Ok(api.ApplyProjection(change));
        seat.Round=4;seat.LastOutcome=AutoOutcome.Settled;
        Require(!service.Decide(seat,legal,out _,out _),"Missing paid decision for the cancellation check.");
        Wait(()=>!service.Waiting(battle,"friend",4));
        var replace=Ok(api.LoadProjection());replace.Notes="本步改用本地规则";
        Ok(api.ApplyProjection(replace,cancelAnalysis:true));
        Require(service.Decide(seat,legal,out _,out var fallback)&&fallback!=null&&Ok(api.ProjectionStatus(battle)).Contains("模型调用 3/")&&
            Ok(api.ProjectionStatus(battle)).Contains("已回报 30 词元 · 出站 3 次 · 用量未确认 0 次"),
            "Applying a replacement strategy sent another paid request for the cancelled step.");
        Ok(api.Ask(battle,"取消请求"));
        Ok(api.Cancel(battle,true));
        Require(!api.Ask(battle,"超出上限").IsSuccess,"Clearing the conversation reset the spending limit.");
        Require(!Ok(api.Inspect(battle)).Pending&&Ok(api.Inspect(battle)).Messages.Length==0,"Cancellation retained state.");
        int round=3;service.CurrentRound=_=>round;
        Console.WriteLine("Cancellation and fallback settled");
        var guide=Ok(api.Load());guide.Guidance=AdvisorMode.Turn;guide.BattleLimit=1;
        Ok(api.Apply(guide));Ok(api.SetMute(battle,false));Ok(api.Inspect(battle));
        bool early=false;
        Wait(()=>
        {
            service.Tick();var current=Ok(api.Inspect(battle));
            early|=current.Pending&&current.RouteOrigin!="模型"&&current.Route.Length>0&&current.Strategy!="先稳住本场节奏";
            return !current.Pending&&current.Usage.Contains("回合分析 1/1");
        });
        Console.WriteLine("Automatic strategy settled");
        var guided=Ok(api.Inspect(battle));
        Require(early&&guided.Strategy=="先稳住本场节奏"&&guided.Candidates.Any(c=>c.Suggested&&c.HandInstance=="first")&&
            guided.RouteOrigin!="模型"&&guided.Performance.Contains("请求 3 次"),"Local control or bounded strategic analysis missing. "+guided.Performance);
        var line=guided.Candidates.First(c=>c.Suggested&&c.HandInstance=="first");
        Require(line.Token=="H1@U2,H2"&&!line.Current,"The full proposed continuation was shortened to its first action.");
        Ok(api.ComparePlan(battle,guided.StateKey,guided.PlanVersion,line));
        var comparison=Ok(api.Inspect(battle));
        Require(comparison.Comparison!=null&&comparison.RouteOrigin==guided.RouteOrigin&&comparison.PlanVersion==guided.PlanVersion,
            "Reviewing a proposal adopted it automatically.");
        Ok(api.PreferPlan(battle,guided.StateKey,guided.PlanVersion,comparison.Comparison!));
        var adopted=Ok(api.Inspect(battle));
        Require(adopted.RouteOrigin=="本人选择"&&adopted.Route.Length==2&&adopted.Route[1].HandInstance=="second",
            "Explicitly adopting a model route lost the second physical card.");
        round++;Ok(api.Inspect(battle));System.Threading.Thread.Sleep(320);service.Tick();
        Require(!Ok(api.Inspect(battle)).Pending,"Battle budget reset on a new turn.");
        var retry=Ok(api.Load());retry.BattleLimit=2;retry.Notes="解释截断测试";Ok(api.Apply(retry));Ok(api.Inspect(battle));
        bool provisional=false;
        Wait(()=>
        {
            service.Tick();var current=Ok(api.Inspect(battle));
            provisional|=current.Pending&&current.Strategy!="先稳住本场节奏"&&current.Route.Length>0;
            return !current.Pending&&current.Usage.Contains("回合分析 2/2");
        });
        var incomplete=Ok(api.Inspect(battle));
        Require(provisional&&incomplete.RouteOrigin!="模型"&&incomplete.Route.Length>0&&incomplete.Strategy!="先稳住本场节奏",
            "A failed final response left a provisional strategy or marks in use.");
        var continuous=Ok(api.Load());continuous.Notes="";continuous.Guidance=AdvisorMode.Continuous;
        continuous.BattleLimit=3;continuous.ManualLimit=6;Ok(api.Apply(continuous));
        round++;
        Ok(api.Ask(battle,"手动确认这一轮"));
        Wait(()=>{service.Tick();return !Ok(api.Inspect(battle)).Pending;});
        System.Threading.Thread.Sleep(1900);
        service.Tick();var manual=Ok(api.Inspect(battle));
        Require(!manual.Pending&&manual.Strategy=="先稳住本场节奏"&&manual.RouteOrigin!="模型"&&manual.Usage.Contains("回合分析 2/3"),
            "Manual planning was followed by another paid request for the same state.");
        live.Unlocked=true;
        Wait(()=>{service.Tick();var changed=Ok(api.Inspect(battle));return !changed.Pending&&changed.Usage.Contains("回合分析 3/3");});
        Require(Ok(api.Inspect(battle)).Strategy=="先稳住本场节奏","A newly usable existing card failed to trigger continuous advice.");
        Console.WriteLine("Guidance loopback · "+guided.Performance);
        var isolation=Ok(api.Load());
        isolation.Guidance=AdvisorMode.Manual;isolation.Chatter=TacticalChatter.Passive;isolation.ManualLimit=20;
        isolation.Models.Add(new TacticalModel{Name="另一服务",Endpoint=Environment.GetEnvironmentVariable("AURA_TEST_SECOND_MODEL")!,
            Model="local",KeyVariable="AURA_TACTICS_TEST",Context=16384,InputTokens=14336,Tokens=1024,Seconds=20});
        isolation.Trace=DecisionTrace.Full;isolation.DeepModel=1;Ok(api.Apply(isolation));Ok(api.Cancel(battle,true));
        TacticalReport Consult(string question,bool deep=false)
        {
            Ok(api.Ask(battle,question,deep));Wait(()=>{service.Tick();return !Ok(api.Inspect(battle)).Pending;});
            return Ok(api.Inspect(battle));
        }
        Console.WriteLine("Model isolation and request limits");
        var privatePlan=Consult("普通服务独有问题");
        Require(privatePlan.Strategy=="普通服务独有战略"&&privatePlan.RouteOrigin!="模型","strategy without a supplied move was lost: "+privatePlan.Strategy+" / "+privatePlan.Conversation.Last().Text+" / "+privatePlan.Performance);
        var otherProvider=Consult("深度服务本次问题",true);
        Require(otherProvider.Conversation.Last().Text.Contains("建议留手"),"independent second service failed");
        var cut=Consult("四次无进展");
        Require(cut.Performance.Contains("请求 5 次")&&cut.Performance.Contains("查阅 4 次"),"failed investigation did not close at four attempts "+cut.Performance);
        Ok(api.Ask(battle,"最终回复前变局"));
        Wait(()=>{service.Tick();return Ok(api.Inspect(battle)).PartialText.Length>0;});
        live.Health--;
        var stale=Ok(api.Inspect(battle));
        Require(!stale.Pending&&stale.Strategy!="变局前的方针"&&stale.Conversation.Last().Outdated,"stale answer or proposal applied after state changed");
        var hold=Consult("这张聚炎护盾留给我，别碰它");
        Require(hold.IntentOffer.Contains("聚炎护盾")&&hold.AppliedIntent==""&&hold.Conversation.Last().Text.StartsWith("保留聚炎护盾")&&
            hold.Conversation.Last().Basis.Contains("确认或撤回"),"Structured preference or detail missing.");
        Require(!api.SetPreference(battle,hold.StateKey,hold.PlanVersion-1,hold.IntentOffer).IsSuccess,"Stale offer accepted.");
        Ok(api.SetPreference(battle,hold.StateKey,hold.PlanVersion,hold.IntentOffer));
        var confirmed=Ok(api.Inspect(battle));
        Require(confirmed.AppliedIntent!=""&&confirmed.IntentOffer==""&&confirmed.Candidates.All(x=>x.HandInstance!="second"),
            "Confirmation did not change the local candidate set.");
        Ok(api.SetPreference(battle,confirmed.StateKey,confirmed.PlanVersion,null));
        Require(Ok(api.Inspect(battle)).AppliedIntent=="","Revoke did not restore local policy.");
        var textOnly=Ok(api.Load());textOnly.Trace=DecisionTrace.Off;textOnly.Models[0].Tools=0;textOnly.Guidance=AdvisorMode.Turn;textOnly.BattleLimit=4;
        round++;Ok(api.Apply(textOnly));
        Consult("只要文字说明");
        System.Threading.Thread.Sleep(1900);service.Tick();
        var answered=Ok(api.Inspect(battle));
        Require(!answered.Pending&&answered.Usage.Contains("回合分析 3/4"),"text-only manual consultation caused a second automatic request");
        var disabled=Ok(api.Load());disabled.Guidance=AdvisorMode.Manual;disabled.Models[0].InputTokens=512;Ok(api.Apply(disabled));
        string Sent(TacticalReport r)=>r.Usage.Split(new[]{"出站 "},StringSplitOptions.None).Last().Split(' ')[0];
        var noSend=Consult("本地预算拒绝");
        Require(Sent(answered)==Sent(noSend)&&noSend.Conversation.Last().Text.Contains("预算"),"preflight rejection was counted as an outbound request");
        var traceFolder=System.IO.Path.Combine(root,"Tactics","Traces");
        var trace=string.Join("\n",System.IO.Directory.EnumerateFiles(traceFolder,"*.jsonl",System.IO.SearchOption.AllDirectories).Select(System.IO.File.ReadAllText));
        Require(trace.Contains("promptVersion")&&trace.Contains("recommend_plan")&&trace.Contains("firstMs")&&trace.Contains("聚炎护盾")&&
            !trace.Contains("isolated-key")&&!trace.Contains("AURA_TACTICS_TEST")&&!trace.Contains("未授权秘密"),"Missing or unmasked trace.");
        using var corrupt=new AgentChannel(new PublishedFile(agent,"resource",stream.Length,new string('0',64)),root);
        Require(corrupt.Run("{}",5).GetAwaiter().GetResult().Error.Contains("本机"),"Unverified binary was launched.");
        scopes.Close(battle);published.Close();owner.Close();sim.Close();
    }

    private static void SourceChoices(string root)
    {
        var scopes=new ScopeCatalog("sources",4,Console.WriteLine);
        var battle=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"sources");
        var tools=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        using var service=new TacticalService(root,scopes,new SimulationService(scopes,new Source{WardId="Nebula_ward"}),()=>null);
        service.NativeLibrary=()=>new[]{
            ("Game","1.0.0","Card","spark","星火",""),("Game","1.0.0","Card","blood_1","血刃术",""),("Nebula","1.0.0","Card","Nebula_ward","聚炎护盾",""),("Extra","1.0.0","Card","ball","精灵球","")};
        service.SourceProvider=(_,id)=>id switch{"spark"=>"Game","Nebula_ward"=>"Nebula",_=>"Extra"};
        var declared=new SessionAccess(scopes,"Nebula","Cards",Console.WriteLine);
        service.Knowledge.Owns=(provider,id,career)=>provider=="Nebula"&&id=="Nebula_ward"&&!career;
        Ok(service.Knowledge.Bind(declared).Register("1.0.0",new[]{new TacticalKnowledge("Nebula_ward","聚炎护盾","获得防护。")}));
        var api=service.Bind(tools);
        TacticalReport With(TacticalSources sources)
        {
            var config=Ok(api.Load());config.Advisor=true;config.Sources=sources;
            Ok(api.Apply(config));
            return Ok(api.Inspect(battle));
        }
        var game=With(TacticalSources.Game);
        var mod=With(TacticalSources.Declared);
        var other=With(TacticalSources.Other);
        var none=With(TacticalSources.None);
        Require(game.Knowledge.Any(x=>x.Contains("星火"))&&game.Knowledge.All(x=>!x.Contains("聚炎护盾"))&&
            mod.Knowledge.Any(x=>x.Contains("聚炎护盾"))&&mod.Knowledge.All(x=>!x.Contains("星火"))&&
            other.Knowledge.Any(x=>x.Contains("精灵球"))&&other.Knowledge.All(x=>!x.Contains("星火"))&&
            none.Knowledge.Length==0&&Ok(api.PreviewPrompt(Ok(api.Load()))).Contains("不查阅额外知识库")&&
            game.Hint==none.Hint,"Source selection mixed providers or changed offline decisions.");
        var clipped=TacticalService.PlainReply(new string('a',89)+"🔮extra",90);
        Require(clipped.Contains("已省略")&&!char.IsSurrogate(clipped[89]),"Alert clipping split a code point.");
    }
    private static void DialogueChecks(string root)
    {
        var scopes=new ScopeCatalog("private",4,Console.WriteLine);
        var journey=scopes.Open(ScopeKind.Adventure,scopes.Root,OwnerRef.System,"journey");
        var battle=scopes.Open(ScopeKind.Battle,journey,OwnerRef.System,"private");
        var tools=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        var provider=new SessionAccess(scopes,"Terrias","Runtime",Console.WriteLine);
        var sim=new SimulationService(scopes,new Source());
        int billed=0;
        using var service=new TacticalService(System.IO.Path.Combine(root,"consultation"),scopes,sim,()=>{billed++;return null;});
        var api=service.Bind(tools);
        service.Knowledge.Owns=(owner,id,career)=>owner=="Terrias"&&id==(career?"Terrias_career":"Terrias_skill");
        var contact=service.Knowledge.Bind(provider);
        Result<Unit> Register(string definition,string career)=>contact.Register("1",new[]{
            new TacticalKnowledge(definition,"职业技能","本场力场",skillCareer:career)});
        Require(!Register("Terrias_unknown","Terrias_career").IsSuccess&&!Register("Terrias_skill","Terrias_unknown").IsSuccess&&
            !Register("Other_skill","Terrias_career").IsSuccess,"Prefix ownership replaced catalog eligibility.");
        Ok(Register("Terrias_skill","Terrias_career"));
        Ok(Register("Terrias_skill","Terrias_career"));
        Require(service.Knowledge.Skills("Terrias_career").Count()==1,"Skill registration was not idempotent.");
        var cfg=Ok(api.Load());cfg.Advisor=true;cfg.Preference="偏爱防御";cfg.Chatter=TacticalChatter.Active;
        Ok(api.Apply(cfg));Ok(api.SetObjective(battle,"本次冒险的目标"));
        var report=Ok(api.Inspect(battle));
        Ok(api.ConsultLocal(battle,report.StateKey,TacticalQuery.Reference,0));
        Require(!api.ConsultLocal(battle,report.StateKey,TacticalQuery.Reference,300).IsSuccess,"Unknown reference accepted.");
        service.ObserveSignal(battle,"friend","a","集火");
        Require(!api.ConsultLocal(battle,report.StateKey,TacticalQuery.Reference,0).IsSuccess&&
            Ok(api.Inspect(battle)).Conversation.All(x=>x.Outdated),"Old turn lost its stale marker.");
        var updated=Ok(api.Inspect(battle));
        Require(updated.StateKey!=report.StateKey&&updated.Preview.Contains("偏爱防御")&&updated.Objective=="本次冒险的目标"&&
            !updated.Preview.Contains("移交")&&!updated.Preview.Contains("顾问 · "),"Unexpected personal battle context.");
        service.Tick();
        Require(Ok(api.Inspect(battle)).Alert.Contains("四分之一")&&billed==0,"Local low-health alert missing or called a model.");
        service.ObserveSignal(battle,"friend","b","防守");
        Require(Ok(api.Inspect(battle)).Alert=="","A stale alert stayed on the launcher.");
        Ok(api.SetMute(battle,true));
        Require(Ok(api.Inspect(battle)).Alert=="","Mute did not withdraw a bubble.");
        var previous=Ok(api.Inspect(battle));
        provider.Close();
        var withdrawn=Ok(api.Inspect(battle));
        Require(!service.Knowledge.Skills("Terrias_career").Any()&&withdrawn.StateKey!=previous.StateKey&&
            !api.ConsultLocal(battle,previous.StateKey,TacticalQuery.Advice).IsSuccess&&withdrawn.Conversation.Length==previous.Conversation.Length,
            "Withdrawal retained provider data, reused a stale request, or discarded the conversation.");
        scopes.Close(battle);
        var next=scopes.Open(ScopeKind.Battle,journey,OwnerRef.System,"next");
        var fresh=Ok(api.Inspect(next));
        Require(fresh.Messages.Length==0&&fresh.Journey.Contains("上场")&&fresh.Objective=="本次冒险的目标"&&!fresh.Muted,"Memory scopes leaked.");
        scopes.Close(journey);
        var after=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"after");
        Require(Ok(api.Inspect(after)).Objective==""&&Ok(api.Load()).Preference=="偏爱防御"&&billed==0,"A goal outlived its adventure.");
        tools.Close();sim.Close();
    }

    private static void QuietTurn(string root)
    {
        var scopes=new ScopeCatalog("quiet",4,Console.WriteLine);
        var battle=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"healthy");
        var tools=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        var source=new Source{Health=70,WardId="Terrias_ward"};
        var sim=new SimulationService(scopes,source);
        int requests=0;
        using var service=new TacticalService(root,scopes,sim,()=>{requests++;return null;});
        var api=service.Bind(tools);var cfg=Ok(api.Load());
        cfg.Advisor=true;cfg.Chatter=TacticalChatter.Active;cfg.PromptLimit=2;cfg.AdviceModel=0;
        cfg.Models.Add(new TacticalModel{Name="本机",Model="demo"});Ok(api.Apply(cfg));
        void ObserveTick()
        {
            // Unchanged samples may skip UI notifications. Count reads performed by Tick itself.
            int before=source.Reads;
            Require(System.Threading.SpinWait.SpinUntil(()=>{service.Tick();return source.Reads>before;},3000),"No tactical sample observed.");
        }
        var report=Ok(api.Inspect(battle));
        ObserveTick();
        var after=Ok(api.Inspect(battle));
        Require(after.Alert.Length==0&&after.Messages.Length==0&&requests==0&&after.Hint==report.Hint&&after.Hint.Length>0,
            "A turn without tactical risk generated chatter or an external request.");
        Ok(api.ConsultLocal(battle,after.StateKey,TacticalQuery.Advice));
        Require(Ok(api.Inspect(battle)).Conversation.Length>=2&&requests==0,"Local advice did not work without a notice.");

        // A low ally alone is not a reason to speak. An observed action that can hit the ally is.
        var provider=new SessionAccess(scopes,"Terrias","Runtime",Console.WriteLine);
        service.Knowledge.Owns=(owner,id,career)=>owner=="Terrias"&&!career&&id=="Terrias_ward";
        Ok(service.Knowledge.Bind(provider).Register("1",new[]{
            new TacticalKnowledge("Terrias_ward","聚炎护盾","可能灼伤队友",TacticalEffect.MayBurnAllies)}));
        cfg=Ok(api.Load());cfg.Chatter=TacticalChatter.Passive;Ok(api.Apply(cfg));
        var quiet=Ok(api.Inspect(battle));ObserveTick();
        Require(Ok(api.Inspect(battle)).Messages.Length==quiet.Messages.Length&&requests==0,"A passive advisor initiated a conversation.");
        cfg=Ok(api.Load());cfg.Chatter=TacticalChatter.Active;cfg.PromptLimit=0;Ok(api.Apply(cfg));
        Ok(api.Inspect(battle));ObserveTick();ObserveTick();
        var risk=Ok(api.Inspect(battle));
        Require(risk.Alert.Contains("聚炎护盾")&&risk.Alert.Contains("低生命队友")&&
            risk.Messages.Length==quiet.Messages.Length+1&&requests==0,$"A new risk must produce a single local warning. Messages={quiet.Messages.Length}->{risk.Messages.Length}, requests={requests}");
        provider.Close();tools.Close();sim.Close();
    }
    private static void ReplyChecks(BattleSnapshot source)
    {
        var actor=source.Units[0];
        var first=new VisibleHandCard("one","hit","打击",1,1,true,SimulationTarget.Selected,legalTargets:new[]{"enemy"});
        var second=new VisibleHandCard("two","hit","打击",1,1,true,SimulationTarget.Selected,legalTargets:new[]{"enemy"});
        TacticalPlanner Trial(int life,int count,int modifier=0,TacticalRule[]? principles=null,bool refund=false)
        {
            var enemy=new VisibleUnit("enemy","守卫",VisibleSide.Enemy,life,30,0,true);
            var units=new[]{actor,enemy};
            var hand=Enumerable.Range(0,count).Select(i=>i==0?first:i==1?second:
                new VisibleHandCard("copy"+i,"hit","打击",1,1,true,SimulationTarget.Selected,legalTargets:new[]{"enemy"})).ToArray();
            var empty=new Dictionary<string,float>();
            var values=new Dictionary<string,float>{{"DefaultDamage",modifier}};
            var rules=new BattleRules(new object(),0,0,1,hand.ToDictionary(c=>c.InstanceId,c=>
                CardRule.Read(refund?"Damage(\"5\");SetStatus(\"Self\");ChangePower(\"1\");":"Damage(\"5\");",c.Target,false,1,null)),
                units.ToDictionary(u=>u.InstanceId,u=>new UnitRule(u==actor,u==actor?values:empty,empty,null)));
            var state=new BattleSnapshot(source.Battle,source.Player,source.Revision,actor.InstanceId,true,2,0,0,hand,units,rules);
            var planner=new TacticalPlanner(new TacticalFrame{State=state},principles??Array.Empty<TacticalRule>());
            planner.Plan(hand.Select(c=>new AutoCandidate(c.InstanceId,AutoActionKind.PlayCard,c.DefinitionId,1)),3);
            return planner;
        }
        var twins=Trial(20,2);
        string route=twins.ForecastReply(out string detail,out var numbers);
        Require(route.Contains("第 1 张手牌")&&!route.Contains("第 2 张手牌")&&route.Contains("10 点生命")&&
            detail.Contains("剩余 1 点魔能")&&numbers.Count==1&&numbers[0].Before==2&&numbers[0].After==0,
            "The follow-up cited an obsolete card slot or a last-step cost.");
        Require(twins.PrivateTrials.Any(x=>x.Contains("初始手牌 2")&&x.Contains("全程净变化")&&x.Contains("自己魔能-2")&&x.Contains("生命-10"))&&
            !twins.PrivateTrials.Any(x=>x.Contains("守卫")),"Model tools received only the last step or disclosed an actor label.");
        var stopped=Trial(5,1);
        string partial=stopped.ForecastReply(out _,out var missing);
        Require(missing.Count==0&&partial.Contains("死亡或复活")&&!partial.Contains("失去 5 点生命"),
            "A partially resolved branch acquired a final prediction.");
        var resisted=Trial(5,1,-1);
        var hit=resisted.Choices.Single();
        Require(!hit.PotentialKill&&!hit.AgentReasons.Any(x=>x.Contains("击败"))&&resisted.Describe(hit).Contains("4 点生命")&&
            !resisted.ForecastReply(out _,out _).Contains("击败"),"Surviving targets were presented as a likely kill.");
        var refunded=Trial(20,1,refund:true);
        Require(refunded.Describe(refunded.Choices.Single()).Contains("先消耗 1 点魔能，结算后魔能回到原值")&&
            refunded.ForecastReply(out string costs,out _).Length>0&&costs.Contains("魔能回到原值"),"An immediate refund hid the required debit.");
        var many=Trial(5,73,-1);
        Require(many.Choices.Count==73&&many.Choices.Last().Gap.Contains("试算范围")&&!many.Choices.Any(x=>x.PotentialKill),
            "A candidate outside the simulation budget gained an unverified kill bonus.");
        Require(TacticalService.PlainReply("## **建议**\r\n- 打出【防御】\n\n\n<size=60>")=="建议\n• 打出【防御】\n\n＜size=60＞",
            "Model output retained markup or excessive line breaks.");
        var weighted=Trial(20,1,0,Enumerable.Range(1,128).Select(i=>new TacticalRule{
            Name=new string('甲',42)+i,Weight=TacticalWeight.Prefer,Subject=TacticalSubject.Any}).ToArray());
        Require(weighted.Describe(weighted.Choices.Single()).Length<320&&weighted.Choices.Single().RuleNames.Count==128,
            "Formatting lost applicable rules or put every matching rule on the same line.");
    }

    private static void SeparateProfiles(string root)
    {
        var scopes=new ScopeCatalog("tactical-settings",3,Console.WriteLine);
        var access=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        var provider=new SessionAccess(scopes,"Terrias","Runtime",Console.WriteLine);
        var sim=new SimulationService(scopes,new Source());
        using var service=new TacticalService(root,scopes,sim,()=>null);
        PublishProjection(service,provider);
        var api=service.Bind(access);
        var old=TacticalProfiles.Default();
        old.Advisor=true;old.AdviceModel=0;old.Revision=7;old.Notes="2026-12-26T03:10:00Z";
        old.Models.Add(new TacticalModel{Name="旧服务",Model="A"});
        old.Plans[1].Name="稳健推进 ";
        old.Plans[0].Rules.Add(new TacticalRule{Name="前序",When=new TacticalCondition{Fact=TacticalFact.PreviousSkipped}});
        var file=System.IO.Path.Combine(root,"Tactics",Aura.Foundation.Storage.AtomicFileStore.Key("local")+".json");
        var v1=Newtonsoft.Json.Linq.JObject.FromObject(old);
        var legacyModel=(Newtonsoft.Json.Linq.JObject)v1["Models"]![0]!;
        legacyModel.Remove("KeyVariable");legacyModel.Remove("InputTokens");legacyModel["Credential"]="HOME";
        legacyModel["Context"]=8192;legacyModel["Tokens"]=512;v1["Chatter"]=2;
        v1["Guide"]="Terrias_loneer_loneer";v1["Version"]=1;v1["Projection"]=true;v1["AutoPlan"]=1;v1["AutoModel"]=0;
        TacticalProfiles.Write(file,v1);
        var advisor=Ok(api.Load());var seat=Ok(api.LoadProjection());
        Require(advisor.Chatter==TacticalChatter.Active&&advisor.Models[0].InputTokens==8192&&
            advisor.Models[0].KeyVariable=="AURA_TACTICS_HOME","Legacy reminder or environment name was lost.");
        Require(advisor.Revision==7&&seat.Revision==7&&seat.AutoPlan==1&&advisor.AdvicePlan==0&&seat.Projection&&
            seat.Plans[1].Name=="稳健推进 1"&&advisor.Plans[0].Rules.Count==3&&seat.Plans[0].Rules.Count==4&&seat.Notes==old.Notes&&
            TacticalProfiles.Load<Newtonsoft.Json.Linq.JObject>(file)["Version"]!.ToString()=="1","Non-destructive legacy profile import failed.");
        advisor.Plans[0].Name="自用";advisor.Models[0].Model="B";advisor.Notes="个人";Ok(api.Apply(advisor));
        seat.AutomaticLimit=6;Ok(api.ApplyProjection(seat));
        var saved=TacticalProfiles.Read(file);
        Require(Ok(api.LoadProjection()).Models[0].Model=="A"&&Ok(api.LoadProjection()).Notes==old.Notes&&
            Ok(api.Load()).Models[0].Model=="B"&&Ok(api.LoadProjection()).Plans[0].Name!="自用","Catalog edits crossed consumers.");
        Require(saved.Advisor["Guide"]==null&&saved.Projection["Guide"]==null,"A retired selection survived a shared profile save.");
        saved.Advisor["Guide"]="Terrias_wuna_wuna";
        ((Newtonsoft.Json.Linq.JObject)saved.Advisor).Remove("SourceVersion");
        saved.Advisor["Sources"]=2;
        TacticalProfiles.Write(file,saved);
        scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"reload");Ok(api.Load());
        scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"local");
        var migrated=Ok(api.Load());
        Require(migrated.Advisor&&migrated.Sources==TacticalSources.None&&migrated.Libraries.Any(c=>c.Key=="Terrias/Rules"&&c.Enabled)&&migrated.AdviceModel==0&&
            migrated.Models[0].KeyVariable=="AURA_TACTICS_HOME"&&migrated.Notes=="个人"&&Ok(api.LoadProjection()).AutomaticLimit==6&&
            TacticalProfiles.Read(file).Advisor["Guide"]!=null,"Split profile misread or rewritten while loading.");
        Ok(api.Apply(migrated));
        var cleaned=TacticalProfiles.Read(file);
        Require(cleaned.Advisor["Guide"]==null&&Newtonsoft.Json.Linq.JToken.DeepEquals(cleaned.Projection,saved.Projection),
            "Saving the advisor retained the selection or changed projection settings.");
        cleaned.Advisor["Unrecognized"]=true;
        Require(TacticalProfiles.Section<TacticalOptions>(cleaned.Advisor)==null,"Unknown settings became silently accepted.");
        var stale=Ok(api.LoadProjection());
        scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"other");
        stale.Revision=Ok(api.LoadProjection()).Revision;
        Require(!api.ApplyProjection(stale).IsSuccess,"An editor was reused across profiles with the same revision.");
        var broken=Newtonsoft.Json.Linq.JObject.FromObject(saved);
        broken.Remove("Projection");TacticalProfiles.Write(file,broken);
        var partial=TacticalProfiles.Read(file);
        Require(TacticalProfiles.Section<TacticalOptions>(partial.Advisor)!=null&&TacticalProfiles.Section<ProjectionOptions>(partial.Projection)==null,
            "Missing automation configuration invalidated both consumers.");
        broken["Projection"]=null;TacticalProfiles.Write(file,broken);
        Require(TacticalProfiles.Read(file).Projection.Type==Newtonsoft.Json.Linq.JTokenType.Null,"Null section was not isolated.");
        saved.Advisor["ManualLimit"]=-3;TacticalProfiles.Write(file,saved);
        scopes.LocalPlayer=new OwnerRef(OwnerKind.Player,"local");
        Require(!api.Load().IsSuccess&&Ok(api.LoadProjection()).AutomaticLimit==6,"Malformed advisor blocked a healthy automation profile.");
        Ok(api.ApplyProjection(Ok(api.LoadProjection())));
        Require(TacticalProfiles.Read(file).Advisor["ManualLimit"]!.ToString()=="-3","Saving the other consumer wiped unreadable data.");
        scopes.ProfileReady=false;
        Require(!api.Import().IsSuccess&&!api.Export(old.Plans[0]).IsSuccess,"Sharing allowed without a current player.");
        provider.Close();access.Close();sim.Close();
    }
    internal static void Run(string root)
    {
        SeparateProfiles(System.IO.Path.Combine(root,"separate"));
        LibraryChecks(System.IO.Path.Combine(root,"knowledge"));
        SourceChoices(System.IO.Path.Combine(root,"sources"));
        DialogueChecks(root);
        QuietTurn(System.IO.Path.Combine(root,"quiet"));
        GuidanceChecks(System.IO.Path.Combine(root,"guidance"));
        var scopes=new ScopeCatalog("advisor",3,Console.WriteLine);
        var battle=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"trial");
        var access=new SessionAccess(scopes,"AuraTools","Runtime",Console.WriteLine);
        var third=new SessionAccess(scopes,"Other","Runtime",Console.WriteLine);
        var sim=new SimulationService(scopes,new Source());
        using var service=new TacticalService(root,scopes,sim,()=>null);
        var api=service.Bind(access);
        var stranger=service.Bind(third);
        Require(!stranger.Load().IsSuccess&&!stranger.Observe(()=>{}).IsSuccess,"A different module read personal settings.");
        Require(!api.ProjectionAvailable&&!api.LoadProjection().IsSuccess,"A missing projection provider was still configurable.");
        var publisher=new SessionAccess(scopes,"Terrias","Runtime",Console.WriteLine);
        var visitor=new SessionAccess(scopes,"Equinox","Content",Console.WriteLine);
        var guestHandle=new CompanionCollectionRegistration("Equinox/Guests",10,3);
        var other=new CompanionCollectionRegistration("Other/Travellers",10,3);
        service.Knowledge.Holds=(issuer,handle)=>issuer==visitor&&handle==guestHandle||issuer==third&&handle==other;
        var source=service.Knowledge.Bind(visitor);
        var rival=service.Knowledge.Bind(third);
        Require(!rival.RegisterProjection(guestHandle).IsSuccess&&!source.RegisterProjection(other).IsSuccess,
            "Projection accepted a foreign handle");
        Ok(source.RegisterProjection(guestHandle));Ok(source.RegisterProjection(guestHandle));
        var conflict=rival.RegisterProjection(other);
        Require(api.ProjectionProvider=="Equinox"&&!conflict.IsSuccess&&conflict.Error.Code==CoreErrorCode.Conflict,
            "Projection authorization depended on a product name or admitted two owners");
        visitor.Close();
        Require(!api.ProjectionAvailable&&api.ProjectionProvider.Length==0,"Projection owner survived teardown");
        Ok(rival.RegisterProjection(other));
        service.Knowledge.WithdrawProjection(third,other);
        Require(!api.ProjectionAvailable,"Retired collection retained projection access");
        PublishProjection(service,publisher);
        var strategy=Ok(api.LoadProjection());strategy.Projection=true;
        var v=Ok(api.Load());v.Advisor=true;
        var old=Ok(api.Load());Require(!old.Advisor,"Uncommitted settings leaked.");
        Ok(api.Apply(v));
        Ok(api.ApplyProjection(strategy));
        var rejectedTemporary=Ok(api.LoadProjection());
        rejectedTemporary.Projection=false;
        Require(!api.ApplyProjection(rejectedTemporary,battle,new TacticalPlan{Name=""}).IsSuccess&&Ok(api.LoadProjection()).Projection,
            "An invalid temporary rule partially committed personal settings.");
        Require(!api.Apply(old).IsSuccess,"A stale profile replaced a newer one.");
        var historyRule=new TacticalRule{Name="上一次",When=new TacticalCondition{Fact=TacticalFact.Not,Children=new(){
            new TacticalCondition{Fact=TacticalFact.PreviousSkipped}}}};
        var historyPlan=new TacticalPlan{Name="历史",Rules=new(){historyRule}};
        var badRule=Ok(api.Load());badRule.Plans.Add(historyPlan);
        Require(!api.Apply(badRule).IsSuccess&&!api.SetTemporary(battle,historyPlan).IsSuccess&&
            !api.Apply(Ok(api.Load()),battle,historyPlan).IsSuccess,"Advisor accepted a nested automation-only condition.");
        var allowed=Ok(api.LoadProjection());allowed.Plans.Add(historyPlan);Ok(api.ApplyProjection(allowed));
        var edit=Ok(api.Load());
        edit.Models.Add(new TacticalModel{Endpoint="http://example.invalid",Model="user",Name="bad"});
        Require(!api.Apply(edit).IsSuccess,"Unencrypted non-local endpoint.");
        var first=Ok(api.Inspect(battle,true));
        Require(!first.Preview.Contains("真实队友")&&!first.Preview.Contains("私有姓名")&&first.Preview.Contains("友方"),"Visible team/actor alias boundary.");
        Require(!api.Ask(battle,"分析").IsSuccess,"An unbound model ran.");
        var state=Ok(sim.Bind(access).CaptureBattle(battle,scopes.LocalPlayer));
        ReplyChecks(state);
        AdvisorCombatChecks(state);
        SkillChecks(System.IO.Path.Combine(root,"bar"));
        var branchApi=sim.Bind(access);
        var branches=Ok(branchApi.ExploreBattle(state,3,8));
        Require(branches.Count<=8&&branches.Any(x=>x.Depth>1)&&branches.All(x=>x.Parent?.Result.FirstGap==null)&&
            !branchApi.ExploreBattle(state,4,10).IsSuccess&&!branchApi.ExploreBattle(state,1,97).IsSuccess,"Invalid simulation budget or continuation after a gap.");
        Require(!new SimulationService(scopes).Bind(access).ExploreBattle(state,1,8).IsSuccess,"A foreign snapshot was accepted.");
        service.ObserveSignal(battle,"friend","a","集火");
        var signal=Ok(api.Inspect(battle)).Preview;
        Require(signal.Contains("集火")&&!signal.Contains("真实队友"),"Public signals were missing or disclosed a sender.");
        var frame=new TacticalFrame{State=state,Career="Wuna",Round=1};
        frame.Facts["spark"]=new TacticalKnowledge("spark","星火","基础 5",TacticalEffect.Attack,5);
        frame.Facts["ward"]=new TacticalKnowledge("ward","聚炎护盾","基础 6",TacticalEffect.Shield,6);
        frame.Facts["song"]=new TacticalKnowledge("song","圣庭墓曲","影响队友",TacticalEffect.IgniteAllies|TacticalEffect.SpendEmber,resource:"ember");
        var cards=new List<AutoCandidate>{new("first",AutoActionKind.PlayCard,"spark"),new("second",AutoActionKind.PlayCard,"ward",1),
            new("song",AutoActionKind.UseSkill,"song"),new("end",AutoActionKind.EndTurn,"")};
        Require(service.Active(scopes.LocalPlayer.Id)&&!service.Active("a teammate"),"Wrong projection owner.");
        Require(service.Decide(frame,cards,out var planner,out var chosen)&&chosen?.Target?.InstanceId=="a","Did not prefer the low enemy.");
        Require(planner.Blocked.Any(c=>c.Action.Id=="song"),"A low ally should veto immediate ignition.");
        Require(planner.Forecasts.Any(sequence=>sequence.Contains("聚炎护盾")&&sequence.Contains("星火"))&&state.Power==1&&state.Hand.Count==3,"Missing isolated multi-step forecast.");
        Require(!planner.PrivateTrials.Any(s=>s.Contains("乙")),"Trial disclosed a target name.");
        Require(planner.Choices.Any(m=>m.Target?.InstanceId=="a"&&m.Gap.Length!=0),"Unverified death was simulated as exact.");
        Require(planner.Follow(new[]{new AutoCandidate("b",AutoTargetUse.Offence,false,36,40)},chosen,TacticalSubject.Any)==null,"A departed target got silently replaced.");
        var avoid=new TacticalRule{Name="保护甲",Subject=TacticalSubject.Target,Definition="甲",Weight=TacticalWeight.Forbid};
        frame.CareerName="乌娜";frame.Labels["ember"]="余烬";
        var named=new TacticalRule{Name="保留余烬",Career="乌娜",Subject=TacticalSubject.Skill,Weight=TacticalWeight.Forbid,
            When=new TacticalCondition{Fact=TacticalFact.Buff,Key="余烬",Compare=TacticalCompare.AtLeast,Value=31}};
        Require(TacticalEvaluation.Evaluate(frame,new TacticalMove(frame,cards[2]),new[]{named}).Blocked.Length>0,
            "Career or buff title silently lost a hard rule.");
        frame.SkillTargets["strike"]=new[]{"a","b"};
        var targeted=new TacticalPlanner(frame,new[]{avoid});
        targeted.Plan(cards.Concat(new[]{new AutoCandidate("strike",AutoActionKind.UseSkill,"spark")}),0);
        Require(targeted.Choices.Any(m=>m.Action.Id=="strike"&&m.Target?.InstanceId=="b")&&
            !targeted.Choices.Any(m=>m.Action.Id=="strike"&&m.Target?.InstanceId=="a")&&
            targeted.Blocked.Any(m=>m.Action.Id=="song"),"Single-target and all-combatant skills lost their different ranges.");
        frame.SkillTargets.Clear();
        var test=new TacticalPlanner(frame,new[]{avoid});
        frame.Affected["second"]=new[]{"a","b"};
        test.Plan(cards,0);
        Require(!test.Choices.Any(c=>c.Target?.InstanceId=="a"||c.Action.Id=="second"),"Protected target was ignored in an area or random set.");
        frame.Affected.Clear();
        var extra=CardRule.Read("SetStatus(\"Target\");Damage(\"1\");SetStatus(\"AllTarget\");",SimulationTarget.Selected,false,1,null);
        Require(extra.Affected==Core.Combat.ExtraTargets.Enemies&&
            CardRule.Read("// SetStatus(\"All\")\nDamage(\"1\");",SimulationTarget.Selected,false,1,null,
                "SetStatus(\"AllRandomFriends1\");").Affected==Core.Combat.ExtraTargets.Friends,
            "Card or enchantment selector scope lost.");
        frame.Affected["first"]=new[]{"a","b"};
        var mixed=new TacticalPlanner(frame,new[]{avoid});
        mixed.Plan(cards,0);
        Require(!mixed.Choices.Any(x=>x.Action.Id=="first"),"The secondary area effect bypassed target protection.");
        var safe=new TacticalRule{Name="保护濒危目标",Subject=TacticalSubject.Attack,Weight=TacticalWeight.Forbid,
            When=new TacticalCondition{Fact=TacticalFact.TargetHealth,Compare=TacticalCompare.Less,Value=4}};
        Require(TacticalEvaluation.Evaluate(frame,new TacticalMove(frame,cards[0]),new[]{safe}).Blocked.Length==0,
            "Known area targets were evaluated again as an unknown target.");
        frame.Affected.Clear();
        frame.Labels["unnamed"]="引星";
        var unknownSkill=new TacticalMove(frame,new AutoCandidate("skill/unnamed",AutoActionKind.UseSkill,"unnamed"));
        Require(unknownSkill.ActionTitle=="引星"&&TacticalEvaluation.Evaluate(frame,unknownSkill,new[]{
            new TacticalRule{Name="保留技能",Subject=TacticalSubject.Skill,Definition="引星",Weight=TacticalWeight.Forbid}
        }).Blocked.Length>0,"An unregistered skill was mislabeled or ignored by title rules.");
        var sacrifice=new TacticalRule{Name="保护精灵球",Subject=TacticalSubject.BurnChoice,Definition="精灵球",Weight=TacticalWeight.Forbid};
        var only=new[]{sacrifice};
        frame.Facts["offering"]=new TacticalKnowledge("offering","供奉","选一张手牌焚毁",TacticalEffect.BurnOne|TacticalEffect.Heal);
        var offering=new AutoCandidate("first",AutoActionKind.PlayCard,"offering");
        frame.Unselectable.Add("second");
        Require(TacticalEvaluation.Evaluate(frame,new TacticalMove(frame,offering),only).Blocked.Length>0,"Held cards bypassed the offering restriction.");
        frame.Unselectable.Clear();
        frame.BurnProtected.Add("second");
        Require(TacticalEvaluation.Evaluate(frame,new TacticalMove(frame,offering),only).Blocked.Length>0,"A seat spent power to burn a protected card.");
        frame.BurnProtected.Clear();
        var offer=TacticalEvaluation.Evaluate(frame,new TacticalMove(frame,offering),only);
        Require(offer.PreferredCard=="second"&&planner.Describe(offer).Contains("焚毁")&&offer.AgentReasons.Any(x=>x.Contains("聚炎护盾")),
            "Offering did not describe the positive-cost legal alternative.");
        var cure=new TacticalMove(frame,new AutoCandidate("skill",AutoActionKind.UseSkill,"offering"),state.Units.First(u=>u.InstanceId=="a"));
        Require(TacticalEvaluation.Evaluate(frame,cure,only).Blocked.Length>0,"Enemy was treated as a healing target.");
        var unknown=new TacticalCondition{Fact=TacticalFact.Not,Children=new(){new TacticalCondition{Fact=TacticalFact.SkillCooldown,Key="missing"}}};
        Require(TacticalEvaluation.Test(unknown,frame,cure)==null,"Negation turned an unknown skill into a known fact.");
        var staged=new TacticalPlan{Name="本轮",Rules=new(){new TacticalRule{Name="全部停止",Subject=TacticalSubject.Any,Weight=TacticalWeight.Forbid}}};
        Ok(api.SetTemporary(battle,staged));
        Require(Ok(api.ProjectionTemporary(battle)).Rules.Count==0&&service.Decide(frame,cards,out _,out var kept)&&kept!=null,
            "Advisor-only temporary restriction reached a projection.");
        Ok(api.SetTemporary(battle,new TacticalPlan{Name="恢复"}));
        Ok(api.ApplyProjection(Ok(api.LoadProjection()),battle,staged));staged.Rules.Clear();
        Require(Ok(api.Temporary(battle)).Rules.Count==0,"Projection temporary rules leaked into the advisor.");
        Require(service.Decide(frame,cards,out _,out var none)&&none==null,"An all-blocked action ran anyway.");
        Ok(api.Export(v.Plans[0]));Require(Ok(api.Import()).Rules.Count==v.Plans[0].Rules.Count,"Plan sharing failed.");
        scopes.Close(battle);
        Require(!api.Inspect(battle).IsSuccess,"A closed battle could be queried.");
        var another=scopes.Open(ScopeKind.Battle,scopes.Root,OwnerRef.System,"trial");
        Require(Ok(api.ProjectionTemporary(another)).Rules.Count==0&&Ok(api.Temporary(another)).Rules.Count==0,"Temporary rules escaped their battle.");
        Require(TacticalService.ParseSteps("[0,1]",2).Length==2&&TacticalService.ParseSteps("[1,1]",2).Length==0&&
            TacticalService.ParseSteps("[9]",2).Length==0&&TacticalService.ParseSteps("[\"1\"]",2).Length==0,"Invalid model candidate accepted.");
        access.Close();third.Close();sim.Close();
        Require(!api.Load().IsSuccess,"Closed module read a profile.");
    }
}
