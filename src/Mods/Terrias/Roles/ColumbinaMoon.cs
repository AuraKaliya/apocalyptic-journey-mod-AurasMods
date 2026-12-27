using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Wallets;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Roles;

internal static partial class ColumbinaMoon
{
    private const string Row="Terrias_terrias_";
    internal const string Career="Terrias_columbina_columbina",Ripple=Row+"gravity_ripple";
    private const string Tide=Career+"_eternal_tide",Home=Career+"_homesickness";
    private const string Gravity=Row+"gravity_value",Domain=Row+"moon_domain",Marrow=Row+"frostmoon_marrow";
    private static readonly string[] Deck={"frostmoon_new_god","flower_sea_moon_night","moon_offering","kuutar_morning_mist","moon_homecoming_night","moon_chronicle_i","moon_chronicle_ii","moon_chronicle_iii","luonnotar","new_moon_blessing"};
    private static readonly string[] Statuses={"gravity_ripple","gravity_value","moon_domain","frostmoon_marrow","element_pyro","element_electro","element_cryo","element_hydro","element_dendro","dendro_core","frozen","moonlight"};
    private static readonly string[] Chronicles={Row+"moon_chronicle_i",Row+"moon_chronicle_ii",Row+"moon_chronicle_iii"};
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var content=session.GetService<IContentApi>();if(!content.IsSuccess)return Result<Unit>.Failure(content.Error);
        var career=session.GetService<ICareerRuleApi>();if(!career.IsSuccess)return Result<Unit>.Failure(career.Error);
        var worlds=session.GetService<ICareerWorldApi>();if(!worlds.IsSuccess)return Result<Unit>.Failure(worlds.Error);
        var entries=new List<(ContentKind Kind,string File,string Id)>{(ContentKind.Career,"columbina","columbina"),(ContentKind.Role,"columbina","columbina"),
            (ContentKind.Card,"columbina","columbina_eternal_tide"),(ContentKind.Card,"columbina","columbina_homesickness"),(ContentKind.CardPack,"terrias","cardpack_moon_homecoming")};
        entries.AddRange(Deck.Select(s=>(ContentKind.Card,"terrias",s)));entries.AddRange(Statuses.Select(s=>(ContentKind.Buff,"terrias",s)));
        foreach(var e in entries)
        {
            var registered=content.Value.RegisterContent(new ContentDefinition("Moon."+e.Kind+"."+e.Id,e.Kind,packageRow:new NativeTableRow(e.File,e.Id)));
            if(registered.IsSuccess)continue;
            if(registered.Error.Code==CoreErrorCode.SourceUnavailable)
            {var table=content.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));if(table.IsSuccess&&table.Value.Rows.Count==0)break;}
            return Result<Unit>.Failure(registered.Error);
        }
        var rule=career.Value.Register(new CareerRule(Career,"3",new[]{Tide,Home},Deck.Select(x=>Row+x),Statuses.Select(x=>Row+x),Array.Empty<string>())
            .WithSeatHandEntry().WithAutomaticTurns(Act).WithOtherHandCard(Row+"moon_offering"),Act);
        if(!rule.IsSuccess)return Result<Unit>.Failure(rule.Error);
        var wallet=session.GetService<ICardWalletRewardApi>();
        if(!wallet.IsSuccess)return Result<Unit>.Failure(wallet.Error);
        var blessing=wallet.Value.Register(new CardWalletRewardDefinition("NewMoonBlessing",Row+"new_moon_blessing","1",30,90));
        if(!blessing.IsSuccess)return Result<Unit>.Failure(blessing.Error);
        var field=worlds.Value.RegisterField(new CareerFieldDefinition(Domain,Career,"2",1,
            new[]{new CareerFieldTrigger(Row+"frostmoon_new_god"),new CareerFieldTrigger(Row+"flower_sea_moon_night",0,FieldTriggerMode.Observe),new CareerFieldTrigger(Row+"kuutar_morning_mist",0,FieldTriggerMode.Observe),
                new CareerFieldTrigger(Row+"moon_homecoming_night",0,FieldTriggerMode.Observe,Chronicles[1])},
            new[]{new CareerFieldTrigger(Home,mode:FieldTriggerMode.AfterSource),new CareerFieldTrigger(Tide,0,FieldTriggerMode.Observe)}));
        if(!field.IsSuccess)return Result<Unit>.Failure(field.Error);
        var program=Companions.SpiritIntents.ReactionProgram(session);
        var authority=worlds.Value.RegisterAuthorityRules(Career,"2",Ripple,Tide,t=>World(t,program),Ripple,Gravity,Marrow);
        if(!authority.IsSuccess)return Result<Unit>.Failure(authority.Error);
        var core=worlds.Value.RegisterNextTurnBuff(Career,Row+"dendro_core","1",t=>{int stacks=t.Stacks;if(stacks>0){t.Damage(Product(stacks,10),"True");t.Remove();}});
        if(!core.IsSuccess)return Result<Unit>.Failure(core.Error);
        var frozen=worlds.Value.RegisterNextTurnBuff(Career,Row+"frozen","1",t=>{if(t.Stacks>0){t.SkipTurn();t.Remove();}});
        if(!frozen.IsSuccess)return Result<Unit>.Failure(frozen.Error);
        if(worlds.Value is not ICareerRoundEndBuffApi roundEnd)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"缺少原持有者回合末状态接口。");
        var light=roundEnd.RegisterRoundEndBuff(Career,Row+"moonlight","1",new[]{"buff_keenedge","buff_resilient"});
        return light.IsSuccess?ShowBoard(session,worlds.Value):Result<Unit>.Failure(light.Error);
    }
    private static int Percent(int amount,int percent)=>(int)Math.Min(int.MaxValue,(long)Math.Max(0,amount)*percent/100);
    private static string Pick(ICareerWorldTurn t,string pool,IEnumerable<string> options)=>t.DrawRandom(pool,options.Select(s=>new RandomCandidate(s)).ToArray());
    private static int ChronicleMask(ICareerWorldTurn t)
    {var hand=t.Cards().Where(c=>c.Zone==CardZone.Hand).Select(c=>c.NativeId).ToArray();int mask=0;for(int i=0;i<Chronicles.Length;i++)if(hand.Contains(Chronicles[i]))mask|=1<<i;return mask;}
    private static void TickSkill(ICareerWorldTurn t,string skill)
    {int value=t.Cooldown(skill);if(value>0)t.SetCooldown(skill,value-1);}
    private static void Act(ICareerTurn callback)
    {
        if(callback is not ICareerWorldTurn t)return;
        switch(t.Moment)
        {
            case CareerMoment.Initialized:if(t.HasCareer){t.SetCooldown(Tide,0);t.SetCooldown(Home,0);}break;
            case CareerMoment.BattleOpened:if(t.HasCareer)t.WriteText("哥伦比娅","1");break;
            case CareerMoment.RoundStarted:if(t.HasCareer){TickSkill(t,Tide);TickSkill(t,Home);}break;
            case CareerMoment.CardObtained:
                if(t.HasCareer)TickSkill(t,Home);
                break;
            case CareerMoment.HandEntered:
                if(t.Definition==Chronicles[0])t.AdjustBattleEnergyMaximum(1);
                else if(t.Definition==Chronicles[1])t.IncreaseAdventureHealth(5,"Chronicle.II");
                else if(t.Definition==Chronicles[2])t.GainShield(Percent(t.MaxHealth,10));
                break;
            case CareerMoment.Skill:
                if(!t.HasCareer||t.Cooldown(t.Definition)>0)return;
                if(t.Definition==Tide)t.SetCooldown(Tide,3);
                if(t.Definition==Home)t.SetCooldown(Home,7);
                break;
            case CareerMoment.CardPrepared:
                if(t.Definition==Row+"moon_offering")t.SetUsable(t.Cards().Any(c=>c.Zone==CardZone.Hand&&c.InstanceId!=t.OriginalCard));
                break;
            case CareerMoment.ActionStarted:
                if(t.Definition==Row+"moon_homecoming_night"&&t.PlayId!=null)t.SetBattleValue("Chronicles/"+t.PlayId,ChronicleMask(t));break;
            case CareerMoment.Card:Play(t);break;
        }
    }
    private static void Play(ICareerWorldTurn t)
    {
        switch(t.Definition)
        {
            case Row+"moon_offering":Offering(t);break;
            case Row+"kuutar_morning_mist":t.Draw(1);break;
            case Row+"moon_homecoming_night":
                if(t.PlayId==null)return;
                int mask=t.ReadBattleValue("Chronicles/"+t.PlayId);
                if((mask&1)!=0){t.ChangeEnergy(2);t.Draw(1);}
                if((mask&4)!=0)t.RepeatNextCard(1);break;
            case Row+"luonnotar":t.AddBuff("buff_rebirth",30);t.Give(Pick(t,"Moon.Chronicle",Chronicles),CardZone.Discard);break;
        }
    }
    private static void Offering(ICareerWorldTurn t)
    {
        t.ChooseOneHand("供奉 · 选择焚毁的手牌",(next,candidate,quote)=>
        {
            int cost=quote.Debit;
            int heal=(int)Math.Min(Math.Max(0,next.MaxHealth-next.Health),(long)next.MaxHealth*cost/10);
            if(next.Burn(candidate.InstanceId)&&heal>0)next.Heal(heal);
        });
    }
    private static Result<Unit> ShowBoard(ICoreSession session,ICareerWorldApi fields)
    {
        var board=session.GetService<ICareerBoardApi>();if(!board.IsSuccess)return Result<Unit>.Failure(board.Error);
        var views=session.GetService<IViewApi>();if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
        var scopes=session.GetService<IScopeLifecycle>();if(!scopes.IsSuccess)return Result<Unit>.Failure(scopes.Error);
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var icon=resources.Value.RegisterResource(new ResourceDescriptor("Battle.MoonCrystal",ResourceKind.Image,new Version(1,0,0),
            "Resources/GUI/Battle/moon-crystal.png","4b7488734077354d503d2e10d04bdbb4522067fea0400304c01d1a7032269188",ResourceSyncPolicy.SyncFromHost));
        if(!icon.IsSuccess)return Result<Unit>.Failure(icon.Error);
        var hud=views.Value.RegisterView(new ViewDefinition("MoonCrystals","2",ScopeKind.Battle,
            new MountSpec(ViewSurface.BattleHud,new ViewRect(.31f,.62f,.73f,.74f)),new ViewTheme(background:"#00000000")),ctx=>
        {
            var offers=fields.GetShieldClaims(ctx.Scope);
            if(!offers.IsSuccess)return new ViewComponent("Hidden",ComponentKind.Hidden);
            var items=offers.Value.Where(x=>x.Career==Career&&x.Status==ShieldClaimStatus.Available)
                .OrderBy(x=>x.DueUnixMilliseconds).ThenBy(x=>x.Id,StringComparer.Ordinal)
                .Select(o=>ViewComponent.TimedPickup("Take."+o.Id,"Terrias/Battle.MoonCrystal",o.DueUnixMilliseconds,"元素结晶 · "+o.Target)).ToArray();
            return items.Length==0?new ViewComponent("Hidden",ComponentKind.Hidden):new ViewComponent("Crystals",ComponentKind.Row,children:items);
        },(ctx,action)=>action.Key.StartsWith("Take.",StringComparison.Ordinal)?fields.ClaimShield(ctx.Scope,action.Key.Substring(5)):
            Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Unknown crystal control."));
        if(!hud.IsSuccess)return Result<Unit>.Failure(hud.Error);
        var notices=board.Value.ObserveBoards(_=>views.Value.Refresh(hud.Value));return notices.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(notices.Error);
    }
}
