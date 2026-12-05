using System.Collections.Generic;

namespace Aura.Core.Api.Combat.Careers
{
    /// <summary>Native operations on a physical hand card or a unit captured during this original callback.</summary>
    public interface ICareerCardOperations : ICareerBoardTurn, ICareerUnitTargets
    {
        bool DiscardHandCard(string instance);
        IReadOnlyDictionary<string,int> GetUnitBuffs(string unit,CareerBuffPolarity polarity=CareerBuffPolarity.Any);
        bool ChangeUnitBuff(string unit,string definition,int amount);
        bool RemoveUnitBuff(string unit,string definition);
        /// <summary>Positive net stacks removed from the original unit after synchronous listeners complete.</summary>
        int RemoveUnitBuffStacks(string unit,string definition);
        void SetShieldDisplay(int amount);
    }
}
