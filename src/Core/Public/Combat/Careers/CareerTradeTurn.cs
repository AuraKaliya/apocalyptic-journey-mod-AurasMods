using System;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Careers
{
    /// <summary>Personal currency and the native check die during an original combat effect.</summary>
    public interface ICareerTradeTurn : ICareerWorldTurn, ICareerCardOperations
    {
        int AdventureGold {get;}
        int ReadOriginalCardValue(string field);
        void SetOriginalCardValue(string field,int value);
        void DiscardEntireHand();
        int Energy {get;}
        /// <summary>During a settlement continuation, checks the physical player round in which the order originated.</summary>
        bool IsOriginalPlayerTurn {get;}
        /// <summary>The latest actual entry of this physical card into this player's hand in this battle.</summary>
        string HandArrival(string instance);
        void RefreshTradePreviews();
        /// <summary>Runs the continuation once, in its original battle, after the host has read back the original role wallet.
        /// A zero-value settlement still consumes the original effect or round once.</summary>
        Result<Unit> SettleGold(string localId,Action<ICareerTradeTurn,CareerGoldChange> after);
        int RollCheckDie(string step);
        Result<Unit> UseTargetedSkill(string localId);
        void ClearShield();
        void SetValueDisplay(int value);
        void DamageUnit(string unit,int amount,string damageType);
    }

    public sealed class CareerGoldChange
    {
        public string Operation {get;}
        public int Requested {get;}
        public int Before {get;}
        public int After {get;}
        public int StatusBalance {get;}
        public int StatusCredit {get;}
        public CareerGoldChange(string operation,int requested,int before,int after,int statusBalance,int statusCredit)
        {Operation=operation;Requested=requested;Before=before;After=after;StatusBalance=statusBalance;StatusCredit=statusCredit;}
    }
}
