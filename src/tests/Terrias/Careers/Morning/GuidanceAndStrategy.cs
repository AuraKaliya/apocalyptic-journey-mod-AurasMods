using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat;
using Aura.Core.Combat.Cards;

namespace Aura.Content.Tests;

internal static partial class MorningFlowChecks
{
    private static void SeatCopyCosts()
    {
        var ledger=new CostLedger("","owner");
        var board=new CardBoard();
        var copy=new CardRecord{Id="copy",Definition=Score};
        var other=new CardRecord{Id="other",Definition=Score};
        board.Cards.Add(copy);board.Cards.Add(other);
        void Apply(CostModifierSpec rule)=>ledger.Change("source",rule.LocalId,rule,null,board);
        Apply(new CostModifierSpec("guide",CostLifetime.Battle,CostTarget.Both,CostSelector.BattleInstance,copy.Id,fixedValue:1));
        Apply(new CostModifierSpec("short",CostLifetime.Turn,CostTarget.Both,CostSelector.BattleInstance,copy.Id,fixedValue:3));
        Apply(new CostModifierSpec("next",CostLifetime.Play,CostTarget.Both,CostSelector.BattleInstance,copy.Id,fixedValue:0,nextAcceptedPlay:true));
        var frozen=ledger.SnapshotFixedCost(copy);
        Require(frozen==1&&ledger.SnapshotFixedCost(other)==null,"same definition, distinct battle prices");
        ledger.Change("source","guide",null,null,board);
        Require(ledger.SnapshotFixedCost(copy)==null&&frozen==1,"the seat price is independent of later source changes");
        var personal=new CostLedger("","seat");
        CostModifierSpec Increase(int amount)=>new("wheel",CostLifetime.Battle,CostTarget.Both,CostSelector.Definition,Score,add:amount);
        Apply(Increase(1));
        foreach(var (provider,spec) in ledger.BattleDefinitionAdds())
            personal.Change(provider,spec.LocalId,spec,null,board);
        var owner=new Aura.Core.Api.Hosting.OwnerRef(Aura.Core.Api.Hosting.OwnerKind.Player,"seat");
        int Price(CostLedger costs,CardRecord card)=>costs.Quote(default,owner,board,card,null,default).Debit;
        Require(Price(personal,other)==1,"definition cost missing from battle copy");
        personal.Change("source","wheel",Increase(2),null,board);
        Require(Price(personal,copy)==2&&Price(personal,other)==2&&ledger.BattleDefinitionAdds().Single().Rule.Add==1,
            "the next definition adjustment must update both seat instances without changing the owner's rule");
    }

    internal static void Automation()
    {
        StrategyChoices();
        SeatAutomation();
    }

    private static void StrategyChoices()
    {
        var baseline=new AutoStrategies().Freeze();
        var candidates=new List<AutoCandidate>{new("end",AutoActionKind.EndTurn,""),new("id2",AutoActionKind.PlayCard,"same",2),
            new("id1",AutoActionKind.PlayCard,"same",1)};
        var first=new AutoDecision("seat",2,10,1,candidates);
        candidates.Clear();
        Require(first.Candidates.Count==3&&baseline.Choose(first)?.Id=="id1","independent card identity and price");
        Require(baseline.Choose(new AutoDecision("seat",2,10,1,candidates))==null,"empty candidate set");
        var targets=new[]{new AutoCandidate("big",AutoActionKind.Target,"",health:10),new AutoCandidate("small",AutoActionKind.Target,"",health:2)};
        Require(baseline.Choose(new AutoDecision("seat",1,10,1,targets))?.Id=="small","default target strategy");
    }

