using System;
using System.Linq;
using System.Collections.Generic;
using Aura.Core.Api.GUI;
using Terrias.Presentation;
using System.Text;
using Aura.Core.Api.Adventure.Modes;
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
    private const string Digest=RegisteredJson.FamiliarGrowthSha256;
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var resources=session.GetService<IResourceApi>();if(!resources.IsSuccess)return Result<Unit>.Failure(resources.Error);
        var api=session.GetService<IFamiliarTrainingApi>();if(!api.IsSuccess)return Result<Unit>.Failure(api.Error);
        const string id="FamiliarTrainingRules";var version=new Version(1,0,0);
        var registered=resources.Value.RegisterResource(new ResourceDescriptor(id,ResourceKind.Other,version,RegisteredJson.FamiliarGrowthPath,Digest,ResourceSyncPolicy.SyncFromHost));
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
        var tables=new[]{"","Terrias_terrias_","Terrias_cursecard_","Terrias_loneer_","Terrias_wuna_","Terrias_columbina_","Terrias_solar_memory_"};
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
        var archive=FamiliarArchive.Register(session,runtime,api.Value,resources.Value);
        if(!archive.IsSuccess)return archive;
        var modes=session.GetService<IAdventureModeApi>();
        if(!modes.IsSuccess)return Result<Unit>.Success(Unit.Value);
        var views=session.GetService<IViewApi>();if(!views.IsSuccess)return Result<Unit>.Failure(views.Error);
        var scopes=session.GetService<IScopeLifecycle>();if(!scopes.IsSuccess)return Result<Unit>.Failure(scopes.Error);
        var gui=((IGuiSource)views.Value).Gui;
        GuiRegistration? tool=null;
        ScopeRef? visible=null,cached=null;
        OwnerRef? member=null;
        long retry=0;
        TrainedFamiliar? snapshot=null;
        const string plan="Terrias/Familiars";
        bool Available(GuiContext c)
        {
            if(!scopes.Value.HasLocalPlayer)return false;
            var mode=modes.Value.GetModePlan(c.Scope);
            if(!mode.IsSuccess||!mode.Value.Spec.MapFeatures.Contains(MapIcons.FamiliarFeature,StringComparer.Ordinal))return false;
            if(!cached.Equals(c.Scope)||!member.Equals(scopes.Value.LocalPlayer))
            {cached=c.Scope;member=scopes.Value.LocalPlayer;snapshot=null;retry=0;}
            // The departure snapshot is immutable. Avoid reopening the player's file on every GUI poll.
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            if(snapshot==null&&now>=retry)
            {
                var read=api.Value.GetRunSnapshot(c.Scope,plan);
                if(read.IsSuccess)snapshot=read.Value;
                retry=now+2*System.Diagnostics.Stopwatch.Frequency;
            }
            return snapshot!=null;
        }
        var panel=views.Value.RegisterView(new ViewDefinition("RunFamiliar","1",ScopeKind.Adventure,
            new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),ctx=>{
            if(!visible.Equals(ctx.Scope)||snapshot==null||!scopes.Value.HasLocalPlayer||!member.Equals(scopes.Value.LocalPlayer))
                return new ViewComponent("Hidden",ComponentKind.Hidden);
            var body=snapshot;var rows=new List<ViewComponent>();
            void Label(string text)=>rows.Add(new ViewComponent("Line"+rows.Count,ComponentKind.Text,text));
            var header=new ViewComponent("Header",ComponentKind.Column,children:new[]{
                GuiControls.Heading("Name","本局使魔 · "+body.Name),
                GuiControls.TableRow("Values",GuiControls.Label("Level","等级 "+body.Level),GuiControls.Label("Aptitude","资质 "+body.Aptitude))});
            rows.Add(GuiControls.Section("Blessings","出发时的祝福"));
            foreach(var blessing in body.Blessings)Label(blessing.Name+"　"+blessing.Description);
            if(body.Blessings.Count==0)Label("出发时尚无祝福。");
            var effects=api.Value.GetRunEffects(ctx.Scope,plan);
            if(effects.IsSuccess)
            {
                foreach(var effect in effects.Value)
                {
                    var title=body.Blessings.FirstOrDefault(b=>b.Id==effect.Blessing)?.Name;
                    if(title!=null&&effect.Amount!=0)Label(title+"　生效数值 "+effect.Amount);
                }
            }
            else Label(effects.Error.Message);
            return GuiControls.Workspace("Run",header,GuiControls.List("Info",rows),GuiControls.Action("Close","关闭"));
        },(ctx,_)=>((IGuiFloatingApi)gui).CloseDetail(tool!,ctx.Scope));
        if(!panel.IsSuccess)return Result<Unit>.Failure(panel.Error);
        var entry=gui.Register(new GuiMapTool("RunFamiliar","本局使魔",30,"Terrias/Map.familiar","RunFamiliar",
            ()=>{visible=null;views.Value.Refresh(panel.Value);}),c=>{
                var current=api.Value.GetRunSnapshot(c.Scope,plan);
                if(!current.IsSuccess){snapshot=null;return Result<Unit>.Failure(current.Error);}
                snapshot=current.Value;visible=c.Scope;return views.Value.Refresh(panel.Value);
            },Available);
        if(!entry.IsSuccess)return Result<Unit>.Failure(entry.Error);
        tool=entry.Value;
        return Result<Unit>.Success(Unit.Value);
    }
}
