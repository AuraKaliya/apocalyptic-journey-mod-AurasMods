using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Registration;
using Aura.Core.Combat.Cards;

namespace Aura.Combat.Tests;

public static partial class CombatCardContractChecks
{
    private static void PhysicalTagChecks()
    {
        var sameRow=new string('a',2);
        var rows=new Dictionary<string,string>{{"first",sameRow},{"second",new string('a',2)}};
        Assert(PhysicalTagView.UniqueReference(rows,sameRow)=="first"&&PhysicalTagView.UniqueReference(rows,new string('a',2))==null,
            "a pile preview must match its physical object, never an equal definition");
        rows.Add("duplicate",sameRow);
        Assert(PhysicalTagView.UniqueReference(rows,sameRow)==null,"shared row cannot authorize an individual tag override");
        var vars=new Dictionary<string,string>{{"Tag","Burnout,Froze"},{"SpecialTag","Retain"},{"InstanceID","original"}};
        var native=new HashSet<string>{"Burnout","Froze","Retain"};
        var source=new PhysicalTagSources();
        var additions=new[]{"Burnout","白曜"};
        var once=new[]{"白曜"};
        Assert(source.Add("prayer",additions,once)&&!source.Add("prayer",additions,once),"party award replay");
        var combined=source.Merge(native);
        var display=PhysicalTagView.ForDisplay(vars,combined);
        Assert(display["Tag"].Split(',').Length==4&&combined.SetEquals(display["Tag"].Split(','))&&
            combined.SetEquals(new[]{"Burnout","Froze","Retain","白曜"})&&!display.ContainsKey("SpecialTag"),"all tags visible once");
        Assert(vars["SpecialTag"]=="Retain"&&vars["Tag"]=="Burnout,Froze"&&display["InstanceID"]=="original"&&
            !native.Contains("白曜"),"painting a hand mutated the owner's source");
        var suppressed=new PhysicalTagView().Merge(combined,Array.Empty<string>(),new[]{"Froze","白曜"});
        Assert(PhysicalTagView.ForDisplay(vars,suppressed)["Tag"].Split(',').ToHashSet().SetEquals(new[]{"Burnout","Retain"}),
            "display restored suppressed native or temporary tags");
        Assert(source.CaptureUse(suppressed)==null,"suppression consumed a hidden award");
        Assert(PhysicalTagView.MatchesNative(new(),new(){""}),"empty tag should not force a hand repaint");
        var reserved=source.CaptureUse(combined)!;
        Assert(source.SingleUse().SequenceEqual(once),"copy must know which tags expire");
        var copy=new PhysicalTagSources();
        copy.Add("copy",source.SingleUse(),source.SingleUse());
        var baseCopy=combined.Except(source.SingleUse()).ToHashSet();
        source.Add("later",additions,once);
        reserved();
        Assert(source.Merge(native).Contains("白曜"),"a later award was consumed by an earlier play");
        source.CaptureUse(source.Merge(native))!();
        Assert(source.Merge(native).SetEquals(native)&&copy.Merge(baseCopy).Contains("白曜"),"copy or native source shared consumption");
        copy.CaptureUse(copy.Merge(baseCopy))!();
        Assert(!copy.Merge(baseCopy).Contains("白曜"),"copy retained a spent temporary tag");
        native.Add("白曜");
        var third=new PhysicalTagSources();
        third.Add("again",additions,once);
        third.Merge(native);
        Assert(third.SingleUse().Length==0,"a permanent native tag became temporary");
        third.CaptureUse(third.Merge(native))!();
        Assert(third.Merge(native).Contains("白曜"),"permanent tag removed");
    }

