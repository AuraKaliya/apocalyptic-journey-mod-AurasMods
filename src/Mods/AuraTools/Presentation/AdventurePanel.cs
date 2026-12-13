using Aura.Core.Api.GUI;
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.SharedInventory;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Inventory;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Rewards;
using Aura.Core.Api.Shop;

namespace AuraTools.Presentation
{
    internal sealed class AdventurePanel : IDisposable
    {
        private readonly IInventoryApi inventory;
        private readonly ISharedInventoryApi? shared;
        private readonly INetworkActionApi? network;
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
        private IDisposable? readOnly, scopeWatch, mealBatch;
        private IDisposable? sharedViewWatch,sharedReceiptWatch;
        private NetworkTicket? sharedTicket;
        private OwnerRef? recipient;
        private string notice = "";

        private readonly ToolPreferences tools;
        internal AdventurePanel(ICoreSession session,ToolPreferences tools)
        {
            this.tools=tools;
            inventory = session.GetService<IInventoryApi>().Value; rewards = session.GetService<IRewardApi>().Value;
            shop = session.GetService<IShopApi>().Value; views = session.GetService<IViewApi>().Value;
            choices = session.GetService<IChoiceApi>().Value; scopes = session.GetService<IScopeLifecycle>().Value;
            operations = session.GetService<IOperationApi>().Value;
            var sharedApi=session.GetService<ISharedInventoryApi>();if(sharedApi.IsSuccess)shared=sharedApi.Value;
            var commands=session.GetService<INetworkActionApi>();if(commands.IsSuccess)network=commands.Value;
        }
        internal Result<Unit> Register()
        {
            var definition = new ViewDefinition("AdventurePanel", "1", ScopeKind.Adventure,
                new MountSpec(ViewSurface.Overlay, new ViewRect(.17f, .14f, .83f, .86f)), capturesInput: true);
            var registered = views.RegisterView(definition, Render, Click);
            if (!registered.IsSuccess) return Result<Unit>.Failure(registered.Error);
            panel = registered.Value;
            var launchers = new[] { (ViewSurface.BattleRewards,"奖励明细"), (ViewSurface.RewardChoice,"候选与刷新"),
                (ViewSurface.Shop,"货单与待领商品"), (ViewSurface.Rest,"美餐与共享食物") };
            foreach (var (mount, title) in launchers)
            {
                var launcher = new ViewDefinition("Open" + mount, "1", ScopeKind.Adventure,
                    new MountSpec(mount, new ViewRect(.77f, .015f, .97f, .072f)));
                var result = views.RegisterView(launcher, ctx =>
                {
                    return new ViewComponent("Open", ComponentKind.Button, title);
                }, (ctx, _) => Open(ctx.Scope, mount));
                if (!result.IsSuccess) return Result<Unit>.Failure(result.Error);
            }
            if(inventory is IMapVaultApi mapVault)
            {
                var openVault=((IGuiSource)views).Gui.Register(
                    new GuiMapEntry("MapVault","保险箱","AuraTools/Gui.vault",20,
                        c=>new GuiEntryState(disabledReason:(inventory as IMapVaultAvailability)?.MapVaultDisabledReason(c.Scope)??"")),
                    ctx=>mapVault.OpenMapVault(ctx.Scope),ctx=>tools.On(ctx.Scope,"SafeBox"));
                if(!openVault.IsSuccess)return Result<Unit>.Failure(openVault.Error);
            }
            var watch = scopes.Observe(change =>
            {
                if (change.Kind == ScopeChangeKind.Closed && opened.HasValue && change.Scope.Equals(opened.Value)) Close();
            });
            if (!watch.IsSuccess) return Result<Unit>.Failure(watch.Error);
            scopeWatch = watch.Value;
            if(inventory is ILocalMealBatchApi meals)
            {
                var batch=meals.RegisterLocalMealBatch(scope=>tools.On(scope,"Feast")?tools.MealLimit(scope):0);
                if(!batch.IsSuccess)return Result<Unit>.Failure(batch.Error);
                mealBatch=batch.Value;
            }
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
            if(shared!=null&&mount==ViewSurface.Rest)
            {
                var observation=shared.Observe(scope,()=>{if(opened.HasValue&&opened.Value.Equals(scope)&&panel!=null)views.Refresh(panel);});
                if(observation.IsSuccess)sharedViewWatch=observation.Value;
            }
            return views.Refresh(panel!);
        }
        private void Close() { opened = null; readOnly?.Dispose(); readOnly = null;sharedViewWatch?.Dispose();sharedViewWatch=null;sharedReceiptWatch?.Dispose();sharedReceiptWatch=null;sharedTicket=null;recipient=null;actions.Clear(); notice = ""; }
        public void Dispose() { Close(); mealBatch?.Dispose();mealBatch=null;scopeWatch?.Dispose(); scopeWatch = null; }

