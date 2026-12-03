using Terrias.Dll.Infrastructure;
using TextCatalog = Terrias.Dll.Infrastructure.TerriasTextCatalog;
using System.Collections.Generic;

namespace Terrias.Dll.Mechanics;

public sealed class EndlessAbyssChoiceOption
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool Available { get; set; } = true;
    public string UnavailableReason { get; set; } = "";
}

public static class EndlessAbyssChoiceCatalog
{
    public static readonly string[] ShockIds = { "sacrifice", "crack-cards", "increase-gaze", "evolution" };
    public static readonly string[] MilestoneIds = { "relic", "other-dimension-card", "remove-burnout", "add-extinction" };

    public static IReadOnlyList<EndlessAbyssChoiceOption> ShockOptions()
    {
        var config = EndlessAbyssConfigStore.Current.Shock;
        return new[]
        {
            Option(ShockIds[0], TextCatalog.Text("献祭"), TextCatalog.Text("随机销毁 1 件已装备遗物，获得 {0} 张随机卡牌。\n没有遗物时，深渊注视 +1。", config.SacrificeCardRewardCount)),
            Option(ShockIds[1], TextCatalog.Text("裂痕"), TextCatalog.Text("为卡组中随机 {0} 张无裂痕卡牌添加裂痕，获得 {1} 金币。\n无可用目标时，深渊注视 +1。", config.CrackCardCount, config.CrackGold)),
            Option(ShockIds[2], TextCatalog.Text("注视"), TextCatalog.Text("深渊注视 +1。\n生命上限 +{0}。\n随机 1 个本源 +{1}。", config.GazeMaxHpReward, config.GazeOriginReward)),
            Option(ShockIds[3], TextCatalog.Text("进化"), TextCatalog.Text("敌人额外获得 1 个高级特性。\n获得 1 个随机祝福。"))
        };
    }

    public static IReadOnlyList<EndlessAbyssChoiceOption> MilestoneOptions() => new[]
    {
        Option(MilestoneIds[0], TextCatalog.Text("遗物馈赠"), TextCatalog.Text("从当前可用的 1～3 阶遗物中，任选 1 件。"), EndlessAbyssMilestoneRewardService.RelicCandidates().Count > 0, TextCatalog.Text("没有可选遗物")),
        Option(MilestoneIds[1], TextCatalog.Text("异界来客"), TextCatalog.Text("随机获得 1 张异次元卡牌。"), EndlessAbyssMilestoneRewardService.OtherDimensionCardCandidates().Count > 0, TextCatalog.Text("异次元卡池为空")),
        Option(MilestoneIds[2], TextCatalog.Text("焚毁净化"), TextCatalog.Text("选择卡组中的 1 张卡牌，永久清除其焚毁。"), EndlessAbyssMilestoneRewardService.BurnoutCards().Count > 0, TextCatalog.Text("卡组中没有可净化的卡牌")),
        Option(MilestoneIds[3], TextCatalog.Text("绝灭铭刻"), TextCatalog.Text("选择卡组中的 1 张卡牌，为其附加绝灭。"), EndlessAbyssMilestoneRewardService.ExtinctionTargets().Count > 0, TextCatalog.Text("卡组中没有可附加绝灭的卡牌"))
    };

    private static EndlessAbyssChoiceOption Option(string id, string name, string description, bool available = true, string reason = "") =>
        new() { Id = id, Name = name, Description = description, Available = available, UnavailableReason = available ? "" : reason };
}
