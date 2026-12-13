using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.State;
using Terrias.Storage;
using Terrias.Presentation;
using Terrias.Companions;

namespace Terrias;

public sealed class TerriasModule : ICoreModule
{
    private TerriasViews? presentation;
    public Result<Unit> Activate(ICoreSession session)
    {
        var files = session.GetService<ISystemFileApi>();
        if(!files.IsSuccess)return Result<Unit>.Failure(files.Error);
        var registered=LegacyCollections.Register(files.Value);
        if(!registered.IsSuccess)return registered;
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);
        if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
        var collections=session.GetService<Aura.Core.Api.Companions.ICompanionCollectionApi>();
        if(!collections.IsSuccess)return Result<Unit>.Failure(collections.Error);
        var spirits=collections.Value.RegisterCollection(new Aura.Core.Api.Companions.CompanionCollectionDefinition("Spirits",int.MaxValue,6));
        if(!spirits.IsSuccess)return Result<Unit>.Failure(spirits.Error);
        var intents=ProjectionIntents.Register(session,runtime.Value);
        if(!intents.IsSuccess)return intents;
        var progression=SpiritProgression.Register(session);
        if(!progression.IsSuccess)return progression;
        var dimensions=DimensionCards.Register(session,runtime.Value);
        if(!dimensions.IsSuccess)return dimensions;
        var career=Roles.WunaSolar.Register(session,runtime.Value);
        if(!career.IsSuccess)return career;
        var loneer=Roles.LoneerMorning.Register(session,runtime.Value);
        if(!loneer.IsSuccess)return loneer;
        var moon=Roles.ColumbinaMoon.Register(session,runtime.Value);
        if(!moon.IsSuccess)return moon;
        var training=Companions.FamiliarTraining.Register(session,runtime.Value);
        if(!training.IsSuccess)return training;
        var familiars=Companions.NativeFamiliars.Register(session,runtime.Value);
        if(!familiars.IsSuccess)return familiars;
        var masks=Masquerade.ThousandSelves.Register(session,runtime.Value);
        if(!masks.IsSuccess)return masks;
        var origins=Roles.OriginBlessings.Register(session,runtime.Value);
        if(!origins.IsSuccess)return origins;
        var forms=Masquerade.Polymorph.Register(session,runtime.Value);
        if(!forms.IsSuccess)return forms;
        var ranks=Roles.MoonConstellations.Register(session,runtime.Value);
        if(!ranks.IsSuccess)return ranks;
        var jackpot=Companions.LuckyJackpot.Register(session,runtime.Value);
        if(!jackpot.IsSuccess)return jackpot;
        var gold=Roles.OlimyaGold.Register(session,runtime.Value);
        if(!gold.IsSuccess)return gold;
        presentation=new TerriasViews(session);
        var views=presentation.Register(runtime.Value);
        return views.IsSuccess?PublishedTerriasMedia.Register(session):views;
    }

    public void Deactivate(ModuleStopReason reason) => presentation?.Dispose();
}