    private static void WindowPaths(string root)
    {
        var f=new Fixture(Path.Combine(root,"windows"));
        f.Game.Add("first",CardZone.Hand);
        f.Game.Add("delay",CardZone.Hand,1,"sample","Instant");
        var rules=f.Reg.BindRules(f.A);
        var other=f.Reg.BindRules(f.B);
        HookDeclaration Hook(string name)=>new(name,f.Battle,name,"1");
        Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
        var events=new List<string>();
        var instances=(ICardInstanceApi)f.Api;
        var card=new BattleCardRef(f.Battle,f.Player,"first");
        Assert(Take(instances.GetIdentity(card)).AdventureOrigin==null,"unproven origin");
        var tag=new CardContribution("tag","item",CardContributionKind.AddTag,"Star",CardContributionLifetime.Turn);
        f.Write(s=>instances.SetContribution(s,card,tag));
        var original=Take(instances.ListContributions(card)).Single();
        f.Write(s=>instances.SetContribution(s,card,tag));
        Assert(Take(instances.ListContributions(card)).Single().Revision.Value==original.Revision.Value,"duplicate contribution");
        f.World.ExpireTurn();
        Assert(Take(instances.ListContributions(card)).Count==0,"turn contribution leaked");

        Take(rules.Register(new BusinessRule<CardPlayReceipt>(Hook("paid"),CombatCardPoints.PaymentConfirmed,
            e=>{events.Add("paid");return Ok();})));
        Take(rules.Register(new BusinessRule<CardPlayReceipt>(Hook("played"),CombatCardPoints.Played,
            e=>{events.Add("played");return Ok();})));
        var settled=Take(rules.Register(new BusinessRule<CardPlayReceipt>(Hook("settled"),CombatCardPoints.PlaySettled,
            e=>{events.Add("settled");return Ok();})));
        f.Game.HoldDelay=true;
        var op=f.Write(s=>f.Api.PlayCard(s,new CardPlayRequest(f.Q("delay"))));
        Assert(events.SequenceEqual(new[]{"paid","played"}) &&
            Take(f.Api.GetPlay(f.Battle,f.Player,op)).Settlement==CardSettlement.Pending,"premature settlement");
        Take(rules.Unregister(settled,settled.Revision));
        var play=f.Game.Pending!;
        var prior=f.World.StartEffect(play);f.World.Resolved(play);f.World.EndEffect(prior);
        play.PendingEffects--;f.World.Settle(play);f.World.Settle(play);
        Assert(events.SequenceEqual(new[]{"paid","played","settled"}) &&
            Take(f.Api.GetPlay(f.Battle,f.Player,op)).Settlement==CardSettlement.Settled,"frozen delayed window");
        events.Clear();

        var point=CombatCardPoints.EnteredHand;
        var old=f.World.RegisteredHand("first","sample")!;
        Action<CardSelectionResult>? answer=null;
        Action? close=null;
        var compiler=new CardRuleCompiler(rules,f.Api,f.A,(owner,scope,request,eligible,complete,live,release)=>
        {answer=complete;close=release;return Ok();});
        Take(compiler.RegisterChoice(new BusinessRule<CombatCardFact>(Hook("pick"),point,
            e=>{events.Add(e.DecisionValue!);return Ok();},new RulePolicy(waitBefore:RuleMilestone.Choice)),
            new CardSelectionRequest("pick",1,1),(e,c)=>true));
        Take(other.Register(new BusinessRule<CombatCardFact>(Hook("gone"),point,
            e=>{events.Add("closed");return Ok();},new RulePolicy(1,"pool",RuleConsumption.OnMatch),
            after:new[]{new StepRef(f.A.Provider,"pick")})));
        Take(rules.Register(new BusinessRule<CombatCardFact>(Hook("bad"),point,e=>Ok(),
            new RulePolicy(1,consume:RuleConsumption.OnConfirmation,confirmAt:RuleMilestone.Settled))));
        var next=f.World.RegisteredHand("first","sample")!;
        f.World.Entered("first","sample",old);
        Assert(answer==null,"registration changed an earlier arrival");
        f.World.Entered("first","sample",next);f.World.Entered("first","sample",next);
        var history=Take(rules.Read(f.Battle));
        var pending=history.Single(s=>s.WaitingFor==RuleMilestone.Choice);
        Assert(history.Any(s=>s.Progress==RuleProgress.Rejected && s.Reserved==0),"unsupported confirmation was left pending");
        Assert(!rules.Resume(f.Battle,pending.Ticket!,RuleMilestone.Choice,RuleDecision.Continue,"fake").IsSuccess,"choice forgery");
        f.B.Close();
        var hand=f.Zones().Hand.ToArray();
        answer!(new CardSelectionResult(false,hand,hand,hand));close!();
        Assert(events.SequenceEqual(new[]{"first"}) && !f.Reg.Schedule.PoolConflict(f.B.Provider,"pool",2,f.Battle,f.Scopes.Contains),
            "closed dependent ran or reserved quota");
        f.World.Entered("first","sample");close!();
        Assert(!Take(rules.Read(f.Battle)).Any(s=>s.WaitingFor.HasValue),"expired choice remained pending");
    }

