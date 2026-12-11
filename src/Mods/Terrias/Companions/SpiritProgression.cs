using System;
using Aura.Core.Api.GUI;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Rewards;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private const string Collection="Terrias/Spirits",Deployment="Terrias/SpiritForm",Partner="FightPartner_10001";

    internal static Result<Unit> Register(ICoreSession session)
    {
        var dev=session.GetService<ICompanionDevelopmentApi>();var combat=session.GetService<ICompanionBattleApi>();
        var content=session.GetService<IContentApi>();var views=session.GetService<IViewApi>();var owners=session.GetService<ICompanionCollectionApi>();
        var scope=session.GetService<IScopeLifecycle>();var choices=session.GetService<IChoiceApi>();
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);
        if(!dev.IsSuccess)return Result<Unit>.Failure(dev.Error);
        if(!combat.IsSuccess)return Result<Unit>.Failure(combat.Error);
        if(!content.IsSuccess)return Result<Unit>.Failure(content.Error);
        if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
        if(!owners.IsSuccess)return Result<Unit>.Failure(owners.Error);
        if(!scope.IsSuccess)return Result<Unit>.Failure(scope.Error);
        if(!choices.IsSuccess)return Result<Unit>.Failure(choices.Error);
        if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
        var intents=SpiritIntents.Register(session,runtime.Value);if(!intents.IsSuccess)return intents;
        var rules=new[]{
            new CompanionRule("SpiritForm",Collection,"精灵出战",CompanionRuleKind.Deployment,new CompanionAttributes(),species:"*",partnerDefinition:Partner,useCapturedForm:true).WithGrowth(SpiritGrowthCatalog.Plan()),
            new CompanionRule("Vitality",Collection,"耐力训练",CompanionRuleKind.Training,new CompanionAttributes(health:2),maximumLevel:50),
            new CompanionRule("Strength",Collection,"攻击训练",CompanionRuleKind.Training,new CompanionAttributes(attack:1),maximumLevel:50),
            new CompanionRule("TenacityFlower",Collection,"勋绩之花",CompanionRuleKind.Equipment,new CompanionAttributes(health:8),maximumLevel:5,slot:"flower",set:"Terrias/Tenacity").WithEquipmentMaterial("Terrias/Essence"),
            new CompanionRule("TenacityPlume",Collection,"昭武翎羽",CompanionRuleKind.Equipment,new CompanionAttributes(attack:2),maximumLevel:5,slot:"plume",set:"Terrias/Tenacity").WithEquipmentMaterial("Terrias/Essence"),
            new CompanionRule("TenacityPair",Collection,"千岩牢固 · 两件",CompanionRuleKind.EquipmentSet,new CompanionAttributes(health:10),set:"Terrias/Tenacity",pieces:2)};
        foreach(var rule in rules){var registered=dev.Value.RegisterRule(rule);if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);}
        var gear=session.GetService<ICompanionEquipmentApi>();
        if(!gear.IsSuccess)return Result<Unit>.Failure(gear.Error);
        foreach(var rule in rules.Where(r=>r.Kind==CompanionRuleKind.Equipment))
        {
            var economy=gear.Value.RegisterEconomy(new EquipmentEconomy("Terrias/"+rule.LocalId,"Terrias/Essence",1,
                new Dictionary<int,int>{{1,1},{2,3},{3,8}},new[]{10,20,30,40},70));
            if(!economy.IsSuccess)return Result<Unit>.Failure(economy.Error);
        }
        var wishes=SpiritArtifactWishes.Register(session,dev.Value,gear.Value);if(!wishes.IsSuccess)return Result<Unit>.Failure(wishes.Error);
        var carry=session.GetService<ICompanionCarryApi>();if(!carry.IsSuccess)return Result<Unit>.Failure(carry.Error);
        var growth=session.GetService<ICompanionGrowthApi>();if(!growth.IsSuccess)return Result<Unit>.Failure(growth.Error);
        var startup=session.GetService<ICompanionRosterBootstrapApi>();if(!startup.IsSuccess)return Result<Unit>.Failure(startup.Error);
        var training=session.GetService<ICompanionTrainingApi>();if(!training.IsSuccess)return Result<Unit>.Failure(training.Error);
        var list=startup.Value.Register(new CompanionRosterBootstrap(Collection,Deployment,1,58,"GrantAllSpiritsOnFirstLoad","SpiritCollection.v13",
            "SpiritCollectionProfiles","Terrias/ArtifactWishes","Terrias_SpiritArtifactTruthDebitTokens",(enemy,variant)=>training.Value.GetBirthProfile(Collection,enemy,variant),
            Storage.LegacyCollections.DecodeRoster));
        if(!list.IsSuccess)return list;
        var archive=SpiritArchive.Register(session,dev.Value,gear.Value,wishes.Value);
        if(!archive.IsSuccess)return archive;
        var school=new SpiritSchool(dev.Value,owners.Value,scope.Value,choices.Value,views.Value,runtime.Value,gear.Value,carry.Value,growth.Value,wishes.Value,startup.Value,training.Value);
        var controls=school.Register();if(!controls.IsSuccess)return controls;
        var ids=new List<string>();
        foreach(string row in new[]{"Summon","Recall","Heart","Mimic"})
        {
            var registered=content.Value.RegisterContent(new ContentDefinition("SpiritArts."+row,ContentKind.Card,packageRow:new NativeTableRow("SpiritArts",row)));
            if(!registered.IsSuccess)
            {
                var table=content.Value.GetCardTable(new ContentQuery(runtime.Value,ContentKind.Card));
                if(registered.Error.Code==CoreErrorCode.SourceUnavailable&&table.IsSuccess&&table.Value.Rows.Count==0)return Result<Unit>.Success(Unit.Value);
                return Result<Unit>.Failure(registered.Error);
            }
            var resolved=content.Value.ResolveContent(new DefinitionId(session.Provider,ContentKind.Card,"SpiritArts."+row),runtime.Value);
            if(!resolved.IsSuccess)return Result<Unit>.Failure(resolved.Error);
            string? id=resolved.Value.NativeId;if(string.IsNullOrEmpty(id))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"无法定位精灵术原生卡 "+row);
            var effect=row switch{
                "Summon"=>new CompanionCardEffect(id!,CompanionCardEffectKind.Summon,Partner),
                "Recall"=>new CompanionCardEffect(id!,CompanionCardEffectKind.Summon,Partner,returnRule:new CompanionReturnRule(id!,new[]{CompanionExit.Withdrawn})),
                "Heart"=>new CompanionCardEffect(id!,CompanionCardEffectKind.ControlTarget,targetPolicy:CompanionTargetPolicy.Reselect),
                _=>new CompanionCardEffect(id!,CompanionCardEffectKind.BorrowTarget)};
            var installed=combat.Value.RegisterCardEffect(effect);if(!installed.IsSuccess)return Result<Unit>.Failure(installed.Error);
            ids.Add(id!);
        }
        var rewards=session.GetService<IRewardApi>();var hooks=session.GetService<IRegistrationApi>();
        if(!rewards.IsSuccess)return Result<Unit>.Failure(rewards.Error);if(!hooks.IsSuccess)return Result<Unit>.Failure(hooks.Error);
        var pool=rewards.Value.RegisterRewardPool(runtime.Value,new RewardPoolSpec("SpiritArts",ids.Select(id=>new WeightedRewardCard(id,1))));
        if(!pool.IsSuccess)return Result<Unit>.Failure(pool.Error);
        var handler=hooks.Value.RegisterHandler(new HandlerSpec<string>("OfferSpiritArt",runtime.Value,"1"),ctx=>
        {
            var added=rewards.Value.AppendReward(ctx.Staging,"SpiritArts",new RewardEntrySpec(RewardEntryKind.CardChoice,poolId:"SpiritArts",label:"精灵术 · Terrias"));
            return added.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(added.Error);
        });
        if(!handler.IsSuccess)return Result<Unit>.Failure(handler.Error);
        var grant=hooks.Value.RegisterHook(new HookDeclaration("VictorySpiritArts",runtime.Value,"OfferSpiritArt","1",new[]{RewardOrigin.Victory.ToString()}),BattleRewardPoints.EntriesReady,
            ctx=>Result<StepPlan>.Success(ctx.Fact.Origin==RewardOrigin.Victory?new StepPlan(PlannedStep.Create("SpiritArts",new HandlerRef("OfferSpiritArt","1"),"SpiritArts")):StepPlan.Empty));
        return grant.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(grant.Error);
    }

    private sealed partial class SpiritSchool
    {
        private readonly ICompanionDevelopmentApi dev;private readonly ICompanionCollectionApi collections;
        private readonly IScopeLifecycle scopes;
        private readonly IChoiceApi choices;private readonly IViewApi views;private readonly ScopeRef runtime;
        private readonly Dictionary<string,Func<Result<Unit>>> buttons=new Dictionary<string,Func<Result<Unit>>>();
        private string? selected;private ScopeRef? visible;private string message="";
        private ViewRegistration? window;
        private readonly ArtifactInventoryPanel artifacts;
        private readonly ICompanionCarryApi carry;
        private readonly ICompanionGrowthApi growth;
        private readonly ICompanionRosterBootstrapApi startup;
        private readonly ICompanionTrainingApi training;
        internal SpiritSchool(ICompanionDevelopmentApi dev,ICompanionCollectionApi collections,
            IScopeLifecycle scopes,IChoiceApi choices,IViewApi views,ScopeRef runtime,ICompanionEquipmentApi gear,ICompanionCarryApi carry,ICompanionGrowthApi growth,SpiritArtifactWishes wishes,ICompanionRosterBootstrapApi startup,ICompanionTrainingApi training)
        {this.dev=dev;this.collections=collections;this.scopes=scopes;this.choices=choices;this.views=views;this.runtime=runtime;
         this.carry=carry;this.growth=growth;this.startup=startup;this.training=training;artifacts=new ArtifactInventoryPanel(gear,dev,collections,wishes,text=>message=text);}
        internal Result<Unit> Register()
        {
            var panel=views.RegisterView(new ViewDefinition("SpiritSchool","1",ScopeKind.Adventure,new MountSpec(ViewSurface.Overlay,new ViewRect(.12f,.09f,.88f,.91f)),GuiControls.MapTheme,GuiWindowKind.MapWindow),Render,Click);
            if(!panel.IsSuccess)return Result<Unit>.Failure(panel.Error);window=panel.Value;
            var open=((IGuiSource)views).Gui.Register(new GuiMapEntry("OpenSpiritSchool","精灵","Terrias/Map.spirit",10,
                _=>new GuiEntryState("精灵 · 本局携带与出战")),ctx=>OpenSchool(ctx.Scope),_=>scopes.HasLocalPlayer);
            if(!open.IsSuccess)return Result<Unit>.Failure(open.Error);
            return Result<Unit>.Success(Unit.Value);
        }
        private Result<Unit> OpenSchool(ScopeRef adventure)
        {
            if(choices.HasPendingInput)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先完成当前选择。");
            BeginSchool(adventure);visible=adventure;return views.Refresh(window!);
        }
        private static Result<Unit> AsUnit<T>(Result<T> source)=>source.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(source.Error);
    }
}
