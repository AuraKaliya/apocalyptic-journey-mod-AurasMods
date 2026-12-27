using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private string? handAction;
        private sealed class WaitingHandChoice
        {
            internal ScopeRef Scope;internal OwnerRef Player;internal Func<bool> Live=null!;internal Func<bool> Start=null!;
            internal bool Started,Done;
        }
        private readonly List<WaitingHandChoice> deferredChoices=new List<WaitingHandChoice>();
        private void PumpWorldChoices()
        {
            foreach(var row in deferredChoices.Where(c=>c.Done||!c.Live()).ToArray())deferredChoices.Remove(row);
            if(deferredChoices.Count==0||deferredChoices[0].Started)return;
            var first=deferredChoices[0];first.Started=true;
            try{first.Done=first.Start();}catch(Exception e){first.Done=true;Diag.For(log, "career.hand-choice-rejected")?.Write(("reason", e.GetBaseException()));}
        }
        private readonly Dictionary<(ScopeRef,SessionAccess), (FightPlayer Body,int Amount)> extraPower=new Dictionary<(ScopeRef,SessionAccess),(FightPlayer,int)>();
        private void ActualPileEntry(ScopeRef scope,OwnerRef player,string instance,string definition,string fact)
            =>ReceiveCard(scope,player,definition,fact,false);
        private void ActualHandEntry(ScopeRef scope,OwnerRef player,string instance,string definition,string fact)
            =>ReceiveCard(scope,player,definition,fact,true);
        private void ReceiveCard(ScopeRef scope,OwnerRef player,string definition,string fact,bool hand)
        {
            if(!scopes.IsLive(scope)||!scopes.LocalPlayer.Equals(player)||FightPlayer.Instance?.Status==null||
                RoleTable.Instance?.Career?.scriptExecutor is not ScriptExecutor career||!ReferenceEquals(career.Self,FightPlayer.Instance.Status))return;
            string? prior=handAction;handAction=fact;
            try{foreach(var d in declarations.Values.ToArray()){var a=Ensure(d,career);a.Battle??=scope;Send(a,CareerMoment.CardObtained,definition);if(hand)Send(a,CareerMoment.HandEntered,definition);}}
            finally{handAction=prior;}
        }
        private void ReleasePower(ScopeRef scope,SessionAccess? actor=null)
        {
            foreach(var entry in extraPower.Where(k=>k.Key.Item1.Equals(scope)&&(actor==null||ReferenceEquals(actor,k.Key.Item2))).ToArray())
            {
                extraPower.Remove(entry.Key);
                var player=entry.Value.Body;
                if(!ReferenceEquals(FightPlayer.Instance,player)||player==null)continue;
                player.MaxPowerCount=Math.Max(0,player.MaxPowerCount-entry.Value.Amount);
                if(player.CurPowerCount<0)player.CurPowerCount=0;
            }
        }
        private sealed partial class Turn:ICareerLocalBody
        {
            public void IncreaseBodyMaximum(int amount)
            {
                Check();
                if(ActorFrame!=null){IncreaseAdventureHealth(amount);return;}
                if(amount<=0||executor.Self is not StatusManager body||body.fatherObject is not FightPlayer||
                    !ReferenceEquals(FightPlayer.Instance?.Status,body)||body.CurHp<=0||FightManager.Instance is not FightManager fight||fight.IsFake||
                    !fight.statuses.TryGetValue(body.InstanceId,out var actual)||!ReferenceEquals(actual,body))
                    throw new InvalidOperationException("需要原本机玩家的真实存活身体和正数生命上限增量。");
                body.MaxHp=checked(body.MaxHp+amount);body.UpdateStatus(true);
            }
            public string OriginalAction
            {
                get{CheckRead();return ActorFrame!=null?ActorFrame.Action+"/"+ActorFrame.Step:frozenTradeAction??host.ownerBenefitAction??(Moment==CareerMoment.FieldResolved&&host.fieldDelivery!=null?host.fieldDelivery.Action+"/"+host.fieldDelivery.Step:
                    Moment is CareerMoment.CardObtained or CareerMoment.HandEntered?host.handAction??"":
                    Moment==CareerMoment.RoundStarted||Moment==CareerMoment.RoundDrawn||Moment==CareerMoment.RoundEnded?
                        Battle.InstanceId+"/"+Player.Id+"/"+Moment+"/"+host.TurnNumber(Battle):
                    Moment==CareerMoment.Skill?host.observingMediaSkill?.Operation??"":CombatCardService.CurrentEffectStep??host.cards.DispatchPlay??"");}
            }
            public BattleFieldSnapshot SharedField {get{CheckRead();return host.ReadField(source,Battle).Value;}}
            public FieldApplication? FieldApplication {get{CheckRead();return Moment==CareerMoment.FieldResolved?(ActorFrame?.Field??host.fieldDelivery):null;}}
            public string? OriginalCard {get{CheckRead();return ActorFrame!=null?ActorFrame.Physical:frozenTradePhysical??(host.cards.Source as NativeCombatCards)?.PhysicalSource(executor);}}
            public void ChooseOneHand(string title,Action<ICareerWorldTurn,CombatCardView,CardCostQuote> selected)
            {
                Check();if(selected==null||string.IsNullOrWhiteSpace(title))throw new ArgumentException("Missing hand choice.");
                var battle=Battle;var player=Player;var room=host.network.CurrentMembership.RoomId;string? exclude=OriginalCard;
                if(ActorFrame!=null)
                {
                    bool Eligible(CombatCardView card)=>card.Zone==CardZone.Hand&&card.InstanceId!=exclude;
                    ChooseCards(new CardSelectionRequest(title,1,1),Eligible,(_,result)=>
                    {
                        if(result.Selected.Count!=1||!ActorFrame.Live())return;
                        var current=Cards().SingleOrDefault(c=>c.InstanceId==result.Selected[0].InstanceId&&Eligible(c));
                        if(current!=null)selected(this,current,GetPrice(current.InstanceId));
                    });
                    return;
                }
                bool Live()=>OriginalBoard(battle,player,room);
                var suggested=host.choiceRouter.HandSuggestion?.Invoke(battle,PlayId,exclude);
                var row=new WaitingHandChoice{Scope=battle,Player=player,Live=Live};
                row.Start=()=>
                {
                    var opened=host.choiceRouter.RequestCards(source,battle,new CardSelectionRequest(title,1,1),
                        c=>c.Zone==CardZone.Hand&&c.InstanceId!=exclude,result=>
                        {
                            if(result.Selected.Count!=1||!Live())return;
                            var next=new Turn(host,active,executor,Moment,Definition,Debit,CardTags,source,Live);
                            try
                        {
                            var card=next.Cards().SingleOrDefault(c=>c.Zone==CardZone.Hand&&c.InstanceId!=exclude&&c.InstanceId==result.Selected[0].InstanceId);
                            if(card!=null){next.selectedForBurn=card.InstanceId;selected(next,card,next.GetPrice(card.InstanceId));}
                        }
                            finally{next.Closed=true;}
                        },Live,()=>row.Done=true,suggested);
                    if(!opened.IsSuccess)throw new InvalidOperationException(opened.Error.Message);
                    return row.Done;
                };
                host.deferredChoices.Add(row);
            }
            public IReadOnlyList<CombatUnitSnapshot> Units(CareerTargets side)
            {
                CheckRead();var known=host.boardEffects!.Bind(source).GetCombatSnapshot(Battle).Value.Units;
                var selected=new HashSet<string>(StringComparer.Ordinal);
                Act(side,()=>{foreach(var status in executor.Object)if(status!=null)selected.Add(status.InstanceId);},readOnly:true);
                return known.Where(u=>selected.Contains(u.InstanceId)&&!u.Dead&&u.CurHp>0).OrderBy(u=>u.InstanceId,StringComparer.Ordinal).ToArray();
            }
            public void At(CombatUnitRef target,Action<ICareerWorldTurn> effect)
            {
                Check();if(target==null||effect==null||!target.Battle.Equals(Battle))throw new InvalidOperationException("The original combat target no longer belongs to this battle.");
                var exact=host.boardEffects!.Bind(source).GetCombatSnapshot(Battle).Value.Units.FirstOrDefault(u=>
                    u.InstanceId==target.InstanceId&&u.Unit.Generation==target.Generation);
                if(exact==null||FightManager.Instance?.statuses==null||!FightManager.Instance.statuses.TryGetValue(target.InstanceId,out var unit)||unit==null)
                    throw new InvalidOperationException("The original combat unit retired or changed generation.");
                var old=executor.Target;var oldStatus=executor.status;var oldSet=executor.Object.ToArray();
                try{executor.Target=unit;executor.status=unit;executor.Object.Clear();executor.Object.Add(unit);effect(this);}
                finally{executor.Target=old;executor.status=oldStatus;executor.Object.Clear();executor.Object.AddRange(oldSet);}
            }
            public void AsCard(string ownDefinition,Action<ICareerWorldTurn> effect)
            {
                Check();if(effect==null||!active.Rule.Spec.Skills.Contains(ownDefinition)&&!active.Rule.Spec.Cards.Contains(ownDefinition)||
                    !host.cards.Source!.CanGenerate(ownDefinition))throw new InvalidOperationException("The original declared effect card is unavailable.");
                if(new DataConfig(ownDefinition,DataType.Card).scriptExecutor is not ScriptExecutor original)throw new InvalidOperationException("The original native card executor is unavailable.");
                original.Self=executor.Self;original.Target=executor.Target;
                var next=new Turn(host,active,original,Moment,Definition,Debit,CardTags,source,originalWindow)
                    {ActorFrame=ActorFrame,OriginalFieldTargets=OriginalFieldTargets};
                try{effect(next);}finally{next.Closed=true;}
            }
            public void AdjustBattleEnergyMaximum(int amount)
            {
                Check();if(ActorFrame!=null){if(amount>0)ActorFrame.AddMaximumEnergy!(amount);return;}
                var body=FightPlayer.Instance;if(amount<=0||body==null||!ReferenceEquals(body.Status,executor.Self))return;
                var key=(Battle,source);bool had=host.extraPower.TryGetValue(key,out var previous);
                int before=body.MaxPowerCount;
                body.MaxPowerCount=(int)Math.Min(int.MaxValue,(long)before+amount);
                int earned=body.MaxPowerCount-before;if(earned<=0)return;
                host.extraPower[key]=(body,checked(previous.Amount+earned));
                if(!had){var battle=Battle;source.OnClose(()=>host.ReleasePower(battle,source));}
            }
            public void IncreaseAdventureHealth(int amount,string step="health")
            {
                Check();
                if(ActorFrame!=null)
                {
                    if(amount>0)ActorFrame.Actor.MaxHp=(int)Math.Min(int.MaxValue,(long)ActorFrame.Actor.MaxHp+amount);
                    return;
                }
                var role=RoleTable.Instance;string origin=OriginalAction;
                if(amount<=0||!ValidId(step)||role==null||role.Id!=Player.Id||origin.Length==0||!ReferenceEquals(FightPlayer.Instance?.Status,executor.Self))
                    throw new InvalidOperationException("The original player's adventure, health or effect is unavailable.");
                string key="Aura.Career.Health/"+AtomicFileStore.Key(JsonConvert.SerializeObject(new[]{Player.Id,source.Provider.Value,active.Rule.Spec.Career,origin,Definition,step}));
                if(role.SpecialVarMap.TryGetValue(key,out var old))
                {
                    var proof=JsonConvert.DeserializeObject<HealthWrite>(old);
                    if(proof==null||proof.Player!=Player.Id||proof.Operation!=origin||proof.Amount!=amount||!proof.Complete)
                        throw new InvalidOperationException("Original adventure health change needs reconciliation.");
                    return;
                }
                var status=executor.Self;
                var mark=new HealthWrite{Player=Player.Id,Operation=origin,Amount=amount,Before=status.MaxHp,After=(int)Math.Min(int.MaxValue,(long)status.MaxHp+amount)};
                role.SpecialVarMap[key]=JsonConvert.SerializeObject(mark);
                status.MaxHp=mark.After;status.UpdateStatus(true);
                if(status.MaxHp!=mark.After)throw new InvalidOperationException("The original native maximum health write needs reconciliation.");
                mark.Complete=true;role.SpecialVarMap[key]=JsonConvert.SerializeObject(mark);
                GameSaveManager.UpdateRoles(role);
            }
            private sealed class HealthWrite{public string Player="",Operation="";public int Before,After,Amount;public bool Complete;}
            public void RepeatNextCard(int uses){Check();if(uses>0)Act(CareerTargets.Self,()=>executor.ChangeDynamicVar("UseCount",uses.ToString(CultureInfo.InvariantCulture)));}
        }
    }
}
