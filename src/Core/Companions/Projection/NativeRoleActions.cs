using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;
using Aura.Core.Api.Hosting;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class NativeCompanions
{
    private void AttachRoleActions()
    {
        AttachRoleSchedule();
        AttachSeatDelivery();
        Hook(typeof(BuffItem),nameof(BuffItem.ClearBuff),post:nameof(SeatMarkerCleared));
        Hook(typeof(StatusManager),"IsLocalPlayerControlledStatus",post:nameof(SeatWriter));
        Hook(typeof(FightManager),nameof(FightManager.EndPlayerturn),pre:nameof(WaitForSeats));
        Hook(typeof(BuffBarUI),"get_isDisplay",post:nameof(SeatBar));
        Hook(typeof(FightManager),nameof(FightManager.CmdAnnounceDone),pre:nameof(ConfirmRoleInputs));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.DrawCount),pre:nameof(VirtualDraw));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.ChangePower),pre:nameof(VirtualPower));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.SetPower),pre:nameof(VirtualSetPower));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.TagCheck),pre:nameof(VirtualTagCheck));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.ComboSc),pre:nameof(VirtualCombo));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.ComboCheck),pre:nameof(VirtualComboCheck));
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.SetStatusById),pre:nameof(VirtualById));
    }
    private static bool VirtualDraw(ScriptExecutor __instance,string __0)=>!CompanionProjectionService.RolePower(__instance,__0,"draw");
    private static bool VirtualPower(ScriptExecutor __instance,string __0)=>!CompanionProjectionService.RolePower(__instance,__0,"change");
    private static bool VirtualSetPower(ScriptExecutor __instance,string __0)=>!CompanionProjectionService.RolePower(__instance,__0,"set");
    private static bool VirtualTagCheck(ScriptExecutor __instance,IDataConfig __0,string __1,ref bool __result)=>
        !CompanionProjectionService.RoleTagCheck(__instance,__0,__1,out __result);
    private static bool VirtualCombo(ScriptExecutor __instance)=>!CompanionProjectionService.RoleComboCheck(__instance,false,out _);
    private static bool VirtualComboCheck(ScriptExecutor __instance,ref bool __result)=>!CompanionProjectionService.RoleComboCheck(__instance,true,out __result);
    private static bool VirtualById(ScriptExecutor __instance,string __0)=>!CompanionProjectionService.RoleById(__instance,__0);
    private sealed class EndOfTurn
    {
        internal FightManager Fight=null!;internal FightPlayer Player=null!;internal object Epoch=null!;
        internal string Owner="";internal bool Dead;
    }
    private EndOfTurn? delayedEnd;
    private static bool ConfirmRoleInputs(FightManager __instance,string __0,bool __1)
    {
        if(active==null||__1||!active.world.AwaitRolePayments(__instance,__0))return true;
        if(active.delayedEnd!=null&&ReferenceEquals(active.delayedEnd.Fight,__instance)&&ReferenceEquals(active.delayedEnd.Epoch,__instance.TempVarsMap))return false;
        var delay=new EndOfTurn{Fight=__instance,Player=FightPlayer.Instance,Epoch=__instance.TempVarsMap,Owner=__0,Dead=__1};
        active.delayedEnd=delay;__instance.StartCoroutine(active.ResumeRoleEnd(delay));return false;
    }
    private IEnumerator ResumeRoleEnd(EndOfTurn delay)
    {
        bool Same()=>ReferenceEquals(delayedEnd,delay)&&ReferenceEquals(FightManager.Instance,delay.Fight)&&ReferenceEquals(delay.Fight.TempVarsMap,delay.Epoch)&&
            ReferenceEquals(delay.Player,FightPlayer.Instance)&&delay.Player.Status?.InstanceId==delay.Owner&&delay.Fight.fightType==FightType.Player&&!FightUI.IsReset;
        while(Same()&&world.AwaitRolePayments(delay.Fight,delay.Owner))yield return null;
        if(Same()){delayedEnd=null;delay.Fight.CmdAnnounceDone(delay.Owner,delay.Dead);}
        else if(ReferenceEquals(delayedEnd,delay))delayedEnd=null;
    }
}

