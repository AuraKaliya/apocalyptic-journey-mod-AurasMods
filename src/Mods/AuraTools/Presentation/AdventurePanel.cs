using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Inventory;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Rewards;
using Aura.Core.Api.Shop;

namespace AuraTools.Presentation
{
    internal sealed class AdventurePanel : IDisposable
    {
        private readonly IInventoryApi inventory;
        private readonly IRewardApi rewards;
        private readonly IShopApi shop;
        private readonly IViewApi views;
        private readonly IChoiceApi choices;
        private readonly IScopeLifecycle scopes;
        private readonly IOperationApi operations;
        private readonly Dictionary<string, Func<string>> actions = new Dictionary<string, Func<string>>(StringComparer.Ordinal);
        private ViewRegistration? panel;
        private ScopeRef? opened;
        private ViewSurface surface;
        private IDisposable? readOnly, scopeWatch;
        private string notice = "";

        internal AdventurePanel(ICoreSession session)
        {
            inventory = session.GetService<IInventoryApi>().Value; rewards = session.GetService<IRewardApi>().Value;
            shop = session.GetService<IShopApi>().Value; views = session.GetService<IViewApi>().Value;
            choices = session.GetService<IChoiceApi>().Value; scopes = session.GetService<IScopeLifecycle>().Value;
            operations = session.GetService<IOperationApi>().Value;
        }
        internal Result<Unit> Register()
        {
            var definition = new ViewDefinition("AdventurePanel", "1", ScopeKind.Adventure,
                new MountSpec(ViewSurface.Overlay, new ViewRect(.17f, .14f, .83f, .86f)), capturesInput: true);
            var registered = views.RegisterView(definition, Render, Click);
            if (!registered.IsSuccess) return Result<Unit>.Failure(registered.Error);
            panel = registered.Value;
            var launchers = new[] { (ViewSurface.BattleRewards,"奖励明细"), (ViewSurface.RewardChoice,"候选与刷新"),
                (ViewSurface.Shop,"货单与待领商品"), (ViewSurface.Vault,"保险箱存取"), (ViewSurface.Rest,"本机美餐"), (ViewSurface.Map,"待领商品") };
            foreach (var (mount, title) in launchers)
            {
                var launcher = new ViewDefinition("Open" + mount, "1", ScopeKind.Adventure,
                    new MountSpec(mount, new ViewRect(.77f, .015f, .97f, .072f)));
                var result = views.RegisterView(launcher, ctx =>
                {
                    if (mount == ViewSurface.Map)
                    {
                        var pending = shop.GetPendingChoices(ctx.Scope);
                        if (!pending.IsSuccess || pending.Value.Count == 0) return new ViewComponent("Empty", ComponentKind.Hidden);
                    }
                    return new ViewComponent("Open", ComponentKind.Button, title);
                }, (ctx, _) => Open(ctx.Scope, mount));
                if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
            }
            var watch = scopes.Observe(change =>
            {
                if (change.Kind == ScopeChangeKind.Closed && opened.HasValue && change.Scope.Equals(opened.Value)) Close();
            });
            if (!watch.IsSuccess) return Result<Unit>.Failure(watch.Error);
            scopeWatch = watch.Value;
            return Result<Unit>.Success(Unit.Value);
        }
        private Result<Unit> Open(ScopeRef scope, ViewSurface mount)
        {
            Close();
            if (choices.HasPendingInput)
            {
                var guard = choices.OpenReadOnly(scope);
                if (!guard.IsSuccess) return Result<Unit>.Failure(guard.Error);
                readOnly = guard.Value;
            }
            opened = scope; surface = mount;
            return views.Refresh(panel!);
        }
        private void Close() { opened = null; readOnly?.Dispose(); readOnly = null; actions.Clear(); notice = ""; }
        public void Dispose() { Close(); scopeWatch?.Dispose(); scopeWatch = null; }

