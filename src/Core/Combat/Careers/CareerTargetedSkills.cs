using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class MarkRequest
        {
            public string Provider="",Rule="",Signature="",Target="",Room="",Nonce="",Action="";
            public long Membership;
            public int Birth;
        }
        private sealed class SentMark
        {
            internal MarkRequest Request=null!;
            internal Active Actor=null!;
            internal RoleTable Role=null!;
            internal ReactionEntry Rule=null!;
            internal NetworkTicket Ticket=null!;
            internal int SubmittedTurn;
        }
        private readonly Dictionary<(ScopeRef Scope,string Player,string Skill),int> nextMarkTurn=new Dictionary<(ScopeRef,string,string),int>();
        private readonly Dictionary<(ScopeRef Scope,string Skill),SentMark> awaitingMarks=new Dictionary<(ScopeRef,string),SentMark>();
        private readonly Dictionary<(ScopeRef Scope,string Actor),int> actorStarts=new Dictionary<(ScopeRef,string),int>();
        private int OwnerTurn(ScopeRef battle,string actor)=>actorStarts.TryGetValue((battle,actor),out int n)?n:0;
        private void RecordMarkTurn(ScopeRef battle,string actor)=>actorStarts[(battle,actor)]=(int)Math.Min(int.MaxValue,(long)OwnerTurn(battle,actor)+1);

        internal bool AwaitingSkill(ScopeRef scope,string id)=>awaitingMarks.ContainsKey((scope,id));
        private void ConfigureTargetedSkills()
        {
            var registered=commands.RegisterNetworkAction<MarkRequest>(new NetworkActionSpec("UseTargetedCareerBuff",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Career.TargetAndCooldown.v1","Career.MarkNativeEnemy.v1","Career.MarkReceipt.v1"),c=>CheckMark(c.Scope,c.Player.Id,c.IntentId,c.Payload),(stage,c)=>{
                var ok=CheckMark(c.Scope,c.Player.Id,c.IntentId,c.Payload);
                if(!ok.IsSuccess)return Result<string>.Failure(ok.Error);
                var frozen=reactions[(c.Payload.Provider,c.Payload.Rule)];
                var original=FightManager.Instance.statuses[c.Payload.Target];
                var changed=transactions.StageNativeStep(system,stage,"career/target-skill/"+c.Payload.Action,
                    ()=>CheckMark(c.Scope,c.Player.Id,c.IntentId,c.Payload),()=>ApplyMarkToEnemy(c.Scope,c.Player.Id,c.Payload,frozen,original));
                return changed.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Action):Result<string>.Failure(changed.Error);
            });
            if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
        }
        private Result<Unit> CheckMark(ScopeRef scope,string actor,string intent,MarkRequest request)
        {
            var fight=FightManager.Instance;var room=network.CurrentMembership;
            if(request==null||!IsFieldAuthority||scope.Kind!=ScopeKind.Battle||!scopes.IsLive(scope)||!cards.Current.Equals(scope)||
                fight==null||fight.IsFake||fight.fightType!=FightType.Player||!ValidId(request.Provider)||!ValidId(request.Rule)||!ValidId(request.Target)||
                !Guid.TryParseExact(request.Action,"N",out _)||intent!="career-mark/"+request.Action||room.RoomId!=request.Room||
                room.Generation!=request.Membership||FieldSlot(scope).Nonce!=request.Nonce||!CanAct(actor))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The original player turn, room or battle is unavailable.");
            if(!reactions.TryGetValue((request.Provider,request.Rule),out var entry)||!entry.Live||entry.Signature!=request.Signature||
                entry.Rule is not TargetedBuffSkill skill||NativeCareer(actor)!=skill.Career)
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The original targeted skill is unavailable.");
            if(!fight.statuses.TryGetValue(request.Target,out var unit)||unit?.fatherObject is not Enemy||!Living(fight,unit))
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The originally selected enemy has retired.");
            ObserveFieldBody(unit);
            if(!fieldBodies.TryGetValue((scope,unit.InstanceId),out var body)||body.Birth!=request.Birth||!ReferenceEquals(body.Status,unit))
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The target was replaced.");
            if(nextMarkTurn.TryGetValue((scope,actor,skill.Skill),out int next)&&OwnerTurn(scope,actor)<next)
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"The native skill is still cooling down.");
            return Result<Unit>.Success(Unit.Value);
        }
        private void ApplyMarkToEnemy(ScopeRef scope,string actor,MarkRequest request,ReactionEntry entry,StatusManager original)
        {
            var skill=(TargetedBuffSkill)entry.Rule;
            if(!ReferenceEquals(FightManager.Instance.statuses[request.Target],original)||original.AddBuff(skill.Buff,skill.Stacks)==null||
                (original.GetBuff(skill.Buff)?.buffConfig?.Level??0)<1)throw new InvalidOperationException("The original enemy did not accept the native status.");
            nextMarkTurn[(scope,actor,skill.Skill)]=(int)Math.Min(int.MaxValue,(long)OwnerTurn(scope,actor)+skill.Cooldown);
            Diag.For(log, "career.target-skill")?.Write(
                ("action", request.Action), ("player", actor), ("target", request.Target),
                ("birth", request.Birth), ("status", skill.Buff));
        }
        private sealed partial class Turn
        {
            public Result<Unit> UseTargetedSkill(string localId)
            {
                Check();
                if(Moment!=CareerMoment.Skill||!HasCareer||!ValidId(localId)||!host.reactions.TryGetValue((source.Provider.Value,localId),out var rule)||
                    !rule.Sessions.Contains(source)||rule.Rule is not TargetedBuffSkill skill||skill.Skill!=Definition||skill.Career!=active.Rule.Spec.Career)
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Only the declared original skill can apply this mark.");
                var fight=FightManager.Instance;var unit=(ActorFrame!=null?ActorFrame.Target:executor.Target) as StatusManager;
                if(fight==null||fight.IsFake||unit==null||unit.fatherObject is not Enemy||!Living(fight,unit))
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"请选择仍在场的原敌人。");
                if(ActorFrame!=null)
                {
                    if(!host.IsFieldAuthority||!ActorFrame.Live()||!ActorFrame.Enemies.Contains(unit)||Cooldown(Definition)!=0||
                        !fight.statuses.TryGetValue(unit.InstanceId,out var original)||!ReferenceEquals(original,unit))
                        return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"当前投影或目标已经失效。");
                    if(unit.AddBuff(skill.Buff,skill.Stacks)==null||(unit.GetBuff(skill.Buff)?.buffConfig?.Level??0)<1)
                        return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"原敌人未接受该状态。");
                    SetCooldown(Definition,skill.Cooldown);
                    return Result<Unit>.Success(Unit.Value);
                }
                if(Cooldown(Definition)>0||host.awaitingMarks.ContainsKey((Battle,skill.Skill)))
                    return Result<Unit>.Failure(CoreErrorCode.Conflict,"该技能仍在冷却或等待主机确认。");
                host.ObserveFieldBody(unit);var room=host.network.CurrentMembership;
                var slot=host.IsFieldAuthority?host.FieldSlot(Battle):(host.fieldSlots.TryGetValue(Battle,out var remote)?remote:null);
                if(slot==null||slot.Room!=room.RoomId||slot.Membership!=room.Generation||!host.fieldBodies.TryGetValue((Battle,unit.InstanceId),out var identified))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"等待房主确认原战斗和目标。");
                var req=new MarkRequest{Provider=rule.Provider,Rule=localId,Signature=rule.Signature,Target=unit.InstanceId,Birth=identified.Birth,
                    Room=room.RoomId,Membership=room.Generation,Nonce=slot.Nonce,Action=Guid.NewGuid().ToString("N")};
                string intent="career-mark/"+req.Action;
                if(host.IsFieldAuthority)
                {
                    var valid=host.CheckMark(Battle,Player.Id,intent,req);if(!valid.IsSuccess)return valid;
                    host.ApplyMarkToEnemy(Battle,Player.Id,req,rule,unit);SetCooldown(Definition,skill.Cooldown);return Result<Unit>.Success(Unit.Value);
                }
                var sent=host.commands.SubmitNetworkAction(new NetworkActionRequest<MarkRequest>(host.system.Provider.Value+"/UseTargetedCareerBuff",1,Battle,intent,req));
                if(!sent.IsSuccess)return Result<Unit>.Failure(sent.Error);
                host.awaitingMarks[(Battle,skill.Skill)]=new SentMark{Actor=active,Role=RoleTable.Instance,Request=req,Rule=rule,Ticket=sent.Value,SubmittedTurn=host.TurnNumber(Battle)};
                return Result<Unit>.Success(Unit.Value);
            }
        }
        private void TickTargetedSkills()
        {
            foreach(var kv in awaitingMarks.ToArray())
            {
                var sent=kv.Value;var room=network.CurrentMembership;
                if(!scopes.IsLive(kv.Key.Scope)||room.RoomId!=sent.Request.Room||room.Generation!=sent.Request.Membership)
                {
                    awaitingMarks.Remove(kv.Key);
                    Diag.For(log, "career.target-skill-ended")?.Write(("action", sent.Request.Action), ("reason", "original-battle-closed"));
                    continue;
                }
                var receipt=commands.GetNetworkResult(sent.Ticket);
                if(!receipt.IsSuccess||receipt.Value.Status==OperationStatus.Accepted)continue;
                awaitingMarks.Remove(kv.Key);
                if(receipt.Value.Status==OperationStatus.Committed)
                {
                    var spec=(TargetedBuffSkill)sent.Rule.Rule;
                    if(!ReferenceEquals(sent.Role,RoleTable.Instance)||!ReferenceEquals(sent.Role.Career,sent.Actor.Executor.dataConfig)||
                        !ReferenceEquals(sent.Actor.Unit,FightPlayer.Instance?.Status))
                    {
                        Diag.For(log, "career.target-skill-unresolved")?.Write(("action", sent.Request.Action), ("reason", "original-recipient-changed"));
                        UIManager.Instance?.ShowTip("原目标已生效，技能冷却无法写回原角色。");
                        continue;
                    }
                    int elapsed=Math.Max(0,TurnNumber(kv.Key.Scope)-sent.SubmittedTurn);
                    sent.Role.SkillTime[spec.Skill]=Math.Max(0,spec.Cooldown-elapsed);
                    sent.Actor.Executor.UpdateSkillTime();
                    PublishMediaSkill(kv.Key.Scope,scopes.LocalPlayer.Id,spec.Skill,"career-target/"+sent.Request.Action);
                }
                else UIManager.Instance?.GetUI<CaptionUI>("CaptionUI")?.ShowCaption(receipt.Value.Error?.Message??"原目标技能未生效。",CaptionStyle.Top,3f,1.5f,3);
            }
        }
        private void ReleaseReactions(ScopeRef scope)
        {
            foreach(var k in awaitingMarks.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())awaitingMarks.Remove(k);
            foreach(var k in nextMarkTurn.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())nextMarkTurn.Remove(k);
            foreach(var k in actorStarts.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())actorStarts.Remove(k);
            ReleaseGoldTrades(scope);ReleaseDamageReactions(scope);
            if(scope.Kind==ScopeKind.Battle)moneyPreviewCards.Clear();
        }
    }
}
