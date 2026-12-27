using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Core.Companions.Collection;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private SessionAccess? authority;
        private CombatCardService? cards;
        private NetworkActionService? network;
        private INetworkActionApi? sender;
        private IDisposable? networkProjection;
        private Action<string> log=_=>{};
        private string commandPrefix="",room="";
        private readonly Dictionary<(ScopeRef,string),Actor> actors=new Dictionary<(ScopeRef,string),Actor>();
        private readonly Dictionary<(ScopeRef,string),CompanionActionFact> actions=new Dictionary<(ScopeRef,string),CompanionActionFact>();
        private readonly Dictionary<(ScopeRef,string,long),CompanionExitReceipt> exits=new Dictionary<(ScopeRef,string,long),CompanionExitReceipt>();
        private readonly Dictionary<(ScopeRef,string,string),(OwnerRef Owner,Result<CompanionLoadout> Result)> baselines=new Dictionary<(ScopeRef,string,string),(OwnerRef,Result<CompanionLoadout>)>();
        private readonly Dictionary<ScopeRef,CoreError> entryUnavailable=new Dictionary<ScopeRef,CoreError>();
        private readonly Dictionary<ScopeRef,string> saves=new Dictionary<ScopeRef,string>();
        private readonly Dictionary<(ScopeRef,string,string),string> previousDeployment=new Dictionary<(ScopeRef,string,string),string>();
        private readonly Dictionary<string,EffectRegistration> cardRules=new Dictionary<string,EffectRegistration>(StringComparer.Ordinal);
        private readonly Dictionary<(ScopeRef,string),PendingEffect> cardEffects=new Dictionary<(ScopeRef,string),PendingEffect>();
        private bool dirty,closed;
        private long roomGeneration;
        private long nextScan;
        [ThreadStatic] private static CompanionActionFact? currentAction;
        internal static CompanionActionFact? CurrentAction(CombatUnitRef executor)
            =>executor!=null&&currentAction!=null&&Same(executor,currentAction.Unit)?currentAction:null;
        private static bool Same(CombatUnitRef a,CombatUnitRef b)=>a.Battle.Equals(b.Battle)&&a.InstanceId==b.InstanceId&&a.Generation==b.Generation;
        private static T Require<T>(Result<T> r)=>r.IsSuccess?r.Value:throw new InvalidOperationException(r.Error.Message);
        private sealed class Actor
        {
            internal CombatUnitRef Unit=null!;internal WireUnit Data=null!;
            internal OtherPlayer? Seat;
            internal bool Admitting;
            internal OtherObj? Model;internal bool VerifiedReplica,LocalRetired;
            internal NativeCompanions.Form? Borrowed;
            internal IBuffItem? ControlMarker;
            internal string ControlMarkerId="";
            internal IBuffItem? CancelledMarker;
            internal string CancelledMarkerId="";
            internal StatusManager? CancelledMarkerBody;
            internal string AppliedForm="";internal long LocalSlots;
            internal string AppliedRole="";
        }
        private sealed class WireUnit
        {
            public string Token="",Native="",Definition="",Owner="",Controller="",Individual="",OriginIndividual="",Collection="",DeploymentRule="",Species="",Fingerprint="",Previous="",Play="",Step="",SourceCard="";
            public string Borrowed="",BorrowDefinition="",ExitId="",Detail="",ControlLease="";
            public string ControlOrigin="",FormOrigin="";
            public SortedDictionary<string,int> RoleSkillClock=new(StringComparer.Ordinal);
            public SortedDictionary<string,int>? SeatBuffs;
            public string RoleCareer="",RoleSource="",RoleModel="",RoleName="",RoleDeck="",RoleWriter="";
            public string CarryId="";
            public long Revision,Sequence;
            public int Health,Attack,Defense,Actions,ControlSlots,FormSlots,RoleMaximum;
            public IStatusManager.State RoleState;
            public CombatTeam Team,Side;
            public CompanionTargetPolicy TargetPolicy;
            public BorrowedTraits Traits;
            public bool CapturedForm,AttachedToOwner,Retired,Preparing,Uncertain;
            public bool AbsoluteGrowth;
            public int IntentEnergy,Initiative=100;
            public SortedDictionary<string,int> OpeningEffects=new(StringComparer.Ordinal);
            public SortedDictionary<string,string> OpeningSources=new(StringComparer.Ordinal);
            public int SetTurn;
            public long SetSettledThrough;
            public SetIntentRule[] SetActions=Array.Empty<SetIntentRule>();
            public SortedDictionary<string,int> SetCounters=new(StringComparer.Ordinal);
            public bool UseCarriedBody;
            public string IntentVariant="*",IntentDeckSource="";
            public string[] TrainedActions=Array.Empty<string>();
            public TrainingOffer? School;
            public int SchoolPending;
            public FrozenIntent[] PlannedIntents=Array.Empty<FrozenIntent>();
            public int IntentRemaining=-1;
            public IntentCarryState? IntentState;
            public CompanionExit Exit;
            public CompanionReturnStatus ReturnStatus;
            public CardZone? Destination;
            public CompanionReturnRule? Return;
            public NativeCompanions.FormPlan? Form;
            public IntentRow[] Intent=Array.Empty<IntentRow>();
        }
        private sealed class EffectRegistration
        {
            internal CompanionCardEffect Spec=null!;internal string Signature="";internal Revision Version;
            internal readonly HashSet<SessionAccess> Holders=new HashSet<SessionAccess>();
        }
        private sealed class PendingEffect
        {
            internal string Player="",Card="",Play="",Target="",Signature="";internal int Step;internal NetworkTicket? Ticket;internal long After;
            internal int Attempts;
        }
        private readonly Dictionary<(ScopeRef,string),WireUnit> pendingUnits=new Dictionary<(ScopeRef,string),WireUnit>();
        private readonly Dictionary<(ScopeRef,string),WireUnit> replicas=new Dictionary<(ScopeRef,string),WireUnit>();
        private readonly Dictionary<(ScopeRef,string),WireUnit> retiredUnits=new Dictionary<(ScopeRef,string),WireUnit>();

        internal void Configure(CompanionCollectionService collection,CombatCardService cardService,NetworkActionService transport,SessionAccess host,Action<string> write)
        {
            if(ReferenceEquals(network,transport))return;
            if(network!=null)throw new InvalidOperationException("Companion actions already have a transport.");
            collections=collection;cards=cardService;network=transport;log=write;authority=new SessionAccess(scopes,"Core/Companions","Battle",write);
            collection.BirthInventory=BirthInventory;collection.RestorePending=RestorePendingDraw;
            commandPrefix=authority.Provider.Value+"/";sender=network.Bind(authority);
            RegisterCommand<EndSeat>("EndSeat",CheckEndSeat,StageEndSeat);
            RegisterCommand<DeployRequest>("Deploy",CheckDeploy,StageDeploy);
            RegisterCommand<EffectRequest>("CompanionCard",CheckEffect,StageEffect);
            RegisterSetOwners();
            RegisterSchoolSurvey();
            RegisterCommand<GrowthSeat>("GrowthSeat",CheckGrowthSeat,StageGrowthSeat);
            RegisterCommand<PlayerBodyProof>("IntentPlayerBody",CheckIntentPlayer,StageIntentPlayer);
            RegisterCommand<WriteAnswer>("ConfirmIntentWrite",CheckOwnedWrite,StageOwnedWrite);
            RegisterCommand<ElementResult>("ConfirmElement",CheckElementReply,StageElementReply);
            RegisterCommand<SchoolContact>("SchoolContact",CheckSchoolContact,StageSchoolContact);
            RegisterCommand<ShieldAnswer>("SchoolShield",CheckShieldAnswer,StageShieldAnswer);
            RegisterCommand<CarryOffer>("CarryEntry",CheckCarryOffer,StageCarryOffer);
            RegisterCommand<CarryApplied>("CarryApplied",CheckCarryApplied,StageCarryApplied);
            RegisterCommand<ReturnAnswer>("CardReturn",CheckReturn,StageReturn);
            RegisterCommand<ActionWire>("CompanionActionFact",CheckReport,StageReport);
            networkProjection=network.RegisterMemberProjection("Companions.Battle.v1",PublishBattle,ReceiveBattle);
            scopes.Changed+=ScopeChanged;network.Ticked+=BattleTick;network.MembershipChanged+=MembershipChanged;
            cards.ValidateUse=ValidateRolePlay;
            cards.PlayerRequestedEnd+=StopMySeat;
            cards.CaptureCompanionSource=CaptureCompanion;cards.CaptureCompanionGrant=CaptureGrantStep;
            cards.TargetedEffectResolved+=CardResolved;MembershipChanged(network.CurrentMembership);
        }
        private void RegisterCommand<T>(string name,Func<NetworkActionContext<T>,Result<Unit>> check,Func<IStagingContext,NetworkActionContext<T>,Result<string>> execute)
            =>Require(sender!.RegisterNetworkAction(new NetworkActionSpec(name,1,ScopeKind.Battle,NetworkInitiator.RoomMember,"Companions."+name+".Validate.v1","Companions."+name+".Apply.v1","Companions.Battle.v1"),check,execute));
        internal ICompanionBattleApi BindBattle(SessionAccess access)=>new BattleApi(this,access);
        private void CloseDevelopment()
        {
            (native as NativeCompanions)?.ResetSeatWait();pendingStops.Clear();replicaRetries.Clear();
            closed=true;scopes.Changed-=ScopeChanged;
            if(cards!=null){cards.PlayerRequestedEnd-=StopMySeat;cards.ValidateUse=null;cards.TargetedEffectResolved-=CardResolved;cards.CaptureCompanionSource=null;cards.CaptureCompanionGrant=null;}
            if(network!=null){network.Ticked-=BattleTick;network.MembershipChanged-=MembershipChanged;}
            networkProjection?.Dispose();
            foreach(var row in actors.Values){ClearControlMarker(row);row.Borrowed?.Restore(false);}
            battleCardSources.Clear();localCardSources.Clear();
            liveEncounters.Clear();originalGrowthFields.Clear();verifiedEncounters.Clear();growthTickets.Clear();growthJoined.Clear();ownVerdicts.Clear();dirtyEncounters.Clear();growthArchive.Clear();scannedGrowth.Clear();
            damagedGrowth.Clear();damagedGrowthFiles.Clear();
            parties.Clear();writtenParties.Clear();readParties.Clear();failedPartyReads.Clear();paidParties.Clear();
            foreach(var a in actors.Values)ReleaseSeat(a);
            setStates.Clear();actors.Clear();actions.Clear();pendingUnits.Clear();replicas.Clear();retiredUnits.Clear();cardEffects.Clear();exits.Clear();
            paidGrants.Clear();localRoleInputs.Clear();roleOffers.Clear();roleDecks.Clear();stoppedSeats.Clear();ownedSeats.Clear();observedRoleTurns.Clear();roleCompletions.Clear();
            localCarries.Clear();carrySeats.Clear();carryPayments.Clear();
            baselines.Clear();entryUnavailable.Clear();saves.Clear();previousDeployment.Clear();developmentRules.Clear();cardRules.Clear();replies.Clear();issued.Clear();
            originalTargets.Clear();pendingReports.Clear();reports.Clear();reportTickets.Clear();usedCards.Clear();expectedReports.Clear();witnesses.Clear();reportExpiry.Clear();
            authority?.Close();network=null;authority=null;
            cardTargets.Clear();intentBodies.Clear();intentPlayerProofs.Clear();
        }
        private void CloseBattleState(ScopeRef s)
        {
            CloseIntentPlayers(s);CloseIntentWrites(s);CloseSchool(s);
            foreach(var k in cardTargets.Keys.Where(k=>k.Battle.Equals(s)).ToArray())cardTargets.Remove(k);
            if(s.Kind==ScopeKind.Adventure){pinnedTeams.RemoveWhere(k=>k.Scope.Equals(s));saves.Remove(s);return;}
            if(s.Kind!=ScopeKind.Battle)return;
            ClearSetOwners(s);
            ClearRoleBattle(s);
            CloseIntentDecks(s);
            ClearCarryCards(s);
            CloseGrowth(s);
            foreach(var k in battleCardSources.Keys.Where(k=>k.Scope.Equals(s)).ToArray())battleCardSources.Remove(k);
            foreach(var k in localCardSources.Keys.Where(k=>k.Scope.Equals(s)).ToArray())localCardSources.Remove(k);
            foreach(var k in actors.Keys.Where(k=>k.Item1.Equals(s)).ToArray())
            {
                var a=actors[k];ClearControlMarker(a);if(!a.Data.Retired)FinishExit(s,a,CompanionExit.BattleEnded,false);a.Borrowed?.Restore(false);ReleaseSeat(a);actors.Remove(k);
            }
            foreach(var k in actions.Keys.Where(k=>k.Item1.Equals(s)).ToArray())actions.Remove(k);
            foreach(var k in baselines.Keys.Where(k=>k.Item1.Equals(s)).ToArray())baselines.Remove(k);
            foreach(var k in previousDeployment.Keys.Where(k=>k.Item1.Equals(s)).ToArray())previousDeployment.Remove(k);
            foreach(var k in pendingUnits.Keys.Where(k=>k.Item1.Equals(s)).ToArray())pendingUnits.Remove(k);
            foreach(var k in replicas.Keys.Where(k=>k.Item1.Equals(s)).ToArray())replicas.Remove(k);
            foreach(var k in retiredUnits.Keys.Where(k=>k.Item1.Equals(s)).ToArray())retiredUnits.Remove(k);
            foreach(var k in cardEffects.Keys.Where(k=>k.Item1.Equals(s)).ToArray())cardEffects.Remove(k);
            foreach(var k in replies.Keys.Where(k=>k.Item1.Equals(s)).ToArray())replies.Remove(k);
            foreach(var k in reports.Keys.Where(k=>k.Item1.Equals(s)).ToArray())reports.Remove(k);
            foreach(var k in pendingReports.Keys.Where(k=>k.Item1.Equals(s)).ToArray())pendingReports.Remove(k);
            foreach(var k in reportTickets.Keys.Where(k=>k.Item1.Equals(s)).ToArray())reportTickets.Remove(k);
            foreach(var k in expectedReports.Keys.Where(k=>k.Item1.Equals(s)).ToArray())expectedReports.Remove(k);
            foreach(var k in witnesses.Keys.Where(k=>k.Item1.Equals(s)).ToArray())witnesses.Remove(k);
            foreach(var k in reportExpiry.Keys.Where(k=>k.Item1.Equals(s)).ToArray())reportExpiry.Remove(k);
            foreach(var k in issued.Keys.Where(k=>k.Item1.Equals(s)).ToArray())issued.Remove(k);
            entryUnavailable.Remove(s);usedCards.RemoveWhere(k=>k.Item1.Equals(s));
            originalTargets.Clear();(native as NativeCompanions)?.EndBattle();
        }
        private Result<string> AdventureKey(ScopeRef adventure)
        {
            if(adventure.Kind!=ScopeKind.Adventure||!scopes.IsLive(adventure))return Fail<string>(CoreErrorCode.ScopeClosed,"A live adventure is required.");
            if(scopes.IsAuthority)
            {
                var host=network?.CurrentMembership.HostMember;
                if(!Named(host))return Fail<string>(CoreErrorCode.SourceUnavailable,"正在等待房主存档身份。");
                var save=GameSaveManager.GetNowSave();if(save!=null&&Named(save.Name)&&Named(save.CreatedTime))
                    return Result<string>.Success(Hash(host!,save.Name,save.CreatedTime));
            }
            return saves.TryGetValue(adventure,out var key)?Result<string>.Success(key):Fail<string>(CoreErrorCode.SourceUnavailable,"The authoritative save identity is not available.");
        }
        private ScopeRef? Adventure(ScopeRef battle)=>scopes.OfKind(ScopeKind.Adventure).Where(a=>scopes.Contains(a,battle)).Cast<ScopeRef?>().SingleOrDefault();
        private ScopeRef? Battle=>scopes.OfKind(ScopeKind.Battle).Cast<ScopeRef?>().SingleOrDefault();
        private void MembershipChanged(NetworkMembership m)
        {
            if(room==m.RoomId&&roomGeneration==m.Generation&&m.Connected)return;
            if(room.Length!=0&&(!m.Connected||room!=m.RoomId))
            {
                foreach(var b in scopes.OfKind(ScopeKind.Battle))CloseBattleState(b);
                saves.Clear();
            }
            setStates.Clear();
            foreach(var actor in actors.Values)actor.Data.SetSettledThrough=0;
            room=m.Connected?m.RoomId:"";roomGeneration=m.Generation;nextScan=0;
            if(m.Connected&&m.IsHost)
                foreach(var a in actors.Values.Where(a=>a.Data.ControlSlots>0&&!m.Members.Contains(a.Data.Controller)&&
                    !(LiveControllerSeat(a.Unit.Battle,a.Data.Controller) is {} seat&&m.Members.Contains(seat.Data.Owner))).ToArray())
                    ReleaseControl(a);
        }
        private void ScopeChanged(ScopeChange c)
        {if(c.Kind==ScopeChangeKind.Opened&&c.Scope.Kind==ScopeKind.Battle)CaptureEntry(c);}
        private void CaptureEntry(ScopeChange change)
        {
            using var timing=Diag.Time(log,"battle.open.companions");
            var battle=change.Scope;
            if(entryUnavailable.ContainsKey(battle))return;
            CoreError Missing(string reason)=>new CoreError(CoreErrorCode.SourceUnavailable,reason);
            entryUnavailable[battle]=Missing("The deployment rule was not present at the native battle entry.");
            if(change.Source=="Hosting.AttachBattle")
            {entryUnavailable[battle]=Missing("The runtime attached after this native battle had already started.");return;}
            if(authority==null||!authority.HasLocalPlayer||network?.CurrentMembership.LocalMember!=authority.LocalPlayer.Id||Adventure(battle) is not ScopeRef adventure)
            {entryUnavailable[battle]=Missing("The owner or adventure identity was unavailable at native battle entry.");return;}
            var save=AdventureKey(adventure);if(!save.IsSuccess){entryUnavailable[battle]=save.Error;return;}
            var owner=authority.LocalPlayer;
            try{OpenGrowthEncounter(battle,save.Value);}catch(Exception e){GrowthIssue(e);}
            foreach(var rule in developmentRules.Values.Select(r=>r.Registration).Where(r=>r.Rule.Kind==CompanionRuleKind.Deployment))
            {
                string collection=rule.Rule.Collection;
                var pinned=PinRoster(adventure,collection,save.Value);
                if(!pinned.IsSuccess){entryUnavailable[battle]=pinned.Error;continue;}
                var file=collections!.DevelopmentFile(authority,collection,false);
                // Selection, training and all equipment must come from the same original document revision.
                var load=!file.IsSuccess?Result<CompanionLoadout>.Failure(file.Error):file.Value.ReadDevelopment(collection,doc=>
                {
                    CaptureGrowthParty(battle,save.Value,owner,rule,doc);
                    if(CompanionRosters.Selected(doc,collections.CarryCapacity(collection),save.Value) is not string selected)return Result<CompanionLoadout>.Failure(Missing("No individual was selected at native battle entry."));
                    if(!CompanionRosters.CanDeploy(doc,collections.CarryCapacity(collection),save.Value,selected))
                        return Result<CompanionLoadout>.Failure(Missing("本局原选个体未占用携带位，等待玩家调整下一次出战。"));
                    var selectedLoadout=Loadout(collection,owner,selected,rule.Id,doc);
                    if(selectedLoadout.IsSuccess&&CarryPair(selectedLoadout.Value.DeploymentRule,out var pair,out _)&&pair.Spec.OpeningBlessing==null)
                        FreezeCarryEntry(battle,save.Value,owner,selectedLoadout.Value);
                    return selectedLoadout;
                });
                baselines[(battle,collection,rule.Id)]=(owner,load);
                if(load.IsSuccess)Diag.For(log, "companion.entry-loadout")?.Write(
                    ("battle", battle.InstanceId), ("owner", owner.Id), ("individual", load.Value.Individual),
                    ("fingerprint", load.Value.Fingerprint));
                else Diag.For(log, "companion.entry-unavailable")?.Write(
                    ("battle", battle.InstanceId), ("owner", owner.Id), ("rule", rule.Id),
                    ("reason", load.Error.Message));
            }
            try{JoinForGrowth(battle,save.Value,owner.Id);}catch(Exception e){GrowthIssue(e);}
        }
        private static OwnerRef? Player(string id)=>id.Length==0?(OwnerRef?)null:new OwnerRef(OwnerKind.Player,id);
        private bool HasState(CombatUnitRef id)=>actors.TryGetValue((id.Battle,id.InstanceId),out var a)&&Same(id,a.Unit)&&!a.Data.Retired&&
            (a.Data.ControlSlots>0||a.Data.FormSlots>0);
        private CompanionProjection Presentation(CombatUnitSnapshot unit,string definition,CompanionProjection? old)
        {
            if(actors.TryGetValue((unit.Unit.Battle,unit.InstanceId),out var row)&&Same(row.Unit,unit.Unit)&&!row.Data.Retired)
                return Projection(row);
            return new CompanionProjection(unit.Unit,definition,old?.Owner??unit.Owner,unit.Owner,old?.Origin,old?.CreatedBy);
        }
        private CompanionProjection Projection(Actor a)
        {
            var d=a.Data;
            return new CompanionProjection(a.Unit,d.Definition,Player(d.Owner),Player(d.Controller),new CompanionOrigin(d.Individual.Length>0?d.Individual:d.OriginIndividual.Length>0?d.OriginIndividual:null,
                d.Play.Length==0?null:d.Play,d.Step.Length==0?null:d.Step),new OperationId(d.Token));
        }
        private Result<Actor> Resolve(CombatUnitRef unit,bool create)
        {
            if(unit==null||unit.Battle.Kind!=ScopeKind.Battle||!scopes.IsLive(unit.Battle))return Fail<Actor>(CoreErrorCode.ScopeClosed,"The original battle has ended.");
            var state=snapshot(unit.Battle);if(!state.IsSuccess)return Result<Actor>.Failure(state.Error);
            var live=state.Value.Units.FirstOrDefault(u=>Same(u.Unit,unit)&&!u.Dead&&u.CurHp>0);
            if(live==null)return Fail<Actor>(CoreErrorCode.SourceUnavailable,"The original unit generation has retired.");
            if(actors.TryGetValue((unit.Battle,unit.InstanceId),out var row)&&Same(row.Unit,unit))
            {
                if(row.Data.Uncertain)return Fail<Actor>(CoreErrorCode.NeedsReconciliation,"This native entry was interrupted after it began.");
                if(row.LocalRetired||row.Data.Retired)return Fail<Actor>(CoreErrorCode.SourceUnavailable,"The original native unit has already left.");
                return Result<Actor>.Success(row);
            }
            if(!create||native is not NativeCompanions n||!n.TryUnit(unit.InstanceId,out var other))return Fail<Actor>(CoreErrorCode.SourceUnavailable,"This unit has no live native companion action surface.");
            var d=new WireUnit{Token=Guid.NewGuid().ToString("N"),Native=unit.InstanceId,Definition=other.Id,Team=live.Team,Side=live.Team,
                Owner=live.Team==CombatTeam.Enemies?"":live.Owner?.Id??""};d.Controller=d.Owner;
            row=new Actor{Unit=live.Unit,Data=d,Model=other};actors[(unit.Battle,unit.InstanceId)]=row;return Result<Actor>.Success(row);
        }
        private void Install(ScopeRef battle,CombatUnitRef unit,WireUnit data)
        {
            if(actors.TryGetValue((battle,unit.InstanceId),out var previous)&&Same(previous.Unit,unit)&&previous.Data.Token==data.Token){bool changed=previous.Data.Controller!=data.Controller||previous.Data.Side!=data.Side;previous.Data=data;if(changed)ObserveUnit(previous,data.ControlSlots==0?"Restored":"Control");return;}
            previous?.Borrowed?.Restore(false);
            var actor=new Actor{Unit=unit,Data=data};
            if(native is NativeCompanions n&&n.TryUnit(data.Native,out var model))actor.Model=model;
            actors[(battle,unit.InstanceId)]=actor;ObserveUnit(actor,"Joined");dirty=true;
        }
        private Result<StepId> StageChange(SessionAccess actor,IStagingContext stage,CombatUnitRef unit,string action,Func<Actor,Result<Unit>> validate,Action<Actor> execute)
        {
            if(stage==null||unit==null||!stage.Scope.Equals(unit.Battle))return Fail<StepId>(CoreErrorCode.InvalidInput,"The transaction must name the unit's battle.");
            if(!actor.IsAuthority)return Fail<StepId>(CoreErrorCode.NotAuthorized,"The host owns battle projections.");
            Result<Unit> Check(){var a=Resolve(unit,true);return a.IsSuccess?validate(a.Value):Result<Unit>.Failure(a.Error);}
            var pre=Check();if(!pre.IsSuccess)return Result<StepId>.Failure(pre.Error);
            return operations.StageNativeStep(actor,stage,"companion/"+action+"/"+unit.InstanceId,Check,()=>{execute(Require(Resolve(unit,true)));dirty=true;});
        }
        private sealed partial class BattleApi:ICompanionBattleApi
        {
            private readonly CompanionProjectionService w;private readonly SessionAccess actor;
            internal BattleApi(CompanionProjectionService world,SessionAccess actor){w=world;this.actor=actor;}
            public Result<CompanionLoadout> GetEntryLoadout(ScopeRef battle,string c,string rule)
            {
                var check=actor.CheckRead(battle);if(!check.IsSuccess)return Result<CompanionLoadout>.Failure(check.Error);
                if(w.baselines.TryGetValue((battle,c,rule),out var entry))
                    return actor.HasLocalPlayer&&entry.Owner.Equals(actor.LocalPlayer)?entry.Result:Fail<CompanionLoadout>(CoreErrorCode.NotAuthorized,"The native entry observation belongs to another player.");
                return w.entryUnavailable.TryGetValue(battle,out var missing)?Result<CompanionLoadout>.Failure(missing):
                    Fail<CompanionLoadout>(CoreErrorCode.SourceUnavailable,"No original native battle-entry observation is available.");
            }
            public Result<IReadOnlyList<CompanionDeployment>> GetDeployments(ScopeRef battle)
            {
                var check=actor.CheckRead(battle);if(!check.IsSuccess)return Result<IReadOnlyList<CompanionDeployment>>.Failure(check.Error);
                return Result<IReadOnlyList<CompanionDeployment>>.Success(w.actors.Values.Where(a=>a.Unit.Battle.Equals(battle)&&!a.Data.Retired&&a.Data.Individual.Length>0)
                    .Select(a=>new CompanionDeployment(a.Data.Token,a.Data.Previous.Length==0?null:a.Data.Previous,a.Data.Fingerprint,a.Data.Collection,a.Data.Individual,
                        a.Data.Revision,w.Projection(a)){SetStatuses=ReadSetStatuses(a.Data),RoleSkillCooldowns=new System.Collections.ObjectModel.ReadOnlyDictionary<string,int>(new SortedDictionary<string,int>(a.Data.RoleSkillClock,StringComparer.Ordinal))}).ToArray());
            }
            public Result<CompanionIntent> GetUnitIntent(CombatUnitRef unit)
            {
                if(unit==null)return Fail<CompanionIntent>(CoreErrorCode.InvalidInput,"A unit is required.");
                var ok=actor.CheckRead(unit.Battle);if(!ok.IsSuccess)return Result<CompanionIntent>.Failure(ok.Error);
                var row=w.Resolve(unit,true);if(!row.IsSuccess)return Result<CompanionIntent>.Failure(row.Error);
                if(w.native is not NativeCompanions n||!n.TryUnit(unit.InstanceId,out var model))return Fail<CompanionIntent>(CoreErrorCode.SourceUnavailable,"Native intent is unavailable.");
                var d=row.Value.Data;var queue=model.FightAction.CaptureIntent();
                return Result<CompanionIntent>.Success(new CompanionIntent(unit,Player(d.Owner),Player(d.Controller),d.Team,d.Side,d.ControlSlots,
                    queue.CardIds,queue.ObjectIds.SelectMany(t=>t).Concat(queue.TargetIds).Where(NamedId).Distinct(),d.Borrowed.Length==0?null:d.Borrowed,
                    d.FormSlots,d.FormSlots>0?d.Traits:0){ControlStep=d.ControlSlots>0&&d.ControlOrigin.Length>0?d.ControlOrigin:null,
                    BorrowedStep=d.FormSlots>0&&d.FormOrigin.Length>0?d.FormOrigin:null});
            }
            public Result<IReadOnlyList<CompanionActionFact>> GetActionHistory(ScopeRef battle)
            {
                var check=actor.CheckRead(battle);return check.IsSuccess?Result<IReadOnlyList<CompanionActionFact>>.Success(w.actions.Where(k=>k.Key.Item1.Equals(battle)).Select(k=>k.Value).ToArray()):Result<IReadOnlyList<CompanionActionFact>>.Failure(check.Error);
            }
            public Result<StepId> RequestUnitControl(IStagingContext tx,CombatUnitRef unit,OwnerRef controller,CombatTeam side,int duration,CompanionTargetPolicy policy)
                =>w.StageChange(actor,tx,unit,"control",a=>w.CheckControl(controller,side,duration,policy),a=>w.ApplyControl(a,controller,side,duration,policy));
            public Result<StepId> BorrowForm(IStagingContext tx,CombatUnitRef unit,CombatUnitRef source,BorrowedTraits traits,int duration)
                =>w.StageChange(actor,tx,unit,"borrow",a=>w.CheckForm(a,source,traits,duration),a=>w.ApplyForm(a,source,traits,duration));
            public Result<StepId> ReleaseUnit(IStagingContext tx,CombatUnitRef unit,CompanionExit reason)
                =>w.StageChange(actor,tx,unit,"release",a=>w.CheckRelease(a,reason),a=>w.Remove(a,reason));
            public Result<CompanionExitReceipt> GetRelease(CombatUnitRef unit)
            {
                if(unit==null)return Fail<CompanionExitReceipt>(CoreErrorCode.InvalidInput,"A unit is required.");
                var ok=actor.CheckRead(actor.Runtime);if(!ok.IsSuccess)return Result<CompanionExitReceipt>.Failure(ok.Error);
                return w.exits.TryGetValue((unit.Battle,unit.InstanceId,unit.Generation),out var e)?Result<CompanionExitReceipt>.Success(e):
                    Fail<CompanionExitReceipt>(CoreErrorCode.SourceUnavailable,"The original generation has no exit receipt.");
            }
            private static bool NamedId(string s)=>!string.IsNullOrEmpty(s);
        }
    }
}
