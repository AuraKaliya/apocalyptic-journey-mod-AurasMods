using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Effects;

/// <summary>At the original holder's turn, each native opponent receives floor(its original source stacks / divisor) output stacks.</summary>
public sealed class HolderRoundConversion
{
    public string Id {get;}
    public string Version {get;}
    public string RequiredStatus {get;}
    public string ReadStatus {get;}
    public string GrantedStatus {get;}
    public int Divisor {get;}
    public HolderRoundConversion(string id,string version,string requiredStatus,string readStatus,string grantedStatus,int divisor)
    {Id=id;Version=version;RequiredStatus=requiredStatus;ReadStatus=readStatus;GrantedStatus=grantedStatus;Divisor=divisor;}
}
public interface IHolderRoundStatusApi
{
    Result<Revision> Register(HolderRoundConversion rule);
    Result<Revision> Update(HolderRoundConversion rule,Revision expected);
    Result<Unit> Withdraw(string id,Revision expected);
}
