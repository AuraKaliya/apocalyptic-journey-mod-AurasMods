using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Core.Combat.Careers;
using Aura.Core.Combat.Effects;
using Aura.Core.Hosting.Modules;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Companions
{
    internal sealed partial class FamiliarSelectionService
    {
        private sealed class BattleDeclaration
        {
            internal readonly FamiliarBattleRule Rule;
            internal readonly string Signature,Key,Partner;
            internal readonly long Revision;
            internal readonly HashSet<SessionAccess> Owners=new HashSet<SessionAccess>();
            internal BattleDeclaration(FamiliarBattleRule rule,string key,string partner,string signature,long revision)
            {Rule=rule;Key=key;Partner=partner;Signature=signature;Revision=revision;}
        }
        private sealed class OriginalFamiliar
        {
            internal string Member="",Partner="",Choice="";
            internal StatusManager? Body;
            internal readonly List<OpeningBinding> OriginalTraining=new();
            internal readonly Dictionary<(string Binding,string Buff),string> OpeningSources=new();
            internal readonly Dictionary<string,TrainingLoadout> OpeningLoadouts=new(StringComparer.Ordinal);
            internal readonly HashSet<string> OpenedBenefits=new(StringComparer.Ordinal);
            internal readonly Dictionary<string,int> OpeningChoices=new(StringComparer.Ordinal);
            internal bool OpeningExpired;
            internal readonly HashSet<string> OfferedMarkers=new HashSet<string>(StringComparer.Ordinal);
            internal readonly List<BattleDeclaration> AtOpening=new List<BattleDeclaration>();
        }
        private sealed class FamiliarFight
        {
            internal ScopeRef Scope;
            internal FightManager Original=null!;
            internal FightUnit? Ending;
            internal SaveInfo Save=null!;
            internal readonly List<OriginalFamiliar> Party=new List<OriginalFamiliar>();
        }
        private readonly Dictionary<string,BattleDeclaration> battleRules=new Dictionary<string,BattleDeclaration>(StringComparer.Ordinal);
        private readonly Dictionary<ScopeRef,FamiliarFight> familiarFights=new Dictionary<ScopeRef,FamiliarFight>();
        private CombatCardService battleCards=null!;
        private CombatEffectsService battleEffects=null!;
        private CareerRuleService benefits=null!;
        private CompanionProjectionService controllers=null!;
        private long battleRevision;

        internal void ConfigureBattle(CombatCardService cards,CombatEffectsService effects,CompanionProjectionService companions,CareerRuleService careers)
        {battleCards=cards;battleEffects=effects;controllers=companions;benefits=careers;}
        private void AttachBattle()
        {
            AttachPaidOrigins();
            AttachStatusPrograms();
            AttachOriginalAttacks();
            AttachOwnerRecovery();
            AttachFamiliarRescue();AttachFamiliarSettlement();AttachFamiliarHits();AttachPaidHands();scopes.Changed+=OpenFamiliarBattle;scopes.Released+=ReleaseFamiliarBattle;
            network.Ticked+=PumpStatusBenefits;battleEffects.OriginalEnemyRetiring+=FamiliarEnemyRetiring;scopes.Released+=CloseStatusBenefits;
            benefits.OriginalStatusLimit=OriginalStatusLimit;scopes.Released+=CloseStatusLimit;
            network.Ticked+=ReconcileBattleMarkers;battleEffects.OriginalStatusStarted+=BeginFamiliarStatus;
        }
        private void DisposeBattle()
        {
            DetachStatusPrograms();
            DetachOriginalAttacks();
            DetachDefeatCounters();
            DetachOwnerRecovery();
            scopes.Changed-=OpenFamiliarBattle;scopes.Released-=ReleaseFamiliarBattle;
            network.Ticked-=ReconcileBattleMarkers;battleEffects.OriginalStatusStarted-=BeginFamiliarStatus;
            network.Ticked-=PumpStatusBenefits;battleEffects.OriginalEnemyRetiring-=FamiliarEnemyRetiring;scopes.Released-=CloseStatusBenefits;statusRules.Clear();pendingStatus.Clear();statusRoundClaims.Clear();
            benefits.OriginalStatusLimit=null;scopes.Released-=CloseStatusLimit;statusLimits.Clear();
            DetachPaidOrigins();
            DetachPaidHands();DetachFamiliarHits();DetachFamiliarRescue();familiarFights.Clear();battleRules.Clear();
        }
        private void ReleaseFamiliarBattle(ScopeRef scope)=>familiarFights.Remove(scope);
        private void OpenFamiliarBattle(ScopeChange change)
        {
            if(change.Kind!=ScopeChangeKind.Opened||change.Scope.Kind!=ScopeKind.Battle||change.Source!="Fight_Start.Init"||
                !Mirror.NetworkServer.active||FightManager.Instance is not FightManager fight||fight.IsFake)return;
            var save=GameSaveManager.GetNowSave();if(save?.GameVars==null||save.roleTable==null)return;
            var field=new FamiliarFight{Scope=change.Scope,Original=fight,Save=save};
            foreach(var p in save.roleTable.ToArray())
            {
                if(p.Value?.Id!=p.Key)continue;
                try
                {
                    var original=Stored(save,p.Key)??OpeningCandidate(save,p.Value,field.Original);
                    if(original==null)continue;
                    var signed=new OriginalFamiliar{Member=p.Key,Partner=original.Partner,Choice=original.Operation};
                    FreezeOpeningBindings(signed,original);
                    signed.AtOpening.AddRange(battleRules.Values.Where(d=>d.Partner==original.Partner).OrderBy(d=>d.Key,StringComparer.Ordinal));
                    if(fight.statuses!=null&&fight.statuses.TryGetValue(p.Key,out var unit))signed.Body=unit;
                    field.Party.Add(signed);
                }
                catch(Exception error){Report(p.Key,error.GetBaseException().Message);}
            }
            familiarFights.Add(change.Scope,field);ReconcileBattleMarkers();
        }
        private bool CurrentBattle(FamiliarFight field)=>scopes.IsLive(field.Scope)&&battleCards.Current.Equals(field.Scope)&&
            ReferenceEquals(FightManager.Instance,field.Original)&&!field.Original.IsFake&&ReferenceEquals(GameSaveManager.GetNowSave(),field.Save);
        private CareerRuleService.OriginalBody? OriginalReceiver(FamiliarFight field,OriginalFamiliar owner,BattleDeclaration declaration)
        {
            if(!CurrentBattle(field)||!field.Save.roleTable.TryGetValue(owner.Member,out var original)||original?.Id!=owner.Member||
                Stored(field.Save,owner.Member) is not Selection confirmed||confirmed.Operation!=owner.Choice||confirmed.Partner!=owner.Partner)return null;
            var receiver=benefits.CaptureBenefitBody(field.Scope,owner.Member,declaration.Key);
            if(receiver==null||receiver.Body.CurHp<=0||receiver.Body.state==IStatusManager.State.Dead)return null;
            owner.Body??=receiver.Body;
            return ReferenceEquals(owner.Body,receiver.Body)?receiver:null;
        }
        private void ReconcileBattleMarkers()
        {
            if(battleCards.Current is not ScopeRef scope||!familiarFights.TryGetValue(scope,out var fight)||!CurrentBattle(fight))return;
            foreach(var owner in fight.Party)
                try{IssueOpeningTraining(fight,owner);}
                catch(Exception issue){Report(owner.Member,"training-opening "+issue.GetBaseException().Message);}
            foreach(var owner in fight.Party)
            foreach(var rule in owner.AtOpening)
            {
                if(owner.OfferedMarkers.Contains(rule.Key))continue;
                var original=OriginalReceiver(fight,owner,rule);if(original==null)continue;
                string start=Hash("familiar/open",scope.InstanceId,owner.Choice,rule.Key,rule.Signature);
                try{if(benefits.DeliverStatus(original,rule.Rule.Marker,1,start))owner.OfferedMarkers.Add(rule.Key);}
                catch(Exception error){Report(owner.Member,"opening "+rule.Key+" "+error.GetBaseException().Message);}
            }
        }
        private void BeginFamiliarStatus(OriginalStatusResolution original)
        {
            var fact=original.Settlement;var target=fact.Target;string source=fact.Source.DefinitionId;
            if(original.Holder.fatherObject is not Enemy||!familiarFights.TryGetValue(target.Battle,out var fight)||!CurrentBattle(fight)||
                !fight.Original.statuses.TryGetValue(target.InstanceId,out var body)||!ReferenceEquals(body,original.Holder)||
                controllers.RecordTargetSide(target,CombatTeam.Enemies)!=CombatTeam.Enemies)return;
            var active=battleRules.Values.Where(r=>r.Rule.Effects.Any(e=>e.SourceStatus==source)).OrderBy(r=>r.Key,StringComparer.Ordinal).ToArray();
            var grants=new List<OriginalGrant>();
            foreach(var owner in fight.Party)
            foreach(var declaration in active)
            {
                if(owner.Partner!=declaration.Partner)continue;
                var receiver=OriginalReceiver(fight,owner,declaration);if(receiver==null)continue;
                var opening=owner.AtOpening.FirstOrDefault(r=>r.Key==declaration.Key&&r.Rule.Marker==declaration.Rule.Marker);
                if(opening==null)continue;
                string marker=Hash("familiar/open",fight.Scope.InstanceId,owner.Choice,opening.Key,opening.Signature);
                if(!benefits.HasDeliveredStatus(receiver,opening.Rule.Marker,marker))continue;
                string order=Hash("familiar/status",receiver.Seat,receiver.Player,owner.Choice,fact.Operation.Value,fact.Step.Value,declaration.Signature);
                foreach(var effect in declaration.Rule.Effects.Where(e=>e.SourceStatus==source))
                {
                    int amount=(int)Math.Min(int.MaxValue,(long)(original.Stacks/effect.Divisor)*effect.Amount);
                    if(amount>0)grants.Add(new OriginalGrant{Owner=owner,Receiver=receiver,Source=declaration.Key,Status=effect.GrantedStatus,Amount=amount,Order=order});
                }
            }
            BindStatusResults(fight,original,grants);
        }
        internal IFamiliarBattleApi BindBattle(SessionAccess owner)=>new BattleApi(this,owner);
        private sealed class BattleApi : IFamiliarBattleApi
        {
            private readonly FamiliarSelectionService service;
            private readonly SessionAccess owner;
            internal BattleApi(FamiliarSelectionService service,SessionAccess owner){this.service=service;this.owner=owner;}
            public Result<Revision> Register(FamiliarBattleRule rule)=>service.SaveBattle(owner,rule,null);
            public Result<Revision> Update(FamiliarBattleRule rule,Revision expected)=>service.SaveBattle(owner,rule,expected);
            public Result<Unit> Withdraw(string id,Revision expected)
            {
                var ok=owner.CheckControl();if(!ok.IsSuccess)return ok;
                string key=owner.Provider.Value+"/"+id;
                if(!service.battleRules.TryGetValue(key,out var existing))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Unknown familiar battle rule.");
                if(existing.Revision!=expected.Value)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The familiar battle rule changed.");
                service.battleRules.Remove(key);return Result<Unit>.Success(Unit.Value);
            }
        }
        private Result<Revision> SaveBattle(SessionAccess owner,FamiliarBattleRule spec,Revision? expected)
        {
            var ok=owner.CheckContentControl();if(!ok.IsSuccess)return Result<Revision>.Failure(ok.Error);
            if(spec==null||!Key(spec.Id)||!Key(spec.Version)||!Key(spec.Species)||!Key(spec.Marker)||
                !declarations.TryGetValue(owner.Provider.Value+"/"+spec.Species,out var species)||
                !spec.Marker.StartsWith(owner.Provider.Value+"_",StringComparison.Ordinal)||spec.Effects.Count>64||
                spec.RescueStatus!=null&&(!Key(spec.RescueStatus)||!spec.RescueStatus.StartsWith(owner.Provider.Value+"_",StringComparison.Ordinal)||spec.MaximumDivisor<1||
                    battleRules.Values.Any(other=>other.Rule.RescueStatus==spec.RescueStatus&&other.Key!=owner.Provider.Value+"/"+spec.Id))||
                spec.SettlementPercent<0||spec.SettlementPercent>1000||spec.SettlementFlat<0||
                spec.Effects.Any(e=>e==null||!Key(e.SourceStatus)||!Key(e.GrantedStatus)||e.Divisor<1||e.Amount<1)||
                spec.Effects.GroupBy(e=>(e.SourceStatus,e.GrantedStatus)).Any(g=>g.Count()!=1))
                return Result<Revision>.Failure(CoreErrorCode.InvalidInput,"Invalid original familiar, marker or duplicate status conversion.");
            string key=owner.Provider.Value+"/"+spec.Id;
            string signature=Hash(key,species.Spec.Partner,JsonConvert.SerializeObject(spec));
            battleRules.TryGetValue(key,out var old);
            if(expected.HasValue&&(old==null||old.Revision!=expected.Value.Value))return Result<Revision>.Failure(CoreErrorCode.StaleRevision,"The familiar battle rule changed.");
            if(old!=null&&old.Signature!=signature&&!expected.HasValue)return Result<Revision>.Failure(CoreErrorCode.Conflict,"The familiar battle rule already exists with different content.");
            var declaration=old;
            if(old==null||old.Signature!=signature)
            {
                declaration=new BattleDeclaration(spec,key,species.Spec.Partner,signature,++battleRevision);battleRules[key]=declaration;
                if(old!=null)foreach(var holder in old.Owners.Where(x=>x.IsActive))OwnBattle(holder,declaration);
            }
            OwnBattle(owner,declaration!);return Result<Revision>.Success(new Revision(declaration!.Revision));
        }
        private void OwnBattle(SessionAccess owner,BattleDeclaration declaration)
        {
            if(!declaration.Owners.Add(owner))return;
            owner.OnClose(()=>{
                declaration.Owners.Remove(owner);
                if(declaration.Owners.Count==0&&battleRules.TryGetValue(declaration.Key,out var live)&&ReferenceEquals(declaration,live))battleRules.Remove(declaration.Key);
            });
        }
    }
}
