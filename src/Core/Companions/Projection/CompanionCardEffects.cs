using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private readonly HashSet<(ScopeRef,string,string)> usedCards=new HashSet<(ScopeRef,string,string)>();
        private static bool ReturnValid(CompanionReturnRule r,string card)
            =>r.CardDefinition==card&&r.Reasons.Count>0&&r.Reasons.All(x=>Enum.IsDefined(typeof(CompanionExit),x))&&
                (r.Source==CardZone.DrawPile||r.Source==CardZone.Removed||r.Source==CardZone.Discard||r.Source==CardZone.Hand)&&
                (r.Destination==CardZone.DrawPile||r.Destination==CardZone.Removed||r.Destination==CardZone.Discard||r.Destination==CardZone.Hand)&&r.Source!=r.Destination&&
                Enum.IsDefined(typeof(PilePosition),r.Position)&&OverflowValid(r.Overflow,0);
        private static bool OverflowValid(OverflowPolicy p,int depth)=>p!=null&&depth<5&&Enum.IsDefined(typeof(OverflowKind),p.Kind)&&
            Enum.IsDefined(typeof(CardZone),p.Destination)&&Enum.IsDefined(typeof(PilePosition),p.Position)&&p.WaitTurns>=0&&p.WaitTurns<=100&&
            (p.Kind!=OverflowKind.Named||Named(p.NamedProvider)&&Named(p.NamedId))&&(p.Fallback==null||OverflowValid(p.Fallback,depth+1));
        private Result<Revision> SaveEffect(SessionAccess caller,CompanionCardEffect rule,Revision? expected)
        {
            var control=caller.CheckControl();if(!control.IsSuccess)return Result<Revision>.Failure(control.Error);
            if(rule==null||!Named(rule.CardDefinition)||!rule.CardDefinition.StartsWith(caller.Provider.Value+"_",StringComparison.OrdinalIgnoreCase)||
                !Enum.IsDefined(typeof(CompanionCardEffectKind),rule.Kind)||rule.Actions<1||rule.Actions>128||!Enum.IsDefined(typeof(CompanionTargetPolicy),rule.TargetPolicy)||
                rule.Traits==0||(rule.Traits&~(BorrowedTraits.Appearance|BorrowedTraits.Actions))!=0||rule.Kind==CompanionCardEffectKind.Summon&&!Named(rule.PartnerDefinition)||
                rule.Kind==CompanionCardEffectKind.DeploySelected&&!Named(rule.DeploymentRule)||rule.Return!=null&&
                ((rule.Kind!=CompanionCardEffectKind.Summon&&rule.Kind!=CompanionCardEffectKind.DeploySelected)||!ReturnValid(rule.Return,rule.CardDefinition)))
                return Fail<Revision>(CoreErrorCode.InvalidInput,"A summon effect needs a provider-owned native card and a valid outcome declaration.");
            var key=rule.CardDefinition;string signature=Hash(JsonConvert.SerializeObject(rule));cardRules.TryGetValue(key,out var current);
            if(expected.HasValue&&(current==null||!current.Holders.Contains(caller)||!expected.Value.Equals(current.Version)))
                return Fail<Revision>(CoreErrorCode.StaleRevision,"The current effect is owned by another holder or revision.");
            if(current!=null&&current.Signature!=signature&&!expected.HasValue)return Fail<Revision>(CoreErrorCode.Conflict,"The same card has a different active effect.");
            if(current==null){current=new EffectRegistration();cardRules.Add(key,current);}
            if(current.Signature!=signature){current.Version=new Revision(++ruleRevision);current.Signature=signature;current.Spec=rule;}
            if(current.Holders.Add(caller))caller.OnClose(()=>ReleaseEffect(current,caller));
            return Result<Revision>.Success(current.Version);
        }
        private void ReleaseEffect(EffectRegistration current,SessionAccess owner)
        {
            current.Holders.Remove(owner);
            if(current.Holders.Count==0&&cardRules.TryGetValue(current.Spec.CardDefinition,out var live)&&ReferenceEquals(current,live))cardRules.Remove(current.Spec.CardDefinition);
        }
        private sealed partial class BattleApi
        {
            public Result<Revision> RegisterCardEffect(CompanionCardEffect rule)=>w.SaveEffect(actor,rule,null);
            public Result<Revision> UpdateCardEffect(CompanionCardEffect rule,Revision expected)=>w.SaveEffect(actor,rule,expected);
            public Result<Unit> WithdrawCardEffect(string card,Revision expected)
            {
                var ok=actor.CheckControl();if(!ok.IsSuccess)return ok;
                if(card==null||!w.cardRules.TryGetValue(card,out var key)||!key.Holders.Contains(actor))return Fail<Unit>(CoreErrorCode.NotAuthorized,"The caller does not hold this card effect.");
                if(!key.Version.Equals(expected))return Fail<Unit>(CoreErrorCode.StaleRevision,"The card effect has changed.");
                w.ReleaseEffect(key,actor);return Ok();
            }
        }
        private void CardResolved(ScopeRef b,OwnerRef player,string card,string play,string? target)
        {
            if(authority==null||!player.Equals(authority.LocalPlayer)||!cardRules.TryGetValue(card,out var rule)||cardEffects.ContainsKey((b,play)))return;
            cardEffects[(b,play)]=new PendingEffect{Player=player.Id,Card=card,Play=play,Target=target??"",Signature=rule.Signature};
        }
        private void AdvanceEffects(ScopeRef battle)
        {
            if(cards==null||authority==null||sender==null)return;
            var published=cards.Bind(authority).GetPublishedPlays(battle);if(!published.IsSuccess)return;
            foreach(var pair in cardEffects.Where(k=>k.Key.Item1.Equals(battle)).ToArray())
            {
                var p=pair.Value;if(p.After>DateTime.UtcNow.Ticks)continue;
                if(p.Ticket!=null)
                {
                    var receipt=sender.GetNetworkResult(p.Ticket);if(!receipt.IsSuccess||receipt.Value.Status==OperationStatus.Accepted)continue;
                    log("event=companion.card-receipt play="+p.Play+" status="+receipt.Value.Status+" reason="+receipt.Value.Error?.Message);
                    cardEffects.Remove(pair.Key);continue;
                }
                if(!published.Value.Any(f=>f.PlayId==p.Play&&f.Player.Id==p.Player&&f.ExecutedEffects>0))continue;
                if(!cardRules.TryGetValue(p.Card,out var declared)||p.Signature!=declared.Signature)
                {log("event=companion.card-cancelled play="+p.Play+" reason=source-changed");cardEffects.Remove(pair.Key);continue;}
                var message=new EffectRequest{Card=p.Card,Play=p.Play,Target=p.Target,Signature=p.Signature};
                if(declared.Spec.Kind==CompanionCardEffectKind.DeploySelected)
                {
                    if(!developmentRules.TryGetValue(declared.Spec.DeploymentRule!,out var deployment)){cardEffects.Remove(pair.Key);continue;}
                    var frozen=RequestData(authority,battle,deployment.Registration.Rule.Collection,deployment.Registration.Id,p.Play);
                    if(!frozen.IsSuccess){log("event=companion.card-cancelled play="+p.Play+" reason="+frozen.Error.Message);cardEffects.Remove(pair.Key);continue;}
                    message.Deployment=frozen.Value;
                }
                var sent=sender.SubmitNetworkAction(new NetworkActionRequest<EffectRequest>(commandPrefix+"CompanionCard",1,battle,"effect/"+p.Play,message));
                if(sent.IsSuccess)p.Ticket=sent.Value;else p.After=DateTime.UtcNow.AddMilliseconds(500).Ticks;
            }
        }
        private Result<Actor> EffectTarget(ScopeRef b,string id)
        {
            var snap=snapshot(b);if(!snap.IsSuccess)return Result<Actor>.Failure(snap.Error);
            var row=snap.Value.Units.SingleOrDefault(x=>x.InstanceId==id&&!x.Dead&&x.CurHp>0);
            return row==null?Fail<Actor>(CoreErrorCode.SourceUnavailable,"The original card target has retired."):Resolve(row.Unit,true);
        }
        private Result<Actor> OwnActor(ScopeRef b,OwnerRef player)
        {
            var all=Read(authority!,b);if(!all.IsSuccess)return Result<Actor>.Failure(all.Error);
            var mine=all.Value.Where(a=>a.Owner.Equals(player)).OrderBy(a=>a.Unit.InstanceId,StringComparer.Ordinal).FirstOrDefault();
            return mine==null?Fail<Actor>(CoreErrorCode.SourceUnavailable,"There is no live partner owned by this player."):Resolve(mine.Unit,true);
        }
        private Result<Unit> CheckEffect(NetworkActionContext<EffectRequest> c)
        {
            var p=c.Payload;
            if(p==null||cards==null||!Named(p.Card)||!Named(p.Play)||!cardRules.TryGetValue(p.Card,out var r)||r.Signature!=p.Signature||
                usedCards.Contains((c.Scope,c.Player.Id,p.Play)))return Fail<Unit>(CoreErrorCode.Conflict,"The original play was consumed or its card effect is unavailable.");
            var published=cards.Bind(authority!).GetPublishedPlays(c.Scope);
            if(!published.IsSuccess||published.Value.FirstOrDefault(f=>f.Player.Equals(c.Player)&&f.PlayId==p.Play&&f.Definition==p.Card&&f.ExecutedEffects>0) is not PublicCardPlay play||
                (play.TargetInstance??"")!=p.Target)return Fail<Unit>(CoreErrorCode.NotAuthorized,"The host has no matching accepted, resolved card play and target.");
            if(UsesTarget(r.Spec.Kind)&&(play.TargetGeneration==null||play.TargetGeneration!=IdentifyTargetGeneration(c.Scope,p.Card,p.Target)))
                return Fail<Unit>(CoreErrorCode.ScopeClosed,"The selected native unit generation or form changed after this card was played.");
            switch(r.Spec.Kind)
            {
                case CompanionCardEffectKind.Summon:return native?.CanAdd(c.Player,r.Spec.PartnerDefinition!)??Fail<Unit>(CoreErrorCode.SourceUnavailable,"No native party.");
                case CompanionCardEffectKind.DeploySelected:
                    if(p.Deployment==null||p.Deployment.Rule!=r.Spec.DeploymentRule||p.Deployment.Play!=p.Play)return Fail<Unit>(CoreErrorCode.InvalidInput,"The selected deployment is missing.");
                    var valid=ValidateLoadout(c.Scope,c.Player,p.Deployment);return valid.IsSuccess?Ok():Result<Unit>.Failure(valid.Error);
                case CompanionCardEffectKind.ControlTarget:
                    var target=EffectTarget(c.Scope,p.Target);if(!target.IsSuccess)return Result<Unit>.Failure(target.Error);
                    if(target.Value.Data.Team!=CombatTeam.Enemies)return Fail<Unit>(CoreErrorCode.InvalidInput,"This card targets an enemy.");
                    return CheckControl(c.Player,CombatTeam.Players,r.Spec.Actions,r.Spec.TargetPolicy);
                case CompanionCardEffectKind.BorrowTarget:
                    var model=EffectTarget(c.Scope,p.Target);if(!model.IsSuccess)return Result<Unit>.Failure(model.Error);
                    var mine=OwnActor(c.Scope,c.Player);return mine.IsSuccess?CheckForm(mine.Value,model.Value.Unit,r.Spec.Traits,r.Spec.Actions):Result<Unit>.Failure(mine.Error);
                default:return Fail<Unit>(CoreErrorCode.InvalidInput,"Unknown companion card effect.");
            }
        }
        private Result<string> StageEffect(IStagingContext stage,NetworkActionContext<EffectRequest> c)
        {
            var staged=operations.StageNativeStep(authority!,stage,"companion/card/"+c.Payload.Play,()=>CheckEffect(c),()=>
            {
                var p=c.Payload;var rule=cardRules[p.Card].Spec;
                if(!usedCards.Add((c.Scope,c.Player.Id,p.Play)))throw new InvalidOperationException("Original card already resolved.");
                if(rule.Kind==CompanionCardEffectKind.Summon||rule.Kind==CompanionCardEffectKind.DeploySelected)
                {
                    var d=rule.Kind==CompanionCardEffectKind.DeploySelected?Require(ValidateLoadout(c.Scope,c.Player,p.Deployment!)):
                        new WireUnit{Owner=c.Player.Id,Controller=c.Player.Id,Team=CombatTeam.Players,Side=CombatTeam.Players,Definition=rule.PartnerDefinition!};
                    d.SourceCard=p.Card;d.Play=p.Play;d.Step=p.Play+"/1";d.Return=rule.Return;Spawn(c.Scope,stage.Operation,c.Player,d);
                }
                else if(rule.Kind==CompanionCardEffectKind.ControlTarget)ApplyControl(Require(EffectTarget(c.Scope,p.Target)),c.Player,CombatTeam.Players,rule.Actions,rule.TargetPolicy);
                else ApplyForm(Require(OwnActor(c.Scope,c.Player)),Require(EffectTarget(c.Scope,p.Target)).Unit,rule.Traits,rule.Actions);
            });
            return staged.IsSuccess?Result<string>.Success(JsonConvert.SerializeObject(new{source=c.Payload.Play})):Result<string>.Failure(staged.Error);
        }
    }
}
