using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Witch.Core;

namespace Aura.Core.Combat.Careers
{
    /// <summary>The game's precompiled Lua tables call these functions with their actual executor.</summary>
    public static class CareerScriptBridge
    {
        internal static CareerRuleService? Current;
        public static void Begin(object executor)=>Current?.Enter(executor as ScriptExecutor);
        public static void Use(object executor)=>Current?.Row(executor as ScriptExecutor,CareerMoment.Card);
        public static void Progress(object executor)=>Current?.ObserveRankSource(executor as ScriptExecutor);
        public static void Apply(object executor)=>Current?.Row(executor as ScriptExecutor,CareerMoment.BuffApplied);
        public static void Clear(object executor)=>Current?.Row(executor as ScriptExecutor,CareerMoment.BuffCleared);
        public static void Prepare(object executor)=>Current?.Row(executor as ScriptExecutor,CareerMoment.CardPrepared);
        public static void Equipment(object executor)=>Current?.Row(executor as ScriptExecutor,CareerMoment.EquipmentPresent);
        public static void Acquired(object executor)=>Current?.EquipmentAcquired(executor as ScriptExecutor);
    }

    internal sealed partial class CareerRuleService
    {
        private sealed class Declaration
        {
            internal CareerRule Spec=null!;
            internal string Provider="";
            internal Revision Revision;
            internal readonly Dictionary<SessionAccess,Action<ICareerBoardTurn>> Automatic=new();
            internal readonly Dictionary<SessionAccess,Action<CareerActorCard>> ActorCards=new();
            internal readonly Dictionary<SessionAccess,Action<ICareerTurn>> Handlers=new Dictionary<SessionAccess,Action<ICareerTurn>>();
        }
        private sealed class Active
        {
            internal Declaration Rule=null!;
            internal ScriptExecutor Executor=null!;
            internal IStatusManager Unit=null!;
            internal bool OwnCareer;
            internal ScopeRef? Battle;
            internal readonly HashSet<string> PendingSelections=new(StringComparer.Ordinal);
            internal readonly Dictionary<string,int> Values;
            internal readonly Dictionary<string,string> Text;
            // Nested callbacks on one projected actor must observe and retain each other's writes.
            internal Active(SeatEffect? seat=null)
            {
                Values=seat?.Values??new Dictionary<string,int>(StringComparer.Ordinal);
                Text=seat?.Text??new Dictionary<string,string>(StringComparer.Ordinal);
            }
            internal Func<CareerPriceQuery,IReadOnlyList<Aura.Core.Api.Combat.Cards.CostModifierSpec>>? Pricing;
            internal SessionAccess? PricingOwner;
            internal (string Counter,int Cost,int Add,HashSet<string> Excluded,SessionAccess Owner)? BuffBonus;
            internal CareerPileReplacement? RecordDeck;
            internal bool RecordReady;
            internal bool Ended;
        }
        private readonly ScopeCatalog scopes;
        private readonly CombatCardService cards;
        private readonly Action<string> log;
        private readonly Dictionary<string,Declaration> declarations=new Dictionary<string,Declaration>(StringComparer.Ordinal);
        private readonly Dictionary<string,Active> active=new Dictionary<string,Active>(StringComparer.Ordinal);
        private long revision;
        private ScriptExecutor? readyCareer;
        private IStatusManager? readyBody;
        private ScopeRef? readyBattle;
        private readonly HashSet<CareerPileReplacement> replacementDecks=new();
        internal CareerRuleService(ScopeCatalog scopes,CombatCardService cards,NetworkActionService network,OperationCoordinator operations,Action<string> log)
        {
            this.scopes=scopes;this.cards=cards;this.log=log;
            ConfigureNetwork(network,operations);
            scopes.Changed+=OpeningScope;cards.NativeActionPaid+=SealPaidOpening;
            cards.CheckGeneratedSource=CheckOpeningCardSource;cards.OnGenerated=MarkOpeningCard;
            cards.RecordPayment+=ConfirmOpeningPaid;
            scopes.Released+=Released;cards.NativeActionPaid+=FreezePaidActions;cards.NativeActionCommitted+=CommittedAction;cards.NativeActionBegan+=ActionBegan;cards.NativeActionResolved+=ActionResolved;network.Ticked+=Tick;
            cards.NativeActionAccepted+=AcceptedAction;
            cards.NeedsPlayerInput=NeedsPlayerInput;cards.SettlementPending=SettlementPending;
            cards.BeginPaidPrelude=BeforeCardEffects;
            cards.HasPaidPrelude=HasPaidPrelude;
            cards.NativePaidActionCancelled+=CancelPaidAction;
        }
        internal void Attach()
        {
            CareerScriptBridge.Current=this;
            AttachWalletRebates();
            ModHookRegistry.AddBefore("GameServer.ReceiveRoleTable",RecordIncomingRole);
            ModHookRegistry.AddAfter("BuffBarUI.AddBuff",BuffBarChanged);
            ModHookRegistry.AddAfter("BuffBarUI.RemoveBuff",BuffBarChanged);
            ModHookRegistry.AddAfter("BuffItemConfig.set_Level",BuffLevelChanged);
            ModHookRegistry.AddAfter("FightUI.CreateCardItemInternal",NativeHandChanged);
            ModHookRegistry.AddAfter("CardItem.InternalThrow",NativeHandChanged);
            ModHookRegistry.AddAfter("CardItem.InternalBurning",NativeHandChanged);
            AttachRoundEnds();cards.CaptureTagUse=CaptureTagUse;
            AttachHolderRounds();
            AttachMilestones();
            AttachDifficulties();
            ModHookRegistry.AddBefore("GameServer.StartRole",BindSelectedRoles);
            ModHookRegistry.AddBefore("Fight_PlayerTurn.Init",OnNativeFieldTurn);
        }
        private static void BuffBarChanged(ModHookContext input)
        {
            var current=CareerScriptBridge.Current;
            if(current==null||input.Target is not Witch.UI.Window.BuffBarUI bar||input.Arguments.Length==0)return;
            var id=input.Arguments[0] as string??(input.Arguments[0] as IBuffItemConfig)?.BuffId;
            if(id!=null)current.ObserveBuff(bar.status,id);
        }
        internal event Action<IBuffItemConfig>? LevelWritten;
        private static void BuffLevelChanged(ModHookContext input)
        {
            if(input.Target is IBuffItemConfig buff&&CareerScriptBridge.Current is {} service)
                service.ObserveBuff(buff.status,buff.BuffId,buff);
        }
        private void ObserveBuff(IStatusManager? target,string id,IBuffItemConfig? written=null)
        {
            try
            {
                if(target!=null&&NativeCareerStatusImage.Restoring(target,id))return;
                ObserveGazeNative(target,id);
                if(target==null||FightManager.Instance?.statuses.TryGetValue(target.InstanceId,out var actual)!=true||!ReferenceEquals(actual,target))return;
                // A watched buff may be refilled synchronously by the first business listener.
                if(written!=null)LevelWritten?.Invoke(written);
                if(declarations.Values.Any(d=>d.Spec.SupportsAutomaticTurns&&d.Spec.WatchedBuffs.Contains(id)))
                    Aura.Core.Companions.NativeCompanions.ObserveSeatStatus(target,CareerMoment.BuffChanged,id);
                // Enemy counters are observed by the local career. A teammate has its own career and counters.
                if(target.fatherObject is OtherPlayer)return;
                foreach(var a in active.Values.ToArray())if(a.Rule.Spec.WatchedBuffs.Contains(id))Send(a,CareerMoment.BuffChanged,id);
            }
            catch(Exception e){Diag.For(log, "career.status-observation-failed")?.Write(("reason", e.GetBaseException()));}
        }
        internal ICareerRuleApi Bind(SessionAccess access)=>new Api(this,access);
        internal Func<string,string,bool,bool>? OwnsCombatRow;
        internal Func<string,string,bool>? AllowsCareerGroup;
        private static bool ValidId(string? id)=>id!=null&&id.Length>0&&id.Length<=220&&!id.Any(char.IsControl);
        private static bool Same(IReadOnlyList<string> a,IReadOnlyList<string> b)=>a.Count==b.Count&&a.All(b.Contains);
        private static bool Same(CareerRule a,CareerRule b)=>a.Version==b.Version&&Same(a.DrawSettlementStatuses,b.DrawSettlementStatuses)&&a.OpeningWard==b.OpeningWard&&a.OffsetStatus==b.OffsetStatus&&a.OffsetResource==b.OffsetResource&&a.CyclingBuff==b.CyclingBuff&&a.StackPeriod==b.StackPeriod&&a.HandlesPaymentConfirmed==b.HandlesPaymentConfirmed&&
            a.HandlesCardUseAccepted==b.HandlesCardUseAccepted&&a.SupportsAutomaticTurns==b.SupportsAutomaticTurns&&a.HandlesSeatEntry==b.HandlesSeatEntry&&
            a.SkillConditions.Select(x=>(x.Skill,x.Buff,x.Minimum)).SequenceEqual(b.SkillConditions.Select(x=>(x.Skill,x.Buff,x.Minimum)))&&
            Same(a.RequiresOtherHandCard,b.RequiresOtherHandCard)&&
            a.FormSource==b.FormSource&&a.FormTemplate==b.FormTemplate&&a.FormCarrier==b.FormCarrier&&
            a.HandlesBeforeCardEffects==b.HandlesBeforeCardEffects&&Same(a.BeforeCardEffectsBuffs,b.BeforeCardEffectsBuffs)&&Same(a.Skills,b.Skills)&&Same(a.Cards,b.Cards)&&
            Same(a.ProjectionCards,b.ProjectionCards)&&a.ProjectionResultTargets.SequenceEqual(b.ProjectionResultTargets)&&Same(a.Buffs,b.Buffs)&&Same(a.WatchedBuffs,b.WatchedBuffs)&&Same(a.PartyHandTags,b.PartyHandTags)&&Same(a.OnceHandTags,b.OnceHandTags)&&
            a.PartyHandSkill==b.PartyHandSkill&&a.PartyHandCooldown==b.PartyHandCooldown&&Same(a.Equipment,b.Equipment)&&SameOriginGrants(a,b)&&SameMilestones(a,b)&&Same(a.PersonalRecordFields,b.PersonalRecordFields);
        private Result<Revision> Save(SessionAccess caller,CareerRule rule,Action<ICareerTurn> handler,Revision? expected)
        {
            var check=caller.CheckContentControl();if(!check.IsSuccess)return Result<Revision>.Failure(check.Error);
            bool Own(string id)=>ValidId(id)&&id.StartsWith(caller.Provider.Value+"_",StringComparison.OrdinalIgnoreCase);
            if(handler==null||rule==null||!Own(rule.Career)||!ValidId(rule.Version)||
                rule.DrawSettlementStatuses.Any(id=>!rule.Buffs.Contains(id))||rule.OpeningWard!=null&&!rule.Buffs.Contains(rule.OpeningWard)||
                rule.OffsetStatus!=null&&(!ValidId(rule.OffsetStatus)||!rule.WatchedBuffs.Contains(rule.OffsetStatus)||
                    rule.OffsetResource==null||!rule.Buffs.Contains(rule.OffsetResource)||rule.OffsetStatus==rule.OffsetResource||
                    declarations.Values.Any(d=>d.Spec.Career!=rule.Career&&d.Spec.OffsetStatus==rule.OffsetStatus))||new[]{rule.Skills,rule.Cards,rule.Buffs,rule.WatchedBuffs,rule.PartyHandTags}
                .Any(group=>group.Count>256||group.Any(x=>!ValidId(x))||group.Distinct().Count()!=group.Count)||
                rule.Skills.Concat(rule.Cards).Concat(rule.Buffs).Concat(rule.Equipment).Any(x=>!Own(x))||rule.Equipment.Distinct().Count()!=rule.Equipment.Count||rule.Equipment.Count>256||rule.Skills.Intersect(rule.Cards).Any()||
                rule.CyclingBuff!=null&&!rule.Buffs.Contains(rule.CyclingBuff)||rule.ProjectionCards.Distinct().Count()!=rule.ProjectionCards.Count||rule.ProjectionCards.Except(rule.Cards).Any()||
                rule.FormSource!=null&&(!rule.Cards.Contains(rule.FormSource)||!rule.Cards.Contains(rule.FormTemplate!)||!rule.Buffs.Contains(rule.FormCarrier!))||
                rule.PersonalRecordFields.Count>32||rule.PersonalRecordFields.Any(f=>!ValidId(f)||!f.StartsWith(caller.Provider.Value+".",StringComparison.Ordinal))||
                rule.PersonalRecordFields.Distinct().Count()!=rule.PersonalRecordFields.Count||
                !ValidOrigins(rule)||!ValidMilestones(rule)||rule.OnceHandTags.Any(x=>!rule.PartyHandTags.Contains(x))||rule.PartyHandTags.Count>0&&(rule.PartyHandSkill==null||!rule.Skills.Contains(rule.PartyHandSkill)||rule.PartyHandCooldown<1))
                return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"Career scripts need unique, provider-owned definitions and a semantic version.");
            string provider=caller.Provider.Value;
            if(AllowsCareerGroup?.Invoke(provider,rule.Career)==false||
                OwnsCombatRow!=null&&(rule.Cards.Concat(rule.Skills).Any(id=>!OwnsCombatRow(provider,id,false))||
                    rule.Buffs.Any(id=>!OwnsCombatRow(provider,id,true))))
                return Result<Revision>.Failure(CoreErrorCode.NotAuthorized,"职业脚本只能登记本人已发布的卡牌与状态。");
            declarations.TryGetValue(rule.Career,out var registration);
            if(declarations.Values.Any(d=>d!=registration&&(d.Spec.Cards.Intersect(rule.Cards).Any()||d.Spec.Buffs.Intersect(rule.Buffs).Any()||d.Spec.Equipment.Intersect(rule.Equipment).Any()||d.Spec.PersonalRecordFields.Intersect(rule.PersonalRecordFields).Any())))
                return Result<Revision>.Failure(CoreErrorCode.Conflict,"A package card or buff script already has a handler.");
            if(expected.HasValue&&(registration==null||registration.Revision.Value!=expected.Value.Value))
                return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"The career declaration changed.");
            if(registration!=null&&(registration.Provider!=caller.Provider.Value||!expected.HasValue&&!Same(registration.Spec,rule)))
                return Result<Revision>.Failure(CoreErrorCode.Conflict,"The native career already has a different declaration.");
            if(registration==null||expected.HasValue)
            {
                if(registration!=null&&active.TryGetValue(rule.Career,out var previous))End(previous);
                if(registration?.Spec.CyclingBuff is string oldCycle)cyclingBuffs.Remove(oldCycle);
                registration=new Declaration{Provider=caller.Provider.Value,Spec=rule,Revision=new Revision(++revision)};
                declarations[rule.Career]=registration;
                readyBattle=null;
                if(rule.CyclingBuff!=null)cyclingBuffs.Add(rule.CyclingBuff,registration);
            }
            if(!registration.Handlers.ContainsKey(caller))
            {
                registration.Handlers.Add(caller,handler);
                if(rule.AutomaticTurn!=null)registration.Automatic.Add(caller,rule.AutomaticTurn);
                if(rule.ProjectionAction!=null)registration.ActorCards.Add(caller,rule.ProjectionAction);
                var initial=registration;caller.OnClose(()=>{initial.Handlers.Remove(caller);initial.ActorCards.Remove(caller);initial.Automatic.Remove(caller);if(initial.Handlers.Count==0&&declarations.TryGetValue(rule.Career,out var current)&&current==initial)Forget(rule.Career,initial);});
            }
            return Result<Revision>.Success(registration.Revision);
        }
        private void Forget(string id,Declaration entry){declarations.Remove(id);readyBattle=null;if(entry.Spec.CyclingBuff!=null)cyclingBuffs.Remove(entry.Spec.CyclingBuff);if(active.TryGetValue(id,out var a)&&a.Rule==entry)End(a);}
        private sealed class Api:ICareerRuleApi
        {
            private readonly CareerRuleService service;private readonly SessionAccess caller;
            internal Api(CareerRuleService service,SessionAccess caller){this.service=service;this.caller=caller;}
            public Result<Revision> Register(CareerRule rule,Action<ICareerTurn> handler)=>service.Save(caller,rule,handler,null);
            public Result<Revision> Update(CareerRule rule,Revision expected,Action<ICareerTurn> handler)=>service.Save(caller,rule,handler,expected);
            public Result<Unit> Withdraw(string career,Revision expected)
            {
                var check=caller.CheckControl();if(!check.IsSuccess)return check;
                if(!service.declarations.TryGetValue(career,out var d)||d.Provider!=caller.Provider.Value)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"No owned career declaration exists.");
                if(d.Revision.Value!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The career declaration changed.");
                service.Forget(career,d);return Result<Unit>.Success(Unit.Value);
            }
        }
        internal void Enter(ScriptExecutor? executor)
        {
            try
            {
                if(executor?.Self==null||FightPlayer.Instance?.Status==null||!ReferenceEquals(executor.Self,FightPlayer.Instance.Status)||
                    !ReferenceEquals(executor.dataConfig,RoleTable.Instance?.Career)||!declarations.TryGetValue(executor.Id,out var declaration))return;
                Ensure(declaration,executor,true);
            }
            catch(Exception e){Diag.For(log, "career.initialize-failed")?.Write(("reason", e.GetBaseException()));}
        }
        private Active Ensure(Declaration declaration,ScriptExecutor executor,bool nativeInitialize=false)
        {
                if(active.TryGetValue(declaration.Spec.Career,out var prior))
                {
                    if(Live(prior)&&ReferenceEquals(prior.Unit,executor.Self))return prior;
                    End(prior);
                }
                var owner=new Active{Rule=declaration,Executor=executor,Unit=executor.Self,OwnCareer=executor.Id==declaration.Spec.Career,Battle=cards.Current};active.Add(declaration.Spec.Career,owner);
                if(owner.Battle is ScopeRef opened)dirtyBoards.Add(opened);
                foreach(var kind in new[]{("FightStart",CareerMoment.BattleOpened),("StartRound",CareerMoment.RoundStarted),("StartRoundEnd",CareerMoment.RoundDrawn),("EndRound",CareerMoment.RoundEnded),("Win",CareerMoment.Victory),("Escape",CareerMoment.Escape)})
                    EventCenter.Instance.AddEventListener(kind.Item1+executor.Self.InstanceId,(Action)(()=>
                    {
                        if(!Live(owner))return;
                        if(kind.Item2==CareerMoment.Victory && declaration.Spec.Milestones.Count>0 &&
                            (currentVictory==null || !owner.Battle.Equals(currentVictory.Battle) || !ReferenceEquals(currentVictory.Body,owner.Unit))) return;
                        if(kind.Item2==CareerMoment.BattleOpened&&owner.Battle.HasValue)OpenEquipmentFields(owner.Battle.Value);
                        if(kind.Item2==CareerMoment.RoundDrawn&&QueueRoundSettlement(owner))return;
                    Send(owner,kind.Item2,declaration.Spec.Career);
                        if(kind.Item2==CareerMoment.BattleOpened)ObserveRecordReady(owner);
                        if(kind.Item2==CareerMoment.Victory||kind.Item2==CareerMoment.Escape)End(owner);
                    }),owner,EventDispose.OnFightEnd);
                if(nativeInitialize)Send(owner,CareerMoment.Initialized,declaration.Spec.Career);
                return owner;
        }
        internal void Row(ScriptExecutor? executor,CareerMoment moment)
        {
            if(Aura.Core.Companions.CompanionProjectionService.UseActorCard(executor,moment))return;
            try
            {
                if(moment==CareerMoment.BuffCleared&&executor?.Self!=null)PartyBuffRemoved(executor);
                if((moment==CareerMoment.BuffApplied||moment==CareerMoment.BuffCleared)&&executor?.Self!=null)
                {
                    ObserveRoundBuff(executor,moment);
                    if(executor.Self.fatherObject is OtherPlayer&&declarations.Values.Any(d=>d.Spec.SupportsAutomaticTurns&&d.Spec.Buffs.Contains(executor.Id)))
                        Aura.Core.Companions.NativeCompanions.ObserveSeatStatus(executor.Self,moment,executor.Id);
                }
                if(executor?.Self==null||!ReferenceEquals(executor.Self,FightPlayer.Instance?.Status)||RoleTable.Instance?.Career?.scriptExecutor is not ScriptExecutor career)return;
                if(moment==CareerMoment.Card)CaptureOriginalFieldTargets(executor);
                var id=executor.Id;
                foreach(var d in declarations.Values.ToArray())
                {
                    var point=moment==CareerMoment.Card&&d.Spec.Skills.Contains(id)?CareerMoment.Skill:moment;
                    var ids=(point==CareerMoment.Card||point==CareerMoment.CardPrepared)?d.Spec.Cards:
                        (point==CareerMoment.EquipmentPresent||point==CareerMoment.EquipmentAcquired)?d.Spec.Equipment:d.Spec.Buffs;
                    if(point==CareerMoment.Skill?career.Id!=d.Spec.Career:!ids.Contains(id))continue;
                    var a=Ensure(d,career);Send(a,point,id,executor);
                }
            }
            catch(Exception e){Diag.For(log, "career.script-failed")?.Write(("reason", e.GetBaseException()));}
        }
        private bool Live(Active a)=>!a.Ended&&a.Rule.Handlers.Keys.Any(h=>h.IsActive)&&ReferenceEquals(a.Executor.dataConfig,RoleTable.Instance?.Career)&&
            FightPlayer.Instance!=null&&ReferenceEquals(a.Unit,FightPlayer.Instance.Status)&&ReferenceEquals(a.Unit,a.Executor.Self);
        private void Send(Active a,CareerMoment moment,string definition,ScriptExecutor? executor=null,int debit=0,IReadOnlyCollection<string>? tags=null)
        {
            if(!Live(a))return;
            var registration=a.Rule.Handlers.FirstOrDefault(h=>h.Key.IsActive);if(registration.Value==null)return;
            var window=new Turn(this,a,executor??a.Executor,moment,definition,debit,tags,registration.Key);
            var observed=BeginMediaSkill(a,moment,definition);window.SkillObservation=observed;
            window.SkillOrigin=moment==CareerMoment.Skill;
            bool returned=false;
            try
            {
                using var preview = moment == CareerMoment.CardPrepared ? ExecutionGuard.Restrict(registration.Key) : null;
                registration.Value(window);
                returned=true;
            }
            catch(Exception ex){Diag.For(log, "career.rule-failed")?.Write(("career", a.Rule.Spec.Career), ("point", moment), ("reason", ex.GetBaseException()));}
            finally{window.Closed=true;EndMediaSkill(observed,returned);}
        }
        private void ActionBegan(ScopeRef battle,OwnerRef owner,string play,string physical,string definition,int debit,IReadOnlyCollection<string> tags)
        {if(owner.Equals(scopes.LocalPlayer))ObserveHand(battle,false,true);Action(battle,owner,definition,debit,tags,CareerMoment.ActionStarted);}
        private void ActionResolved(ScopeRef battle,OwnerRef owner,string play,string physical,string definition,int debit,IReadOnlyCollection<string> tags)
        {ResolvePaidActions(battle,owner,play,physical);}
        private void Action(ScopeRef battle,OwnerRef owner,string definition,int debit,IReadOnlyCollection<string> tags,CareerMoment moment)
        {if(owner.Equals(scopes.LocalPlayer))foreach(var a in active.Values.ToArray())if(!a.Battle.HasValue||a.Battle.Value.Equals(battle))Send(a,moment,definition,null,debit,tags);}
        private bool NeedsPlayerInput(ScopeRef battle)=>SettlementPending()||choiceRouter.HasBattleInput(battle)||
            originalWork.Any(x=>x.Returned!=null&&x.Scope.Equals(battle)&&x.Player==scopes.LocalPlayer.Id)||
            pendingSkills.Keys.Any(x=>x.Scope.Equals(battle))||
            namedEffectQueues.Values.Any(q=>q.Battle.Equals(battle)&&!q.Active.Ended&&q.Count>0&&
                (q.Waiting.Keys.Any(k=>!q.Running.ContainsKey(k))||q.Running.Values.Any(e=>e.Open()&&!e.Unknown)))||
            active.Values.Any(a=>!a.Ended&&a.Battle.Equals(battle)&&a.PendingSelections.Count!=0);

        private void Tick()
        {
            PumpOriginalWork();
            TickPersonalDifficulties();
            if(unresolvedHardSkills.Count>0)SettleDifficultySkills();
            TickPersonalRecords();
            TickForms();
            if(replacementDecks.Count!=0)foreach(var deck in replacementDecks.ToArray())
                try{deck.Tick();}catch(Exception error){Diag.For(log, "career.card-replacement-retry")?.Write(("error", error.GetBaseException().Message));}
            TickFields();TickOpening();
            TickRanks();
            TickOrigins();
            PollMilestones();
            TickPartyCards();
            foreach(var visible in dirtyBoards.ToArray())
            {
                dirtyBoards.Remove(visible);
                if(scopes.IsLive(visible))foreach(Action<ScopeRef> watch in BoardsChanged?.GetInvocationList()??Array.Empty<Delegate>())
                    try{watch(visible);}catch(Exception ex){Diag.For(log, "career.board-observer-failed")?.Write(("reason", ex.GetBaseException()));}
            }
            foreach(var wait in waitingForHand.ToArray())
                try{if(wait())waitingForHand.Remove(wait);}catch(Exception ex){waitingForHand.Remove(wait);Diag.For(log, "career.hand-completion-failed")?.Write(("reason", ex.GetBaseException()));}
            var battle=cards.Current;
            if(battle.HasValue&&FightManager.Instance!=null&&FightManager.Instance.fightType!=FightType.Win&&FightManager.Instance.fightType!=FightType.Escape&&
                FightManager.Instance.fightType!=FightType.Loss&&FightPlayer.Instance?.Status!=null&&RoleTable.Instance?.Career?.scriptExecutor is ScriptExecutor c&&ReferenceEquals(c.Self,FightPlayer.Instance.Status))
                BindBattleCareers(battle.Value,c);
            TickNetwork();UpdateWalletPreviews();TickTargetedSkills();TickDrawSettlement();TickGoldTrades();FinishPaidActions();
        }
        private void BindBattleCareers(ScopeRef battle,ScriptExecutor career)
        {
            if(readyBattle.Equals(battle)&&ReferenceEquals(readyCareer,career)&&ReferenceEquals(readyBody,career.Self))return;
            var version=revision;
            bool ready=true;
            foreach(var declaration in declarations.Values.ToArray())
            {
                if(!declarations.TryGetValue(declaration.Spec.Career,out var current)||current!=declaration){ready=false;continue;}
                var actor=Ensure(declaration,career);
                actor.Battle??=battle;
                ObserveRecordReady(actor);
                ready&=actor.RecordReady&&!actor.Ended;
            }
            if(ready&&version==revision&&active.Count==declarations.Count)
            {readyBattle=battle;readyCareer=career;readyBody=career.Self;}
        }
        private void Released(ScopeRef scope)
        {
            DropPersonalDifficulties(scope);
            DropDifficultyScope(scope);
            ReleaseForms(scope);
            ReleasePaidActions(scope);

            ReleaseRanks(scope);
            ReleaseMilestones(scope);
            ReleaseReactions(scope);ReleaseFields(scope);ReleasePower(scope);
            foreach(var a in active.Values.Where(a=>a.Battle?.Equals(scope)==true).ToArray())End(a);ReleaseNetwork(scope);ReleasePartyCards(scope);dirtyBoards.Remove(scope);
        }
        private void End(Active a)
        {
            readyBattle=null;readyCareer=null;readyBody=null;
            if(a.RecordDeck!=null){replacementDecks.Remove(a.RecordDeck);a.RecordDeck.Reset();}
            namedEffectQueues.Remove(a);
            active.Remove(a.Rule.Spec.Career);a.Ended=true;EventCenter.Instance?.Clear(a);
        }
        internal void Close()
        {
            cards.NativeActionAccepted-=AcceptedAction;
            if(namedEffectReleaseHooked){scopes.Released-=ReleaseNamedEffects;namedEffectReleaseHooked=false;}
            namedEffectQueues.Clear();
            cards.NeedsPlayerInput=null;cards.SettlementPending=null;
            cards.BeginPaidPrelude=null;
            cards.HasPaidPrelude=null;
            cards.NativePaidActionCancelled-=CancelPaidAction;
            scopes.Changed-=OpeningScope;cards.NativeActionPaid-=SealPaidOpening;openingWindows.Clear();
            cards.CheckGeneratedSource=null;cards.OnGenerated=null;openingHands.Clear();openingHandOperations.Clear();
            cards.RecordPayment-=ConfirmOpeningPaid;openingClosedAtHost.Clear();openingEnemies.Clear();
            ClosePersonalRecords();
            CloseForms();
            cards.RecordPayment-=CaptureRankPlay;cards.CaptureProgressionSources=null;scopes.Changed-=RankScopeChanged;rankProjection?.Dispose();rankHistoryProjection?.Dispose();
            foreach(var s in rankRoster.Keys.Select(k=>k.Scope).Concat(rankPublic.Keys.Select(k=>k.Scope)).Distinct().ToArray())ReleaseRanks(s);
            rankTracks.Clear();
            tradeHooks?.UnpatchAll(TradePatch);reactions.Clear();moneyPreviewCards.Clear();initializingWallets.Clear();
            CloseMilestones();
            CloseDifficulties();
            CloseHolderRounds();
            CloseRoundEnds();CloseReactionDamage();CloseFields();
            if(ReferenceEquals(CareerScriptBridge.Current,this))CareerScriptBridge.Current=null;
            cards.CareerPrices=null;
            cyclingBuffs.Clear();
            cards.CareerPhysicalTags=null;cards.CaptureTagUse=null;
            if(boardEffects!=null)boardEffects.RecordOutcome-=OnSettledBuff;
            waitingForHand.Clear();
            ClosePartyCards();BoardsChanged=null;dirtyBoards.Clear();
            cards.NativeActionPaid-=FreezePaidActions;cards.NativeActionCommitted-=CommittedAction;paidActions.Clear();receivedRounds.Clear();
            cards.NativeActionBegan-=ActionBegan;cards.NativeActionResolved-=ActionResolved;scopes.Released-=Released;network.Ticked-=Tick;CloseNetwork();foreach(var a in active.Values.ToArray())End(a);declarations.Clear();
        }
    }
}
