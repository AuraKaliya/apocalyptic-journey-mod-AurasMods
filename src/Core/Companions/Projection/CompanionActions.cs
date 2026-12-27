using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private WireUnit? Initial(Partner partner,string owner)
        {
            if(Battle is not ScopeRef b)return null;
            string id=partner.InstanceId,def=partner.Id;
            if(!pendingUnits.TryGetValue((b,id),out var row)&&!replicas.TryGetValue((b,id),out row))return null;
            if(actors.TryGetValue((b,id),out var old)&&old.VerifiedReplica&&old.Data.Token==row.Token&&!ReferenceEquals(old.Model,null)&&!ReferenceEquals(old.Model,partner))
            {replicas.Remove((b,id));return null;}
            string writer=row.RoleCareer.Length>0&&row.RoleWriter.Length>0?row.RoleWriter:row.Owner;
            return row.Retired||row.Uncertain||writer!=owner||row.Definition!=def?null:row;
        }
        internal void InitialAttributes(Partner partner,string owner)
        {
            var row=Initial(partner,owner);if(native is not NativeCompanions n)return;
            if(row==null)
            {
                if(!scopes.IsAuthority)n.RememberUnboundPartner(partner);
                return;
            }
              if(row.RoleCareer.Length!=0)
              {
                  partner.MaxHp=partner.CurHp=row.Health;partner.Attack=row.Attack;partner.Defend=row.Defense;
                  partner.MaxActionCount=partner.ActionCount=0;
                  n.RoleAppearance(partner,row.RoleCareer,row.RoleModel);return;
              }
            n.Prepare(partner,row.CapturedForm?row.Species:null,new CompanionAttributes(row.Health,row.Attack,row.Defense,row.Actions),row.AbsoluteGrowth);
        }
        internal void BeforePartnerScripts(Partner partner,string owner)
        {
            if(Battle is not ScopeRef b)return;
            var state=snapshot(b);var live=state.IsSuccess?state.Value.Units.FirstOrDefault(u=>u.InstanceId==partner.InstanceId):null;
            if(live==null)return;
            var d=Initial(partner,owner);bool verified=d!=null&&!scopes.IsAuthority;
            if(d==null)
            {
                d=new WireUnit{Native=partner.InstanceId,Definition=partner.Id,Token=Hash(b.InstanceId,partner.InstanceId,Invariant(live.Unit.Generation)),
                    Owner=owner,Controller=owner,Team=CombatTeam.Players,Side=CombatTeam.Players,
                    Play=Combat.Cards.CombatCardService.CurrentPlayId??"",Step=Combat.Cards.CombatCardService.CurrentEffectStep??""};
            }
            Install(b,live.Unit,d);var actor=actors[(b,live.InstanceId)];actor.Model=partner;actor.VerifiedReplica=verified;
        }
        private Result<Unit> CheckControl(OwnerRef controller,CombatTeam side,int duration,CompanionTargetPolicy policy)
        {
            if(duration<1||duration>128||!Enum.IsDefined(typeof(CompanionTargetPolicy),policy)||side!=CombatTeam.Players&&side!=CombatTeam.Enemies||
                controller.Kind!=OwnerKind.Player||!Named(controller.Id))return Fail<Unit>(CoreErrorCode.InvalidInput,"Invalid controller, team, action duration or target policy.");
            return network?.CurrentMembership.Members.Contains(controller.Id)==true||controller.Equals(authority?.LocalPlayer)?Ok():
                Fail<Unit>(CoreErrorCode.SourceUnavailable,"The controller is not present in this room.");
        }
        private void ApplyControl(Actor a,OwnerRef controller,CombatTeam side,int duration,CompanionTargetPolicy policy,string? actualLease=null,string? sourceStep=null)
        {
            ClearControlMarker(a);
            a.Data.Controller=controller.Id;a.Data.Side=side;a.Data.ControlSlots=duration;a.Data.TargetPolicy=policy;
            a.Data.ControlLease=actualLease??Guid.NewGuid().ToString("N");a.Data.ControlOrigin=sourceStep??"";
            a.Data.Sequence=checked(a.Data.Sequence+1);
            if(native is NativeCompanions n&&n.TryUnit(a.Unit.InstanceId,out var u))ReviewIntent(u);
            if(actualLease==null)PublishControl(a);
        }
        private void PublishControl(Actor a)
        {
            ObserveUnit(a,"Control");dirty=true;network?.ProjectionsChanged();Diag.For(log, "companion.control")?.Write(
                ("unit", a.Unit.InstanceId), ("owner", a.Data.Owner), ("controller", a.Data.Controller),
                ("side", a.Data.Side), ("slots", a.Data.ControlSlots));
        }
        private Result<Unit> CheckForm(Actor a,CombatUnitRef source,BorrowedTraits traits,int duration)
        {
            if(source==null||!source.Battle.Equals(a.Unit.Battle)||Same(source,a.Unit)||duration<1||duration>128||traits==0||
                (traits&~(BorrowedTraits.Appearance|BorrowedTraits.Actions))!=0)return Fail<Unit>(CoreErrorCode.InvalidInput,"A distinct live donor and an explicit form duration are required.");
            var donor=Resolve(source,true);if(!donor.IsSuccess)return Result<Unit>.Failure(donor.Error);
            if(native is not NativeCompanions n||!n.TryUnit(source.InstanceId,out var model)||model==null||model.FightAction==null)return Fail<Unit>(CoreErrorCode.SourceUnavailable,"Donor appearance or action deck is unavailable.");
            var plan=NativeCompanions.FormPlan.Capture(model,traits);return plan.IsSuccess?Ok():Result<Unit>.Failure(plan.Error);
        }
        private void ApplyForm(Actor a,CombatUnitRef source,BorrowedTraits traits,int duration,string? sourceStep=null)
        {
            a.Data.FormOrigin=sourceStep??"";
            if(native is not NativeCompanions n||!n.TryUnit(a.Unit.InstanceId,out var obj)||!n.TryUnit(source.InstanceId,out var donor))throw new InvalidOperationException("The borrowed form or its recipient has retired.");
            var plan=Require(NativeCompanions.FormPlan.Capture(donor,traits));
            a.Borrowed?.Restore();a.Borrowed=null;a.AppliedForm="";
            a.Borrowed=new NativeCompanions.Form(n,obj,plan,traits);a.Data.Form=plan;
            a.Data.Borrowed=source.InstanceId;a.Data.BorrowDefinition=donor.Id;a.Data.Traits=traits;a.Data.FormSlots=duration;
            a.Data.Sequence=checked(a.Data.Sequence+1);a.AppliedForm=FormKey(a.Data);
            if((traits&BorrowedTraits.Actions)!=0)ReviewIntent(obj,borrowedFrom:donor);
            dirty=true;network?.ProjectionsChanged();
            if(FightManager.Instance?.isServer==true)FightManager.Instance.BroadcastActionIntent(obj);
            Diag.For(log, "companion.borrow")?.Write(
                ("unit", a.Unit.InstanceId), ("generation", a.Unit.Generation), ("donor", source.InstanceId),
                ("traits", traits), ("slots", duration));
        }
        private static string FormKey(WireUnit d)=>d.FormSlots==0?"":d.Form?.Version??"";
        private Result<Unit> CheckRelease(Actor a,CompanionExit reason,bool fromCarryCard=false)
        {
            if((reason==CompanionExit.Withdrawn||reason==CompanionExit.Replaced)&&PendingSetSettlement(a))
                return Fail<Unit>(CoreErrorCode.StaleRevision,"原精灵的装备效果仍在对账。");
            if(a.Data.CarryId.Length!=0&&reason==CompanionExit.Withdrawn&&!fromCarryCard)return Fail<Unit>(CoreErrorCode.NotAuthorized,"请使用本代精灵的收回实牌。");
            if(reason!=CompanionExit.Withdrawn&&reason!=CompanionExit.Replaced)return Fail<Unit>(CoreErrorCode.InvalidInput,"This exit reason is reserved for the native battle lifecycle.");
            return native is NativeCompanions n&&n.TryUnit(a.Unit.InstanceId,out var model)&&model is Partner p&&FightManager.Instance.patternManager.PatternList.Contains(p)?Ok():
                Fail<Unit>(CoreErrorCode.SourceUnavailable,"Only a live native partner may be withdrawn or replaced.");
        }
        private void Remove(Actor a,CompanionExit reason)
        {
            if(native is not NativeCompanions n||!n.TryUnit(a.Unit.InstanceId,out var o))throw new InvalidOperationException("The partner already left the native roster.");
            n.Withdraw(o,reason);if(!a.Data.Retired)FinishExit(a.Unit.Battle,a,reason,true);
        }
        internal void NativeRetired(Partner p,CompanionExit reason)
        {
            if(Battle is not ScopeRef b||!actors.TryGetValue((b,p.InstanceId),out var a)||a.Data.Retired||!ReferenceEquals(a.Model,p))return;
            if(scopes.IsAuthority){FinishExit(b,a,reason,true);return;}
            a.LocalRetired=true;a.Borrowed?.Restore(false);a.Borrowed=null;
        }
        [ThreadStatic] private static ActionSlot? activeSlot;
        [ThreadStatic] private static ActionCall? activeCall;
        internal sealed class ActionSlot
        {
            internal string IntentKey="";
            internal readonly CombatUnitRef Unit;internal readonly string Token;internal readonly long Number;
            internal readonly OwnerRef? Owner,Controller;internal readonly CombatTeam Team,Side;
            internal readonly CompanionTargetPolicy Policy;internal readonly bool Controlled;
            internal readonly long Version;internal readonly int Control,Form;internal readonly ActionSlot? Parent;
            internal IScriptExecutor? SkippedExecutor;
            internal string ControlLease="",FormLease="";internal bool Redirected,Claimed;
            internal string? ControlOrigin,FormOrigin;
            internal ObjectCard Card=null!;
            internal List<IStatusManager>? Targets;
            internal IReadOnlyDictionary<StatusManager,CombatTeam>? Sides;
            internal ActionSlot(CombatUnitRef unit,string token,long number,OwnerRef? owner,OwnerRef? controller,CombatTeam team,CombatTeam side,
                CompanionTargetPolicy policy,long version,int control,int form,ActionSlot? parent)
            {Unit=unit;Token=token;Number=number;Owner=owner;Controller=controller;Team=team;Side=side;Policy=policy;Version=version;Control=control;Form=form;Controlled=control>0;Parent=parent;}
        }
        internal sealed class ActionCall
        {
            internal readonly CompanionActionFact Fact;internal readonly ObjectCard Card;internal readonly List<IStatusManager>? Targets;
            internal readonly IReadOnlyDictionary<StatusManager,CombatTeam>? Sides;
            internal readonly ActionCall? Previous;internal readonly CompanionActionFact? PreviousFact;
            internal ActionCall(CompanionActionFact fact,ObjectCard card,List<IStatusManager>? targets,IReadOnlyDictionary<StatusManager,CombatTeam>? sides,ActionCall? parent,CompanionActionFact? prior)
            {Fact=fact;Card=card;Targets=targets;Sides=sides;Previous=parent;PreviousFact=prior;}
        }
        private readonly Dictionary<(ScopeRef,string),ActionWire> expectedReports=new Dictionary<(ScopeRef,string),ActionWire>();
        private Actor? ActorFor(OtherObj obj)
        {
            if(obj==null||Battle is not ScopeRef b||obj.Status==null)return null;
            if(actors.TryGetValue((b,obj.InstanceId),out var row)&&!row.Data.Retired&&!row.LocalRetired&&!row.Data.Uncertain&&ReferenceEquals(row.Model,obj))
            {ObserveControlMarker(row);return obj is Partner||row.Data.ControlSlots>0||row.Data.FormSlots>0?row:null;}
            if(obj is not Partner)return null;
            var state=snapshot(b);if(!state.IsSuccess)return null;
            var live=state.Value.Units.FirstOrDefault(x=>x.InstanceId==obj.InstanceId);
            if(live==null)return null;var managed=Resolve(live.Unit,true);return managed.IsSuccess?managed.Value:null;
        }
        internal ActionSlot? BeginActionSlot(OtherObj model,ObjectCard? card)
        {
            if(card==null||EnemyManager.Instance?.enemyList.Count==0)return null;
            var a=ActorFor(model);if(a==null)return null;
            var d=a.Data;var slot=new ActionSlot(a.Unit,d.Token,++a.LocalSlots,Player(d.Owner),Player(d.Controller),d.Team,d.Side,d.TargetPolicy,d.Sequence,d.ControlSlots,d.FormSlots,activeSlot);
            slot.ControlLease=d.ControlLease;slot.FormLease=FormKey(d);slot.Redirected=Redirected(d);slot.Card=card;
            slot.ControlOrigin=d.ControlSlots>0&&d.ControlOrigin.Length>0?d.ControlOrigin:null;
            slot.FormOrigin=d.FormSlots>0&&d.FormOrigin.Length>0?d.FormOrigin:null;
            if(slot.Redirected)
            {
                slot.Targets=ActionTargets(a,card,NativeFallback(model),slot.Side,slot.Policy);
                slot.Sides=FightManager.Instance.statuses.Values.Where(Alive).Distinct().ToDictionary(s=>s,EffectiveSide);
            }
            activeSlot=slot;
            BindDeclaredSlot(a,slot,card);
            if(d.AttachedToOwner&&model is Partner follower&&native is NativeCompanions host&&
                plannerCards.TryGetValue(card.dataConfig,out var intent)&&!intent.Definition.Wait)
                host.Focus(follower,intent.Definition.Type,card.dataConfig.scriptExecutor.Target as StatusManager);
            if(scopes.IsAuthority&&TempDataManager.Instance?.RoleStatusMap is { } map)
            {
                var owners=map.Where(k=>k.Value!=null&&k.Value.Contains(model.InstanceId)).Select(k=>k.Key).Distinct().ToArray();
                string definition=card.dataConfig.data["Id"],id=Hash(d.Token,Invariant(slot.Number),definition);
                if(owners.Length==1)
                {
                    expectedReports[(slot.Unit.Battle,id)]=new ActionWire{Id=id,Token=d.Token,Native=d.Native,Slot=slot.Number,Executor=owners[0],
                        Owner=d.Owner,Controller=d.Controller,Team=d.Team,Side=d.Side,Individual=d.Individual,Card=definition,Room=room,Membership=roomGeneration,
                        ControlOrigin=slot.ControlOrigin,FormOrigin=slot.FormOrigin,CheckTarget=slot.Redirected,Skipped=slot.Redirected&&slot.Targets==null,Target=slot.Targets?.FirstOrDefault()?.InstanceId??""};
                    OriginalRecordSlot?.Invoke(slot.Unit.Battle,id);
                    dirty=true;
                }
            }
            return slot;
        }
        internal void EndActionSlot(ActionSlot slot,bool completed)
        {
            activeSlot=slot.Parent;if(!completed||!actors.TryGetValue((slot.Unit.Battle,slot.Unit.InstanceId),out var a)||!Same(a.Unit,slot.Unit)||a.Data.Retired)return;
            if(!scopes.IsAuthority){if(slot.Form>0&&slot.FormLease==FormKey(a.Data))a.Borrowed?.ConsumeSlot();return;}
            var d=a.Data;bool changed=false,restored=false;
            if(slot.Control>0&&d.ControlSlots>0&&slot.ControlLease==d.ControlLease){changed=true;if(--d.ControlSlots==0){d.Controller=d.Owner;d.Side=d.Team;ClearControlMarker(a);restored=true;}}
            if(slot.Form>0&&d.FormSlots>0&&slot.FormLease==FormKey(d)){changed=true;a.Borrowed?.ConsumeSlot();if(--d.FormSlots==0){a.Borrowed?.Restore();a.Borrowed=null;a.AppliedForm="";d.Form=null;d.Borrowed="";d.BorrowDefinition="";}}
            if(changed){d.Sequence=checked(d.Sequence+1);if(restored)ObserveUnit(a,"Restored");if(a.Model!=null)ReviewIntent(a.Model);dirty=true;}
            else if(d.Sequence!=slot.Version&&a.Model!=null)ReviewIntent(a.Model);
        }
        private CombatTeam EffectiveSide(StatusManager status)
        {
            if(Battle is ScopeRef b&&actors.TryGetValue((b,status.InstanceId),out var actor)&&!actor.Data.Retired&&ReferenceEquals(actor.Model?.Status,status))return actor.Data.Side;
            return status.fatherObject is Enemy?CombatTeam.Enemies:CombatTeam.Players;
        }
        internal bool ConvertedToPlayerSide(StatusManager body)=>body.fatherObject is Enemy&&EffectiveSide(body)==CombatTeam.Players;
        private static CombatTeam NaturalSide(StatusManager status)=>status.fatherObject is Enemy?CombatTeam.Enemies:CombatTeam.Players;
        private static CombatTeam Opposite(CombatTeam side)=>side==CombatTeam.Players?CombatTeam.Enemies:CombatTeam.Players;
        private static bool Alive(StatusManager? s)=>s!=null&&s.fatherObject!=null&&s.CurHp>0&&s.state!=IStatusManager.State.Dead&&
            FightManager.Instance!=null&&FightManager.Instance.statuses.TryGetValue(s.InstanceId,out var current)&&ReferenceEquals(s,current);
        internal ActionCall? BeginCardAction(ObjectCard card,ref StatusManager target)
        {
            if(card?.status?.fatherObject is not OtherObj who)return null;
            var a=ActorFor(who);var slot=activeSlot;
            if(slot!=null&&(!ReferenceEquals(slot.Card,card)||slot.Claimed))slot=null;
            if(a==null&&slot!=null&&actors.TryGetValue((slot.Unit.Battle,slot.Unit.InstanceId),out var original)&&ReferenceEquals(original.Model,who)&&Same(original.Unit,slot.Unit))a=original;
            if(a==null)return null;
            if(slot!=null){if(Same(a.Unit,slot.Unit))slot.Claimed=true;else slot=null;}
            var d=a.Data;
            bool redirected=slot?.Redirected??Redirected(d);
            var chosen=slot!=null?slot.Targets:redirected?ActionTargets(a,card,target,d.Side,d.TargetPolicy):null;bool skip=redirected&&chosen==null;
            if(skip&&slot!=null)slot.SkippedExecutor=card.dataConfig.scriptExecutor;
            if(chosen?.FirstOrDefault() is StatusManager t)target=t;
            string executor=RoleTable.Instance?.Id??"";long sequence=slot?.Number??++a.LocalSlots;
            string factId=Hash(d.Token,Invariant(sequence),card.dataConfig.data["Id"]);
            if(!redirected&&slot?.IntentKey.Length>0&&intentWitnesses.TryGetValue((a.Unit.Battle,factId),out var declared)&&IntentFirst(a,declared) is StatusManager actual)target=actual;
            var fact=new CompanionActionFact(factId,a.Unit,slot!=null?slot.Owner:Player(d.Owner),slot!=null?slot.Controller:Player(d.Controller),
                slot?.Team??d.Team,slot?.Side??d.Side,d.Individual.Length>0?d.Individual:null,card.dataConfig.data["Id"],skip?null:target?.InstanceId,executor,skip)
                {ControlStep=slot!=null?slot.ControlOrigin:d.ControlSlots>0&&d.ControlOrigin.Length>0?d.ControlOrigin:null,
                 BorrowedStep=slot!=null?slot.FormOrigin:d.FormSlots>0&&d.FormOrigin.Length>0?d.FormOrigin:null};
            var sides=slot?.Sides??(redirected?FightManager.Instance.statuses.Values.Where(Alive).Distinct().ToDictionary(s=>s,EffectiveSide):null);
            var call=new ActionCall(fact,card,chosen,sides,activeCall,currentAction);activeCall=call;currentAction=fact;
            actions[(a.Unit.Battle,fact.ActionId)]=fact;RecordAction(a,fact,sequence);
            return call;
        }
        internal void RestoreActionTarget(ObjectCard card)
        {
            var call=activeCall;if(call==null||!ReferenceEquals(call.Card,card)||call.Targets==null)return;
            card.dataConfig.scriptExecutor.Object=new List<IStatusManager>(call.Targets);card.dataConfig.scriptExecutor.Target=call.Targets.FirstOrDefault();
        }
        internal void EndCardAction(ActionCall call)
        {activeCall=call.Previous;currentAction=call.PreviousFact;}
        internal static bool RenderAction(IScriptExecutor executor)=>!ReferenceEquals(activeSlot?.SkippedExecutor,executor);
    }
}
