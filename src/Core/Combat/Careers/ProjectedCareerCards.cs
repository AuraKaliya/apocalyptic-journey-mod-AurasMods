using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Companions;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    internal Cards.NativeCardState? SeatGuidance(string career)
        =>active.TryGetValue(career,out var a)&&guidanceStates.TryGetValue(a,out var state)?state.Current?.State as Cards.NativeCardState:null;

    internal void CopySeatState(string career,RoleTable role,Dictionary<string,int> values,Dictionary<string,string> texts,Dictionary<string,int> times)
    {
        if(active.TryGetValue(career,out var original)&&!original.Ended)
        {
            foreach(var p in original.Values)values.Add(p.Key,p.Value);
            foreach(var p in original.Text)texts.Add(p.Key,p.Value);
        }
        var clock=personalForm!=null&&ReferenceEquals(personalForm.Role,role)&&personalForm.Faces.TryGetValue(career,out var face)
            ?face.Times:role.Career?.data.GetValueOrDefault("Id","")==career?role.SkillTime:null;
        if(clock!=null)foreach(var p in clock)times[p.Key]=Math.Max(0,p.Value);
        // Initial state for a previously unplayed face. An absent clock on an already live
        // actor is not proof that a skill is available.
        if(declarations.TryGetValue(career,out var originalRule))
            InitializeSeatClocks(originalRule.Spec,times);
        foreach(var entry in reactions.Values.Where(r=>r.Live&&r.Rule.Career==career&&r.Rule is WalletRebate))
        {
            var rebate=(WalletRebate)entry.Rule;
            string key=SeatRebateKey(entry);
            if((role.SpecialVarMap.TryGetValue(key,out var saved)||rebate.LegacyRemainder!=null&&role.SpecialVarMap.TryGetValue(rebate.LegacyRemainder,out saved))&&
                int.TryParse(saved,out int carried)&&carried>=0&&carried<rebate.Denominator)values[key]=carried;
        }
    }

    internal IEnumerable<string> OtherSeatCareers(string current)=>active.Where(p=>p.Key!=current&&
        !p.Value.Ended&&p.Value.Rule.Spec.SupportsAutomaticTurns).Select(p=>p.Key);

    internal static int SeatStrength(RoleTable role)
    {
        var vars=ReferenceEquals(role,RoleTable.Instance)&&FightManager.Instance?.TempVarsMap?.Count>0?FightManager.Instance.TempVarsMap:role.VarsMap;
        return vars!=null&&vars.TryGetValue("Strength",out int magic)?Math.Max(0,magic):0;
    }

    internal sealed class ActorCardFrame
    {
        internal int Strength;
        internal Action<string,CostModifierSpec>? ModifyPrice;
        internal Action<string>? SkipEffect;
        internal ScopeRef Battle;
        internal string Action = "", Deployment = "";
        internal int Step;
        internal ScriptExecutor Executor = null!;
        internal IStatusManager Actor = null!;
        internal IStatusManager[] Allies = Array.Empty<IStatusManager>(), Enemies = Array.Empty<IStatusManager>();
        internal IStatusManager? Target;
        internal Func<bool> Live = null!;
        internal Func<IReadOnlyList<CombatCardView>> Cards = null!;
        internal Func<string,bool,bool> Move = null!;
        internal Func<IReadOnlyList<CombatCardView>,int,int,IEnumerable<string>>? Pick;
        internal Func<IReadOnlyList<string>,bool,string?>? PickOption;
        internal Dictionary<string,int>? Clock;
        internal Func<string,bool> OwnBlessing=null!,OwnRelic=null!,GrantBlessing=null!;
        internal CardCostQuote? Price;
        internal string? Physical;
        internal DataConfig? OriginalData;
        internal int MoneyMultiplier=100;
        internal Action ForceDiscard=null!;
        internal Func<string,CardCostQuote>? Quote;
        internal Func<int> ReadEnergy=null!,ReadGold=null!;
        internal Action<int> WriteGold=null!;
        internal Action<int> Draw=null!;
        internal Action<int> Energy=null!;
        internal Func<string,int> Rarity=null!;
        internal Action<string,string> Mark=null!;
        internal Func<string,string?,IReadOnlyList<string>?,int?,IReadOnlyList<string>?,HandEntryLine> Grant=null!;
        internal Action<int>? AddMaximumEnergy;
        internal Func<string,CareerCardSnapshot?> Sample=null!;
        internal Func<CareerCardSnapshot?> Stored=null!;
        internal Action<CareerCardSnapshot?> Store=null!;
        internal Func<CareerCardSnapshot,string?> Create=null!;
        internal Action<string,int> Cost=null!;
        internal Func<string,IReadOnlyList<string>> Marks=null!;
        internal Action<string,string> Tag=null!;
        internal Action<string> Forget=null!;
        internal Func<string,bool,CareerCardGrant> Obtain=null!;
        internal Func<SeatEffect>? Effect;
        internal Func<string,SeatEffect>? MemoryFor;
        internal Action<string,CardZone,string?>? Give;
        internal Func<IReadOnlyList<RandomCandidate>,string>? Roll;
        internal FieldApplication? Field;
    }
    internal sealed class SeatEffect
    {
        internal Dictionary<string,int> Values=null!;
        internal Dictionary<string,string> Text=null!;
        internal string Career="";
    }
    private sealed partial class Turn:ICardEffectFeedback
    {
        public void ReportSkippedEffect(string reason)
        {
            Check();
            if(Moment!=CareerMoment.Card||string.IsNullOrWhiteSpace(reason)||reason.Length>128)
                throw new InvalidOperationException("只有当前卡牌效果可以报告跳过原因。");
            ActorFrame?.SkipEffect?.Invoke(reason);
        }
    }
    internal bool OwnsSeatSkill(string career,string skill)
        =>declarations.TryGetValue(career,out var rule)&&rule.Spec.Skills.Contains(skill)&&rule.Automatic.Keys.Any(k=>k.IsActive);

    internal static void InitializeSeatClocks(CareerRule rule,Dictionary<string,int> times)
    {
        foreach(string skill in rule.Skills)times.TryAdd(skill,0);
    }

    internal static bool MeetsSeatSkillCondition(CareerRule rule,string skill,IReadOnlyDictionary<string,int> times,Func<string,int> level)
        =>rule.Skills.Contains(skill)&&times.TryGetValue(skill,out int remaining)&&remaining==0&&
            rule.SkillConditions.All(c=>c.Skill!=skill||level(c.Buff)>=c.Minimum);

    internal bool AllowsSeatCard(string career,string id,int handSize)
        =>handSize>1||!declarations.Values.Any(d=>d.Spec.RequiresOtherHandCard.Contains(id));

    internal (string Id,bool EnemyTarget)[] ReadySeatSkills(string career,Dictionary<string,int> times,IStatusManager actor)
    {
        if(!declarations.TryGetValue(career,out var rule)||!rule.Automatic.Keys.Any(k=>k.IsActive)||
            actor.CurHp<=0||actor.state!=IStatusManager.State.Default||!IsFieldAuthority||
            FightManager.Instance is not {fightType:FightType.Player} fight||!fight.statuses.TryGetValue(actor.InstanceId,out var current)||
            !ReferenceEquals(actor,current))return Array.Empty<(string,bool)>();
        int Stacks(string buff)=>actor.GetBuff(buff)?.buffConfig?.Level??0;
        return rule.Spec.Skills.Where(id=>MeetsSeatSkillCondition(rule.Spec,id,times,Stacks))
            .Select(id=>(id,reactions.Values.Any(r=>r.Live&&r.Rule is TargetedBuffSkill skill&&skill.Career==career&&skill.Skill==id))).ToArray();
    }

    internal void RunSeat(ActorCardFrame frame,CareerMoment moment,string id,int debit=0,IReadOnlyCollection<string>? tags=null,CareerStackGain? grant=null)
    {
        if(!frame.Live()||frame.Effect?.Invoke() is not {} memory||!scopes.IsLive(frame.Battle)||!IsFieldAuthority)return;
        if(moment==CareerMoment.RoundStarted)SeatRankEvent(frame,RankMoment.HolderTurn);
        if(moment==CareerMoment.ActionStarted&&FindTrigger(id,false) is {} source&&source.Trigger.HandCondition is string required)
            memory.Values["OriginalHand/"+frame.Action]=frame.Cards().Any(c=>c.Zone==CardZone.Hand&&c.NativeId==required)?1:0;
        if(moment==CareerMoment.Skill)
        {
            if(frame.Clock==null||!ReadySeatSkills(memory.Career,frame.Clock,frame.Actor).Any(s=>s.Id==id&&
                (!s.EnemyTarget||frame.Target is {CurHp:>0} target&&frame.Enemies.Contains(target)&&
                FightManager.Instance.statuses.TryGetValue(target.InstanceId,out var now)&&ReferenceEquals(now,target))))return;
            frame.Executor.Target=frame.Target;
        }
        var rules=declarations.Values.Where(d=>moment switch
        {
            CareerMoment.CardObtained or CareerMoment.HandEntered=>d.Spec.HandlesSeatEntry&&(d.Spec.Cards.Contains(id)||d.Spec.Career==memory.Career),
            CareerMoment.Card or CareerMoment.CardPrepared=>d.Spec.SupportsAutomaticTurns&&d.Spec.Cards.Contains(id),
            CareerMoment.StackGained=>d.Spec.SupportsAutomaticTurns&&d.Spec.CyclingBuff==id,
            CareerMoment.BuffApplied or CareerMoment.BuffCleared=>d.Spec.SupportsAutomaticTurns&&d.Spec.Buffs.Contains(id),
            CareerMoment.EquipmentOffsetConsumed=>d.Spec.SupportsAutomaticTurns&&d.Spec.OffsetResource==id,
                    CareerMoment.BuffChanged or CareerMoment.EnemyStatusIncreased=>d.Spec.SupportsAutomaticTurns&&d.Spec.WatchedBuffs.Contains(id),
            CareerMoment.PaymentConfirmed=>d.Spec.HandlesPaymentConfirmed,
            CareerMoment.CardUseAccepted=>d.Spec.HandlesCardUseAccepted,
            CareerMoment.ActionStarted or CareerMoment.ActionResolved or CareerMoment.ActionCommitted or
                CareerMoment.RoundOpening or CareerMoment.RoundAfterField or CareerMoment.RoundSnapshot or CareerMoment.RoundResources or
                    CareerMoment.RoundStarted or CareerMoment.RoundDrawn or CareerMoment.RoundEnded=>d.Spec.SupportsAutomaticTurns,
            CareerMoment.SeatRestored=>d.Spec.SupportsAutomaticTurns,
            _=>d.Spec.Career==memory.Career
        }).ToArray();
        foreach(var d in rules)
        {
            if(!frame.Live())return;
            DispatchSeat(frame,frame.MemoryFor?.Invoke(d.Spec.Career)??memory,d,moment,id,debit,tags,grant);
        }
        if(!frame.Live())return;
        if(moment==CareerMoment.ActionResolved)
        {
            memory.Values.Remove("OriginalHand/"+frame.Action);
            AfterSeatAction(frame);
            SeatRankEvent(frame,RankMoment.PlayerAction);
            return;
        }
        if(moment is not (CareerMoment.Skill or CareerMoment.Card)||FindTrigger(id,moment==CareerMoment.Skill) is not {} trigger)return;
        var step=Math.Max(1,frame.Step);
        bool handCondition=trigger.Trigger.HandCondition!=null&&
            memory.Values.TryGetValue("OriginalHand/"+frame.Action,out int hadCard)&&hadCard!=0;
        ApplyField(frame.Battle,frame.Actor.InstanceId,frame.Action,step,trigger.Rule,trigger.Trigger,handCondition:handCondition,seat:frame);
        PumpWorldEffects();
    }

    private void DispatchSeat(ActorCardFrame frame,SeatEffect memory,Declaration rule,CareerMoment moment,string id,
        int debit,IReadOnlyCollection<string>? tags,CareerStackGain? grant)
    {
        var caller=moment is CareerMoment.CardObtained or CareerMoment.HandEntered
            ?rule.Handlers.Where(p=>p.Key.IsActive).Select(p=>new KeyValuePair<Aura.Core.Hosting.Modules.SessionAccess,Action<ICareerBoardTurn>>(p.Key,t=>p.Value(t))).FirstOrDefault()
            :rule.Automatic.FirstOrDefault(pair=>pair.Key.IsActive);
        if(caller.Value==null||moment==CareerMoment.Skill&&!rule.Spec.Skills.Contains(id))return;
        var state=new Active(memory){Rule=rule,Executor=frame.Executor,Unit=frame.Actor,Battle=frame.Battle,OwnCareer=memory.Career==rule.Spec.Career};
        var turn=new Turn(this,state,frame.Executor,moment,id,debit,tags,caller.Key,frame.Live){ActorFrame=frame,StackGain=grant,
            OriginalFieldTargets=new FieldTargets{Card=frame.Executor,Source=frame.Actor,Selected=frame.Target,
                All=frame.Allies.Concat(frame.Enemies).Distinct().ToArray(),Enemies=frame.Enemies}};
        try
        {
            using var preview=moment==CareerMoment.CardPrepared?ExecutionGuard.Restrict(caller.Key):null;
            caller.Value(turn);
        }
        finally{turn.Closed=true;}
    }

    internal sealed class ActorProgram
    {
        internal string Signature = "";
        internal IReadOnlyList<CareerTargets> ResultTargets=Array.Empty<CareerTargets>();
        internal Func<bool> Available = null!;
        internal Action<ActorCardFrame,CareerMoment> Run = null!;
    }

    internal ActorProgram? CaptureActorCard(string id)
    {
        var original=declarations.Values.FirstOrDefault(d=>d.Spec.SupportsAutomaticTurns&&d.Spec.Cards.Contains(id)&&!d.Spec.ProjectionCards.Contains(id));
        if(original!=null)
        {
            bool Valid()=>original.Automatic.Keys.Any(h=>h.IsActive)&&declarations.TryGetValue(original.Spec.Career,out var live)&&live==original;
            return new ActorProgram{Signature=original.Provider+"/"+original.Spec.Career+"/"+original.Revision.Value,
                Available=Valid,ResultTargets=new[]{CareerTargets.Self,CareerTargets.Selected},
                Run=(context,moment)=>{if(!Valid())throw new InvalidOperationException("职业声明已失效。");RunSeat(context,moment,id);}};
        }
        var rule = declarations.Values.FirstOrDefault(d => d.Spec.ProjectionCards.Contains(id));
        if(rule == null)return null;
        var holders = rule.ActorCards.Where(h => h.Key.IsActive).ToArray();
        if(holders.Length == 0)return null;
        var trigger = FindTrigger(id,false);
        var fieldHolders = trigger?.Rule.Holders.Where(s=>s.IsActive).ToArray();
        bool Available() => holders.Any(h=>h.Key.IsActive) && (fieldHolders == null || fieldHolders.Any(s => s.IsActive));
        void Run(ActorCardFrame frame,CareerMoment moment)
        {
            bool Live() => Available() && frame.Live() && scopes.IsLive(frame.Battle) && ReferenceEquals(frame.Executor.Self,frame.Actor);
            if(!Live())throw new InvalidOperationException("原投影牌的身体、场地或提供者已失效。");
            var memory=frame.MemoryFor?.Invoke(rule.Spec.Career)??frame.Effect?.Invoke();
            var active = new Active(memory) {Rule=rule,Executor=frame.Executor,Unit=frame.Actor,Battle=frame.Battle,OwnCareer=rule.Spec.Career==memory?.Career};
            var targets = new FieldTargets {Card=frame.Executor,Source=frame.Actor,Selected=frame.Target,
                All=frame.Allies.Concat(frame.Enemies).Distinct().ToArray(),Enemies=frame.Enemies};
            void Dispatch(CareerMoment phase)
            {
                var handler=holders.FirstOrDefault(h=>h.Key.IsActive);
                if(handler.Value==null)throw new InvalidOperationException("原职业牌的执行提供者已经退出。");
                var turn = new Turn(this,active,frame.Executor,phase,id,0,null,handler.Key,Live){ActorFrame=frame,OriginalFieldTargets=targets};
                try
                {
                    using var preview=phase==CareerMoment.CardPrepared?ExecutionGuard.Restrict(handler.Key):null;
                    handler.Value(new CareerActorCard(turn));
                }
                finally { turn.Closed=true; }
            }
            Dispatch(moment);
            if(moment!=CareerMoment.Card || trigger==null)return;
            if(!Live() || !IsFieldAuthority)throw new InvalidOperationException("原场地写入权已失效。");
            var slot=FieldSlot(frame.Battle);
            var before=slot.State;
            var disposition=FieldChange(before,trigger.Value.Rule,trigger.Value.Trigger,out var after);
            slot.State=after;
            frame.Field=new FieldApplication(frame.Action,frame.Step,id,before,after,disposition,after.Revision);
            if(!ReferenceEquals(before,after)){fieldDirty.Add(frame.Battle);network.ProjectionsChanged();}
            Dispatch(CareerMoment.FieldResolved);
        }
        return new ActorProgram {ResultTargets=rule.Spec.ProjectionResultTargets,Signature=rule.Provider+"/"+rule.Spec.Career+"/"+rule.Spec.Version+"/"+rule.Revision.Value+"/"+trigger?.Rule.Signature+"/"+trigger?.Rule.Version,Available=Available,Run=Run};
    }

    private sealed partial class Turn
    {
        internal ActorCardFrame? ActorFrame;
        private void CheckActorResults(IEnumerable<IStatusManager> units)
        {
            if(ActorFrame!=null&&units.Any(u=>!Aura.Core.Companions.NativeCompanions.IsRoleWriter(u)))
                throw new InvalidOperationException("投影效果需要原身体的即时实值。");
        }
    }
}