internal sealed partial class CompanionProjectionService
{
    private readonly Dictionary<Partner,object> observedRoleTurns=new();
    internal IEnumerable<Partner> FreshRoleBodies()=>actors.Values.Where(a=>a.Data.RoleCareer.Length!=0&&!a.Data.Retired&&a.Model is Partner).
        Select(a=>(Partner)a.Model!).Where(p=>!observedRoleTurns.ContainsKey(p)).OrderBy(p=>p.InstanceId,StringComparer.Ordinal);
    internal bool LiveNativeRole(Partner p)=>Battle is ScopeRef b&&actors.TryGetValue((b,p.InstanceId),out var a)&&ReferenceEquals(a.Model,p)&&
        a.Data.RoleCareer.Length!=0&&!a.Data.Retired&&p.Status!=null&&p.Status.CurHp>0&&p.Status.state!=IStatusManager.State.Dead&&
        FightManager.Instance?.patternManager.PatternList.Contains(p)==true&&ReferenceEquals(RoleBody(p.InstanceId),p.Status);
    internal void PlayNativeRole(Partner p,object batch,Func<bool> scheduled)
    {
        if(!LiveNativeRole(p)||p.Status.state==IStatusManager.State.NoAction||Battle is not ScopeRef battle||
            observedRoleTurns.TryGetValue(p,out var old)&&ReferenceEquals(old,batch))return;
        observedRoleTurns[p]=batch;
        var actor=actors[(battle,p.InstanceId)];
        if(actor.Data.FormSlots>0&&(actor.Data.Traits&Aura.Core.Api.Companions.BorrowedTraits.Actions)!=0||
            !scopes.IsAuthority||!FightManager.Instance.isServer||!roleDecks.TryGetValue((battle,actor.Data.Token),out var deck)||
            !ReferenceEquals(p,deck.Body)||deck.Playing||FightManager.Instance.IsFake)return;
        bool Live()=>scheduled()&&LiveNativeRole(p)&&ReferenceEquals(actors[(battle,p.InstanceId)],actor)&&p.Status.state!=IStatusManager.State.NoAction&&!FightUI.IsReset;
        RunRole(p,actor,deck,battle,Live,BatchOf(FightManager.Instance));
    }
    private void RunRole(FightObject p,Actor actor,RoleDeck deck,ScopeRef battle,Func<bool> Live,int batch,
        int? requestedDraw=null,Action<Func<RoleProgramFrame>>? statusCallback=null)
    {
        if(actor.Data.RoleWriter!=authority!.LocalPlayer.Id||!NativeCompanions.IsRoleWriter(p.Status))
        {Diag.For(log, "companion.role-turn-unverified")?.Write(("unit", p.InstanceId), ("reason", "holder-runs-on-another-endpoint"));return;}
        bool opening=statusCallback==null&&requestedDraw==null&&deck.Batch!=batch;
        if(opening)
        {
            deck.Round++;deck.Batch=batch;deck.Budget=128;deck.Decisions.Reset();
            if(p is OtherPlayer player)player.isEnd=false;
        }
        deck.Playing=true;
        var random=new System.Random(unchecked((int)Convert.ToUInt32(Hash(deck.Token,Invariant(deck.Round),Invariant(++deck.Attempts)).Substring(0,8),16)));
        int budget=deck.Budget;
        int effects=4096;
        var memory=deck.Decisions;
        var strategy=Strategies.Freeze();
        AutoCandidate? Decide(IEnumerable<AutoCandidate> options)
        {
            var request=new AutoDecision(p.InstanceId,deck.Energy,p.Status.CurHp,deck.Round,options,memory.Previous);
            var result=strategy.Choose(request);
            if(result==null&&request.Candidates.Count>0&&strategy.Owner!=null)
            {
                Strategies.Failed(strategy);
                Diag.For(log,"companion.strategy-invalid")?.Write(("unit",p.InstanceId),("round",deck.Round));
            }
            return result;
        }
        var ledger=deck.Prices;
        ledger.CareerPrices=(card,quote)=>CareerScriptBridge.Current?.Prices(card,quote,p.Status)??Array.Empty<CardCostContribution>();
        CardCostQuote Quote(RoleDeckCard candidate)
        {
            int amount=RolePrice(candidate,p.Status);
            var row=new CardRecord{Id=candidate.VirtualId,Definition=candidate.Id,Baseline=0,Extra=amount,
                Tags=candidate.Tags.ToArray(),Zone=CardZone.Hand};
            var fixedPrice=candidate.FixedCost.HasValue?new[]{new CardCostContribution("Core",
                new CostModifierSpec("SeatPhysical",CostLifetime.Battle,CostTarget.Both,CostSelector.BattleInstance,
                    candidate.VirtualId,fixedValue:candidate.FixedCost,priority:200),0)}:null;
            return ledger.Quote(battle,new OwnerRef(OwnerKind.Player,p.InstanceId),new CardBoard{Energy=deck.Energy},row,null,default,fixedPrice);
        }
        RoleProgramFrame Frame()
        {
            var units=FightManager.Instance!.statuses.Values.Where(Alive).OrderBy(s=>s.InstanceId,StringComparer.Ordinal).ToArray();
            return new RoleProgramFrame{Actor=p.Status,Deck=deck,Live=Live,Decide=Decide,Random=random,Draw=Draw,Entered=Entered,Obtained=Obtained,Battle=battle,Move=MoveHand,ForceDiscard=ForceDiscard,
                Quote=id=>Quote(deck.Hand.Single(c=>c.VirtualId==id)),
                Allies=units.Where(x=>EffectiveSide(x)==actor.Data.Side).Cast<IStatusManager>().ToArray(),
                Opponents=units.Where(x=>EffectiveSide(x)==Opposite(actor.Data.Side)).Cast<IStatusManager>().ToArray()};
        }
        bool Prepare(RoleDeckCard card,RoleProgramFrame frame,bool refresh=false,string pending="init")
        {
            try{return SameSource(card)&&PrepareNativeCard(card,frame,refresh);}
            catch(Exception error) when(error.GetBaseException() is RoleOwnerPending unavailable){Hold(card,unavailable,pending);return false;}
            catch(Exception ex){card.Unavailable=true;Diag.For(log, "companion.role-card-excluded")?.Write(("unit", p.InstanceId), ("card", card.Id), ("reason", ex.GetBaseException()));return false;}
        }
        void Hold(RoleDeckCard card,RoleOwnerPending reason,string phase)
        {
            card.HeldPhase=phase;card.OwnerWaits++;card.Held=true;
            if(reason.Entered)
            {
                card.Unavailable=true;deck.Hand.Remove(card);
                if(!deck.Unresolved.Contains(card))deck.Unresolved.Add(card);
                Diag.For(log, "companion.role-card-unverified")?.Write(
                    ("unit", p.InstanceId), ("card", card.Id), ("original", card.VirtualId),
                    ("phase", phase), ("entered", reason.Entered), ("reason", reason.Message));return;
            }
            card.ReconsiderAfter=deck.Round+1;
            Diag.For(log, "companion.role-card-pending")?.Write(
                ("unit", p.InstanceId), ("card", card.Id), ("original", card.VirtualId),
                ("phase", phase), ("reason", reason.Message));
        }
        void Obtained(RoleDeckCard card)
        {
            if(!Live())return;
            var frame=Frame();frame.Action=Hash(deck.Token,card.VirtualId,"obtained",Invariant(deck.Revision));
            SeatMoment(frame,CareerMoment.CardObtained,card.Id);
        }
        void Entered(RoleDeckCard card)
        {
            if(!Live())return;
            Obtained(card);
            var frame=Frame();frame.Action=Hash(deck.Token,card.VirtualId,"entry",Invariant(deck.Revision));
            SeatMoment(frame,CareerMoment.HandEntered,card.Id);
        }
        void Draw(int count)
        {
            while(count-->0&&deck.Hand.Count<deck.State.HandLimit&&Live())
            {
                if(--effects<0)throw new InvalidOperationException("连续抽牌超过本次结算上限。");
                if(deck.Draw.Count==0){if(deck.Discard.Count==0)break;deck.Draw.AddRange(deck.Discard);deck.Discard.Clear();ShuffleRole(deck);}
                int last=deck.Draw.Count-1;var card=deck.Draw[last];deck.Draw.RemoveAt(last);deck.Hand.Add(card);deck.Revision++;
                Entered(card);var frame=Frame();
                if(!Prepare(card,frame,pending:"draw")){if(!card.Held)card.Unavailable=true;continue;}
                if((card.NativeProgram||card.Draw.Count>0)&&!Lifecycle(card,card.Draw,"draw")&&!card.Held)card.Unavailable=true;
            }
        }
        void ForceDiscard()
        {
            foreach(var card in deck.Hand.ToArray())
            {
                if(!Live()||!deck.Hand.Remove(card))continue;
                deck.Revision++;
                deck.Discard.Add(card);
                if(!card.Held&&!card.Unavailable&&SameSource(card))Lifecycle(card,card.Drop,"drop");
            }
        }
        bool MoveHand(string id,bool burn)
        {
            var other=deck.Hand.FirstOrDefault(c=>c.VirtualId==id);
            if(other==null&&burn&&Live())
            {
                foreach(var pile in new[]{deck.Draw,deck.Discard})
                {
                    int at=pile.FindIndex(x=>x.VirtualId==id);
                    if(at<0)continue;
                    pile.RemoveAt(at);deck.Revision++;return true;
                }
            }
            if(other==null||other.Held||other.Unavailable||!Live()||!SameSource(other))return false;
            if(!burn)
            {
                var prior=Frame();prior.Card=other;prior.Selected=new[]{p.Status};
                RequireRoleOwners(other,prior,"DropScript");
            }
            deck.Hand.Remove(other);deck.Revision++;
            if(burn)return true;
            deck.Discard.Add(other);
            if(!Lifecycle(other,other.Drop,"drop"))throw new InvalidOperationException("原虚拟手牌已弃置，其弃牌效果待核。");
            return true;
        }
        bool Lifecycle(RoleDeckCard card,List<RoleEffect> phase,string name)
        {
            try{Invoke(card,phase);return !card.Held&&!card.Unavailable;}
            catch(Exception e) when(e.GetBaseException() is RoleOwnerPending reason){Hold(card,reason,name);return false;}
            catch(Exception ex){card.Unavailable=true;Diag.For(log, "companion.role-card-excluded")?.Write(
                ("unit", p.InstanceId), ("card", card.Id), ("phase", name),
                ("reason", ex.GetBaseException()));return false;}
        }
        bool SameSource(RoleDeckCard card)
        {
            try{return InstalledCard(card.Id)==card.Source&&(card.Attachment.Length==0||
                GameConfigManager.Instance.AllowedRow(DataType.EnchTag,card.Attachment) is {} ench&&RowHash(ench)==card.AttachmentSource);}
            catch{return false;}
        }
        void Invoke(RoleDeckCard card,IEnumerable<RoleEffect> commands,bool played=false,RoleProgramFrame? accepted=null,int paid=0)
        {
            if(!SameSource(card))throw new InvalidOperationException("投影原牌或永久附魔已经换版。");
            var frame=accepted??Frame();frame.Card=card;
            if(!played&&!Prepare(card,frame,pending:ReferenceEquals(commands,card.Draw)?"draw":"drop"))return;
            var config=card.Config??new DataConfig(card.Id,DataType.Card);var e=(ScriptExecutor)config.scriptExecutor;
            if(!card.NativeProgram)e.Self=p.Status;
            var facts=actor.Data;var opposed=Opposite(facts.Side);
            var foes=FightManager.Instance!.statuses.Values.Where(x=>Alive(x)&&EffectiveSide(x)==opposed)
                .OrderBy(x=>x.InstanceId,StringComparer.Ordinal).Cast<IStatusManager>().ToArray();
            if(accepted==null)frame.Selected=played?RoleTargets(card,frame):new[]{p.Status};
            RequireRoleOwners(card,frame,played?"PreUseScript":ReferenceEquals(commands,card.Draw)?"DrawScript":"DropScript",played?"UseScript":"");
            var single=frame.Selected.FirstOrDefault();
            var prior=currentAction;
            var slot=new ActionSlot(actor.Unit,facts.Token,played?++actor.LocalSlots:actor.LocalSlots,Player(facts.Owner),Player(facts.Controller),
                facts.Team,facts.Side,facts.TargetPolicy,facts.Sequence,facts.ControlSlots,facts.FormSlots,activeSlot)
                {ControlLease=facts.ControlLease,FormLease=FormKey(facts)};
            bool completed=false;
            try
            {
            if(played)
            {
                activeSlot=slot;
                var id=Hash(facts.Token,Invariant(slot.Number),card.Id);frame.Action=id;
                currentAction=new Aura.Core.Api.Companions.CompanionActionFact(id,actor.Unit,slot.Owner,slot.Controller,slot.Team,slot.Side,null,card.Id,single?.InstanceId,authority!.LocalPlayer.Id,false)
                    {ControlStep=facts.ControlSlots>0?facts.ControlOrigin:null,BorrowedStep=facts.FormSlots>0?facts.FormOrigin:null};
                actions[(battle,id)]=currentAction;RecordAction(actor,currentAction,slot.Number);OriginalRecordSlot?.Invoke(battle,id);
                EventCenter.Instance.EventTrigger("Action"+p.InstanceId,new ActionData(config,p.InstanceId));
                SeatMoment(frame,CareerMoment.ActionStarted,card.Id,paid,card.Tags);
                SeatMoment(frame,CareerMoment.PaymentConfirmed,card.Id,paid,card.Tags);
                SeatMoment(frame,CareerMoment.ActionCommitted,card.Id,paid,card.Tags);
                SeatMoment(frame,CareerMoment.CardUseAccepted,card.Id,paid,card.Tags);
            }
            if(card.NativeProgram)RunRolePhase(card,played?"UseScript":ReferenceEquals(commands,card.Draw)?"DrawScript":"DropScript",frame);
            else foreach(var command in commands)
            {
                if(!Live())return;
                if(--effects<0)throw new InvalidOperationException("连续效果超过本次结算上限。");
                if(command.Method=="DrawCount"){Draw(int.Parse(command.Argument,CultureInfo.InvariantCulture));continue;}
                if(command.Method=="ChangePower"){deck.Energy=(int)Math.Clamp((long)deck.Energy+int.Parse(command.Argument,CultureInfo.InvariantCulture),0,int.MaxValue);continue;}
                var targets=command.Target==RoleTarget.Self?new[]{p.Status}:command.Target==RoleTarget.Enemies?foes:
                    single==null?Array.Empty<IStatusManager>():new[]{single};
                e.status=null;e.SetStatus(targets.Where(x=>ReferenceEquals(RoleBody(x.InstanceId),x)));e.Target=single;
                if(e.Object.Count==0)continue;
                switch(command.Method)
                {
                    case "Damage":e.Damage(command.Argument,command.Extra==""?"Normal":command.Extra);break;
                    case "ChangeDefence":e.ChangeDefence(command.Argument);break;
                    case "Heal":case "ChangeHp":e.ChangeHp(command.Argument);break;
                    case "AddBuff":e.AddBuff(command.Argument,command.Extra);break;
                    case "RemoveBuff":e.RemoveBuff(command.Argument);break;
                }
            }
            if(played&&Live())
            {
                EventCenter.Instance.EventTrigger("ActionAfter"+p.InstanceId,new ActionData(config,p.InstanceId));
                SeatMoment(frame,CareerMoment.ActionResolved,card.Id,paid,card.Tags);
                if(card.OnceTags.Count!=0){card.OnceTags.Clear();RoleTags(card);}
                p.Status.CheckAllBuff("ReducePerUse");
                if(card.NativeProgram&&card.Combo)RoleCombo(frame);
                deck.LastPlayed=card;
            }
            completed=true;
            }
            finally{if(played){currentAction=prior;EndActionSlot(slot,completed);}}
        }
        try
        {
            using var seatCallbacks=BindSeatStatusFrame(p.Status,Frame);
            if(statusCallback!=null){statusCallback(Frame);return;}
            RefreshSeatForm(actor,deck,Frame);
            if(requestedDraw.HasValue)
            {
                Draw(requestedDraw.Value);
                return;
            }
            if(opening&&deck.Round>1)
            {
            deck.Revision++;
            foreach(string key in deck.SkillTime.Keys.ToArray())
                if(deck.SkillTime[key]>0&&CareerScriptBridge.Current?.OwnsSeatSkill(deck.Career,key)!=true)deck.SkillTime[key]--;
            foreach(var prior in deck.Hand.Where(c=>c.Held&&!c.Unavailable&&c.ReconsiderAfter<=deck.Round).ToArray())
            {
                string phase=prior.HeldPhase;prior.Held=false;
                if(!SameSource(prior)){prior.Unavailable=true;continue;}
                var f=Frame();
                if(!Prepare(prior,f,true,phase))continue;
                if(phase=="draw")Lifecycle(prior,prior.Draw,"draw");
                if(phase=="drop"&&Lifecycle(prior,prior.Drop,"drop"))
                {
                    deck.Hand.Remove(prior);deck.Revision++;
                    if(!prior.Burn||prior.Config?.Vars.GetValueOrDefault("NeedRemove","False")!="True")deck.Discard.Add(prior);
                }
            }
            var start=Frame();start.Action=Hash(deck.Token,"start",Invariant(deck.Round));
            EventCenter.Instance.EventTrigger("StartRound"+p.InstanceId);
            if(!Live())return;
            SeatMoment(start,CareerMoment.RoundStarted,deck.Career);
            Draw(5);
            var drawn=Frame();drawn.Action=Hash(deck.Token,"drawn",Invariant(deck.Round));
            SeatMoment(drawn,CareerMoment.RoundDrawn,deck.Career);
            }
            bool Active()=>Live()&&deck.StopBatch!=batch&&p.Status.state!=IStatusManager.State.NoAction;
            bool interrupted=false;
            while(budget>0&&Active())
            {
                RefreshSeatForm(actor,deck,Frame);
                strategy=Strategies.Freeze();
                var current=Frame();
                var conditions=SeatConditions(deck,current);
                var position=SeatPosition(deck,conditions,c=>c.Held||c.Unavailable?c.Price:Quote(c).Debit);
                if(!memory.Observe(position))
                {
                    Diag.For(log,"companion.seat-cycle")?.Write(("unit",p.InstanceId),("round",deck.Round));
                    break;
                }
                var available=new List<AutoCandidate>();
                var frames=new Dictionary<string,RoleProgramFrame>(StringComparer.Ordinal);
                foreach(var candidate in deck.Hand.ToArray())
                {
                    var frame=Frame();frame.Card=candidate;
                    if(!memory.Allows(candidate.VirtualId)||candidate.Held||candidate.Unavailable||
                        !SeatCardAllowed(candidate,frame)||candidate.Passive||!Prepare(candidate,frame,true)||
                        !CanOfferCard(deck,candidate))continue;
                    if(NeedsRoleTarget(candidate)&&RoleTargets(candidate,frame,true).Length==0)continue;
                    frame.Price=Quote(candidate);
                    if(!frame.Price.CanPay)continue;
                    frames[candidate.VirtualId]=frame;
                    available.Add(new AutoCandidate(candidate.VirtualId,AutoActionKind.PlayCard,candidate.Id,
                        frame.Price.Debit,memory.Skipped(candidate.Id,conditions)));
                }
                var careers=CareerScriptBridge.Current;
                if(careers!=null)
                foreach(var skill in careers.ReadySeatSkills(deck.Career,deck.SkillTime,p.Status))
                {
                    string key="skill/"+skill.Id;
                    if(memory.Allows(key)&&(!skill.EnemyTarget||current.Opponents.Any(x=>memory.Allows(key,x.InstanceId))))
                        available.Add(new AutoCandidate(key,AutoActionKind.UseSkill,skill.Id,0,memory.Skipped(skill.Id,conditions)));
                }
                if(available.Count==0||!Active())break;
                available.Add(new AutoCandidate("end",AutoActionKind.EndTurn,""));
                budget--;
                var next=Decide(available);
                if(!Active()||next?.Kind==AutoActionKind.EndTurn)break;
                if(next==null)continue; // invalid provider, fallback at the next independent decision
                if(next.Kind==AutoActionKind.UseSkill)
                {
                    var skillFrame=Frame();
                    var ready=careers!.ReadySeatSkills(deck.Career,deck.SkillTime,p.Status).FirstOrDefault(s=>s.Id==next.Definition);
                    if(ready.Id==null){memory.Reject(next,"","SkillUnavailable");continue;}
                    string target="";
                    if(ready.EnemyTarget)
                    {
                        var chosen=Decide(skillFrame.Opponents.Where(u=>memory.Allows(next.Id,u.InstanceId))
                            .Select(u=>new AutoCandidate(u.InstanceId,AutoTargetUse.Offence,false,u.CurHp,u.MaxHp)));
                        var unit=skillFrame.Opponents.FirstOrDefault(u=>u.InstanceId==chosen?.Id);
                        if(unit==null){memory.Reject(next,"","MissingTarget");continue;}
                        target=unit.InstanceId;
                        if(!Frame().Opponents.Contains(unit)){memory.Reject(next,target,"TargetChanged");continue;}
                        skillFrame.Selected=new[]{unit};
                    }
                    if(!Active())break;
                    if(!careers.ReadySeatSkills(deck.Career,deck.SkillTime,p.Status).Contains(ready))
                    {memory.Reject(next,"","SkillChanged");continue;}
                    skillFrame.Action=Hash(deck.Token,Invariant(++deck.Attempts),next.Definition);
                    try{SeatMoment(skillFrame,CareerMoment.Skill,next.Definition);}
                    catch(Exception error)
                    {
                        memory.Complete(next,target,AutoOutcome.Interrupted,conditions,"SkillInterrupted");
                        Diag.For(log,"companion.skill-interrupted")?.Write(("unit",p.InstanceId),("skill",next.Definition),
                            ("action",skillFrame.Action),("reason",error.GetBaseException()));
                        interrupted=true;
                        break;
                    }
                    if(!Live())return;
                    // These skills commit by setting their own cooldown. A refunded prayer
                    // must not consume the incoming form's skill use or end this turn.
                    if(!deck.SkillTime.TryGetValue(next.Definition,out int after)||after<=0)
                    {memory.Reject(next,target,"SkillNotAccepted");continue;}
                    deck.Forms.SkillRound=deck.Round;deck.Forms.SkillCareer=deck.Career;
                    deck.Revision++;
                    memory.Complete(next,target,AutoOutcome.Settled,conditions);
                    if(p is OtherPlayer&&budget>0&&Active())return;
                    continue;
                }
                var card=deck.Hand.SingleOrDefault(c=>c.VirtualId==next.Id);
                if(!frames.TryGetValue(next.Id,out var approved)||card==null||!ReferenceEquals(card,approved.Card)||
                    !SameSource(card)||!CanOfferCard(deck,card))
                {memory.Reject(next,"","CardChanged");continue;}
                approved.Selected=RoleTargets(card,approved);
                if(!Active())break;
                if(approved.Selected.Length==0&&NeedsRoleTarget(card))
                {memory.Reject(next,"","MissingTarget");continue;}
                var latest=Frame();
                approved.Allies=latest.Allies;approved.Opponents=latest.Opponents;
                if(!SeatCardAllowed(card,approved)||!CanOfferCard(deck,card)||!SameSource(card))
                {memory.Reject(next,"","QualificationChanged");continue;}
                if(approved.Selected.Length!=0)
                {
                    var legal=RoleTargets(card,approved,true);
                    var lost=approved.Selected.FirstOrDefault(x=>!ReferenceEquals(RoleBody(x.InstanceId),x)||!legal.Contains(x));
                    if(lost!=null)
                    {memory.Reject(next,approved.Selected.Length==1?lost.InstanceId:"","TargetChanged");continue;}
                }
                try{RequireRoleOwners(card,approved,"PreUseScript","UseScript");}
                catch(RoleOwnerPending reason)
                {Hold(card,reason,"play");memory.Reject(next,"","OwnerUnavailable");continue;}
                var quote=Quote(card);
                if(!Active())break;
                approved.Benefits=SeatWalletTerms?.Invoke(card.Id)??Array.Empty<(int,int)>();
                if(!quote.CanPay||quote.Debit!=approved.Price?.Debit||!deck.Hand.Remove(card))
                {memory.Reject(next,"","PriceOrSourceChanged");continue;}
                approved.Price=quote;int price=quote.Debit;deck.Energy-=price;deck.Revision++;
                string selected=approved.Selected.FirstOrDefault()?.InstanceId??"";
                try{Invoke(card,card.Use,true,approved,price);}
                catch(Exception e)
                {
                    card.Unavailable=true;deck.Unresolved.Add(card);interrupted=true;
                    memory.Complete(next,selected,AutoOutcome.Interrupted,conditions,"PaymentCommitted");
                    Diag.For(log,"companion.role-play-partial")?.Write(("unit",p.InstanceId),("card",card.Id),
                        ("action",approved.Action),("debit",price),("reason",e.GetBaseException()));
                    break;
                }
                if(!Live())return;
                if(card.Recycle)deck.Hand.Add(card);
                else if(card.Ouroboros&&!card.Burn)deck.Draw.Insert(0,card);
                else if(!card.Burn)deck.Discard.Add(card);
                memory.Complete(next,selected,approved.Results.Outcome,conditions,approved.Results.Reason??"");
                Diag.For(log,"companion.role-played")?.Write(("unit",p.InstanceId),("player",deck.Owner),
                    ("action",approved.Action),("round",deck.Round),("card",card.Id),("debit",price),
                    ("outcome",memory.Previous?.Outcome),("power",deck.Energy));
                if(p is OtherPlayer&&budget>0&&Active())return;
            }
            if(budget==0)Diag.For(log,"companion.seat-budget")?.Write(("unit",p.InstanceId),("round",deck.Round));
            if(interrupted&&Live())RoleIssue(actor.Data.Play,"投影的行动未能完成，已停止本轮自动出牌。");
            deck.CompletedBatch=batch;
            if(p is OtherPlayer finished)finished.isEnd=true;
            if(!Live())return;
            foreach(var lost in deck.Hand.Where(c=>c.Tags.Contains("Nihility")).ToArray())
            {deck.Hand.Remove(lost);deck.Revision++;}
            var end=Frame();end.Action=Hash(deck.Token,"end",Invariant(deck.Round));
            SeatMoment(end,CareerMoment.RoundEnded,deck.Career);
            p.Status.CheckAllBuff("ReducePerTurn");
            if(!Live())return;
            RefreshSeatForm(actor,deck,Frame);
            foreach(var card in deck.Hand.Where(x=>!x.Retain&&!x.Held).ToArray())
            {
                bool available=SameSource(card)&&!card.Unavailable;
                if(available&&!Lifecycle(card,card.Drop,"drop")&&!card.Held)
                {deck.Hand.Remove(card);deck.Unresolved.Add(card);continue;}
                if(card.Held)continue;
                deck.Hand.Remove(card);deck.Revision++;
                if(!card.Burn||card.Config?.Vars.GetValueOrDefault("NeedRemove","False")!="True")deck.Discard.Add(card);
            }
        }
        catch(Exception ex)
        {
            Diag.For(log,"companion.role-interrupted")?.Write(("unit",p.InstanceId),("round",deck.Round),("reason",ex.GetBaseException()));
            if(!requestedDraw.HasValue&&Live())
            {
                EndUnavailable(actor,deck,batch,"ActionInterrupted");
                RoleIssue(actor.Data.Play,"投影的行动未能完成，已停止本轮自动出牌。");
            }
        }
        finally{if(!requestedDraw.HasValue)deck.Budget=budget;deck.Playing=false;PublishSkillClock(actor,deck);}
    }
}
