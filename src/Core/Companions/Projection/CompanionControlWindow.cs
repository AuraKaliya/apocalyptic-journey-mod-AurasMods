using System;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private Actor? LiveControllerSeat(ScopeRef battle,string id)=>
            actors.TryGetValue((battle,id),out var actor)&&actor.Data.RoleMaximum>0&&actor.Seat!=null&&
            !actor.Data.Retired&&ReferenceEquals(actor.Seat.Status,RoleBody(id))&&actor.Seat.Status is StatusManager body&&OwnsSeat(body)
            ?actor:null;

        private bool ApplySeatControl(RoleProgramFrame frame,CompanionCardEffect rule)
        {
            var source=LiveControllerSeat(frame.Battle,frame.Actor.InstanceId);
            if(source==null||source.Data.Token!=frame.Deck.Token||!ReferenceEquals(source.Seat,frame.Deck.Body)||
                frame.Selected.FirstOrDefault() is not {} selected||!ReferenceEquals(RoleBody(selected.InstanceId),selected))return false;
            var target=EffectTarget(frame.Battle,selected.InstanceId);
            if(!target.IsSuccess||target.Value.Data.Team!=CombatTeam.Enemies||
                !ReferenceEquals(target.Value.Model?.Status,selected)||!ControlWindow(target.Value,rule).IsSuccess)return false;
            var controller=new OwnerRef(OwnerKind.Player,source.Unit.InstanceId);
            ApplyControlCard(target.Value,controller,rule,frame.Action+"/"+Invariant(frame.EffectStep));
            // A marker may trigger a nested effect which removes its controller.
            if(LiveControllerSeat(frame.Battle,controller.Id)!=source&&target.Value.Data.Controller==controller.Id)
                ReleaseControl(target.Value);
            return true;
        }

        private void ReleaseSeatControls(ScopeRef battle,string id)
        {
            foreach(var target in actors.Values.Where(x=>x.Unit.Battle.Equals(battle)&&!x.Data.Retired&&
                x.Data.ControlSlots>0&&x.Data.Controller==id).ToArray())
                if(target.Data.Controller==id)ReleaseControl(target);
        }

        private void ReleaseControl(Actor target)
        {
            target.Data.ControlSlots=0;
            target.Data.ControlOrigin=target.Data.ControlLease="";
            target.Data.Controller=target.Data.Owner;
            target.Data.Side=target.Data.Team;
            target.Data.Sequence++;
            ClearControlMarker(target);
            if(target.Data.ControlSlots!=0)return;
            ObserveUnit(target,"Restored");
            if(target.Model!=null)ReviewIntent(target.Model);
            dirty=true;
            network?.ProjectionsChanged();
        }

        private Result<Unit> ControlWindow(Actor target,CompanionCardEffect rule)
        {
            if(rule.ControlStatus==null)return Ok();
            var fight=FightManager.Instance;
            if(fight==null||fight.IsFake||fight.fightType==FightType.None||target.Model is not Enemy enemy||enemy.Status==null||
                !fight.statuses.TryGetValue(target.Unit.InstanceId,out var status)||!ReferenceEquals(enemy.Status,status))
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"没有可供本次控制的原敌人。");
            ObserveControlMarker(target);
            if(target.Data.ControlSlots>0||status.GetBuff(rule.ControlStatus)!=null)
                return Fail<Unit>(CoreErrorCode.Conflict,"原目标已在控制中。");
            if(Singleton<GameConfigManager>.Instance?.GetTable(DataType.Buff)?.Getlines().Any(r=>r.TryGetValue("Id",out var id)&&id==rule.ControlStatus)!=true)
                return Fail<Unit>(CoreErrorCode.SourceUnavailable,"控制状态的原定义缺失。");
            var board=snapshot(target.Unit.Battle);if(!board.IsSuccess)return Result<Unit>.Failure(board.Error);
            int available=0;
            foreach(var unit in board.Value.Units)
            {
                if(unit.Dead||unit.CurHp<=0||unit.Team!=CombatTeam.Enemies||!fight.statuses.TryGetValue(unit.InstanceId,out var body)||body?.fatherObject is not Enemy)continue;
                if(actors.TryGetValue((target.Unit.Battle,unit.InstanceId),out var another)&&Same(another.Unit,unit.Unit))
                {
                    ObserveControlMarker(another);if(another.Data.ControlSlots>0)continue;
                }
                if(body.GetBuff(rule.ControlStatus)!=null)continue;
                available++;
            }
            return available>=rule.MinimumUncontrolledEnemies?Ok():Fail<Unit>(CoreErrorCode.Conflict,"仍存活且未被控制的原敌人数量不足。");
        }
        private void ApplyControlCard(Actor target,OwnerRef controller,CompanionCardEffect rule,string sourceStep)
        {
            if(rule.ControlStatus==null)
            {
                ApplyControl(target,controller,CombatTeam.Players,rule.Actions,rule.TargetPolicy,sourceStep:sourceStep);return;
            }
            var body=target.Model?.Status as StatusManager;string id=rule.ControlStatus;
            if(body==null||body.GetBuff(id)!=null)throw new InvalidOperationException("原敌或控制状态占位已改变。");
            using var nativeWrite=NativeCompanions.BeginMarker(body,id)??throw new InvalidOperationException("原敌权威状态栏已关闭，未写控制。");
            string lease=Guid.NewGuid().ToString("N");string oldLease=target.Data.ControlLease;
            try
            {
                nativeWrite.Bar.AddBuff(id,1);
                var actual=body.GetBuff(id);var current=snapshot(target.Unit.Battle);
                if(nativeWrite.Created==null||!ReferenceEquals(nativeWrite.Created,actual)||actual?.buffConfig?.Level!=1||
                    !ReferenceEquals(actual.buffConfig.status,body)||target.Data.ControlSlots!=0||target.Data.ControlLease!=oldLease||
                    !current.IsSuccess||!current.Value.Units.Any(u=>Same(u.Unit,target.Unit)&&!u.Dead&&u.CurHp>0)||
                    !actors.TryGetValue((target.Unit.Battle,target.Unit.InstanceId),out var active)||!ReferenceEquals(active,target)||
                    !ReferenceEquals(target.Model?.Status,body))throw new InvalidOperationException("本次原敌、原标记或控制位置在写入期间改变。");
                ApplyControl(target,controller,CombatTeam.Players,rule.Actions,rule.TargetPolicy,lease,sourceStep);
                if(target.Data.ControlLease!=lease||!ReferenceEquals(body.GetBuff(id),nativeWrite.Created))
                    throw new InvalidOperationException("原状态与本次受理的控制未能共同确认。");
                target.ControlMarker=nativeWrite.Created;target.ControlMarkerId=id;
            }
            catch(Exception failure)
            {
                if(target.Data.ControlLease==lease)
                {
                    target.Data.Controller=target.Data.Owner;target.Data.Side=target.Data.Team;target.Data.ControlSlots=0;
                    target.Data.ControlLease="";target.Data.ControlOrigin="";target.Data.Sequence++;
                    dirty=true;
                }
                string result="no-original-marker-written";
                if(nativeWrite.Created!=null)
                {
                    target.CancelledMarker=nativeWrite.Created;target.CancelledMarkerId=id;target.CancelledMarkerBody=body;
                    result=RetryCancelledMarker(target)?"original-marker-revoked":"original-marker-awaiting-reconciliation";
                }
                try{if(target.Model!=null)ReviewIntent(target.Model);network?.ProjectionsChanged();}
                catch(Exception ex){Diag.For(log, "companion.control-display-unavailable")?.Write(("step", sourceStep), ("reason", ex.GetBaseException()));}
                Diag.For(log, "companion.control-interrupted")?.Write(("step", sourceStep), ("unit", target.Unit.InstanceId), ("original", result));
                throw new InvalidOperationException("控制未完成，原件处理结果 "+result+"。"+failure.GetBaseException().Message,failure);
            }
            PublishControl(target);
        }
        private bool RetryCancelledMarker(Actor actor)
        {
            var marker=actor.CancelledMarker;string id=actor.CancelledMarkerId;
            if(marker==null)return true;
            try
            {
                if(actor.CancelledMarkerBody is StatusManager body&&body!=null&&ReferenceEquals(body.GetBuff(id),marker))
                {
                    body.RemoveBuff(id);
                    if(ReferenceEquals(body.GetBuff(id),marker))return false;
                }
                actor.CancelledMarker=null;actor.CancelledMarkerId="";actor.CancelledMarkerBody=null;return true;
            }
            catch(Exception error){ReportControlCleanup(actor,id,error);return false;}
        }
        private void ReportControlCleanup(Actor actor,string id,Exception error)
        {Diag.For(log, "companion.control-cleanup-pending")?.Write(("unit", actor.Unit.InstanceId), ("marker", id), ("reason", error.GetBaseException()));}
        private void ObserveControlMarker(Actor actor)
        {
            if(scopes.IsAuthority&&actor.Data.ControlSlots>0&&
                actors.TryGetValue((actor.Unit.Battle,actor.Data.Controller),out var seat)&&seat.Data.RoleMaximum>0&&
                LiveControllerSeat(actor.Unit.Battle,actor.Data.Controller)==null)
            {ReleaseControl(actor);return;}
            if(!scopes.IsAuthority||actor.ControlMarker==null||actor.ControlMarkerId.Length==0)return;
            var actual=actor.Model?.Status?.GetBuff(actor.ControlMarkerId);
            if(ReferenceEquals(actor.ControlMarker,actual)&&(actual?.buffConfig?.Level??0)>0)return;
            actor.ControlMarker=null;actor.ControlMarkerId="";
            actor.Data.ControlSlots=0;actor.Data.Controller=actor.Data.Owner;actor.Data.Side=actor.Data.Team;
            actor.Data.ControlLease="";actor.Data.ControlOrigin="";actor.Data.Sequence=checked(actor.Data.Sequence+1);
            ObserveUnit(actor,"Restored");
            if(actor.Model!=null)ReviewIntent(actor.Model);
            dirty=true;network?.ProjectionsChanged();
        }
        private void ClearControlMarker(Actor actor)
        {
            var item=actor.ControlMarker;string id=actor.ControlMarkerId;
            actor.ControlMarker=null;actor.ControlMarkerId="";
            if(item!=null&&actor.Model?.Status is StatusManager body&&ReferenceEquals(body.GetBuff(id),item))
            {actor.CancelledMarker=item;actor.CancelledMarkerId=id;actor.CancelledMarkerBody=body;RetryCancelledMarker(actor);}
        }
    }
}
