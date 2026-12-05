using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Careers
{
    public enum RankMoment { TierReached, HolderTurn, TeamTurn, PlayerAction, Named }
    public enum RankRecipient { Holder, Actor, Party }
    public enum RankBenefit { Buff, Power, Shield, MaxHealth, Healing, MaxHealthThenHeal }
    public enum RankAmountBasis { Fixed, StartingMaxHealthPercent, CurrentMaxHealthPercent }

    /// <summary>A TierReached rule applies once per native battle for each unlocked tier. Other rules include all tiers up to the current level.</summary>
    public sealed class CareerRankEffect
    {
        public int Threshold { get; }
        public RankMoment Moment { get; }
        public RankRecipient Recipient { get; }
        public RankBenefit Benefit { get; }
        public int Amount { get; }
        public int FlatBonus { get; }
        public int Minimum { get; }
        public RankAmountBasis Basis { get; }
        public string Buff { get; }
        public string Signal { get; }
        public string RequiredField { get; }
        public CareerRankEffect(int threshold,RankMoment moment,RankRecipient recipient,RankBenefit benefit,int amount,
            RankAmountBasis basis=RankAmountBasis.Fixed,string buff="",string signal="",string requiredField="",int flatBonus=0,int minimum=1)
        { Threshold=threshold;Moment=moment;Recipient=recipient;Benefit=benefit;Amount=amount;FlatBonus=flatBonus;Minimum=minimum;Basis=basis;Buff=buff;Signal=signal;RequiredField=requiredField; }
    }

    public sealed class CareerRankBranch
    {
        public string Id { get; }
        /// <summary>Empty selects the fallback branch. Otherwise this matches the real starting adventure career.</summary>
        public string Career { get; }
        public IReadOnlyList<CareerRankEffect> Effects { get; }
        /// <summary>Optional private native buff tooltip fields, such as Name, Name_en and Description_ja.</summary>
        public IReadOnlyDictionary<string,string> Display { get; }
        public CareerRankBranch(string id,string career,IEnumerable<CareerRankEffect> effects,IReadOnlyDictionary<string,string>? display=null)
        {
            Id=id;Career=career;Effects=Array.AsReadOnly(effects.ToArray());
            Display=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>((display??new Dictionary<string,string>()).ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal));
        }
    }

    /// <summary>One authenticated, actually executed source-card step raises this player's track. At its maximum the three native cap fields cover all four origins.</summary>
    public sealed class CareerRankTrack
    {
        public string Id { get; } public string Version { get; } public string SourceCard { get; } public string DisplayBuff { get; }
        public int Maximum { get; } public int OverflowOriginCapIncrease { get; } public string LegacyPrefix { get; }
        public IReadOnlyList<CareerRankBranch> Branches { get; }
        public CareerRankTrack(string id,string version,string sourceCard,string displayBuff,int maximum,int overflowOriginCapIncrease,
            IEnumerable<CareerRankBranch> branches,string legacyPrefix="")
        { Id=id;Version=version;SourceCard=sourceCard;DisplayBuff=displayBuff;Maximum=maximum;OverflowOriginCapIncrease=overflowOriginCapIncrease;
            Branches=Array.AsReadOnly(branches.ToArray());LegacyPrefix=legacyPrefix; }
    }

    public sealed class CareerRankSnapshot
    {
        public string Track { get; } public string Branch { get; } public string OriginalCareer { get; } public OwnerRef Player { get; }
        public int Level { get; } public int Maximum { get; }
        public CareerRankSnapshot(string track,string branch,string originalCareer,OwnerRef player,int level,int maximum)
        {Track=track;Branch=branch;OriginalCareer=originalCareer;Player=player;Level=level;Maximum=maximum;}
    }

    public interface ICareerProgressionApi
    {
        Result<Revision> RegisterTrack(CareerRankTrack track);
        Result<Revision> UpdateTrack(CareerRankTrack track,Revision expected);
        Result<Unit> WithdrawTrack(string id,Revision expected);
        Result<CareerRankSnapshot> GetOwnTrack(ScopeRef battle,string provider,string id);
        /// <summary>Queries this member's original, atomically saved promotion after the battle has closed. The adventure must still identify the same local run.</summary>
        Result<CareerRankReceipt> GetOwnAdvance(ScopeRef adventure,string provider,string id,string play,int step);
    }

    public sealed class CareerRankReceipt
    {
        public string Track {get;} public OwnerRef Player {get;} public string OriginalCareer {get;} public string Branch {get;}
        public string Play {get;} public int Step {get;} public int Before {get;} public int After {get;}
        public IReadOnlyList<int> OriginCapsBefore {get;} public IReadOnlyList<int> OriginCapsAfter {get;}
        public CareerRankReceipt(string track,OwnerRef player,string originalCareer,string branch,string play,int step,int before,int after,
            IEnumerable<int> capsBefore,IEnumerable<int> capsAfter)
        { Track=track;Player=player;OriginalCareer=originalCareer;Branch=branch;Play=play;Step=step;Before=before;After=after;
            OriginCapsBefore=Array.AsReadOnly(capsBefore.ToArray());OriginCapsAfter=Array.AsReadOnly(capsAfter.ToArray()); }
    }

    /// <summary>Available during an original authenticated ICareerAuthorityTurn. Declared named signals belong to the caller's track and the original actor.</summary>
    public interface ICareerProgressionSource
    {
        Result<CareerRankSnapshot> ReadRank(string track);
        Result<Unit> PublishRankSignal(string track,string signal,string step);
    }
}