    private static void SeatAutomation()
    {
        var strategy=new AutoStrategies().Freeze();
        var end=new AutoCandidate("end",AutoActionKind.EndTurn,"");
        var skill=new AutoCandidate("skill",AutoActionKind.UseSkill,"skill");
        var first=new AutoCandidate("a",AutoActionKind.PlayCard,"same",0);
        var second=new AutoCandidate("b",AutoActionKind.PlayCard,"same",0);
        var failed=new AutoCandidate("a",AutoActionKind.PlayCard,"same",0,true);
        var expensive=new AutoCandidate("expensive",AutoActionKind.PlayCard,"different",int.MaxValue);
        string? Pick(params AutoCandidate[] options)=>
            strategy.Choose(new AutoDecision("actor",3,10,2,options))?.Id;
        Require(Pick(end,first,skill)==skill.Id&&Pick(end,second,first)==second.Id,"ready skill and stable hand order");
        Require(Pick(end,failed,expensive)==expensive.Id&&Pick(end,failed)==failed.Id,
            "a skipped effect reduces priority but remains available for hand-use triggers");
        Require(Pick(new AutoCandidate("friend",AutoTargetUse.Offence,true,1,50),
            new AutoCandidate("enemy",AutoTargetUse.Offence,false,35,40),
            new AutoCandidate("weak",AutoTargetUse.Offence,false,20,20))=="weak","attack only prefers weak opponents");
        Require(Pick(new AutoCandidate("enemy",AutoTargetUse.Healing,false,1,500),
            new AutoCandidate("small",AutoTargetUse.Healing,true,4,5),
            new AutoCandidate("large",AutoTargetUse.Healing,true,10,100))=="large","heal by missing fraction on own side");
        Require(Pick(new AutoCandidate("weak",AutoTargetUse.Support,false,1,50),
            new AutoCandidate("ally",AutoTargetUse.Support,true,50,50))=="ally","a targetable positive buff belongs on the friendly side");
        Require(Pick(new AutoCandidate("left",AutoTargetUse.Ordered,false,30,30),
            new AutoCandidate("right",AutoTargetUse.Ordered,false,1,30))=="left","unknown choices preserve producer order");
        var finish=new AutoCandidate("done",AutoActionKind.FinishSelection,"");
        var select=new AutoCandidate("pick",AutoActionKind.CardChoice,"card",2);
        Require(Pick(select,finish)=="done"&&Pick(select)=="pick","finish after the minimum, satisfy mandatory input");

        var results=new AutoEffectResult();
        results.FinishStep("NoCompletedPhrase");
        Require(results.Outcome==AutoOutcome.EffectSkipped&&results.Reason=="NoCompletedPhrase","skip must be explicitly reported");
        results.FinishStep(null);
        Require(results.Outcome==AutoOutcome.PartialEffect,"one skipped step must not hide a successful step");
        var turn=new AutoTurnMemory();
        Require(turn.Observe("start"),"first decision");
        turn.Reject(first,"lost","TargetChanged");
        Require(turn.Observe("start")&&!turn.Allows("a","lost")&&turn.Allows("a","other")&&turn.Allows("b","lost"),
            "one target changing cannot end the turn or disable another instance");
        turn.Reject(first,"","CardChanged");
        Require(!turn.Allows("a","other")&&turn.Allows("b")&&turn.Previous?.Outcome==AutoOutcome.Rejected,
            "failure is scoped to one physical card");
        Require(turn.Observe("power")&&turn.Allows("a","lost"),"re-query after resource change");
        turn.Complete(first,"",AutoOutcome.EffectSkipped,"power");
        var frozen=new AutoDecision("actor",2,10,2,new[]{second},turn.Previous);
        Require(turn.Observe("power")&&!turn.Allows("a")&&turn.Allows("b")&&turn.Skipped("same","power")&&
            !turn.Skipped("same","new"),"no immediate replay of a paid empty action");
        turn.Complete(second,"other",AutoOutcome.PartialEffect,"power");
        Require(!turn.Observe("power")&&turn.Observe("damaged")&&!turn.Skipped("same","power")&&
            frozen.Previous?.Outcome==AutoOutcome.EffectSkipped,"loop ends only at a repeated position, observations are immutable");
        turn.Reset();
        Require(turn.Observe("power")&&turn.Previous==null&&turn.Allows("a"),"another turn forgets previous feedback");
    }

    private static void OrderedGuidance(Action<ICareerTurn> respond)
    {
        var t=new Turn(respond){HoldGrant=true};
        t.Seed(Pouch,1,9);
        t.Guide(Score,"Burnout","original");
        t.Send(CareerMoment.CardUseAccepted);
        t.Send(CareerMoment.CardUseAccepted);
        Require(!t.Pending&&t.Grants.Count==1&&t.Grants[0]==Score&&t.Fixed==1&&t.CopyMarks.SequenceEqual(new[]{"Burnout","original","Nihility"}),
            "a chosen score is a copy, simultaneous white stones must wait for direct settlement");
        t.Piles.RemoveAt(0);
        t.ResumeGrant!(CareerCardGrantState.ReturnedToPile);
        Require(t.Pending&&t.Grants.Count==1,"a routed copy must proceed to a fresh selection");
        t.FinishChoice("copy-b");
        Require(t.Grants.Count==2&&t.Grants[1]==NewGuide&&t.CurrentGuidance?.SourceInstance=="copy-b",
            "the second call must use the newly selected physical snapshot");
        t.ResumeGrant!(CareerCardGrantState.Entered);
        t.FinishChoice("copy-b");
        var failed=new Turn(respond){HoldGrant=true};
        failed.Seed(Pouch,9,9);failed.Guide(OldGuide);
        failed.Send(CareerMoment.Skill,Prayer);
        failed.ResumeGrant!(CareerCardGrantState.Failed);
        Require(failed.SkillResult==CareerEffectState.Failed&&!failed.Pending&&failed.Cooldown(Prayer)==0&&failed.BuffCap(Pouch)==9&&failed.CurrentGuidance?.Definition==OldGuide,
            "a definitive failure without benefit must retain guidance and refund the skill");
    }

