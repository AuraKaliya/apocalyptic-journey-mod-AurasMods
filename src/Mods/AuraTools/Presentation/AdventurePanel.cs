using Aura.Core.Api.GUI;
using Aura.Core.Api.Content;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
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
        private readonly IContentApi? content;
        private ScopeRef? claimScope;
        private MealReceipt? completedMeal;
        private string sharedNotice="";
        private readonly Dictionary<OwnerRef,string> members=new();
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
        private IDisposable? readOnly, scopeWatch, mealBatch, refreshRule;
        private IDisposable? sharedViewWatch,sharedReceiptWatch;
        private NetworkTicket? sharedTicket;
        private OwnerRef? recipient;
        private string notice = "";

        private readonly ToolPreferences tools;
        internal AdventurePanel(ICoreSession session,ToolPreferences tools)
        {
            this.tools=tools;
            var catalog=session.GetService<IContentApi>();if(catalog.IsSuccess)content=catalog.Value;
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
                new MountSpec(ViewSurface.Overlay, new ViewRect(.17f, .14f, .83f, .86f)),GuiControls.MapTheme,GuiWindowKind.Modal,"Close");
            var registered = views.RegisterView(definition, Render, Click);
            if (!registered.IsSuccess) return Result<Unit>.Failure(registered.Error);
            panel = registered.Value;
            var launchers = new[] { (ViewSurface.BattleRewards,"奖励待核对"), (ViewSurface.RewardChoice,"刷新候选"),
                (ViewSurface.Shop,"待领取商品"), (ViewSurface.Rest,"共享食物") };
            foreach (var (mount, title) in launchers)
            {
                var launcher = new ViewDefinition("Open" + mount, "1", ScopeKind.Adventure,
                    new MountSpec(mount,mount switch
                    {
                        ViewSurface.RewardChoice=>new ViewRect(.39f,.085f,.61f,.15f),
                        ViewSurface.BattleRewards=>new ViewRect(.70f,.11f,.86f,.17f),
                        ViewSurface.Shop=>new ViewRect(.33f,.025f,.55f,.085f),
                        _=>new ViewRect(.61f,.13f,.83f,.19f)
                    }),GuiControls.MapTheme,GuiWindowKind.Native);
                var result = views.RegisterView(launcher, ctx =>
                {
                    return Launcher(ctx.Scope,mount,title);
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
                if(change.Kind!=ScopeChangeKind.Closed)return;
                if(opened.HasValue&&change.Scope.Equals(opened.Value))Close();
                if(claimScope.HasValue&&change.Scope.Equals(claimScope.Value))ResetClaim();
            });
            if (!watch.IsSuccess) return Result<Unit>.Failure(watch.Error);
            scopeWatch = watch.Value;
            if(rewards is IRewardRefreshPolicy rules)
            {
                var rule=rules.RegisterRefreshLimit(tools.RefreshLimit);
                if(!rule.IsSuccess)return Result<Unit>.Failure(rule.Error);
                refreshRule=rule.Value;
            }
            if(inventory is ILocalMealBatchApi meals)
            {
                var batch=meals.RegisterLocalMealBatch(scope=>tools.On(scope,"Feast")?tools.MealLimit(scope):0);
                if(!batch.IsSuccess)return Result<Unit>.Failure(batch.Error);
                mealBatch=batch.Value;
            }
            return Result<Unit>.Success(Unit.Value);
        }
        private ViewComponent Launcher(ScopeRef scope,ViewSurface mount,string title)
        {
            ViewComponent Hidden()=>new("Hidden",ComponentKind.Hidden);
            if(mount is ViewSurface.RewardChoice or ViewSurface.BattleRewards)
            {
                var read=rewards.GetBattleRewardEntries(new RewardQuery(scope));
                if(!read.IsSuccess||read.Value.Entries.Count==0)return Hidden();
                if(mount==ViewSurface.BattleRewards&&!read.Value.Entries.Any(e=>e.State==RewardEntryState.NeedsReconciliation))return Hidden();
                if(mount==ViewSurface.RewardChoice)
                {
                    var current=read.Value.Entries.FirstOrDefault(e=>e.State==RewardEntryState.Choosing);
                    if(current==null||!current.ToolOffer||current.RefreshesLeft<=0||!tools.On(scope,"CardRefresh"))return Hidden();
                    title=current.RefreshesLeft==int.MaxValue?"刷新候选 · 不限次数":"刷新候选 · 剩余 "+current.RefreshesLeft+" 次";
                }
            }
            if(mount==ViewSurface.Shop)
            {
                var due=shop.GetPendingChoices(scope);
                if(!due.IsSuccess||due.Value.Count==0)return Hidden();
                title="待领取商品　"+due.Value.Count;
            }
            if(mount==ViewSurface.Rest&&(sharedTicket==null||!scope.Equals(claimScope)))
            {
                if(shared==null)return Hidden();
                var stock=shared.GetInventories(scope);var due=shared.GetMyClaims(scope);
                if(!(stock.IsSuccess&&stock.Value.Any(s=>s.Kind==SharedItemKind.NativeFood&&s.Items.Count>0))&&
                    !(due.IsSuccess&&due.Value.Any(c=>c.Stock==ISharedInventoryApi.NativeFood&&c.Items.Any(NeedsAttention))))return Hidden();
            }
            return GuiControls.Action("Open",title);
        }
        private static bool NeedsAttention(SharedClaimItem item)=>item.State is not (SharedClaimState.Delivered or SharedClaimState.Rejected);
        private string Member(OwnerRef player)
        {
            if(player.Equals(scopes.LocalPlayer))return "自己";
            if(!members.TryGetValue(player,out var name))members[player]=name="队友 "+(members.Count+1);
            return name;
        }
        private void FinishRequest()
        {
            sharedReceiptWatch?.Dispose();sharedReceiptWatch=null;sharedTicket=null;
        }
        private void ResetClaim(){FinishRequest();claimScope=null;completedMeal=null;sharedNotice="";recipient=null;members.Clear();}
        private Result<Unit> RefreshCards(ScopeRef scope,RewardSnapshot snapshot,RewardEntry entry)
        {
            var request = operations.BeginOperation(new OperationRequest(snapshot.Scope, Guid.NewGuid().ToString("N"),
                snapshot.Receiver, "AuraTools.RewardRefresh"));
            if (!request.IsSuccess) return Result<Unit>.Failure(request.Error);
            var tx = request.Value.Transaction!;
            var staged = rewards.RefreshChoice(tx, new ChoiceRefresh(entry.Id, entry.Revision));
            if (!staged.IsSuccess) { operations.Cancel(tx, CancelReason.PrerequisiteLost); return Result<Unit>.Failure(staged.Error); }
            var result = operations.Commit(tx);
            var after=rewards.GetBattleRewardEntries(new RewardQuery(scope));
            if(after.IsSuccess&&after.Value.Entries.FirstOrDefault(i=>i.Id==entry.Id)?.LastDrawFailure!=null)
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"刷新失败，已保留原候选。");
            if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
            return result.Value.Status==OperationStatus.Committed?Result<Unit>.Success(Unit.Value):
                Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,result.Value.Reason);
        }
        private Result<Unit> Open(ScopeRef scope, ViewSurface mount)
        {
            if(mount==ViewSurface.RewardChoice)
            {
                var snapshot=rewards.GetBattleRewardEntries(new RewardQuery(scope));
                if(!snapshot.IsSuccess)return Result<Unit>.Failure(snapshot.Error);
                var current=snapshot.Value.Entries.FirstOrDefault(e=>e.State==RewardEntryState.Choosing&&e.ToolOffer);
                if(current==null||current.RefreshesLeft<=0||!tools.On(scope,"CardRefresh"))
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"这次选牌已无法刷新。");
                return RefreshCards(scope,snapshot.Value,current);
            }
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
                if(!scope.Equals(claimScope))ResetClaim();
                claimScope=scope;
                var observation=shared.Observe(scope,()=>{if(opened.HasValue&&opened.Value.Equals(scope)&&panel!=null)views.Refresh(panel);});
                if(observation.IsSuccess)sharedViewWatch=observation.Value;
                ObserveRequest(scope);
            }
            return views.Refresh(panel!);
        }
        private void Close() { opened = null; readOnly?.Dispose(); readOnly = null;sharedViewWatch?.Dispose();sharedViewWatch=null;sharedReceiptWatch?.Dispose();sharedReceiptWatch=null;recipient=null;actions.Clear(); notice = ""; }
        public void Dispose() { Close(); ResetClaim(); refreshRule?.Dispose();refreshRule=null;mealBatch?.Dispose();mealBatch=null;scopeWatch?.Dispose(); scopeWatch = null; }

        private ViewComponent Render(ViewContext context)
        {
            if (!opened.HasValue || !opened.Value.Equals(context.Scope)) return new ViewComponent("Hidden", ComponentKind.Hidden);
            var rows = new List<ViewComponent>(); actions.Clear();
            switch (surface)
            {
                case ViewSurface.Shop: RenderShop(rows,context.Scope);break;
                case ViewSurface.BattleRewards: RenderRewards(rows,context.Scope); break;
                case ViewSurface.Rest: RenderShared(rows,context.Scope); break;
            }
            var title=surface switch{ViewSurface.Shop=>"待领取商品",ViewSurface.Rest=>"共享食物",_=>"奖励待核对"};
            if(rows.Count==0)rows.Add(Text("Empty","暂无待处理事项。"));
            var header=new List<ViewComponent>{GuiControls.Heading("Title",title)};
            if(readOnly!=null)header.Add(Text("ReadOnly","请先完成当前选择。"));
            if(notice.Length!=0)header.Add(Text("Status",notice));
            return GuiControls.Workspace("Panel",new ViewComponent("Header",ComponentKind.Column,children:header),
                GuiControls.List("Details",rows),GuiControls.TableRow("Controls",
                    GuiControls.Action("Reload","重新查看"),GuiControls.Primary("Close","返回")));
        }
        private string Name(ContentKind kind,string? id,ScopeRef scope,string fallback)
        {
            if(content==null||string.IsNullOrWhiteSpace(id))return fallback;
            var found=content.ResolveNative(kind,id!,scope);
            return found.IsSuccess&&found.Value.IsAvailable&&!string.IsNullOrWhiteSpace(found.Value.Name)&&found.Value.Name!=id?found.Value.Name:fallback;
        }
        private static ViewComponent Text(string id, string text) => new ViewComponent(id, ComponentKind.Text, text);
        private void Command(List<ViewComponent> rows, string label, Func<string> run)
        {
            string id = "Action" + actions.Count;
            actions.Add(id, run);
            rows.Add(GuiControls.Action(id,label,readOnly==null));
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
                if(entry.State!=RewardEntryState.NeedsReconciliation)continue;
                var item=entry.Item;
                string name=item.Kind switch{
                    RewardEntryKind.Money=>"金币　"+(entry.DisplayedMoney??item.Amount),
                    RewardEntryKind.CardChoice=>"选择卡牌",
                    RewardEntryKind.Relic=>Name(ContentKind.Relic,item.NativeId,scope,"遗物"),
                    _=>Name(ContentKind.Blessing,item.NativeId,scope,"祝福")
                };
                if(!string.IsNullOrWhiteSpace(item.Label)&&item.Label!=item.NativeId&&item.Kind!=RewardEntryKind.Money)name=item.Label!;
                rows.Add(GuiControls.TableRow("Reward"+rows.Count,Text("Name"+rows.Count,name),Text("State"+rows.Count,"等待核对")));
            }
        }
        private void RenderShop(List<ViewComponent> rows, ScopeRef scope)
        {
            var pending = shop.GetPendingChoices(scope);
            if (!pending.IsSuccess) { rows.Add(Text("PendingUnavailable",pending.Error.Message)); return; }
            if(pending.Value.Count!=0)rows.Add(GuiControls.Section("Pending","待领商品　"+pending.Value.Count));
            foreach (var item in pending.Value)
                Command(rows, item.Continuation switch {ShopContinuation.Choose=>"继续选择已付款的商品",ShopContinuation.ResumeDelivery=>"按原选择核对并续发",ShopContinuation.ReconcilePayment=>"核对付款进度",_=>"返回待确认商品"}, () =>
                {
                    var result = shop.ResumeChoice(scope, item.Operation);
                    if (!result.IsSuccess) return result.Error.Message;
                    Close(); return "";
                });
        }
        [DataContract]
        private sealed class MealReceipt
        {
            [DataMember(Name="claimId")] internal string? ClaimId {get;set;}
            [DataMember(Name="operation")] internal string? Operation {get;set;}
        }
        private void RememberMeal(string? json,OperationId? operation)
        {
            // A repeat admission may carry the original claim with a different transport operation.
            MealReceipt? result=null;
            if(!string.IsNullOrWhiteSpace(json))
                try
                {
                    using var buffer=new MemoryStream(Encoding.UTF8.GetBytes(json!));
                    result=(MealReceipt?)new DataContractJsonSerializer(typeof(MealReceipt)).ReadObject(buffer);
                }
                catch(SerializationException){ /* The receipt operation remains an exact lookup key. */ }
            result??=new MealReceipt();
            if(string.IsNullOrWhiteSpace(result.Operation))result.Operation=operation?.Value;
            completedMeal=string.IsNullOrWhiteSpace(result.ClaimId)&&string.IsNullOrWhiteSpace(result.Operation)?null:result;
        }
        private string MealSummary(IReadOnlyList<SharedClaim> meals)
        {
            // Admission order restarts when a room opens, while the ledger follows the save.
            string title="本档累计";
            IEnumerable<SharedClaimItem> items;
            if(completedMeal is {} receipt)
            {
                var claim=meals.FirstOrDefault(c=>!string.IsNullOrWhiteSpace(receipt.ClaimId)
                    ?c.ClaimId==receipt.ClaimId:c.Operation.Value==receipt.Operation);
                if(claim==null)return "本次申请 · 等待同步领取进度。";
                title="本次申请 · "+Member(claim.Beneficiary);
                items=claim.Items;
            }
            else
            {
                if(meals.Count==0)return "";
                items=meals.SelectMany(c=>c.Items);
            }
            int delivered=0,refused=0,unknown=0,pending=0;
            foreach(var item in items)
                switch(item.State)
                {
                    case SharedClaimState.Delivered:delivered++;break;
                    case SharedClaimState.Rejected:refused++;break;
                    case SharedClaimState.NeedsReconciliation:unknown++;break;
                    default:pending++;break;
                }
            return title+"  已领取 "+delivered+(pending==0?"":"  处理中 "+pending)+
                (refused==0?"":"  未执行 "+refused)+(unknown==0?"":"  待核对 "+unknown);
        }
        private void RenderShared(List<ViewComponent> rows,ScopeRef scope)
        {
            if(shared==null)return;
            if(sharedTicket!=null)
            {
                var receipt=shared.GetResult(sharedTicket);
                if(!receipt.IsSuccess)
                {
                    if(receipt.Error.Code is CoreErrorCode.ScopeClosed or CoreErrorCode.NotAuthorized or CoreErrorCode.InvalidInput)
                    {
                        FinishRequest();
                        sharedNotice="原申请已失效，请核对领取记录。";
                    }
                    else sharedNotice="暂时无法核对原申请，请稍后再查。";
                }
                else if(receipt.Value.Status!=OperationStatus.Accepted)
                {
                    if(receipt.Value.Status==OperationStatus.Committed)RememberMeal(receipt.Value.ResultJson,receipt.Value.Operation);
                    sharedNotice=receipt.Value.Status==OperationStatus.Committed?"房主已受理，查看领取进度。":
                        "申请未完成　"+receipt.Value.Error?.Message;
                    FinishRequest();
                }
                else sharedNotice="已申请，等待房主确认。";
                if(sharedTicket is NetworkTicket pending&&network!=null)
                    Command(rows,"向房主查询原申请",()=>{
                        if(!ReferenceEquals(pending,sharedTicket))return "";
                        var check=network.RefreshNetworkResult(pending);
                        return check.IsSuccess?"":"暂时无法联系房主，请稍后再查。";
                    });
            }
            if(sharedNotice.Length!=0)rows.Add(Text("SharedDecision",sharedNotice));
            var offered=shared.GetInventories(scope);
            var eligible=shared.GetBeneficiaries(scope);
            var names=new Dictionary<string,string>(StringComparer.Ordinal);
            if(offered.IsSuccess&&eligible.IsSuccess&&eligible.Value.Count!=0)
            {
                foreach(var player in eligible.Value)Member(player);
                if(!recipient.HasValue||!eligible.Value.Contains(recipient.Value))
                    recipient=eligible.Value.Contains(scopes.LocalPlayer)?scopes.LocalPlayer:eligible.Value.First();
                var chosen=recipient.Value;
                foreach(var stock in offered.Value.Where(s=>s.Kind==SharedItemKind.NativeFood))
                {
                    rows.Add(GuiControls.Section("Shared"+rows.Count,"共享食物　剩余 "+stock.Items.Count+" 份"));
                    if(eligible.Value.Count>1&&sharedTicket==null)
                        Command(rows,"受益人　"+Member(chosen)+"　›",()=>{
                            var people=eligible.Value.ToList();recipient=people[(people.IndexOf(chosen)+1)%people.Count];return "";
                        });
                    foreach(var item in stock.Items)
                    {
                        names[item.DefinitionId]=item.Name;
                        if(sharedTicket!=null)continue;
                        string intent=Guid.NewGuid().ToString("N");
                        Command(rows,item.Name+"　给"+Member(chosen),()=>RequestShared(stock,new[]{item.InstanceId},chosen,intent));
                    }
                    if(stock.Items.Count>1&&sharedTicket==null)
                    {
                        var ids=stock.Items.Take(64).Select(i=>i.InstanceId).ToArray();string intent=Guid.NewGuid().ToString("N");
                        Command(rows,"为"+Member(chosen)+"申请 "+ids.Length+" 份",()=>RequestShared(stock,ids,chosen,intent));
                    }
                }
            }
            var mine=shared.GetMyClaims(scope);if(!mine.IsSuccess)return;
            var meals=mine.Value.Where(c=>c.Stock==ISharedInventoryApi.NativeFood).ToArray();
            string summary=MealSummary(meals);
            if(summary.Length!=0)rows.Add(Text("MealSummary",summary));
            foreach(var claim in meals)
            foreach(var part in claim.Items.Where(NeedsAttention))
            {
                string status=part.State switch{SharedClaimState.AwaitingBeneficiary=>"等待本人领取",
                    SharedClaimState.NeedsReconciliation=>"等待核对",_=>"等待结算"};
                rows.Add(GuiControls.TableRow("Claim"+rows.Count,
                    Text("Meal"+rows.Count,names.TryGetValue(part.DefinitionId,out var name)?name:"共享食物"),
                    Text("Beneficiary"+rows.Count,Member(claim.Beneficiary)),Text("ClaimState"+rows.Count,status)));
            }
        }
        private string RequestShared(SharedInventorySnapshot stock,string[] ids,OwnerRef beneficiary,string intent)
        {
            if(sharedTicket!=null)return "正在等待房主确认。";
            var submitted=shared!.Claim(stock,ids,beneficiary,intent);if(!submitted.IsSuccess)return submitted.Error.Message;
            completedMeal=null;sharedNotice="";sharedTicket=submitted.Value;ObserveRequest(stock.Adventure);
            return "";
        }
        private void ObserveRequest(ScopeRef scope)
        {
            sharedReceiptWatch?.Dispose();sharedReceiptWatch=null;
            var ticket=sharedTicket;
            if(network==null||ticket==null)return;
            var observation=network.ObserveNetworkResult(ticket,_=>{
                if(opened.Equals(scope)&&surface==ViewSurface.Rest&&panel!=null)views.Refresh(panel);
            });
            // ObserveNetworkResult publishes the current receipt synchronously during subscription.
            if(!observation.IsSuccess)return;
            if(ReferenceEquals(ticket,sharedTicket)&&opened.Equals(scope))sharedReceiptWatch=observation.Value;
            else observation.Value.Dispose();
        }
    }
}
