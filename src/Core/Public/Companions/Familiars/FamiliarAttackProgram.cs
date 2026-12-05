using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

public enum FamiliarAttackProgram { AdditionalSettlements, EveryCompletedSettlements }

public sealed class FamiliarAttackRule
{
    public string Plan {get;}
    public string EffectKind {get;}
    public string Version {get;}
    public FamiliarAttackProgram Program {get;}
    public string DamageType {get;}
    public int PerSettlement {get;}
    public FamiliarAttackRule(string plan,string effectKind,string version,FamiliarAttackProgram program,string damageType,int perSettlement=0)
    {Plan=plan;EffectKind=effectKind;Version=version;Program=program;DamageType=damageType;PerSettlement=perSettlement;}
}
public interface IFamiliarAttackProgramApi
{
    Result<Revision> RegisterAttackRule(FamiliarAttackRule rule,Revision? expected=null);
    Result<Unit> WithdrawAttackRule(string plan,string effectKind,Revision expected);
}