    private static void RulePaths(string root)
    {
        var f=new Fixture(Path.Combine(root,"rules"));
        var rules=f.Reg.BindRules(f.A);
        var other=f.Reg.BindRules(f.B);
        HookDeclaration Hook(string id)=>new(id,f.Battle,id,"1");
        Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
        var compiler=new CardRuleCompiler(rules,f.Api);
        const string json="{\"Version\":1,\"Template\":\"Cards.EntryCost\",\"Id\":\"star\",\"Tag\":\"Star\",\"Add\":-1,\"Limit\":3}";
        var first=Take(compiler.Register(f.Battle,json));
        Assert(Take(compiler.Register(f.Battle,json)).Revision.Value==first.Revision.Value,"equivalent rule registration");
        Assert(!compiler.Register(f.Battle,json.Replace(":-1",":-2")).IsSuccess && !compiler.Register(f.Battle,json.Replace("Tag","Unknown")).IsSuccess,"rule signature or schema ignored");
        f.Game.Board.Capacity=12;
        for(int i=0;i<4;i++)
        {
            var card=f.Game.Add("star"+i,CardZone.Hand,4,"star","Star");
            var arrival=f.World.RegisteredHand(card.Id,card.Definition)!;
            card.Tags=Array.Empty<string>();
            f.World.Entered(card.Id,card.Definition,arrival);
            Assert(f.Q(card.Id).Debit==(i<3?3:4),"entry tag snapshot, quota or cost "+i);
        }
        f.Game.Board.Turn="2";
        Assert(f.Q("star0").Debit==4,"turn expiry");
        var history=Take(rules.Read(f.Battle));
        Assert(history.Count(s=>s.Progress==RuleProgress.Committed)==3 && history.Last().Progress==RuleProgress.Skipped,"quota accounting");
        var order=new List<string>();
        var point=CombatCardPoints.EnteredHand;
        Take(rules.Register(new BusinessRule<CombatCardFact>(Hook("pick"),point,s=>
            {order.Add(s.DecisionValue!);return Ok();},new RulePolicy(limit:1,waitBefore:RuleMilestone.Choice))));
        Take(rules.Register(new BusinessRule<CombatCardFact>(Hook("then"),point,s=>
            {order.Add("dependent");return Ok();},after:new[]{new StepRef(f.A.Provider,"pick")})));
        Take(rules.Register(new BusinessRule<CombatCardFact>(Hook("side"),point,s=>
            {order.Add("independent");return Ok();})));
        var notifications=new List<RuleProgress>();
        using var watch=Take(rules.Observe(f.Battle,s=>
        {
            notifications.Add(s.Progress);
            if(s.Ticket!=null)Assert(!rules.Resume(f.Battle,s.Ticket,RuleMilestone.Choice,RuleDecision.Continue).IsSuccess,"observer wrote");
        }));
        f.World.Entered("star0","star");
        var pending=Take(rules.Read(f.Battle)).Single(s=>s.WaitingFor==RuleMilestone.Choice);
        Assert(pending.Reserved==1 && order.SequenceEqual(new[]{"independent"}),"waiting must block only dependent steps");
        Assert(!other.Resume(f.Battle,pending.Ticket!,RuleMilestone.Choice,RuleDecision.Continue).IsSuccess,"foreign choice");
        Assert(!rules.Resume(f.Battle,pending.Ticket!,RuleMilestone.Moment,RuleDecision.Continue).IsSuccess,"wrong moment");
        Take(rules.Resume(f.Battle,pending.Ticket!,RuleMilestone.Choice,RuleDecision.Continue,"chosen"));
        Assert(notifications.Contains(RuleProgress.Waiting) && notifications.Contains(RuleProgress.Committed),"missing rule signals");
        Assert(order.SequenceEqual(new[]{"independent","chosen","dependent"}) &&
            !rules.Resume(f.Battle,pending.Ticket!,RuleMilestone.Choice,RuleDecision.Continue).IsSuccess,"one-shot resume");
        Take(rules.Register(new BusinessRule<CombatCardFact>(Hook("pool1"),point,_=>Ok(),new RulePolicy(2,"shared"))));
        Assert(!rules.Register(new BusinessRule<CombatCardFact>(Hook("pool2"),point,_=>Ok(),new RulePolicy(1,"shared"))).IsSuccess,"ambiguous shared limit");

        var g=new Fixture(Path.Combine(root,"rule-queue"));
        var api=g.Reg.BindRules(g.A);
        g.Game.Board.Capacity=6;
        g.Game.Add("a",CardZone.DrawPile);g.Game.Add("b",CardZone.DrawPile);
        int times=0;
        Take(api.Register(new BusinessRule<CombatCardFact>(new HookDeclaration("once",g.Battle,"once","1"),point,
            e=>{times++;return Ok();},new RulePolicy(reentry:RuleReentry.OncePerRoot))));
        g.Enter(new HandEntryRequest(HandEntryKind.Draw,count:2),new OverflowPolicy());
        g.Game.Build("a");g.Game.Build("b");
        Assert(times==1,"two arrivals lost their common cause");
        var third=g.Game.Add("c",CardZone.DrawPile);
        Take(api.Register(new BusinessRule<CombatCardFact>(new HookDeclaration("draw",g.Battle,"draw","1"),point,e=>
        {
            var step=g.Api.RequestHandEntry(e.Staging,g.Player,g.Zones().Revision,new HandEntryRequest(HandEntryKind.Draw),new OverflowPolicy());
            return step.IsSuccess?Ok():Result<Unit>.Failure(step.Error);
        },new RulePolicy(1,consume:RuleConsumption.OnConfirmation,confirmAt:RuleMilestone.Applied))));
        g.World.Entered("a","sample");
        var hold=Take(api.Read(g.Battle)).Single(s=>s.WaitingFor==RuleMilestone.Applied);
        Assert(!api.Resume(g.Battle,hold.Ticket!,RuleMilestone.Applied,RuleDecision.Continue).IsSuccess,"module fabricated native result");
        g.Game.Build(third.Id);
        var applied=Take(api.Read(g.Battle,hold.Cause.Parent)).Single(s=>s.Rule==hold.Rule);
        Assert(applied.Progress==RuleProgress.Committed && applied.Consumed==1 && applied.Reserved==0,"native arrival must release its waiter");
        Assert(Take(api.Read(g.Battle)).Any(s=>s.Rule==hold.Rule && s.Progress==RuleProgress.Skipped && s.Reason.Contains("重入")),"native continuation lost causal guard");
        WindowPaths(root);
        Console.WriteLine("Rule snapshots, declaration equivalence, quotas, dependency waits, native confirmation and causal reentry passed.");
    }
}
