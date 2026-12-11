using System;

namespace Aura.Core.Api.Combat.Careers;

/// <summary>The holder's committed grant, measured before the native BUFF limit discards overflow.</summary>
public sealed class CareerStackGain
{
    public int Before { get; }
    public int Amount { get; }
    public int Period { get; }
    public long Total => (long)Before + Amount;
    public int Remainder => (int)(Total % Period);
    public int Cycles => (int)(Total / Period);

    public CareerStackGain(int before, int amount, int period)
    {
        if (before < 0) throw new ArgumentOutOfRangeException(nameof(before));
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
        Before = before % period;
        Amount = amount;
        Period = period;
    }
}

public interface ICareerStackGainTurn
{
    CareerStackGain? StackGain { get; }
    bool WasGrantedBy(ICareerTurn turn);
}

public sealed partial class CareerRule
{
    public string? CyclingBuff { get; private set; }
    public int StackPeriod { get; private set; }

    /// <summary>Keep the remainder on an owned BUFF and notify its holder once per positive native grant.</summary>
    public CareerRule WithStackCycle(string buff, int period)
    {
        if (string.IsNullOrWhiteSpace(buff)) throw new ArgumentException("A buff identity is required.", nameof(buff));
        if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
        var copy = (CareerRule)MemberwiseClone();
        copy.CyclingBuff = buff;
        copy.StackPeriod = period;
        return copy;
    }
}