        private ViewComponent Render(ViewContext context)
        {
            if (!opened.HasValue || !opened.Value.Equals(context.Scope)) return new ViewComponent("Hidden", ComponentKind.Hidden);
            var rows = new List<ViewComponent>(); actions.Clear();
            switch (surface)
            {
                case ViewSurface.Shop:
                case ViewSurface.Map: RenderShop(rows, context.Scope); break;
                case ViewSurface.BattleRewards:
                case ViewSurface.RewardChoice: RenderRewards(rows, context.Scope); break;
                default: RenderInventory(rows, context.Scope); break;
            }
            if (notice.Length > 0) rows.Add(Text("Status", notice));
            return new ViewComponent("Panel", ComponentKind.Column, children: new[]
            {
                new ViewComponent("Details", ComponentKind.Scroll, children: rows),
                new ViewComponent("Controls", ComponentKind.Row, children: new[]
                { new ViewComponent("Reload", ComponentKind.Button, "重新读取"), new ViewComponent("Close", ComponentKind.Button, "返回") })
            });
        }
        private static ViewComponent Text(string id, string text) => new ViewComponent(id, ComponentKind.Text, text);
        private void Command(List<ViewComponent> rows, string label, Func<string> run)
        {
            string id = "Action" + actions.Count;
            actions.Add(id, run);
            rows.Add(new ViewComponent(id, ComponentKind.Button, label, enabled: readOnly == null));
        }
        private Result<Unit> Click(ViewContext context, ViewAction action)
        {
            if (!opened.HasValue || !opened.Value.Equals(context.Scope))
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed, "冒险已经结束。");
            if (action.Key == "Close") Close();
            else if (action.Key == "Reload") notice = "";
            else if (readOnly == null && actions.TryGetValue(action.Key, out var run)) notice = run();
            return views.Refresh(panel!);
        }
        private void RenderRewards(List<ViewComponent> rows, ScopeRef scope)
        {
            var snapshot = rewards.GetBattleRewardEntries(new RewardQuery(scope));
            if (!snapshot.IsSuccess) { rows.Add(Text("Unavailable", snapshot.Error.Message)); return; }
            foreach (var entry in snapshot.Value.Entries)
            {
                string name = entry.Item.Label ?? entry.Item.NativeId ?? (entry.Item.Kind == RewardEntryKind.Money ? "金币" :
                    entry.Item.Kind == RewardEntryKind.CardChoice ? "选牌" : entry.Item.Kind == RewardEntryKind.Relic ? "遗物" : "祝福");
                rows.Add(Text("Reward" + rows.Count, entry.Provider + " · " + name +
                    (entry.Item.Kind == RewardEntryKind.Money ? " × " + entry.Item.Amount : "")));
                if (entry.State != RewardEntryState.Choosing) continue;
                rows.Add(Text("Candidates" + rows.Count, "候选　" + string.Join("、", entry.Candidates)));
                if (entry.RefreshesLeft <= 0) continue;
                Command(rows, "刷新候选（剩余 " + entry.RefreshesLeft + " 次）", () =>
                {
                    var request = operations.BeginOperation(new OperationRequest(snapshot.Value.Scope, Guid.NewGuid().ToString("N"),
                        snapshot.Value.Receiver, "AuraTools.RewardRefresh"));
                    if (!request.IsSuccess) return request.Error.Message;
                    var tx = request.Value.Transaction!;
                    var staged = rewards.RefreshChoice(tx, new ChoiceRefresh(entry.Id, entry.Revision));
                    if (!staged.IsSuccess) { operations.Cancel(tx, CancelReason.PrerequisiteLost); return staged.Error.Message; }
                    var result = operations.Commit(tx);
                    return result.IsSuccess && result.Value.Status == OperationStatus.Committed ? "候选已刷新。" :
                        result.IsSuccess ? result.Value.Reason : result.Error.Message;
                });
            }
        }
        private void RenderShop(List<ViewComponent> rows, ScopeRef scope)
        {
            if (surface == ViewSurface.Shop)
            {
                var openShops = shop.GetShops(scope);
                if (!openShops.IsSuccess) { rows.Add(Text("Unavailable", openShops.Error.Message)); return; }
                foreach (var window in openShops.Value)
                {
                    var shelf = shop.GetShopEntries(window);
                    if (!shelf.IsSuccess) { rows.Add(Text("Shelf" + rows.Count, shelf.Error.Message)); continue; }
                    foreach (var entry in shelf.Value.Entries) rows.Add(Text("Item" + rows.Count, entry.Title + "　" + entry.Price + " 金币"));
                    var quote = shop.GetRefreshQuote(window, scopes.LocalPlayer);
                    if (!quote.IsSuccess) continue;
                    string intent = Guid.NewGuid().ToString("N");
                    Command(rows, "刷新货单（" + shelf.Value.RefreshCost + " 金币）", () =>
                    {
                        var result = shop.RefreshShop(quote.Value, intent);
                        return !result.IsSuccess ? result.Error.Message : result.Value.Status == ShopTradeStatus.Refreshed ?
                            "货单已刷新，钱包余额 " + result.Value.WalletAfter : result.Value.Reason;
                    });
                }
            }
            var pending = shop.GetPendingChoices(scope);
            if (!pending.IsSuccess) { rows.Add(Text("PendingUnavailable",pending.Error.Message)); return; }
            if (pending.Value.Count == 0 && surface == ViewSurface.Map) rows.Add(Text("Empty", "没有待领商品。"));
            foreach (var item in pending.Value)
                Command(rows, "继续选择已付款的商品", () =>
                {
                    var result = shop.ResumeChoice(scope, item.Operation);
                    if (!result.IsSuccess) return result.Error.Message;
                    Close(); return "";
                });
        }
        private void RenderInventory(List<ViewComponent> rows, ScopeRef scope)
        {
            var read = inventory.GetInventory(scope, scopes.LocalPlayer);
            if (!read.IsSuccess) { rows.Add(Text("Unavailable", read.Error.Message)); return; }
            var snapshot = read.Value;
            if (surface == ViewSurface.Rest)
            {
                var food = snapshot.Items.Where(i => i.Container == InventoryContainer.LocalFood).ToArray();
                if (food.Length == 0) { rows.Add(Text("Empty", "当前没有可食用的本机食物。")); return; }
                foreach (var piece in food) rows.Add(Text("Food" + rows.Count, piece.Name));
                string intent = Guid.NewGuid().ToString("N");
                Command(rows, "依次食用这 " + food.Length + " 份", () => Describe(inventory.ConsumeFood(snapshot,
                    food.Select(i => i.InstanceId).ToArray(), intent)));
                return;
            }
            rows.Add(Text("Wallet", "随身金币 " + snapshot.Balances.Wallet + "　保险箱金币 " + snapshot.Balances.VaultMoney));
            foreach (var moneyAction in new[] { VaultMoneyAction.Deposit, VaultMoneyAction.Withdraw })
            {
                string intent = Guid.NewGuid().ToString("N");
                Command(rows, moneyAction == VaultMoneyAction.Deposit ? "按原生额度存入金币" : "按原生额度取出金币",
                    () => Describe(inventory.TransferMoney(snapshot, moneyAction, intent)));
            }
            foreach (var item in snapshot.Items.Where(i => i.Container != InventoryContainer.LocalFood))
            {
                string intent = Guid.NewGuid().ToString("N");
                bool vault = item.Container == InventoryContainer.VaultCards || item.Container == InventoryContainer.VaultRelics;
                Command(rows, (vault ? "取出 " : "存入 ") + item.Name + (item.PendingVaultDeposit ? "（暂存）" : ""),
                    () => Describe(inventory.TransferItem(snapshot, item.Container, item.InstanceId, intent)));
            }
        }
        private static string Describe(Result<InventoryReceipt> result)
        {
            if (!result.IsSuccess) return result.Error.Message;
            var changes = result.Value.Changes;
            string failures = string.Join("；", changes.Where(x => x.Status != InventoryChangeStatus.Applied).Select(x => x.Reason));
            return "实际完成 " + changes.Count(x => x.Status == InventoryChangeStatus.Applied) + "/" + changes.Count +
                (failures.Length == 0 ? "" : "　" + failures);
        }
    }
}
