using System;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Presentation;

public sealed partial class MorningNotation:ICoreModule
{
    internal const string Track="MorningOvertures";
    public Result<Unit> Activate(ICoreSession session)
    {
        var assets=session.GetService<IResourceApi>();if(!assets.IsSuccess)return Result<Unit>.Failure(assets.Error);
        var service=session.GetService<IPresentationApi>();if(!service.IsSuccess)return Result<Unit>.Failure(service.Error);
        if(service.Value is not ICombatNotationApi notation)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"本机缺少实战谱面接口。");
        for(int i=0;i<Files.Length;i++)
        {
            var result=assets.Value.RegisterResource(Files[i]);
            if(!result.IsSuccess&&i is 2 or 3)return Result<Unit>.Failure(result.Error);
        }
        var refs=Files.Select(f=>new PublishedResourceRef(new ResourceId(session.Provider,f.LocalId),f.Version,f.Sha256)).ToArray();
        string[] cards={"start","sustain","turn","close"};
        float[] sizes={48,68,52,54};
        string[][] inks={
            new[]{"#4F49A13D","#F3FBFF2E","#C7BDF0BD","#F5DFB5EB"},
            new[]{"#5046963D","#F6F5E72E","#F5F7EEBD","#FDE9B5EB"},
            new[]{"#4D35973D","#F1D7ED2E","#F1E4F4BD","#FDE6B6EB"},
            new[]{"#4445A13D","#DFF3FF2E","#E4F5FFBD","#FAE9B8EB"}};
        var glyphs=cards.Select((card,i)=>new CombatNotationGlyph("SUTC"[i].ToString(),"Terrias_terrias_stellar_overture_"+card,refs[4+i],refs[8+i],
            sizes[i],inks[i][0],inks[i][1],inks[i][2],inks[i][3]));
        var registered=notation.RegisterNotation(new CombatNotationDefinition(Track,Terrias.Roles.LoneerMorning.Career,"星谱",refs[2],refs[3],refs[0],refs[1],
            "Terrias/StarScoreHud","Terrias/CardUseStardust",Hud,Flights,new[]{"_TerriasLitAmount","_TerriasPulse","_TerriasFlowTime","_TerriasFlowStrength","_TerriasSlotIndex","_TerriasTint"},glyphs).WithLayout(Layout));
        return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
    }
    public void Deactivate(ModuleStopReason reason){}
}
