using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Tactics;
using Aura.Core.Simulation;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal CardForecastBook? Forecasts;
    private TacticalFrame SeatPerspective(ScopeRef battle,RoleDeck deck,RoleProgramFrame current,
        IReadOnlyDictionary<string,RoleProgramFrame> approved,Func<RoleDeckCard,int> debit)
    {
        var f=new TacticalFrame{Career=deck.Career,Round=deck.Round,Previous=deck.Decisions.Previous?.Definition??"",
            LastOutcome=deck.Decisions.Previous?.Outcome};
        foreach(var cd in deck.SkillTime)f.Clock.Add(cd.Key,cd.Value);
        var cards=new List<VisibleHandCard>();
        var programs=new Dictionary<string,CardRule>();
        var units=new List<VisibleUnit>();
        var effects=new Dictionary<string,UnitRule>();
        foreach(var unit in current.Allies.Concat(current.Opponents))
        {
            var live=Combat.Careers.NativeCareerStatusImage.LiveBuffs(unit).Select(x=>x.buffConfig).Where(x=>x.Level>0).ToArray();
            var buffs=live.Select(x=>new VisibleBuff(x.BuffId,x.Level)).ToArray();
            var side=unit==current.Actor?VisibleSide.LocalPlayer:current.Allies.Contains(unit)?VisibleSide.Ally:VisibleSide.Enemy;
            units.Add(new VisibleUnit(unit.InstanceId,unit.Name,side,unit.CurHp,unit.MaxHp,unit.Defend,unit.CurHp>0,buffs));
            effects[unit.InstanceId]=new UnitRule(unit.fatherObject is FightPlayer,unit.dynamicVariables,unit.DamageFilter,
                live.Any(x=>!StatusMath.Supported(x.BuffId,x.UpperBound,x.ReducePerUse,x.ReducePerAttacked))?"投影状态需要实际结算":null,
                shieldKnown:unit.fatherObject is OtherObj or FightPlayer);
        }
        foreach(var card in deck.Hand)
        {
            bool eligible=approved.TryGetValue(card.VirtualId,out var frame);
            string mode=ProjectionOption(card,"TargetMode").ToLowerInvariant();
            bool manual=mode is "singlefriendly" or "singleenemy" or "anysingleunit"||mode==""&&NeedsRoleTarget(card);
            if(card.Held||card.Unavailable)f.Unselectable.Add(card.VirtualId);
            if(card.Tags.Contains("Froze"))f.BurnProtected.Add(card.VirtualId);
            var target=manual?SimulationTarget.Selected:SimulationTarget.Self;
            var legal=eligible&&manual?RoleTargets(card,frame!,true).Select(u=>u.InstanceId).ToArray():null;
            int price=eligible?frame!.Price!.Debit:card.Held||card.Unavailable?card.Price:debit(card);
            var name=card.Config?.data?.Localize("Name");
            var item=new VisibleHandCard(card.VirtualId,card.Id,string.IsNullOrWhiteSpace(name)?"手牌":name!,
                eligible?frame!.Price!.Threshold:price,price,eligible&&frame!.Price!.CanPay,target,legalTargets:legal){RecheckEnergy=eligible};
            cards.Add(item);f.Tags[item.InstanceId]=card.Tags.ToArray();
            if(card.Enchantment!=null)f.Enchanted.Add(item.InstanceId);
            if(card.Config!=null)f.Numbers[item.InstanceId]=VisibleKnowledge.Numbers(key=>card.Config.Vars.GetValueOrDefault(key,""));
            string script=card.Config?.data?.GetValueOrDefault("UseScript","")??"";
            if(eligible&&!manual)
            {
                var affected=RoleTargets(card,frame!,true).Select(u=>u.InstanceId).ToArray();
                if(affected.Length>0&&(affected.Length>1||affected[0]!=current.Actor.InstanceId))
                    f.Affected[item.InstanceId]=affected;
            }
            if(manual)f.Purpose[item.InstanceId]=ProjectionOption(card,"TargetUse").ToLowerInvariant() switch
            {
                "healing"=>AutoTargetUse.Healing,"support"=>AutoTargetUse.Support,"offence"=>AutoTargetUse.Offence,
                _ when mode=="singleenemy"=>AutoTargetUse.Offence,
                _=>TargetPurpose(script,Combat.Careers.CareerRuleService.Polarity)
            };
            var gap=script.Length==0||card.Enchantment!=null||card.Burn||card.Recycle||card.Ouroboros||card.Combo||mode.StartsWith("random",StringComparison.Ordinal)
                ?"需要投影原生结算":null;
            if(IsTimedTemplate(card.Tags.Contains("Instant"),frame?.SeatCard?.Effect?.Kind,frame?.SeatCard?.Form!=null))gap=CardRule.Deferred;
            int extra=card.Config==null?0:RoleInteger(card.Config.Vars,"ExUseCount");
            int repeats=(int)Math.Clamp((long)(current.Actor.dynamicVariables.TryGetValue("UseCount",out var uses)?uses:1)+extra,1,256);
            programs[item.InstanceId]=CardRule.Read(script,target,false,repeats,gap,card.Enchantment?.data?.GetValueOrDefault("UseScript",""),
                card.Config?.Vars.GetValueOrDefault("IsAllFriend","")=="True",NativeSimulationSource.StatusLimit)
                .Subsequent(Math.Clamp(1L+extra,1,256));
        }
        var vars=FightManager.Instance.TempVarsMap;
        var rules=new BattleRules(this,vars.GetValueOrDefault("Strength"),vars.GetValueOrDefault("Perceive"),Commands.DebugPlayerDefendGainMultiplier,
            programs,effects,seatPowerCap:deck.MaxEnergy);
        f.State=new BattleSnapshot(battle,scopes.LocalPlayer,new Revision(deck.Revision),current.Actor.InstanceId,true,deck.Energy,
            deck.Draw.Count,deck.Discard.Count,cards,units,Forecasts?.Freeze(cards,rules)??rules);
        return f;
    }
}
