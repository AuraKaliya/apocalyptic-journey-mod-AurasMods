using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    // 只保留召唤时的战斗能力。队友没有可用于写入成长证明的角色、账户或存档。
    private readonly Dictionary<(ScopeRef Scope,string Track,string Unit),RankMember> seatRanks=new();

    internal void ReleaseSeatRanks(ScopeRef scope,StatusManager body)
    {
        foreach(var key in seatRanks.Where(p=>p.Key.Scope.Equals(scope)&&ReferenceEquals(p.Value.Body,body)).Select(p=>p.Key).ToArray())
            seatRanks.Remove(key);
    }

    internal void CaptureSeatRanks(ScopeRef scope,string summoner,StatusManager body)
    {
        if(!IsFieldAuthority||!scopes.IsLive(scope)||companionOrigins.ReadSeatCareer(body)==null)return;
        var owner=PlayerBody(scope,summoner);
        var seat=boardEffects!.Bind(system).GetCombatSnapshot(scope);
        var unit=seat.IsSuccess?seat.Value.Units.FirstOrDefault(u=>u.InstanceId==body.InstanceId):null;
        if(owner!=null&&unit!=null)
            foreach(var p in combatValues.Where(v=>v.Key.Scope.Equals(scope)&&v.Key.Member==summoner&&v.Key.Body==owner.Unit.Generation).ToArray())
                combatValues[(scope,p.Key.Rule,body.InstanceId,unit.Unit.Generation,p.Key.Name)]=p.Value;
        foreach(var track in rankTracks.Values.ToArray())
        {
            var origin=GetRankMember(scope,track,summoner);
            if(origin==null)continue;
            var key=(scope,track.Key,body.InstanceId);
            if(seatRanks.TryGetValue(key,out var prior)&&ReferenceEquals(prior.Body,body))continue;
            seatRanks[key]=new RankMember{Scope=scope,Track=track.Key,Signature=track.Signature,TrackRule=track,
                Player=body.InstanceId,Career=origin.Career,Branch=origin.Branch,Rule=origin.Rule,Level=origin.Level,
                Maximum=origin.Maximum,Room=origin.Room,Members=origin.Members,Seat=origin.Seat,OpeningMax=body.MaxHp,
                Body=body,Projected=true};
        }
    }

    private RankMember? CombatRank(ScopeRef scope,RankDeclaration track,string unit)
    {
        if(!seatRanks.TryGetValue((scope,track.Key,unit),out var member))return GetRankMember(scope,track,unit);
        if(FightManager.Instance is not {} fight||fight.IsFake||!Living(fight,member.Body)||
            !ReferenceEquals(member.TrackRule,track)||companionOrigins.ReadSeatCareer(member.Body)==null||
            !RankSeat(scope,member.Seat,member.Room,member.Members))return null;
        return member;
    }
    private IEnumerable<RankMember> CombatParty(ScopeRef scope,RankDeclaration track)
    {
        var ids=RankParty().Concat(seatRanks.Keys.Where(k=>k.Scope.Equals(scope)&&k.Track==track.Key)
            .Select(k=>k.Unit).OrderBy(id=>id,StringComparer.Ordinal)).ToArray();
        foreach(string id in ids)if(CombatRank(scope,track,id) is {} member)yield return member;
    }
    private void SeatRankEvent(ActorCardFrame frame,RankMoment moment)
    {
        foreach(var track in rankTracks.Values.ToArray())
        {
            if(CombatRank(frame.Battle,track,frame.Actor.InstanceId) is not {Projected:true} actor)continue;
            if(moment==RankMoment.HolderTurn)EmitRank(actor,actor,moment,frame.Action);
            else foreach(var origin in CombatParty(frame.Battle,track).ToArray())
                EmitRank(origin,actor,moment,frame.Action);
        }
    }
    private void DeliverSeatRank(RankMember recipient,CareerRankEffect effect,int amount)
    {
        if(!ReferenceEquals(CombatRank(recipient.Scope,recipient.TrackRule,recipient.Player),recipient))return;
        var body=recipient.Body;
        static int Plus(int value,int n)=>(int)Math.Min(int.MaxValue,(long)value+n);
        switch(effect.Benefit)
        {
            case RankBenefit.Power:companionOrigins.GrantSeatEnergy(body,amount);break;
            case RankBenefit.Shield:body.Defend=Plus(body.Defend,amount);break;
            case RankBenefit.Healing:body.Heal(amount,"Heal");break;
            case RankBenefit.Buff:body.AddBuff(effect.Buff,amount);break;
            case RankBenefit.MaxHealth:case RankBenefit.MaxHealthThenHeal:
                int before=body.MaxHp;
                body.MaxHp=Plus(before,amount);
                if(effect.Benefit==RankBenefit.MaxHealthThenHeal&&body.MaxHp>before)body.Heal(body.MaxHp-before,"Heal");
                break;
        }
        body.UpdateStatus(true);
    }
}
