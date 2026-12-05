using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation;

/// <summary>A local introduction at the original native ready call. The provider owns its setting and presentation priority.</summary>
public sealed class BattleOpeningDefinition
{
    public string LocalId {get;}
    public string PersonalSetting {get;}
    public int Priority {get;}
    public bool IncludeCompanions {get;}
    public float LetterboxRatio {get;}
    public float StartDelaySeconds {get;}
    public BattleOpeningDefinition(string localId,string personalSetting,int priority=0,bool includeCompanions=true,
        float letterboxRatio=.13f,float startDelaySeconds=.30f)
    {
        LocalId=localId;PersonalSetting=personalSetting;Priority=priority;IncludeCompanions=includeCompanions;
        LetterboxRatio=letterboxRatio;StartDelaySeconds=startDelaySeconds;
    }
}

/// <summary>One native preparation can hold only this local participant's ready signal. Other room members retain their own original ready call.</summary>
public interface IBattleOpeningApi
{
    Result<Revision> RegisterBattleOpening(BattleOpeningDefinition definition,Revision? expected=null);
    Result<Unit> WithdrawBattleOpening(string localId,Revision expected);
}
