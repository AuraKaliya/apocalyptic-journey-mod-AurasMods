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
        internal Func<string,string,bool,bool>? OwnsCombatRow;
        private bool OwnsEffect(SessionAccess holder,CompanionCardEffect effect)
        {
            if(!holder.IsActive)return false;
            if(OwnsCombatRow==null)return true;
            bool Owned(string? card)=>card==null||OwnsCombatRow(holder.Provider.Value,card,false);
            return Owned(effect.CardDefinition)&&Owned(effect.PairedCard)&&Owned(effect.RoleCardTemplate)&&Owned(effect.BasicRoleAction)&&
                (effect.RoleVariants==null||effect.RoleVariants.Values.All(Owned))&&
                (effect.ControlStatus==null||OwnsCombatRow(holder.Provider.Value,effect.ControlStatus,true));
        }
        private readonly HashSet<(ScopeRef,string,string)> usedCards=new HashSet<(ScopeRef,string,string)>();
        private readonly Dictionary<(ScopeRef Scope,string Signature),CompanionCardEffect> battleCardSources=new Dictionary<(ScopeRef,string),CompanionCardEffect>();
        private readonly Dictionary<(ScopeRef Scope,string Member,string Play),string> localCardSources=new Dictionary<(ScopeRef,string,string),string>();
        private void RememberEffect(EffectRegistration current)
        {
            if(current.Spec==null||current.Signature.Length==0)return;
            foreach(var b in scopes.OfKind(ScopeKind.Battle))battleCardSources[(b,current.Signature)]=current.Spec;
        }
        private (string? Source,bool GrantsRole) CaptureCompanion(ScopeRef battle,OwnerRef who,string play,string card,string physical)
        {
            var current=FrozenCarrySource(battle,physical,card);
            if(current==null&&(!cardRules.TryGetValue(card,out current)||!current.Holders.Any(h=>OwnsEffect(h,current.Spec))))return default;
            string? proof=IsRoleEffect(current.Spec)?CaptureRoleInput(battle,who,play,physical,current):
                IsCarryCard(current.Spec)?CaptureCarry(battle,who,play,physical,current):current.Signature;
            if(proof==null)return default;
            battleCardSources[(battle,current.Signature)]=current.Spec;localCardSources[(battle,who.Id,play)]=current.Signature;
            return (proof,current.Spec.Kind==CompanionCardEffectKind.GrantRoleCard);
        }
        private CompanionCardEffect? IssuedEffect(ScopeRef battle,string card,string signature)
        {
            if(cardRules.TryGetValue(card,out var current)&&current.Signature==signature)return current.Spec;
            return battleCardSources.TryGetValue((battle,signature),out var retired)&&retired.CardDefinition==card?retired:null;
        }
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
            var control=caller.CheckContentControl();if(!control.IsSuccess)return Result<Revision>.Failure(control.Error);
            if(rule==null||!Named(rule.CardDefinition)||!rule.CardDefinition.StartsWith(caller.Provider.Value+"_",StringComparison.OrdinalIgnoreCase)||
                (rule.ControlStatus!=null||rule.MinimumUncontrolledEnemies!=0)&&(rule.Kind!=CompanionCardEffectKind.ControlTarget||
                    rule.MinimumUncontrolledEnemies<1||rule.MinimumUncontrolledEnemies>64||!Named(rule.ControlStatus)||
                    !rule.ControlStatus!.StartsWith(caller.Provider.Value+"_",StringComparison.Ordinal))||
                !ValidRoleDeclaration(caller,rule)||!ValidCarryRule(caller,rule)||!Enum.IsDefined(typeof(CompanionCardEffectKind),rule.Kind)||rule.Actions<1||rule.Actions>128||!Enum.IsDefined(typeof(CompanionTargetPolicy),rule.TargetPolicy)||
                rule.Traits==0||(rule.Traits&~(BorrowedTraits.Appearance|BorrowedTraits.Actions))!=0||rule.Kind==CompanionCardEffectKind.Summon&&!Named(rule.PartnerDefinition)||
                rule.Kind==CompanionCardEffectKind.DeploySelected&&!Named(rule.DeploymentRule)||rule.Return!=null&&
                ((rule.Kind!=CompanionCardEffectKind.Summon&&rule.Kind!=CompanionCardEffectKind.DeploySelected)||!ReturnValid(rule.Return,rule.CardDefinition)))
                return Fail<Revision>(CoreErrorCode.InvalidInput,"A summon effect needs a provider-owned native card and a valid outcome declaration.");
            var key=rule.CardDefinition;string signature=Hash(JsonConvert.SerializeObject(rule));cardRules.TryGetValue(key,out var current);
            if(!OwnsEffect(caller,rule)||current!=null&&current.Holders.Any(h=>!h.Provider.Equals(caller.Provider)))
                return Fail<Revision>(CoreErrorCode.NotAuthorized,"投影卡及关联卡牌必须属于同一实际提供者。");
            if(expected.HasValue&&(current==null||!current.Holders.Contains(caller)||!expected.Value.Equals(current.Version)))
                return Fail<Revision>(CoreErrorCode.StaleRevision,"The current effect is owned by another holder or revision.");
            if(current!=null&&current.Signature!=signature&&!expected.HasValue)return Fail<Revision>(CoreErrorCode.Conflict,"The same card has a different active effect.");
            if(current==null){current=new EffectRegistration();cardRules.Add(key,current);}
            if(current.Signature!=signature){RememberEffect(current);current.Version=new Revision(++ruleRevision);current.Signature=signature;current.Spec=rule;}
            if(current.Holders.Add(caller))caller.OnClose(()=>ReleaseEffect(current,caller));
            return Result<Revision>.Success(current.Version);
        }
        private void ReleaseEffect(EffectRegistration current,SessionAccess owner)
        {
            current.Holders.Remove(owner);
            if(current.Holders.Count==0&&cardRules.TryGetValue(current.Spec.CardDefinition,out var live)&&ReferenceEquals(current,live)){RememberEffect(current);cardRules.Remove(current.Spec.CardDefinition);}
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
            if(authority==null||!player.Equals(authority.LocalPlayer)||!localCardSources.TryGetValue((b,player.Id,play),out var source)||cardEffects.ContainsKey((b,play)))return;
            string? current=Combat.Cards.CombatCardService.CurrentEffectStep;
            if(current==null||!current.StartsWith(play+"/",StringComparison.Ordinal)||!int.TryParse(current.Substring(play.Length+1),
                System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int step)||step<1)return;
            var spec=IssuedEffect(b,card,source);
            if(spec==null)return;
            bool grant=spec.Kind==CompanionCardEffectKind.GrantRoleCard;
            string key=EffectKey(play,step,grant);
            if(cardEffects.ContainsKey((b,key)))return;
            if(grant&&!localRoleInputs.ContainsKey((b,key)))return;
            if(!grant&&localRoleInputs.TryGetValue((b,play),out var entry))
            {
                if(entry.Input.State!=null)return;
                entry.Deadline=ProjectionAfter(30000);
                try{entry.Input.State=CaptureBattle(b,player,entry);}
                catch(Exception ex){entry.Finished=true;RoleIssue(play,"未能取得召唤时的战斗状态。",ex);return;}
            }
            cardEffects[(b,key)]=new PendingEffect{Player=player.Id,Card=card,Play=play,Target=target??"",Signature=source,Step=step};
        }
        internal enum ReceiptStep { Consume, Wait, Refresh, Expire }
        internal static ReceiptStep ReceiptPlan(OperationStatus? status,bool localOnly,long now,long deadline,long nextQuery)
        {
            // A host decision already present in memory always wins, including at the turn boundary.
            if(status.HasValue&&status!=OperationStatus.Accepted)return ReceiptStep.Consume;
            if(localOnly)return ReceiptStep.Wait;
            if(now>=deadline)return ReceiptStep.Expire;
            return now<nextQuery?ReceiptStep.Wait:ReceiptStep.Refresh;
        }
        private void AdvanceEffects(ScopeRef battle,bool localOnly=false)
        {
            if(cards==null||authority==null||sender==null)return;
            Result<IReadOnlyList<PublicCardPlay>>? published=null;
            foreach(var pair in cardEffects.Where(k=>k.Key.Item1.Equals(battle)).ToArray())
            {
                var p=pair.Value;
                if(localOnly&&(p.Ticket==null||!localRoleInputs.ContainsKey(pair.Key)))continue;
                // A member can be replaced between a failed send and the next poll.
                // Never rebuild the old paid snapshot as a command in the new room generation.
                if(p.Ticket==null&&localRoleInputs.TryGetValue(pair.Key,out var waiting)&&
                    (waiting.Finished||waiting.Room!=room||waiting.Membership!=roomGeneration||waiting.Deadline<=ProjectionNow))
                {waiting.Finished=true;cardEffects.Remove(pair.Key);RoleIssue(p.Play,"原投影操作已失效，请查看原行动结果。");continue;}
                if(p.Ticket!=null)
                {
                    var receipt=sender.GetNetworkResult(p.Ticket);
                    localRoleInputs.TryGetValue(pair.Key,out var pending);
                    var plan=ReceiptPlan(receipt.IsSuccess?receipt.Value.Status:null,
                        localOnly||pending==null||pending.Finished||pending.Room!=room||pending.Membership!=roomGeneration,
                        ProjectionNow,pending?.Deadline??0,p.After);
                    if(plan==ReceiptStep.Wait)continue;
                    if(plan==ReceiptStep.Expire)
                    {
                        // Stop transmitting and release the turn. Keep the ticket for a late local
                        // receipt until battle teardown. Delivery still validates the original batch.
                        pending!.Finished=true;
                        RoleIssue(p.Play,"投影操作回执尚未确认，已保留原单，未重复执行。");continue;
                    }
                    if(plan==ReceiptStep.Refresh)
                    {
                        // Query the original ticket. A missing upload may retransmit only
                        // its frozen parts, never a new action or a new battle sample.
                        bool priorQuery=p.After!=0;
                        p.After=ProjectionAfter(1000);
                        receipt=sender.RefreshNetworkResult(p.Ticket);
                        if(!receipt.IsSuccess)continue;
                        if(receipt.Value.Status==OperationStatus.Accepted)
                        {
                            if(!priorQuery)continue;
                            network?.RetryUpload(authority,p.Ticket);
                            receipt=sender.GetNetworkResult(p.Ticket);
                            if(!receipt.IsSuccess||receipt.Value.Status==OperationStatus.Accepted)continue;
                        }
                    }
                    if(localRoleInputs.TryGetValue(pair.Key,out var open))
                    {
                        if(receipt.Value.Status==OperationStatus.Rejected&&WaitingForRole(receipt.Value.Error)&&
                            !open.Finished&&open.Room==room&&open.Membership==roomGeneration&&p.Attempts<6&&ProjectionNow<open.Deadline)
                        {p.Attempts++;p.Ticket=null;p.After=ProjectionAfter(750);continue;}
                        open.Finished=true;
                    }
                    if(receipt.Value.Status==OperationStatus.Committed)ReceiveRoleGrant(battle,p);
                    FinishCarryPlay(battle,p,receipt.Value);
                    Diag.For(log, "companion.card-receipt")?.Write(("play", p.Play), ("step",p.Step), ("status", receipt.Value.Status), ("reason", receipt.Value.Error?.Message));
                    if(receipt.Value.Status==OperationStatus.NeedsReconciliation&&open!=null)
                        RoleIssue(p.Play,"投影操作尚未确认，已停止重复执行。");
                    else if(receipt.Value.Error!=null)Witch.UI.UIManager.Instance?.ShowTip(receipt.Value.Error.Message);
                    cardEffects.Remove(pair.Key);continue;
                }
                if(localOnly||p.After>ProjectionNow)continue;
                published??=cards.Bind(authority).GetPublishedPlays(battle);
                if(!published.IsSuccess||!published.Value.Any(f=>f.PlayId==p.Play&&f.Player.Id==p.Player&&f.SuccessfulEffectSteps.Contains(p.Step)))continue;
                var declared=IssuedEffect(battle,p.Card,p.Signature);
                if(declared==null)
                {Diag.For(log, "companion.card-cancelled")?.Write(("play", p.Play), ("reason", "source-changed"));cardEffects.Remove(pair.Key);continue;}
                var message=new EffectRequest{Card=p.Card,Play=p.Play,Target=p.Target,Signature=p.Signature,Step=p.Step};
                if(IsRoleEffect(declared)&&localRoleInputs.TryGetValue(pair.Key,out var role))message.Role=role.Input;
                if(IsCarryCard(declared)&&carryPayments.TryGetValue((battle,p.Play),out var carrier))message.Carry=carrier;
                if(declared.Kind==CompanionCardEffectKind.DeploySelected)
                {
                    if(!developmentRules.TryGetValue(declared.DeploymentRule!,out var deployment)){cardEffects.Remove(pair.Key);continue;}
                    var frozen=RequestData(authority,battle,deployment.Registration.Rule.Collection,deployment.Registration.Id,p.Play);
                    if(!frozen.IsSuccess){Diag.For(log, "companion.card-cancelled")?.Write(("play", p.Play), ("reason", frozen.Error.Message));cardEffects.Remove(pair.Key);continue;}
                    message.Deployment=frozen.Value;
                }
                var sent=sender.SubmitNetworkAction(new NetworkActionRequest<EffectRequest>(commandPrefix+"CompanionCard",1,battle,
                    "effect/"+pair.Key.Item2+(p.Attempts==0?"":"/retry/"+Invariant(p.Attempts)),message));
                if(sent.IsSuccess){p.Ticket=sent.Value;p.After=0;}
                else if(sent.Error.Code is CoreErrorCode.SourceUnavailable or CoreErrorCode.ScopeClosed||
                    !localRoleInputs.TryGetValue(pair.Key,out var failed))
                    p.After=ProjectionAfter(500);
                else
                {
                    cardEffects.Remove(pair.Key);
                    failed.Finished=true;
                    RoleIssue(p.Play,"投影原单无法提交，已停止重试。",new InvalidOperationException(sent.Error.Message));
                }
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
            if(p==null||cards==null||p.Step<1||!Named(p.Card)||!Named(p.Play)||IssuedEffect(c.Scope,p.Card,p.Signature) is not CompanionCardEffect original||
                IsRoleEffect(original)!=(p.Role!=null)||
                usedCards.Contains((c.Scope,c.Player.Id,EffectKey(p.Play,p.Step,original.Kind==CompanionCardEffectKind.GrantRoleCard))))
                return Fail<Unit>(CoreErrorCode.Conflict,"The original play was consumed or its card effect is unavailable.");
            var published=cards.Bind(authority!).GetPublishedPlays(c.Scope);
            string proof=IsRoleEffect(original)&&p.Role!=null?RoleProof(p.Signature,p.Role):
                IsCarryCard(original)&&p.Carry!=null?CarryProof(p.Signature,p.Carry):p.Signature;
            if(!published.IsSuccess||published.Value.FirstOrDefault(f=>f.Player.Equals(c.Player)&&f.PlayId==p.Play&&f.Definition==p.Card&&
                f.SuccessfulEffectSteps.Contains(p.Step)&&(original.Kind==CompanionCardEffectKind.GrantRoleCard?
                    f.CompanionSource==p.Signature&&f.CompanionGrants!=null&&f.CompanionGrants.TryGetValue(p.Step,out var saved)&&saved==proof:
                    f.CompanionSource==proof&&f.CompanionStep==p.Step)) is not PublicCardPlay play||
                (play.TargetInstance??"")!=p.Target)return Fail<Unit>(CoreErrorCode.NotAuthorized,"The host has no matching accepted, resolved card play and target.");
            if(UsesTarget(original.Kind)&&(play.TargetGeneration==null||play.TargetGeneration!=OriginalCardTarget(c.Scope,p.Target)))
                return Fail<Unit>(CoreErrorCode.ScopeClosed,"The selected native unit generation or form changed after this card was played.");
            switch(original.Kind)
            {
                case CompanionCardEffectKind.DeployEntryCard:
                case CompanionCardEffectKind.RecallEntryCard:return CheckCarryPlay(c,original,play);
                case CompanionCardEffectKind.GrantRoleCard:
                case CompanionCardEffectKind.ProjectRole:return CheckRoleInput(c,original,play);
                case CompanionCardEffectKind.Summon:return native?.CanAdd(c.Player,original.PartnerDefinition!)??Fail<Unit>(CoreErrorCode.SourceUnavailable,"No native party.");
                case CompanionCardEffectKind.DeploySelected:
                    if(p.Deployment==null||p.Deployment.Rule!=original.DeploymentRule||p.Deployment.Play!=p.Play)return Fail<Unit>(CoreErrorCode.InvalidInput,"The selected deployment is missing.");
                    var valid=ValidateLoadout(c.Scope,c.Player,p.Deployment);return valid.IsSuccess?Ok():Result<Unit>.Failure(valid.Error);
                case CompanionCardEffectKind.ControlTarget:
                    var target=EffectTarget(c.Scope,p.Target);if(!target.IsSuccess)return Result<Unit>.Failure(target.Error);
                    if(target.Value.Data.Team!=CombatTeam.Enemies)return Fail<Unit>(CoreErrorCode.InvalidInput,"This card targets an enemy.");
                    var window=ControlWindow(target.Value,original);return window.IsSuccess?CheckControl(c.Player,CombatTeam.Players,original.Actions,original.TargetPolicy):window;
                case CompanionCardEffectKind.BorrowTarget:
                    var model=EffectTarget(c.Scope,p.Target);if(!model.IsSuccess)return Result<Unit>.Failure(model.Error);
                    var mine=OwnActor(c.Scope,c.Player);return mine.IsSuccess?CheckForm(mine.Value,model.Value.Unit,original.Traits,original.Actions):Result<Unit>.Failure(mine.Error);
                default:return Fail<Unit>(CoreErrorCode.InvalidInput,"Unknown companion card effect.");
            }
        }
        private Result<string> StageEffect(IStagingContext stage,NetworkActionContext<EffectRequest> c)
        {
            var staged=operations.StageNativeStep(authority!,stage,"companion/card/"+c.Payload.Play,()=>CheckEffect(c),()=>
            {
                var p=c.Payload;var rule=IssuedEffect(c.Scope,p.Card,p.Signature)??throw new InvalidOperationException("Original companion declaration unavailable.");
                string sourceStep=p.Play+"/"+p.Step.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var key=(c.Scope,c.Player.Id,EffectKey(p.Play,p.Step,rule.Kind==CompanionCardEffectKind.GrantRoleCard));
                if(!usedCards.Add(key))throw new InvalidOperationException("Original card already resolved.");
                if(IsRoleEffect(rule))ApplyRoleInput(c,rule,sourceStep,stage.Operation);
                else if(IsCarryCard(rule))ApplyCarryPlay(c,rule,sourceStep,stage.Operation);
                else if(rule.Kind==CompanionCardEffectKind.Summon||rule.Kind==CompanionCardEffectKind.DeploySelected)
                {
                    var d=rule.Kind==CompanionCardEffectKind.DeploySelected?Require(ValidateLoadout(c.Scope,c.Player,p.Deployment!)):
                        new WireUnit{Owner=c.Player.Id,Controller=c.Player.Id,Team=CombatTeam.Players,Side=CombatTeam.Players,Definition=rule.PartnerDefinition!};
                    d.SourceCard=p.Card;d.Play=p.Play;d.Step=sourceStep;d.Return=rule.Return;Spawn(c.Scope,stage.Operation,c.Player,d);
                }
                else if(rule.Kind==CompanionCardEffectKind.ControlTarget)ApplyControlCard(Require(EffectTarget(c.Scope,p.Target)),c.Player,rule,sourceStep);
                else
                {
                    var actor=Require(OwnActor(c.Scope,c.Player));ApplyForm(actor,Require(EffectTarget(c.Scope,p.Target)).Unit,rule.Traits,rule.Actions,sourceStep);
                }
            });
            return staged.IsSuccess?Result<string>.Success(JsonConvert.SerializeObject(new{source=c.Payload.Play,step=c.Payload.Step})):Result<string>.Failure(staged.Error);
        }
    }
}
