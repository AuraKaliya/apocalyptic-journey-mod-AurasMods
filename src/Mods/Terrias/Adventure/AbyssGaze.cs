using Aura.Core.Api.Combat.Difficulties;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Adventure;

public sealed class AbyssGaze : ICoreModule
{
    public Result<Unit> Activate(ICoreSession session)
    {
        var service=session.GetService<IDifficultyApi>();if(!service.IsSuccess)return Result<Unit>.Failure(service.Error);
        if(service.Value is not ICardGainDifficultyApi api)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"深渊凝视需要真实持牌者的个人回合。");
        const string prefix="Terrias_terrias_abyss_gaze_";
        var result=api.RegisterCardGain(new CardGainDifficulty("AbyssGaze","1",NativeDifficulties.HardRow("terrias_abyss_gaze"),1,new[]{
            new CardGainTier(prefix+"i",new[]{10},dedicatedRoundCounter:true),new CardGainTier(prefix+"ii",new[]{10,15},15,dedicatedRoundCounter:true),
            new CardGainTier(prefix+"iii",new[]{10,15},15,20,dedicatedRoundCounter:true)}));
        return result.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(result.Error);
    }
    public void Deactivate(ModuleStopReason reason) { }
}
