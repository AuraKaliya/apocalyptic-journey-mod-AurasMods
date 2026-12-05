using System;
using System.Linq;
using System.Text;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Terrias.Companions;

internal static class FamiliarTraining
{
    private const string Digest="d1b9eb9520a84286b3fb57f7c663b8a38976a12944e68d7538155afc30f19eaa";
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var api=session.GetService<IFamiliarTrainingApi>();if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        const string id="FamiliarTrainingRules";var version=new Version(1,0,0);
        var registered=resources.Value.RegisterResource(new ResourceDescriptor(id,ResourceKind.Other,version,"Resources/Familiars/Growth.json",Digest,ResourceSyncPolicy.SyncFromHost));
        if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        var bytes=resources.Value.ReadPublished(new PublishedResourceRef(new ResourceId(session.Provider,id),version,Digest),runtime);
        if(!bytes.IsSuccess)return Result<Unit>.Failure(bytes.Error);
        var json=new UTF8Encoding(false,true).GetString(bytes.Value).TrimStart('\uFEFF');
        var source=api.Value.Register(new FamiliarTrainingPlan("Familiars","1",json));
        if(!source.IsSuccess)return Result<Unit>.Failure(source.Error);
        if(api.Value is not IFamiliarAttackProgramApi attacks)return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable,"原攻击结算服务不可用。");
        foreach(var rule in new[]{
            new FamiliarAttackRule("Terrias/Familiars","CrowExtraSettlement","1",FamiliarAttackProgram.AdditionalSettlements,"True",5),
            new FamiliarAttackRule("Terrias/Familiars","CrowEveryNthSettlementHpDamage","1",FamiliarAttackProgram.EveryCompletedSettlements,"True")})
        {
            var enabled=attacks.RegisterAttackRule(rule);if(!enabled.IsSuccess)return Result<Unit>.Failure(enabled.Error);
        }
        if(api.Value is not IFamiliarDefeatCounterApi counter)return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable,"缺少本人冒险计数服务。");
        var souls=counter.RegisterDefeatCounter(new FamiliarDefeatCounter("Terrias/Familiars","EnemyDeathPersistentSoul","1","Soul","buff_Soul"));
        if(!souls.IsSuccess)return Result<Unit>.Failure(souls.Error);
        foreach(var rule in new[]{
            new FamiliarRecoveryRule("Terrias/Familiars","NetherChaseRebirthBonus","1",FamiliarRecoveryKind.UnusedAtOpening,"SpecialBuff_meow","meowCount","1",
                sourceBlessing:"blessing_39",originalGrant:"buff_rebirth",originalAmount:70),
            new FamiliarRecoveryRule("Terrias/Familiars","AfterResurrectionRecovery","1",FamiliarRecoveryKind.AfterRevival,
                protectedStatuses:Terrias.Roles.WunaSolar.ProtectedStatusIds)})
        {
            var enabled=api.Value.RegisterRecovery(rule);if(!enabled.IsSuccess)return Result<Unit>.Failure(enabled.Error);
        }
        var hooks=session.GetService<IRegistrationApi>();if(!hooks.IsSuccess)return Result<Unit>.Failure(hooks.Error);
        var die=hooks.Value.RegisterHook(new HookDeclaration("FamiliarDie",runtime,"FamiliarDie","1"),PersonalDicePoints.Adjust,
            context=>api.Value.GetRunEffectAmount(context.Snapshot.Adventure,"Terrias/Familiars","RunDiceBonus"));
        if(!die.IsSuccess)return Result<Unit>.Failure(die.Error);
        if (api.Value is not IFamiliarPaidHandApi paid) return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable, "原行动补牌服务不可用。");
        var pocket = paid.RegisterPaidHand(new FamiliarPaidHandRule("Terrias/Familiars", "PocketCardReplacePerRound", "1",
            "TerriasFamiliarPocketCard", "Burnout", -999, 1, 3, "Curse", "Burnout", 0));
        if (!pocket.IsSuccess) return Result<Unit>.Failure(pocket.Error);
        if (api.Value is not IFamiliarPaidOriginApi paidOrigin) return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable, "原行动本源服务不可用。");
        var jackpot = paidOrigin.RegisterPaidOrigin("Terrias/Familiars", "CardUseAdventureOrigin", "1");
        if (!jackpot.IsSuccess) return Result<Unit>.Failure(jackpot.Error);
        var extra=FamiliarRewardChoices.Register(session,runtime,api.Value);if(!extra.IsSuccess)return extra;
        if(api.Value is not IFamiliarStatusProgramApi nativePrograms)return Result<Unit>.Failure(new CoreError(CoreErrorCode.SourceUnavailable,"缺少使魔原生状态事件。"));
        foreach(var r in new[]{
            new FamiliarStatusProgramRule("Terrias/Familiars","CompositeDoomProcPlayerBuff","1",FamiliarStatusProgram.OriginalBlessingAddsOwnerStatus,"blessing_40"),
            new FamiliarStatusProgramRule("Terrias/Familiars","CompositeDoomProcRandomEnemyBundle","1",FamiliarStatusProgram.OriginalBlessingAddsEnemyBundle,"blessing_40"),
            new FamiliarStatusProgramRule("Terrias/Familiars","RoundStartExtraordinaryPerEnemyDebuffKind","1",FamiliarStatusProgram.OwnerRoundCountsEnemyDebuffs,
                excludedStatuses:Terrias.Roles.WunaSolar.ProtectedStatusIds)})
        {
            var reg=nativePrograms.RegisterStatusProgram(r);if(!reg.IsSuccess)return Result<Unit>.Failure(reg.Error);
        }
        foreach(var spec in new[]{
            new FamiliarHitRule("Terrias/Familiars","FirstDamageTargetBuffPerRound","1",FamiliarHitBenefit.FirstHitAddsStatus),
            new FamiliarHitRule("Terrias/Familiars","FirstDamageTrueEchoPerRound","1",FamiliarHitBenefit.FirstHitEchoPercent,"True"),
            new FamiliarHitRule("Terrias/Familiars","DamageTrueEchoByBuff","1",FamiliarHitBenefit.EchoByAttackerStatus,"True"),
            new FamiliarHitRule("Terrias/Familiars","DamageNormalEchoByBuff","1",FamiliarHitBenefit.EchoByAttackerStatus,"Normal")})
        {
            var hit=api.Value.RegisterHitBenefit(spec);if(!hit.IsSuccess)return Result<Unit>.Failure(hit.Error);
        }
        foreach(var rule in new[]{
            new FamiliarStatusReaction("Terrias/Familiars","DuskAfterheatMultiplierAndCap","1",FamiliarStatusReactionKind.MultiplyOriginalGrant,"buff_burn","Terrias_terrias_ember","Terrias/Dusk"),
            new FamiliarStatusReaction("Terrias/Familiars","BurnTriggeredEmber","1",FamiliarStatusReactionKind.FirstResolutionEachTurn,"buff_burn","Terrias_terrias_ember","Terrias/Dusk"),
            new FamiliarStatusReaction("Terrias/Familiars","EnemyDeathBurnTransfer","1",FamiliarStatusReactionKind.TransferAtDefeat,"buff_burn","buff_burn")})
        {
            var enabled=api.Value.RegisterStatusReaction(rule);if(!enabled.IsSuccess)return Result<Unit>.Failure(enabled.Error);
        }
        var victory=api.Value.RegisterVictoryGold(new FamiliarVictoryGoldRule("Terrias/Familiars","BattleWinGold","1"));
        if(!victory.IsSuccess)return Result<Unit>.Failure(victory.Error);
        if(api.Value is not IFamiliarVictoryBlessingApi prizes)return Result<Unit>.Failure(new CoreError(CoreErrorCode.SourceUnavailable,"缺少胜利祝福发放接口。"));
        var hidden=new[]{"dusk_afterheat_recovery","star_clay_doll_placeholder","sandrone_cat_placeholder","origin_strength_50",
            "origin_spirit_50","origin_fortune_50","origin_perceive_50"};
        var tables=new[]{"","Terrias_terrias_","Terrias_cursecard_","Terrias_loneer_","Terrias_wuna_","Terrias_columbina_","Terrias_solar_memory_",
            "SunExp_sunexp_","SunExp_cursecard_","SunExp_loneer_","SunExp_wuna_","SunExp_columbina_","SunExp_solar_memory_"};
        var box=prizes.RegisterVictoryBlessing(new FamiliarVictoryBlessingRule("Terrias/Familiars","UnusedNetherChaseWinBlessing","1",
            "meowCount","1",1,hidden.SelectMany(id=>tables.SelectMany(prefix=>new[]{prefix+id,prefix+"*"+id}))));
        if(!box.IsSuccess)return Result<Unit>.Failure(box.Error);
        foreach(var pair in new[]{("CombatStartBuff",FamiliarOpeningBenefit.Status),("CombatStartShield",FamiliarOpeningBenefit.Shield),("CombatStartHeal",FamiliarOpeningBenefit.Healing),
            ("CombatStartDraw",FamiliarOpeningBenefit.Draw),("CombatStartCard",FamiliarOpeningBenefit.Generate),
            ("CombatStartModifiedCard",FamiliarOpeningBenefit.GenerateTagged),("CombatStartEnemyBuffRandom",FamiliarOpeningBenefit.RandomEnemyStatus)})
        {
            var enabled=api.Value.RegisterOpeningBenefit(new FamiliarTraitBinding("Terrias/Familiars",pair.Item1,"1",pair.Item2));
            if(!enabled.IsSuccess)return Result<Unit>.Failure(enabled.Error);
        }
        var modification=api.Value.RegisterOpeningBenefit(new FamiliarTraitBinding("Terrias/Familiars","CombatStartRandomModification","1",
            FamiliarOpeningBenefit.RandomPersonal,new[]{new FamiliarOpeningOption(FamiliarPersonalBenefit.Status,100,"buff_extraordinary"),
            new FamiliarOpeningOption(FamiliarPersonalBenefit.PercentHealing,10),new FamiliarOpeningOption(FamiliarPersonalBenefit.Energy,2)}));
        if(!modification.IsSuccess)return Result<Unit>.Failure(modification.Error);
        var views=session.GetService<IViewApi>();if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
        var launch=views.Value.RegisterView(new ViewDefinition("FamiliarRoster","1",ScopeKind.Runtime,new MountSpec(ViewSurface.Menu,new ViewRect(.02f,.35f,.18f,.40f))),
            _=>new ViewComponent("Open",ComponentKind.Button,"使魔培养"),(ctx,_)=>api.Value.OpenManagement(ctx.Scope,"Terrias/Familiars"));
        if(!launch.IsSuccess)return Result<Unit>.Failure(launch.Error);
        var adventure=views.Value.RegisterView(new ViewDefinition("FamiliarMapRoster","1",ScopeKind.Adventure,new MountSpec(ViewSurface.Map,new ViewRect(.02f,.35f,.18f,.40f))),
            _=>new ViewComponent("Open",ComponentKind.Button,"本局使魔"),(ctx,_)=>api.Value.OpenManagement(ctx.Scope,"Terrias/Familiars"));
        return adventure.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(adventure.Error);
    }
}
