using TextCatalog = Terrias.Dll.Infrastructure.TerriasTextCatalog;
using System;
using System.Collections.Generic;
using System.Linq;
using Data.Save;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;
using Witch;
using Witch.Core;

namespace Terrias.Dll.Mechanics;

public static class EndlessAbyssMilestoneRewardKind
{
    public const string Relic = "relic";
    public const string OtherDimensionCard = "other-dimension-card";
    public const string RemoveBurnout = "remove-burnout";
    public const string AddExtinction = "add-extinction";
}

public sealed class EndlessAbyssMilestoneResolution
{
    public int Floor { get; set; }
    public string Kind { get; set; } = "";
    public string RelicId { get; set; } = "";
    public string CardId { get; set; } = "";
    public string CardInstanceId { get; set; } = "";
    public string CardBaseId { get; set; } = "";
    public string Source { get; set; } = "";
    public string Token { get; set; } = "";
}

public sealed class EndlessAbyssRelicOption
{
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public int Tier { get; set; }
}

public sealed class EndlessAbyssCardOption
{
    public IDataConfig Card { get; set; } = null!;

    public string InstanceId { get; set; } = "";

    public string Name { get; set; } = "";
}

public static class EndlessAbyssMilestoneRewardService
{
    public static bool CanClaimCurrentFloor()
    {
        return CanClaim(EndlessSeaModeRuntimeCurrentFloor());
    }

    public static bool CanClaim(int floor)
    {
        floor = Math.Max(1, floor);
        var key = Key(floor);
        return floor >= EndlessAbyssConfigStore.Current.Milestones.MinFloor
            && !EndlessAbyssRunLedger.Contains(key)
            && !EndlessAbyssRunLedger.ContainsPrefix(ResultPrefix(floor));
    }

