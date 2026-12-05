using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>Bind one original selected training effect to a player's adventure counter and exact battle status.</summary>
public sealed class FamiliarDefeatCounter
{
    public string Plan {get;}
    public string EffectKind {get;}
    public string Version {get;}
    public string RoleField {get;}
    public string Status {get;}
    public FamiliarDefeatCounter(string plan,string effectKind,string version,string roleField,string status)
    {Plan=plan;EffectKind=effectKind;Version=version;RoleField=roleField;Status=status;}
}

public interface IFamiliarDefeatCounterApi
{
    Result<Revision> RegisterDefeatCounter(FamiliarDefeatCounter rule,Revision? expected=null);
    Result<Unit> WithdrawDefeatCounter(string plan,string effectKind,Revision expected);
}
