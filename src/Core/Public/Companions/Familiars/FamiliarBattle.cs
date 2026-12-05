using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    /// <summary>Runs after a hostile original status has actually used its native direct-health script. Each recipient is the owner of their previously selected native Partner.</summary>
    public sealed class FamiliarStatusReward
    {
        public string SourceStatus{get;}public string GrantedStatus{get;}public int Divisor{get;}public int Amount{get;}
        public FamiliarStatusReward(string sourceStatus,string grantedStatus,int divisor,int amount=1)
        {SourceStatus=sourceStatus;GrantedStatus=grantedStatus;Divisor=divisor;Amount=amount;}
    }
    public sealed class FamiliarBattleRule
    {
        public string Id{get;}public string Version{get;}public string Species{get;}public string Marker{get;}
        public IReadOnlyList<FamiliarStatusReward> Effects{get;}
        /// <summary>Any original player holding this status can spend a stack after both native resurrection sources decline.</summary>
        public string? RescueStatus{get;}
        public int MaximumDivisor{get;}
        public int SettlementPercent{get;}
        public int SettlementFlat{get;}
        public FamiliarBattleRule(string id,string version,string species,string marker,IEnumerable<FamiliarStatusReward> effects)
            :this(id,version,species,marker,effects,null,1,0,0){}
        private FamiliarBattleRule(string id,string version,string species,string marker,IEnumerable<FamiliarStatusReward> effects,string? rescue,int divisor,int percent,int flat)
        {Id=id;Version=version;Species=species;Marker=marker;Effects=Array.AsReadOnly(effects.ToArray());RescueStatus=rescue;MaximumDivisor=divisor;SettlementPercent=percent;SettlementFlat=flat;}
        public FamiliarBattleRule WithRescue(string status,int maximumDivisor)
            =>new FamiliarBattleRule(Id,Version,Species,Marker,Effects,status,maximumDivisor,SettlementPercent,SettlementFlat);
        /// <summary>The original owner's maximum grows by the flat amount plus the rounded-up percentage at a native victory or escape settlement.</summary>
        public FamiliarBattleRule WithSettlementGrowth(int percent,int flat)
            =>new FamiliarBattleRule(Id,Version,Species,Marker,Effects,RescueStatus,MaximumDivisor,percent,flat);
    }
    public interface IFamiliarBattleApi
    {
        Result<Revision> Register(FamiliarBattleRule rule);
        Result<Revision> Update(FamiliarBattleRule rule,Revision expected);
        Result<Unit> Withdraw(string id,Revision expected);
    }
}
