using System;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal static partial class MoonConstellations
{
    internal const string Track="Constellations",Dove="columbina",Traveler="traveler",Lunar="LunarReaction",Gravity="GravityInterference",MarrowGrowth="MarrowGrowth",FlowerWard="FlowerWard";
    private const string Native="Terrias_terrias_",Columbina="Terrias_columbina_columbina",Extraordinary="buff_extraordinary",Domain=Native+"moon_domain";
    private static CareerRankEffect Power(int n,RankMoment point,RankRecipient receivers,int amount,string signal="")=>
        new CareerRankEffect(n,point,receivers,RankBenefit.Power,amount,signal:signal);
    private static CareerRankEffect Shield(int n,RankMoment point,RankRecipient receivers,int percent)=>
        new CareerRankEffect(n,point,receivers,RankBenefit.Shield,percent,RankAmountBasis.CurrentMaxHealthPercent);
    private static CareerRankEffect Buff(int n,RankMoment point,RankRecipient receivers,int amount,string field="")=>
        new CareerRankEffect(n,point,receivers,RankBenefit.Buff,amount,buff:Extraordinary,requiredField:field);
    private static readonly CareerRankEffect MarrowBenefit=new CareerRankEffect(0,RankMoment.Named,RankRecipient.Holder,RankBenefit.MaxHealth,
        1,RankAmountBasis.CurrentMaxHealthPercent,signal:MarrowGrowth,flatBonus:1);
    private static readonly CareerRankEffect FlowerBenefit=new CareerRankEffect(0,RankMoment.Named,RankRecipient.Holder,RankBenefit.Shield,
        20,RankAmountBasis.CurrentMaxHealthPercent,signal:FlowerWard,minimum:0);
    private static CareerRankEffect Once(int n,int amount)=>Buff(n,RankMoment.TierReached,RankRecipient.Holder,amount);
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var content=session.GetService<IContentApi>();if(!content.IsSuccess)return Result<Unit>.Failure(content.Error);
        var api=session.GetService<ICareerProgressionApi>();if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        foreach(var item in new[]{(ContentKind.CardPack,"cardpack_more_dimensions"),(ContentKind.Card,"fate_star"),(ContentKind.Buff,"constellation")})
        {
            var bind=content.Value.RegisterContent(new ContentDefinition("Constellation."+item.Item1+"."+item.Item2,item.Item1,packageRow:new NativeTableRow("terrias",item.Item2)));
            if(bind.IsSuccess)continue;
            if(bind.Error.Code==CoreErrorCode.SourceUnavailable)
            {
                var tables=content.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));
                if(tables.IsSuccess&&tables.Value.Rows.Count==0)break;
            }
            return Result<Unit>.Failure(bind.Error);
        }
        var traveler=new CareerRankBranch(Traveler,"",new[]{
            MarrowBenefit,FlowerBenefit,Once(1,50),Shield(2,RankMoment.HolderTurn,RankRecipient.Holder,10),Once(3,100),
            Power(4,RankMoment.HolderTurn,RankRecipient.Holder,1),Once(5,100),
            Buff(6,RankMoment.TeamTurn,RankRecipient.Party,300),Shield(6,RankMoment.TeamTurn,RankRecipient.Party,20),
            Power(6,RankMoment.TeamTurn,RankRecipient.Party,2)},TravelerDisplay);
        var dove=new CareerRankBranch(Dove,Columbina,new[]{
            MarrowBenefit,FlowerBenefit,Power(1,RankMoment.Named,RankRecipient.Party,1,Lunar),
            new CareerRankEffect(1,RankMoment.Named,RankRecipient.Party,RankBenefit.MaxHealthThenHeal,1,RankAmountBasis.StartingMaxHealthPercent,signal:Lunar),
            Once(3,100),new CareerRankEffect(4,RankMoment.Named,RankRecipient.Holder,RankBenefit.MaxHealth,50,signal:Gravity),
            Once(5,100),Buff(6,RankMoment.PlayerAction,RankRecipient.Actor,80,Domain)},DoveDisplay);
        var registered=api.Value.RegisterTrack(new CareerRankTrack(Track,"1",Native+"fate_star",Native+"constellation",6,10,
            new[]{traveler,dove},"TerriasConstellation"));
        return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
    }
    internal static bool CanInterfereAtFifty(ICareerAuthorityTurn original)
    {
        if(original is not ICareerProgressionSource source)return false;
        var rank=source.ReadRank(Track);
        return rank.IsSuccess&&rank.Value.Branch==Dove&&rank.Value.Level>=2;
    }
    internal static void Signal(ICareerAuthorityTurn original,string signal,string step)
    {
        if(original is not ICareerProgressionSource source)return;
        var observed=source.PublishRankSignal(Track,signal,step);
        if(!observed.IsSuccess&&observed.Error.Code!=CoreErrorCode.SourceUnavailable)
            throw new InvalidOperationException(observed.Error.Message);
    }
}
