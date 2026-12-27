using System;
using System.Linq;
using Aura.Core.Api.GUI;
using System.Collections.Generic;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Settings;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static partial class SpiritProgression
{
    private const string Collection="Terrias/Spirits",Deployment="Terrias/SpiritForm",Partner="FightPartner_10001";

    internal static Result<Unit> Register(ICoreSession session)
    {
        var dev=session.GetService<ICompanionDevelopmentApi>();
        var views=session.GetService<IViewApi>();var owners=session.GetService<ICompanionCollectionApi>();
        var scope=session.GetService<IScopeLifecycle>();var choices=session.GetService<IChoiceApi>();
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);
        if(!dev.IsSuccess)return Result<Unit>.Failure(dev.Error);
        if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
        if(!owners.IsSuccess)return Result<Unit>.Failure(owners.Error);
        if(!scope.IsSuccess)return Result<Unit>.Failure(scope.Error);
        if(!choices.IsSuccess)return Result<Unit>.Failure(choices.Error);
        if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
        var intents=SpiritIntents.Register(session,runtime.Value);if(!intents.IsSuccess)return intents;
        var rules=new[]{
            new CompanionRule("SpiritForm",Collection,"精灵出战",CompanionRuleKind.Deployment,new CompanionAttributes(),species:"*",partnerDefinition:Partner,useCapturedForm:true).WithOwnerAttachment().WithGrowth(SpiritGrowthCatalog.Plan()),
            new CompanionRule("Vitality",Collection,"耐力训练",CompanionRuleKind.Training,new CompanionAttributes(health:2),maximumLevel:50).ForExistingOnly(),
            new CompanionRule("Strength",Collection,"攻击训练",CompanionRuleKind.Training,new CompanionAttributes(attack:1),maximumLevel:50).ForExistingOnly(),
            new CompanionRule("TenacityFlower",Collection,"勋绩之花",CompanionRuleKind.Equipment,new CompanionAttributes(health:8),maximumLevel:5,slot:"flower",set:"Terrias/Tenacity").WithEquipmentMaterial("Terrias/Essence").ForExistingOnly(),
            new CompanionRule("TenacityPlume",Collection,"昭武翎羽",CompanionRuleKind.Equipment,new CompanionAttributes(attack:2),maximumLevel:5,slot:"plume",set:"Terrias/Tenacity").WithEquipmentMaterial("Terrias/Essence").ForExistingOnly(),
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
        var startup=session.GetService<ICompanionRosterBootstrapApi>();if(!startup.IsSuccess)return Result<Unit>.Failure(startup.Error);
        var training=session.GetService<ICompanionTrainingApi>();if(!training.IsSuccess)return Result<Unit>.Failure(training.Error);
        const string grant="GrantAllSpiritsOnFirstLoad";
        var settings=session.GetService<ISettingsApi>();
        if(!settings.IsSuccess)return Result<Unit>.Failure(settings.Error);
        var declared=settings.Value.RegisterSetting(new SettingSpec(grant,"未领取时首次载入赠送全部精灵（关闭不收回）",
            SettingValueKind.Boolean,"true"));
        if(!declared.IsSuccess)return Result<Unit>.Failure(declared.Error);
        var list=startup.Value.Register(new CompanionRosterBootstrap(Collection,Deployment,1,58,grant,
            (enemy,variant)=>training.Value.GetBirthProfile(Collection,enemy,variant)));
        if(!list.IsSuccess)return list;
        var ranks=session.GetService<ICompanionAscensionApi>();
        var index=session.GetService<ICompanionIndexApi>();
        if(!ranks.IsSuccess)return Result<Unit>.Failure(ranks.Error);
        if(!index.IsSuccess)return Result<Unit>.Failure(index.Error);
        SpiritSchool Create()=>new(dev.Value,owners.Value,scope.Value,choices.Value,views.Value,gear.Value,carry.Value,wishes.Value,training.Value);
        var map=Create().Register();
        if(!map.IsSuccess)return map;
        return Create().RegisterWarehouse(session,runtime.Value,index.Value,ranks.Value);
    }
}