    public static IReadOnlyList<EndlessAbyssRelicOption> RelicCandidates()
    {
        try
        {
            var rows = TerriasConfigIndex.Rows(DataType.Relic);
            var checkedRows = Singleton<GameConfigManager>.Instance.CardPackCheck(rows);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            return checkedRows
                .Where(row =>
                {
                    var id = DictionaryUtil.Get(row, "Id");
                    var tier = DictionaryUtil.ParseInt(DictionaryUtil.Get(row, "Rarity"), -1);
                    return !string.IsNullOrWhiteSpace(id)
                        && !id.StartsWith("*", StringComparison.Ordinal)
                        && !TerriasIds.IsHiddenRelicId(id)
                        && tier >= 1
                        && tier <= 3
                        && seen.Add(id)
                        && !IsLocked(id);
                })
                .Select(row => new EndlessAbyssRelicOption
                {
                    Id = DictionaryUtil.Get(row, "Id"),
                    Name = DisplayName(row, DictionaryUtil.Get(row, "Id")),
                    Tier = DictionaryUtil.ParseInt(DictionaryUtil.Get(row, "Rarity"), 1)
                })
                .OrderBy(option => option.Tier)
                .ThenBy(option => option.Name, StringComparer.Ordinal)
                .ThenBy(option => option.Id, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex)
        {
            TerriasLog.Warn("[EndlessAbyssMilestone] relic candidates failed: " + ex.Message);
            return Array.Empty<EndlessAbyssRelicOption>();
        }
    }

    public static IReadOnlyList<EndlessAbyssCardOption> BurnoutCards()
    {
        return CurrentDeckCards()
            .Where(option => EndlessSeaBurnoutPolicy.HasBurnout(option.Card)
                && !EndlessSeaBurnoutPolicy.IsPurified(option.Card))
            .ToList();
    }

    public static IReadOnlyList<EndlessAbyssCardOption> ExtinctionTargets()
    {
        return CurrentDeckCards()
            .Where(option => !HasExtinction(option.Card))
            .ToList();
    }

    public static bool GrantRelic(int floor, string relicId, out string message)
    {
        var resolution = new EndlessAbyssMilestoneResolution
        {
            Floor = Math.Max(1, floor),
            Kind = EndlessAbyssMilestoneRewardKind.Relic,
            RelicId = relicId ?? "",
            Source = "GrantRelic",
            Token = Guid.NewGuid().ToString("N")
        };
        return ApplyResolution(resolution, "EndlessAbyssMilestone.GrantRelic", out message);
    }

    public static bool GrantRandomOtherDimensionCard(int floor, out string message)
    {
        message = "";
        if (!CanClaim(floor))
        {
            message = TextCatalog.Text("当前里程碑已结算。");
            return false;
        }

        var ids = OtherDimensionCardCandidates();

        if (ids.Count == 0)
        {
            message = TextCatalog.Text("异次元卡池为空。");
            return false;
        }

        var cardId = ids[PickIndex(ids.Count)];
        var resolution = new EndlessAbyssMilestoneResolution
        {
            Floor = Math.Max(1, floor),
            Kind = EndlessAbyssMilestoneRewardKind.OtherDimensionCard,
            CardId = cardId,
            Source = "GrantOtherDimensionCard",
            Token = Guid.NewGuid().ToString("N")
        };
        return ApplyResolution(resolution, "EndlessAbyssMilestone.OtherDimensionCard", out message);
    }

    public static IReadOnlyList<string> OtherDimensionCardCandidates()
    {
        var config = EndlessAbyssConfigStore.Current.Rewards;
        var ids = EndlessAbyssRewardPoolService.CardIds(config.OtherDimensionCardPoolId).ToList();
        return ids.Count > 0 ? ids : config.OtherDimensionCardIds
            .Select(CardApi.ResolveCardId)
            .Where(id => !string.IsNullOrWhiteSpace(id) && TerriasConfigIndex.Row(DataType.Card, id) != null)
            .Distinct(StringComparer.Ordinal).ToList();
    }

    public static EndlessAbyssChoiceState Choices(int floor) => EndlessAbyssChoiceStore.Load(
        EndlessAbyssChoiceStore.Milestone, Key(floor), EndlessAbyssChoiceCatalog.MilestoneIds);

    public static bool RemoveBurnout(int floor, IDataConfig card, out string message)
    {
        message = "";
        var resolution = CardResolution(
            floor,
            EndlessAbyssMilestoneRewardKind.RemoveBurnout,
            card,
            "RemoveBurnout");
        return ApplyResolution(resolution, "EndlessAbyssMilestone.RemoveBurnout", out message);
    }

    public static bool AddExtinction(int floor, IDataConfig card, out string message)
    {
        message = "";
        var resolution = CardResolution(
            floor,
            EndlessAbyssMilestoneRewardKind.AddExtinction,
            card,
            "AddExtinction");
        return ApplyResolution(resolution, "EndlessAbyssMilestone.AddExtinction", out message);
    }

    public static bool ApplyNetworkResolution(EndlessAbyssMilestoneResolution? resolution, string source)
    {
        if (resolution == null)
        {
            return false;
        }

        return ApplyResolution(resolution, source, out _, validateChoice: false);
    }

    private static bool ApplyResolution(
        EndlessAbyssMilestoneResolution resolution,
        string source,
        out string message,
        bool validateChoice = true)
    {
        message = "";
        var floor = Math.Max(1, resolution?.Floor ?? 1);
        if (resolution == null || !CanClaim(floor))
        {
            message = TextCatalog.Text("当前里程碑已结算。");
            return true;
        }

        try
        {
            if (validateChoice)
            {
                var choice = Choices(floor);
                if (!choice.IsReady(1, _ => true) || choice.Selected[0] != resolution.Kind)
                {
                    message = TextCatalog.Text("请先选中一个当前展示的里程碑奖励。");
                    return false;
                }
            }
            var success = resolution.Kind switch
            {
                EndlessAbyssMilestoneRewardKind.Relic => ApplyRelicResolution(floor, resolution, out message),
                EndlessAbyssMilestoneRewardKind.OtherDimensionCard => ApplyOtherDimensionResolution(floor, resolution, out message),
                EndlessAbyssMilestoneRewardKind.RemoveBurnout => ApplyRemoveBurnoutResolution(floor, resolution, out message),
                EndlessAbyssMilestoneRewardKind.AddExtinction => ApplyAddExtinctionResolution(floor, resolution, out message),
                _ => UnknownResolution(resolution, out message)
            };

            return success;
        }
        catch (Exception ex)
        {
            message = TextCatalog.Text("里程碑奖励结算失败，请稍后重试。");
            TerriasLog.Warn("[EndlessAbyssMilestone] resolution failed from "
                + source
                + ": "
                + ex.Message);
            return false;
        }
    }

    private static bool ApplyRelicResolution(int floor, EndlessAbyssMilestoneResolution resolution, out string message)
    {
        if (string.IsNullOrWhiteSpace(resolution.RelicId) || !RelicCandidates().Any(option => option.Id == resolution.RelicId))
        {
            message = TextCatalog.Text("遗物结算缺少 ID。");
            return false;
        }

        PlayerApi.AddRelic(resolution.RelicId);
        Claim(floor, "relic:" + resolution.RelicId);
        message = TextCatalog.Text("获得遗物：{0}", RelicName(resolution.RelicId));
        PlayerApi.ShowCaption(message);
        return true;
    }

    private static bool ApplyOtherDimensionResolution(int floor, EndlessAbyssMilestoneResolution resolution, out string message)
    {
        if (string.IsNullOrWhiteSpace(resolution.CardId))
        {
            message = TextCatalog.Text("异次元卡结算缺少 ID。");
            return false;
        }

        if (!PlayerApi.TryAddCardToDeck(resolution.CardId, out var grantedCardId, out var error))
        {
            message = TextCatalog.Text("异次元卡获取失败，请稍后重试。");
            TerriasLog.Warn("[EndlessAbyssMilestone] other-dimension card grant failed; card="
                + resolution.CardId
                + "; error="
                + error);
            return false;
        }

        EndlessSeaCardAffixService.NormalizeOwnedCards("EndlessAbyssMilestone.OtherDimensionCard");
        EndlessSeaCardAffixService.TryPersistCurrentRole("EndlessAbyssMilestone.OtherDimensionCard");
        Claim(floor, "other-dimension:" + grantedCardId);
        message = TextCatalog.Text("获得异次元卡：{0}", CardName(grantedCardId));
        PlayerApi.ShowCaption(message);
        return true;
    }

    private static bool ApplyRemoveBurnoutResolution(int floor, EndlessAbyssMilestoneResolution resolution, out string message)
    {
        var card = ResolveDeckCard(resolution, BurnoutCards);
        if (card == null)
        {
            message = TextCatalog.Text("所选卡牌已不可净化，请重新选择。奖励尚未消耗。");
            return false;
        }

        if (!EndlessAbyssCardRewardTransaction.Apply(card, () => EndlessSeaBurnoutPolicy.Purify(card), () =>
            {
                if (!EndlessSeaCardAffixService.TryPersistCurrentRole("EndlessAbyssMilestone.RemoveBurnout"))
                    throw new InvalidOperationException("Could not persist purified card.");
                Claim(floor, "remove-burnout:" + card.InstanceID);
            }))
        {
            message = TextCatalog.Text("该卡牌已不可净化，请重新选择。奖励尚未消耗。");
            return false;
        }

        message = TextCatalog.Text("已清除焚毁：{0}", CardDisplayName(card));
        PlayerApi.ShowCaption(message);
        return true;
    }

    private static bool ApplyAddExtinctionResolution(int floor, EndlessAbyssMilestoneResolution resolution, out string message)
    {
        var card = ResolveDeckCard(resolution, ExtinctionTargets);
        if (card == null)
        {
            message = TextCatalog.Text("所选卡牌已不可附加绝灭，请重新选择。奖励尚未消耗。");
            return false;
        }

        if (HasExtinction(card))
        {
            message = TextCatalog.Text("该卡已经拥有绝灭。");
            return false;
        }

        if (card is not DataConfig dataConfig)
        {
            message = TextCatalog.Text("该卡暂不支持绝灭附着。");
            return false;
        }

        var role = RoleTable.Instance;
        if (!EndlessAbyssCardRewardTransaction.Apply(card, () =>
            {
                OriginMilestoneService.AttachExtinctionEnchTag(dataConfig);
                return HasExtinction(card);
            }, () =>
            {
                if (!EndlessSeaCardAffixService.TryPersistRole(role, "EndlessAbyssMilestone.AddExtinction"))
                    throw new InvalidOperationException("Could not persist enchanted card.");
                Claim(floor, "add-extinction:" + card.InstanceID);
            }, () => role?.enchasedDict?.Remove(card.InstanceID)))
        {
            message = TextCatalog.Text("未能附加绝灭，请重新选择。奖励尚未消耗。");
            return false;
        }
        message = TextCatalog.Text("已添加绝灭：{0}", CardDisplayName(card));
        PlayerApi.ShowCaption(message);
        return true;
    }

    private static bool UnknownResolution(EndlessAbyssMilestoneResolution resolution, out string message)
    {
        message = TextCatalog.Text("未知的里程碑奖励：{0}", (resolution.Kind ?? ""));
        return false;
    }

    private static IDataConfig? ResolveDeckCard(
        EndlessAbyssMilestoneResolution resolution,
        Func<IReadOnlyList<EndlessAbyssCardOption>> candidatesProvider)
    {
        var candidates = candidatesProvider();
        var byInstance = candidates.FirstOrDefault(option =>
            !string.IsNullOrWhiteSpace(resolution.CardInstanceId)
            && string.Equals(option.InstanceId, resolution.CardInstanceId, StringComparison.Ordinal));
        return byInstance?.Card;
    }

    private static EndlessAbyssMilestoneResolution CardResolution(
        int floor,
        string kind,
        IDataConfig card,
        string source)
    {
        return new EndlessAbyssMilestoneResolution
        {
            Floor = Math.Max(1, floor),
            Kind = kind,
            CardInstanceId = card?.InstanceID ?? "",
            CardBaseId = CardConfigApi.Id(card),
            CardId = CardConfigApi.Id(card),
            Source = source,
            Token = Guid.NewGuid().ToString("N")
        };
    }

    private static IReadOnlyList<EndlessAbyssCardOption> CurrentDeckCards()
    {
        try
        {
            EndlessSeaCardAffixService.NormalizeOwnedCards("EndlessAbyssMilestone.Candidates");
            return EndlessSeaBurnoutPolicy.DistinctInstances(RoleTable.Instance?.cardList ?? Enumerable.Empty<IDataConfig>())
                .Where(card => !string.IsNullOrWhiteSpace(card.InstanceID))
                .Select(card => new EndlessAbyssCardOption
                {
                    Card = card,
                    InstanceId = card.InstanceID ?? "",
                    Name = CardDisplayName(card)
                })
                .OrderBy(option => option.Name, StringComparer.Ordinal)
                .ThenBy(option => option.InstanceId, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception ex)
        {
            TerriasLog.Warn("[EndlessAbyssMilestone] card scan failed: " + ex.Message);
            return Array.Empty<EndlessAbyssCardOption>();
        }
    }

    private static bool HasExtinction(IDataConfig card)
    {
        try
        {
            return RoleTable.Instance?.enchasedDict != null
                && !string.IsNullOrWhiteSpace(card.InstanceID)
                && RoleTable.Instance.enchasedDict.ContainsKey(card.InstanceID);
        }
        catch
        {
            return false;
        }
    }

    private static void Claim(int floor, string source)
    {
        // One receipt commits the selected result and consumes the floor together.
        // CanClaim still recognizes bare floor keys written by older versions.
        if (!EndlessAbyssRunLedger.TryClaim(ResultKey(floor, source), "milestone-result:" + source))
            throw new InvalidOperationException("Milestone result was already committed.");
    }

    private static string Key(int floor)
    {
        return "milestone:player:" + PlayerScopeKey() + ":floor:" + Math.Max(1, floor);
    }

    private static string ResultKey(int floor, string source)
    {
        return ResultPrefix(floor) + Sanitize(source);
    }

    private static string ResultPrefix(int floor)
    {
        return Key(floor) + ":result:";
    }

    private static string PlayerScopeKey()
    {
        var playerId = PlayerApi.LocalNetworkPlayerId();
        if (!string.IsNullOrWhiteSpace(playerId))
        {
            return Sanitize(playerId);
        }

        var roleId = RoleTable.Instance?.Id ?? "";
        return string.IsNullOrWhiteSpace(roleId) ? "solo" : Sanitize(roleId);
    }

    private static string Sanitize(string value)
    {
        var clean = new string((value ?? "")
            .Select(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' ? ch : '_')
            .ToArray());
        return string.IsNullOrWhiteSpace(clean) ? "unknown" : clean;
    }

    private static int EndlessSeaModeRuntimeCurrentFloor()
    {
        return Math.Max(1, GameSaveManager.GetValue<int>(TerriasIds.EndlessSeaFloorKey));
    }

    private static bool IsLocked(string id)
    {
        try
        {
            return Singleton<GameRuntimeData>.Instance != null
                && Singleton<GameRuntimeData>.Instance.IsLocked(id);
        }
        catch
        {
            return false;
        }
    }

    private static string RelicName(string relicId)
    {
        var row = TerriasConfigIndex.Row(DataType.Relic, relicId);
        return row == null ? relicId : DisplayName(row, relicId);
    }

    private static string CardName(string cardId)
    {
        try
        {
            var row = TerriasConfigIndex.Row(DataType.Card, CardApi.ResolveCardId(cardId))
                      ?? TerriasConfigIndex.Row(DataType.Card, cardId);
            return row == null ? cardId : DisplayName(row, cardId);
        }
        catch
        {
            return cardId;
        }
    }

    private static string CardDisplayName(IDataConfig card)
    {
        var name = DictionaryUtil.Get(card?.Vars, "Name");
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        name = DictionaryUtil.Get(card?.data, "Name");
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        return DictionaryUtil.Get(card?.data, "Id", card?.InstanceID ?? "");
    }

    private static string DisplayName(IDictionary<string, string>? data, string fallback)
    {
        if (data == null)
        {
            return fallback ?? "";
        }

        var name = DictionaryUtil.Get(data, "Name");
        return string.IsNullOrWhiteSpace(name) ? fallback ?? "" : name;
    }

    private static int PickIndex(int count)
    {
        if (count <= 1)
        {
            return 0;
        }

        try
        {
            return Math.Abs((MapManager.Instance?.NowDice ?? Dice.Default).Roll().Value) % count;
        }
        catch
        {
            return Math.Abs(Environment.TickCount) % count;
        }
    }
}