        private ViewComponent Render(ViewContext context)
        {
            if (!opened.HasValue || !opened.Value.Equals(context.Scope)) return new ViewComponent("Hidden", ComponentKind.Hidden);
            var rows = new List<ViewComponent>(); actions.Clear();
            switch (surface)
            {
                case ViewSurface.Shop: RenderShop(rows,context.Scope);break;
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
                if (entry.RefreshesLeft <= 0 || !tools.On(scope,"CardRefresh")) continue;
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
            foreach (var item in pending.Value)
                Command(rows, item.Continuation switch {ShopContinuation.Choose=>"继续选择已付款的商品",ShopContinuation.ResumeDelivery=>"按原选择核对并续发",ShopContinuation.ReconcilePayment=>"核对付款进度",_=>"返回待确认商品"}, () =>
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
                if (food.Length == 0) rows.Add(Text("Empty", "当前没有可食用的本机食物。"));
                foreach (var piece in food) rows.Add(Text("Food" + rows.Count, piece.Name));
                string intent = Guid.NewGuid().ToString("N");
                var batch=food.Take(tools.MealLimit(scope)).Select(i=>i.InstanceId).ToArray();
                if(batch.Length>0 && tools.On(scope,"Feast"))Command(rows,"一键美餐　食用 "+batch.Length+" 份",
                    ()=>tools.On(scope,"Feast") && batch.Length<=tools.MealLimit(scope)?Describe(inventory.ConsumeFood(snapshot,batch,intent)):"美餐设置已变更，请重新查看。");
                RenderShared(rows,scope);
                return;
            }
        }
        private void RenderShared(List<ViewComponent> rows,ScopeRef scope)
        {
            if(shared==null)return;
            var offered=shared.GetInventories(scope);if(!offered.IsSuccess)return;
            var eligible=shared.GetBeneficiaries(scope);if(!eligible.IsSuccess||eligible.Value.Count==0)return;
            if(!recipient.HasValue||!eligible.Value.Contains(recipient.Value))recipient=scopes.LocalPlayer;
            OwnerRef chosen=recipient.Value;
            if(eligible.Value.Count>1)
                Command(rows,"受益玩家　"+(chosen.Equals(scopes.LocalPlayer)?"自己":chosen.Id),()=>{
                    var options=eligible.Value.ToList();recipient=options[(options.IndexOf(chosen)+1)%options.Count];return "";
                });
            foreach(var stock in offered.Value.Where(s=>s.Kind==SharedItemKind.NativeFood))
            {
                bool food=stock.Kind==SharedItemKind.NativeFood;
                rows.Add(Text("Shared"+rows.Count,(food?"共享食物":stock.Stock)+"　剩余 "+stock.Items.Count+" 份"));
                foreach(var item in stock.Items)
                {
                    string intent=Guid.NewGuid().ToString("N");
                    Command(rows,(food?"共享进食　":"领取　")+item.Name,()=>RequestShared(stock,new[]{item.InstanceId},chosen,intent));
                }
                if(food&&stock.Items.Count>1)
                {
                    var ids=stock.Items.Take(64).Select(i=>i.InstanceId).ToArray();string intent=Guid.NewGuid().ToString("N");
                    Command(rows,"依次申请 "+ids.Length+" 份共享食物",()=>RequestShared(stock,ids,chosen,intent));
                }
            }
            if(sharedTicket!=null)
            {
                var decision=shared.GetResult(sharedTicket);
                if(decision.IsSuccess)rows.Add(Text("SharedDecision",decision.Value.Status==OperationStatus.Accepted?"等候房主核验":
                    decision.Value.Status==OperationStatus.Committed?"房主已受理　顺序 "+decision.Value.AdmissionSequence:"申请未通过　"+decision.Value.Error?.Message));
            }
            var mine=shared.GetMyClaims(scope);if(!mine.IsSuccess)return;
            foreach(var claim in mine.Value.Where(c=>c.Stock==ISharedInventoryApi.NativeFood).Reverse())foreach(var part in claim.Items)
            {
                string status=part.State==SharedClaimState.Delivered?"已领取":part.State==SharedClaimState.AwaitingBeneficiary?"库存已扣，等待受益玩家确认":
                    part.State==SharedClaimState.NeedsReconciliation?"需要对账":part.State==SharedClaimState.Rejected?"已拒绝":"等待结算";
                string vitality=part.Before!=null&&part.After!=null?"　生命 "+part.Before.Health+"/"+part.Before.Maximum+" → "+part.After.Health+"/"+part.After.Maximum:"";
                rows.Add(Text("SharedClaim"+rows.Count,status+"　"+part.DefinitionId+"　"+claim.Beneficiary.Id+vitality+(part.Reason.Length==0?"":"　"+part.Reason)));
            }
        }
        private string RequestShared(SharedInventorySnapshot stock,string[] ids,OwnerRef beneficiary,string intent)
        {
            var submitted=shared!.Claim(stock,ids,beneficiary,intent);if(!submitted.IsSuccess)return submitted.Error.Message;
            sharedTicket=submitted.Value;sharedReceiptWatch?.Dispose();sharedReceiptWatch=null;
            if(network!=null)
            {
                var observation=network.ObserveNetworkResult(submitted.Value,_=>{if(opened.HasValue&&opened.Value.Equals(stock.Adventure)&&panel!=null)views.Refresh(panel);});
                if(observation.IsSuccess)sharedReceiptWatch=observation.Value;
            }
            return "";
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
