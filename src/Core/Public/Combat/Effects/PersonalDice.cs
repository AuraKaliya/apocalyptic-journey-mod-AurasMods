using Aura.Core.Api.Hosting;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Combat.Effects;

/// <summary>A real local player's numeric or check die. Both the rolled value and its additive bonus receive the signed adjustment.</summary>
public enum PersonalDieKind { Value, Check }

public sealed class PersonalDieRoll
{
    public ScopeRef Adventure { get; }
    public ScopeRef? Battle { get; }
    public OwnerRef Player { get; }
    public PersonalDieKind Kind { get; }
    public int Value { get; }
    public int Bonus { get; }
    public string Source { get; }
    internal PersonalDieRoll(ScopeRef adventure,ScopeRef? battle,OwnerRef player,PersonalDieKind kind,int value,int bonus,string source)
    {Adventure=adventure;Battle=battle;Player=player;Kind=kind;Value=value;Bonus=bonus;Source=source;}
}

public static class PersonalDicePoints
{
    /// <summary>Each provider returns its additive change. Core totals accepted changes once after native and career modifiers.</summary>
    public static readonly TransformPoint<PersonalDieRoll,int> Adjust=new("Adventure.PersonalDie");
}
