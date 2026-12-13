using System;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Adventure.Wallets;
using Newtonsoft.Json.Linq;
using static Aura.Services.Tests.Checks;

namespace Aura.Services.Tests;

internal static class WalletChecks
{
    internal static void Run(string root)
    {
        var order = new WalletOrder
        {
            Host = "host", Actor = "owner", Profile = "local-slot", Save = WalletOrder.Hash(new[] { "adventure" }),
            Provider = "Terrias", LocalId = "NewMoon", Version = "1", Card = "moon", Play = Guid.NewGuid().ToString("N"),
            Step = 1, Sequence = 1, Proposal = 1, Gold = 30, Truth = 90, MoneyBefore = 1000, Multiplier = 150,
            Status = CardWalletStatus.GoldSealed
        };
        order.Id = order.Identity();
        order.MoneyAfter = WalletNative.MoneyAfter(order.MoneyBefore, order.Gold, order.Multiplier);
        order.GoldPrimary = order.MoneyAfter;
        order.GoldAfterCallbacks = order.MoneyAfter - 5;
        order.GoldSeal = WalletNative.RoleStamp(order, order.MoneyAfter);
        Check(order.Valid() && order.MoneyAfter == 1045 && order.Receipt().ActualGold == 45 &&
            order.Receipt().GoldBalanceAfterCallbacks == 1040, "金币倍率与后续回调的余额分别入账");
        Check(WalletNative.MoneyAfter(1000, -30, 150) == 970 && WalletNative.MoneyAfter(1000, 3, 150) == 1004 &&
            WalletNative.MoneyAfter(int.MaxValue - 3, 100, 200) == int.MaxValue - 1, "扣款按实扣，正收益取整并限制上界");
        var journal = new WalletJournal(root, Console.WriteLine);
        journal.SaveOrder(order);
        var person = journal.ReadPerson(order, order.Profile);
        person.Terms = order.Terms();
        person.GoldStarted = true;
        person.GoldPrimary = 1045;
        person.GoldAfterCallbacks = 1040;
        journal.SavePerson(person);

        var reopened = new WalletJournal(root, Console.WriteLine);
        var gold = reopened.List(order.Host, order.Save).Single();
        var pending = reopened.ReadPerson(gold, gold.Profile);
        Check(gold.Status == CardWalletStatus.GoldSealed && gold.ActualTruth == null && !pending.TruthStarted &&
            WalletNative.TryGold(gold.GoldSeal, gold, out int primary) && primary == 1045, "金币已封存、真理尚未开始的中断点可恢复");
        var markers = new JObject { [order.Field] = order.GoldSeal };
        var adventure = new WalletNativeFile(new JObject
        {
            ["roleTable"] = new JObject { [order.Actor] = new JObject { ["Id"] = order.Actor, ["SpecialVarMap"] = markers, ["Money"] = 1040 } },
            ["GameVars"] = new JObject { [order.Field] = "sealed/" + order.GoldSeal }
        }, "adventure", "");
        Check(WalletNative.RoleMarker(adventure, gold) == gold.GoldSeal &&
            WalletNative.WorldMarker(adventure, gold) == "sealed/" + gold.GoldSeal, "原冒险与角色各持同一笔金币证明");
        markers.Remove(order.Field);
        Check(!WalletNative.TryGold(WalletNative.RoleMarker(adventure, gold), gold, out _), "相同余额无法替代丢失的金币证明");

        pending.TruthBefore = 500;
        pending.TruthAfter = 590;
        pending.TruthProof = WalletNative.TruthStamp(gold, 500, 590);
        pending.TruthStarted = pending.TruthReserved = pending.TruthSetterStarted = pending.TruthObserved = pending.TruthComplete = true;
        reopened.SavePerson(pending);
        var lostReply = new WalletJournal(root, Console.WriteLine);
        var receipt = lostReply.ReadPerson(order, order.Profile);
        Check(receipt.TruthComplete && receipt.TruthProof == WalletNative.TruthStamp(gold, receipt.TruthBefore, receipt.TruthAfter) &&
            receipt.TruthProof != WalletNative.TruthStamp(gold, 590, 680) && !lostReply.ReadPerson(order, "other-slot").TruthComplete,
            "真理到账后丢回执，持久证据绑定原档案与原始余额");
        gold.Status = CardWalletStatus.Completed;
        gold.TruthSeal = receipt.TruthProof;
        gold.ActualTruth = receipt.TruthAfter - receipt.TruthBefore;
        lostReply.SaveOrder(gold);
        lostReply.SaveOrder(gold);
        var completed = lostReply.List(order.Host, order.Save).Single();
        Check(completed.Receipt().ActualTruth == 90 && completed.Receipt().ActualGold == 45 &&
            !lostReply.List("other-host", order.Save).Any(), "主机重发保持唯一回执，按原冒险隔离");
        completed.Step++;
        Check(!completed.Valid() && completed.Identity() != order.Id, "同一次出牌的不同步骤具有独立身份");
        completed.Step--;
        completed.Truth++;
        Check(!WalletNative.TryGold(completed.GoldSeal, completed, out _), "原金币封存绑定两笔收益的完整条款");
        try { lostReply.SaveOrder(completed); }
        catch (InvalidDataException)
        {
            Check(lostReply.List(order.Host, order.Save).Single().Truth == 90, "同一操作的冲突金额保留原始回执");
            return;
        }
        throw new InvalidOperationException("同一操作意外覆盖了已到账金额。");
    }
}