    private partial class Turn
    {
        private static T Sample<T>(params object[] args)=>(T)Activator.CreateInstance(typeof(T),
            System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,null,args,null)!;
        private readonly Queue<Action> calls=new();
        internal bool HoldGrant;
        internal Action<CareerCardGrantState>? ResumeGrant;
        internal readonly List<string> CopyMarks=new();
        internal int? Fixed;
        private string nextCopy="";
        public CareerCardSnapshot? CurrentGuidance{get;private set;}
        internal void Guide(string definition,params string[] tags)
        {
            StoreGuidance(definition.Length>0?Sample<CareerCardSnapshot>(definition,"old-id",tags):null);
            SetBattleValue("GuidanceDecided",1);WriteText("指引牌",definition);
        }
        public bool TryCaptureCard(string instance,out CareerCardSnapshot? snapshot)
        {
            var found=Piles.SingleOrDefault(c=>c.InstanceId==instance);
            snapshot=found==null?null:Sample<CareerCardSnapshot>(found.NativeId,instance,found.Tags);
            return snapshot!=null;
        }
        public void StoreGuidance(CareerCardSnapshot? snapshot)=>CurrentGuidance=snapshot;
        public bool TryCreateCopy(CareerCardSnapshot snapshot,out string instance)
        {
            CopyMarks.Clear();CopyMarks.AddRange(snapshot.Tags);Fixed=null;
            instance=nextCopy="grant-"+Grants.Count;
            return true;
        }
        public void SetCopyCost(string instance,int cost)=>Fixed=cost;
        public IReadOnlyList<string> CopyTags(string instance)=>CopyMarks.AsReadOnly();
        public void AddCopyTag(string instance,string tag)=>CopyMarks.Add(tag);
        public void GrantCopy(string instance,Action<ICareerBoardTurn,CareerCardGrant> settled)
        {
            Require(nextCopy==instance&&Fixed==1&&CopyMarks.Contains("Burnout")&&CopyMarks.Contains("Nihility")&&
                CopyMarks.Distinct().Count()==CopyMarks.Count,"copy must have a fixed price and unique tags");
            Issue(CurrentGuidance!.Definition,instance,settled);
        }
        public void GrantDefinition(string definition,Action<ICareerBoardTurn,CareerCardGrant> settled)=>Issue(definition,"plain",settled);
        private void Issue(string definition,string instance,Action<ICareerBoardTurn,CareerCardGrant> settled)
        {
            Grants.Add(definition);history.Add("give/"+definition);
            ResumeGrant=outcome=>settled(this,Sample<CareerCardGrant>(definition,instance,outcome,
                outcome==CareerCardGrantState.Entered?CardZone.Hand:CardZone.DrawPile,""));
            if(!HoldGrant)ResumeGrant(CareerCardGrantState.Entered);
        }
        public void DropCopy(string instance)=>nextCopy="";
        internal int SkillEffects;
        internal CareerEffectState? SkillResult;
        public bool EnqueueSkillEffect(string effect,string context,Action<ICareerBoardTurn,Action<CareerEffectState>> start)
        {
            Require(context=="prayer"&&Definition==Prayer&&Moment==CareerMoment.Skill,"unrelated skill completion");
            SkillEffects++;
            return EnqueueEffect(effect,context,(turn,done)=>start(turn,state=>{SkillResult=state;done(state);}));
        }
        public bool EnqueueEffect(string effect,string context,Action<ICareerBoardTurn,Action<CareerEffectState>> start)
        {
            calls.Enqueue(()=>start(this,_=>{calls.Dequeue();if(calls.Count!=0)calls.Peek()();}));
            if(calls.Count==1)calls.Peek()();
            return true;
        }
    }
}
