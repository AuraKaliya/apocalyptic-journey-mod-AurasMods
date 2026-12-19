using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.SharedInventory;
using Aura.Core.Adventure.SharedInventory;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Shop;
using Aura.Core.Hosting.Modules;
using Aura.Core.Shop;

namespace Aura.Core.Adventure;

/// <summary>Resume existing obligations even when the optional tools provider is absent.
/// The shop journal and the host inventory remain the only writers.</summary>
internal sealed class MapClaims : IDisposable
{
    private readonly ScopeCatalog scopes;
    private readonly SessionAccess owner;
    private readonly IViewApi views;
    private readonly IGuiApi gui;
    private readonly ISharedInventoryApi stock;
    private readonly INetworkActionApi network;
    private readonly IShopApi shop;
    private readonly ShopChoiceJournal journal;
    private readonly ViewRegistration panel;
    private readonly GuiRegistration tool;
    private ScopeRef? scope;
    private OwnerRef player;
    private OwnerRef? recipient;
    private IDisposable? watch;
    private readonly SharedInventoryService inventoryService;
    private sealed class Submission
    {
        internal SharedInventorySnapshot Source=null!;
        internal string Item="",Name="",Intent="",Message="";
        internal OwnerRef Recipient;
        internal bool Accepted;
        internal NetworkTicket? Ticket;
        internal IDisposable? Watch;
    }
    private readonly Dictionary<(string Stock,string Generation,string Item),Submission> pending=new();
    private static (string,string,string) Key(SharedInventorySnapshot source,string id)=>(source.Stock,source.Generation,id);
    private bool changed=true,opened,waiting,discover=true;
    private long revision=-1,nextRetry;
    private bool journalUnavailable;
    private readonly Func<ScopeRef,bool,string> restriction;
    private string blocked="";
    private int count;
    private string message="";
    private IReadOnlyList<ShopReceipt> paid=Array.Empty<ShopReceipt>();
    private IReadOnlyList<SharedInventorySnapshot> offered=Array.Empty<SharedInventorySnapshot>();
    private IReadOnlyList<SharedClaim> claims=Array.Empty<SharedClaim>();
    private IReadOnlyList<OwnerRef> members=Array.Empty<OwnerRef>();
    private readonly Dictionary<string,Func<Result<Unit>>> commands=new(StringComparer.Ordinal);
    private long render;
    internal MapClaims(ScopeCatalog scopes,SessionAccess owner,IViewApi views,ShopService shops,SharedInventoryService inventory,INetworkActionApi network,Func<ScopeRef,bool,string> restriction)
    {
        this.restriction=restriction;this.scopes=scopes;this.owner=owner;this.views=views;inventoryService=inventory;stock=inventory.Bind(owner);this.network=network;
        shop=shops.Bind(owner);journal=shops.Journal;gui=((IGuiSource)views).Gui;
        var view=views.RegisterView(new ViewDefinition("MapClaims","1",ScopeKind.Adventure,
            new MountSpec(ViewSurface.FloatingDetail,ViewRect.Fill)),Render,Click);
        if(!view.IsSuccess)throw new InvalidOperationException(view.Error.Message);
        panel=view.Value;
        var entry=gui.Register(new GuiMapTool("MapClaims","待领取",25,"claim","MapClaims",Close,
            _=>new GuiEntryState(count>0?"领取 · "+count+" 项":"查看处理进度",count)),c=>{
                if(!Current(c.Scope))return Stale();
                opened=true;changed=true;return views.Refresh(panel);
            },c=>Current(c.Scope)&&(opened||count>0||waiting));
        if(!entry.IsSuccess)throw new InvalidOperationException(entry.Error.Message);
        tool=entry.Value;scopes.Released+=Released;scopes.Changed+=ScopeChanged;
    }
    private bool Current(ScopeRef s)=>scope.Equals(s)&&scopes.IsLive(s)&&owner.HasLocalPlayer&&player.Equals(owner.LocalPlayer);
    private static Result<Unit> Stale()=>Result<Unit>.Failure(CoreErrorCode.StaleRevision,"领取内容已改变，请重新选择。");
    private void ScopeChanged(ScopeChange change){if(change.Scope.Kind==ScopeKind.Adventure)discover=true;}
    private void Released(ScopeRef s){if(scope.Equals(s))Reset();}
    private void Close(){opened=false;commands.Clear();recipient=null;changed=true;views.Refresh(panel);}
    private void Reset()
    {
        scope=null;discover=true;opened=false;count=0;waiting=false;revision=-1;nextRetry=0;changed=true;message="";
        watch?.Dispose();watch=null;foreach(var request in pending.Values)request.Watch?.Dispose();pending.Clear();recipient=null;commands.Clear();
        paid=Array.Empty<ShopReceipt>();offered=Array.Empty<SharedInventorySnapshot>();claims=Array.Empty<SharedClaim>();members=Array.Empty<OwnerRef>();
    }
    public void Dispose(){scopes.Released-=Released;scopes.Changed-=ScopeChanged;Reset();}
    internal void Tick()
    {
        if(scope.HasValue&&!Current(scope.Value)){Reset();gui.Invalidate(tool);}
        if(!scope.HasValue)
        {
            if(!owner.HasLocalPlayer||!discover)return;
            discover=false;
            var live=scopes.OfKind(ScopeKind.Adventure).Where(s=>s.Owner.Equals(OwnerRef.System)).Take(2).ToArray();
            if(live.Length!=1)return;
            scope=live[0];player=owner.LocalPlayer;
        }
        long now=System.Diagnostics.Stopwatch.GetTimestamp();
        string reason=paid.Count==0?"":restriction(scope.Value,false);
        if(reason!=blocked)changed=true;
        if(!changed&&revision==journal.Revision&&(nextRetry==0||now<nextRetry))return;
        changed=false;nextRetry=0;
        var s=scope.Value;
        if(watch==null)
        {
            var observation=stock.Observe(s,()=>changed=true);
            if(observation.IsSuccess)watch=observation.Value;
        }
        // No journal reads on the GUI poll. A durable write, new player or scope invalidates this snapshot.
        if(revision!=journal.Revision||journalUnavailable)
        {
            revision=journal.Revision;
            var read=shop.GetPendingChoices(s);
            journalUnavailable=!read.IsSuccess;
            paid=read.IsSuccess?read.Value.Where(r=>r.Continuation is ShopContinuation.Choose or ShopContinuation.ReconcilePayment or ShopContinuation.ResumeDelivery).ToArray():Array.Empty<ShopReceipt>();
        }
        var inventory=stock.GetInventories(s);var mine=stock.GetMyClaims(s);var eligible=stock.GetBeneficiaries(s);
        offered=inventory.IsSuccess?inventory.Value.Where(i=>i.Kind==SharedItemKind.Entitlement&&i.Items.Count>0).ToArray():Array.Empty<SharedInventorySnapshot>();
        claims=mine.IsSuccess?mine.Value.Where(c=>c.Stock!=ISharedInventoryApi.NativeFood).ToArray():Array.Empty<SharedClaim>();
        members=eligible.IsSuccess?eligible.Value:Array.Empty<OwnerRef>();
        if(watch==null||!inventory.IsSuccess||!mine.IsSuccess||!eligible.IsSuccess||journalUnavailable)
            nextRetry=now+System.Diagnostics.Stopwatch.Frequency*2;
        if(!recipient.HasValue||!members.Contains(recipient.Value))recipient=members.Contains(player)?player:members.Count>0?members[0]:(OwnerRef?)null;
        foreach(var request in pending.Values.ToArray())
        {
            // The authority can project a durable claim before the original network reply arrives.
            string claimId=inventoryService.ClaimIdentity(player.Id,request.Intent);
            if(claims.Any(c=>c.ClaimId==claimId))
            {Finish(request,"房主已登记，请查看到账状态。");continue;}
            if(request.Ticket==null)continue;
            var result=stock.GetResult(request.Ticket);
            if(!result.IsSuccess)
            {
                if(result.Error.Code is CoreErrorCode.ScopeClosed or CoreErrorCode.NotAuthorized or CoreErrorCode.InvalidInput)
                    Finish(request,"原申请已失效。"+result.Error.Message);
                else request.Message=result.Error.Message;
            }
            else if(result.Value.Status==OperationStatus.Committed)
            {request.Accepted=true;request.Message="房主已受理，等待本人到账记录。";}
            else if(result.Value.Status!=OperationStatus.Accepted)
                Finish(request,result.Value.Error?.Message??"领取未完成。");
        }
        blocked=paid.Count==0?"":restriction(s,false);
        count=(blocked.Length==0?paid.Count(r=>r.Continuation==ShopContinuation.Choose):0)+(recipient.HasValue?
            offered.Sum(i=>i.Items.Count(item=>!pending.ContainsKey(Key(i,item.InstanceId)))):0);
        waiting=pending.Count!=0||paid.Count!=0||
            claims.Any(c=>c.Items.Any(i=>i.State is not (SharedClaimState.Delivered or SharedClaimState.Rejected)));
        gui.Invalidate(tool);
        if(opened)views.Refresh(panel);
    }
    private void Finish(Submission request,string result)
    {
        request.Watch?.Dispose();pending.Remove(Key(request.Source,request.Item));message=result;
    }
    private Result<Unit> Send(Submission request)
    {
        // A transport failure can happen after admission. Retain the exact payload before sending.
        pending[Key(request.Source,request.Item)]=request;changed=true;
        var result=stock.Claim(request.Source,new[]{request.Item},request.Recipient,request.Intent);
        if(!result.IsSuccess)
        {
            if(result.Error.Code is CoreErrorCode.SourceUnavailable or CoreErrorCode.NeedsReconciliation)
                request.Message="暂未收到回执。"+result.Error.Message;
            else Finish(request,result.Error.Message);
            return Result<Unit>.Failure(result.Error);
        }
        request.Message="等待房主核验。";request.Ticket=result.Value;
        request.Watch?.Dispose();
        var observation=network.ObserveNetworkResult(request.Ticket,_=>changed=true);
        if(observation.IsSuccess)request.Watch=observation.Value;
        return Result<Unit>.Success(Unit.Value);
    }
    private Result<Unit> Click(ViewContext ctx,ViewAction action)
    {
        if(!opened||!Current(ctx.Scope))return Stale();
        if(action.Key=="Close")return ((IGuiFloatingApi)gui).CloseDetail(tool,ctx.Scope);
        if(!commands.TryGetValue(action.Key,out var invoke))return Stale();
        var result=invoke();if(!result.IsSuccess)message=result.Error.Message;
        changed=true;return views.Refresh(panel);
    }
    private Result<Unit> Resume(ScopeRef scope,ShopReceipt order)
    {
        var reason=restriction(scope,true);
        if(reason.Length!=0)return Result<Unit>.Failure(CoreErrorCode.Conflict,reason);
        var result=shop.ResumeChoice(scope,order.Operation);
        if(!result.IsSuccess)return Result<Unit>.Failure(result.Error);
        return ((IGuiFloatingApi)gui).CloseDetail(tool,scope);
    }
    private ViewComponent Render(ViewContext ctx)
    {
        commands.Clear();render++;
        if(!opened||!Current(ctx.Scope))return new ViewComponent("Hidden",ComponentKind.Hidden);
        if(paid.Count==1&&offered.Count==0&&pending.Count==0&&message.Length==0&&blocked.Length==0&&
            paid[0].Continuation==ShopContinuation.Choose&&!claims.Any(c=>c.Items.Any(i=>i.State is not (SharedClaimState.Delivered or SharedClaimState.Rejected))))
        {
            var order=paid[0];
            var sheet=new SceneSheet(420,249,"待领取","Book");
            sheet.Label("随机祝福",24,75,205,46,24,SceneInk.Gold);
            sheet.Label("已付款  "+order.ActualAmount,226,75,170,46,20,SceneInk.Mint,1);
            sheet.Label("继续后由游戏显示原来的祝福选项。",23,124,374,48,19);
            string key="Claim."+render;
            commands[key]=()=>Resume(ctx.Scope,order);
            sheet.Footer(key,"继续选择");
            return ViewComponent.SceneWindow(sheet);
        }
        var rows=new List<ViewComponent>();
        void Label(string title)=>rows.Add(new ViewComponent("L"+rows.Count,ComponentKind.Text,title));
        void Action(string title,Func<Result<Unit>> work)
        {
            string key="Claim."+render+"."+rows.Count;commands[key]=work;
            rows.Add(new ViewComponent(key,ComponentKind.Button,title));
        }
        string Beneficiary(OwnerRef value)
        {
            if(value.Equals(player))return "自己";
            int index=members.Where(m=>!m.Equals(player)).ToList().IndexOf(value);
            return index>=0?"队友 "+(index+1):"已离队成员";
        }
        if(blocked.Length!=0)Label(blocked);
        if(paid.Count>0)rows.Add(GuiControls.Section("Purchases","待领商品"));
        int number=0;
        foreach(var order in paid)
        {
            string title=(order.Continuation switch {ShopContinuation.Choose=>"已付款 · 继续选择　",
                ShopContinuation.ResumeDelivery=>"已选定 · 核对并续发　",_=>"核对付款进度　"})+"商品 "+(++number)+"　"+(order.Continuation==ShopContinuation.ReconcilePayment?
                "标价 "+order.SeenPrice:"实付 "+order.ActualAmount);
            if(blocked.Length!=0){Label(title);continue;}
            Action(title,()=>Resume(ctx.Scope,order));
        }
        if(offered.Count>0)
        {
            rows.Add(GuiControls.Section("Stock","共享库存　"+offered.Sum(s=>s.Items.Count)+" 件"));
            if(!recipient.HasValue)Label("等待确认可领取的玩家。");
            else
            {
                var target=recipient.Value;
                if(members.Count>1)Action("受益玩家　"+Beneficiary(target)+"　切换",()=>{
                    recipient=members[(members.ToList().IndexOf(target)+1)%members.Count];return Result<Unit>.Success(Unit.Value);
                });
                foreach(var source in offered)foreach(var item in source.Items)
                {
                    if(pending.ContainsKey(Key(source,item.InstanceId)))continue;
                    Action("领取　"+item.Name,()=>!recipient.Equals(target)||pending.ContainsKey(Key(source,item.InstanceId))?Stale():
                        Send(new Submission{Source=source,Item=item.InstanceId,Name=item.Name,Recipient=target,Intent=Guid.NewGuid().ToString("N")}));
                }
            }
        }
        foreach(var request in pending.Values)
        {
            Label(request.Name+"　"+Beneficiary(request.Recipient)+"　"+request.Message);
            if(request.Accepted)continue;
            if(request.Ticket!=null)Action("向房主查询原回执",()=>{
                var read=network.RefreshNetworkResult(request.Ticket);
                if(!read.IsSuccess&&read.Error.Code==CoreErrorCode.ScopeClosed)Finish(request,read.Error.Message);
                return read.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(read.Error);
            });
            Action("重发同一申请",()=>pending.ContainsValue(request)?Send(request):Stale());
        }
        if(!inventoryService.IsLocalAuthority&&(offered.Count!=0||pending.Count!=0))
            Action("重新同步库存与到账记录",()=>{
                var refreshed=inventoryService.RefreshClaims(ctx.Scope);
                if(refreshed.IsSuccess)message="已请求房主同步库存。";
                return refreshed;
            });
        if(message.Length>0)Label(message);
        foreach(var c in claims.Reverse())foreach(var item in c.Items)
        {
            if(item.State is SharedClaimState.Delivered or SharedClaimState.Rejected)continue;
            string status=item.State switch {
                SharedClaimState.NeedsReconciliation=>"需要对账",SharedClaimState.AwaitingBeneficiary=>"等待受益玩家确认",_=>"等待结算"};
            var name=offered.Where(s=>s.Stock==c.Stock).SelectMany(s=>s.Items)
                .FirstOrDefault(i=>i.DefinitionId==item.DefinitionId)?.Name??"共享物品";
            Label(name+" · "+Beneficiary(c.Beneficiary)+"　"+status);
        }
        if(rows.Count==0)Label("当前没有待领取内容。");
        return GuiControls.Workspace("Claims",GuiControls.Heading("Title","领取"),
            GuiControls.List("Rows",rows),GuiControls.Action("Close","关闭"));
    }
}
