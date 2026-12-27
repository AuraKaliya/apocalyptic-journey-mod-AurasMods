using System;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Terrias.Adventure;

public sealed class EndlessAbyssModule : ICoreModule
{
    internal static ModeSpec Definition()
    {
        var options=new ExpeditionChoices(1,3,3,5,1,2,new[]{
            new ExpeditionOption("sacrifice","献祭 · 随机移除一件装备遗物，获得两张随机牌，无遗物时注视 +1",
                new ExpeditionChoiceEffect(ExpeditionEffect.LoseEquippedRelic,pressureIfNoTarget:1),new ExpeditionChoiceEffect(ExpeditionEffect.GiveCards,2)),
            new ExpeditionOption("crack-cards","裂痕 · 两张牌获得裂痕，获得300金币，无目标时注视 +1",
                new ExpeditionChoiceEffect(ExpeditionEffect.MarkRandomCards,2,"Crack",1),new ExpeditionChoiceEffect(ExpeditionEffect.GiveGold,300)),
            new ExpeditionOption("increase-gaze","注视 · 队伍注视 +1，本人生命上限 +20、随机本源 +2",
                new ExpeditionChoiceEffect(ExpeditionEffect.RaisePressure),new ExpeditionChoiceEffect(ExpeditionEffect.RaiseMaxHealth,20),new ExpeditionChoiceEffect(ExpeditionEffect.GiveOrigin,2)),
            new ExpeditionOption("evolution","进化 · 敌人进化 +1，每人获得一个随机祝福",
                new ExpeditionChoiceEffect(ExpeditionEffect.EvolveEnemies),new ExpeditionChoiceEffect(ExpeditionEffect.GiveBlessing))},new[]{
            new ExpeditionOption("relic","选择一个已解锁的1至3阶遗物",new ExpeditionChoiceEffect(ExpeditionEffect.ChooseRelic)),
            new ExpeditionOption("other-dimension-card","获得一张随机次元卡",new ExpeditionChoiceEffect(ExpeditionEffect.GivePackCard,1,
                "Terrias_terrias_cardpack_more_dimensions",0,independentPack:true)),
            new ExpeditionOption("remove-burnout","从一张原卡移除焚毁",new ExpeditionChoiceEffect(ExpeditionEffect.RemoveCardTag,1,"Burnout")),
            new ExpeditionOption("add-extinction","给一张未附魔的原卡附加绝灭",new ExpeditionChoiceEffect(ExpeditionEffect.EnchantCard,1,"enchtag_2"))});
        return new ModeSpec("EndlessAbyss","无尽深渊","Normal",Array.Empty<ModeSectionSpec>()).WithPreparation(EndlessExpedition.Opening).WithMapControls(new[]{Terrias.Presentation.MapIcons.FamiliarFeature},"Terrias/Map.evacuate")
            .WithMenuText(new GuiText("无尽深渊","無盡深淵","Endless Abyss","無限の深淵"),
                new GuiText("选择主题牌组\n挑战无尽轮回\n适时撤离","選擇主題牌組\n挑戰無盡輪迴\n適時撤離",
                    "Pick a themed deck\nFight through endless cycles\nChoose when to withdraw","テーマデッキを選択\n終わりなき戦い\n撤退の時を見極めよう"))
            .WithExpedition(EndlessExpedition.Cycle.WithChoices(options));
    }
    public Result<Unit> Activate(ICoreSession session)
    {
        var modes=session.GetService<IAdventureModeApi>();if(!modes.IsSuccess)return Result<Unit>.Failure(modes.Error);
        var runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System);if(!runtime.IsSuccess)return Result<Unit>.Failure(runtime.Error);
        var spec=Definition();
        var saves=session.GetService<IAdventureSaveApi>();if(!saves.IsSuccess)return Result<Unit>.Failure(saves.Error);
        var saveType=saves.Value.RegisterSaveType(spec.LocalId,AdventureSaveKind.Adventure,1);
        if(!saveType.IsSuccess)return saveType;
        var registered=modes.Value.RegisterMode(runtime.Value,spec);
        if(!registered.IsSuccess)return Result<Unit>.Failure(registered.Error);
        var preparation=session.GetService<IOpeningPreparationApi>();
        if(!preparation.IsSuccess)return Result<Unit>.Failure(preparation.Error);
        var opening=preparation.Value.RegisterPanel("EndlessAbyss",new AbyssOpening());
        if(!opening.IsSuccess)return opening;
        return ((IExpeditionPanelRegistry)preparation.Value).RegisterExpeditionPanel("EndlessAbyss",new AbyssJourney());
    }
    public void Deactivate(ModuleStopReason reason) { }
}
