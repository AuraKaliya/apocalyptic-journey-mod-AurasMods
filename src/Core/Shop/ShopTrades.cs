using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Shop;
using Aura.Core.Hosting.Modules;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Shop
{
    internal sealed partial class ShopService
    {
        private Result<ShopReceipt> Submit(SessionAccess access,IOperationApi api,ShopQuote quote,string intent,bool refresh)
        {
            var control=access.CheckControl();if(!control.IsSuccess)return Result<ShopReceipt>.Failure(control.Error);
            if(quote==null||quote.IsRefresh!=refresh||string.IsNullOrWhiteSpace(intent)||intent.Length>240)
                return Failed<ShopReceipt>(CoreErrorCode.InvalidInput,"Expected a matching shop quote and named intent.");
            if(!access.HasLocalPlayer||!quote.Actor.Equals(access.LocalPlayer))return Failed<ShopReceipt>(CoreErrorCode.NotAuthorized,"The original payer has changed.");
            var payload=new JArray(quote.Shop.Id,quote.Entry?.Id??"refresh",quote.Price,quote.ShelfRevision.Value).ToString(Formatting.None);
            var start=api.BeginOperation(new OperationRequest(quote.Shop.Scope,intent,quote.Actor,refresh?"Shop.Refresh":"Shop.Trade",payload));
            if(!start.IsSuccess)return Result<ShopReceipt>.Failure(start.Error);
            if(!start.Value.IsNew)return ReadReceipt(access,start.Value.Operation);
            var tx=start.Value.Transaction!;
            var staged=Stage(access,tx,quote,refresh);
            if(!staged.IsSuccess){api.Cancel(tx,CancelReason.PrerequisiteLost);return Result<ShopReceipt>.Failure(staged.Error);}
            var done=api.Commit(tx);
            if(!done.IsSuccess)return Result<ShopReceipt>.Failure(done.Error);
            return ReadReceipt(access,start.Value.Operation);
        }
        private Result<StepId> Stage(SessionAccess access,IStagingContext write,ShopQuote quote,bool refresh)
        {
            var allowed=operations.ValidateStaging(access,write);
            if(!allowed.IsSuccess)return Result<StepId>.Failure(allowed.Error);
            if(quote==null||quote.IsRefresh!=refresh)return Failed<StepId>(CoreErrorCode.InvalidInput,"Mismatched quote or trade direction.");
            if(!quote.Actor.Equals(access.LocalPlayer))return Failed<StepId>(CoreErrorCode.NotAuthorized,"The acting player does not own this quote.");
            var found=Locate(access,quote.Shop);if(!found.IsSuccess)return Result<StepId>.Failure(found.Error);
            var window=found.Value;
            if(!Matches(allowed.Value,window))return Failed<StepId>(CoreErrorCode.NotAuthorized,"The transaction belongs to a different shop or adventure.");
            Synchronize(window);
            if(refresh?window.Revision!=quote.ShelfRevision.Value:Find(window,quote.Entry!.Id)==null)
                return Failed<StepId>(CoreErrorCode.StaleRevision,"The original listing or refresh quote has expired.");
            if(orders.ContainsKey(write.Operation))return Failed<StepId>(CoreErrorCode.Conflict,"The transaction already has a shop settlement.");
            var frame=registry.Capture(window.Ref.Scope,write.Operation,new Revision(window.Revision),window.Backend.Name);
            var order=new Order(window,quote,write.Operation,frame,access);
            var factScope=quote.Entry?.Kind==ShopItemKind.RandomBlessing?window.Ref.Adventure:window.Ref.Scope;
            var status=refresh?ShopTradeStatus.Refreshed:quote.Entry?.Kind==ShopItemKind.RandomBlessing?ShopTradeStatus.ChoicePurchased:ShopTradeStatus.Delivered;
            var factRequest=FactRequest(factScope,order.Id,status,quote.Actor);
            order.Facts[status]=registry.Capture(factScope,new OperationId(OperationJournal.Identify(factRequest)),quote.ShelfRevision,"Shop."+status);
            Diag.For(log, "shop.intent")?.Write(
                ("provider", access.Provider.Value), ("module", access.Module.Value), ("operation", write.Operation),
                ("owner", quote.Actor.Id), ("adventure", window.Ref.Adventure.InstanceId), ("shop", window.Ref.Id),
                ("entry", quote.Entry?.Id), ("nativeInstance", quote.Entry?.InstanceId), ("quotedRevision", quote.ShelfRevision.Value),
                ("seen", quote.Price));
            Result<Unit> Validate()
            {
                var live=Locate(access,window.Ref);if(!live.IsSuccess)return Result<Unit>.Failure(live.Error);
                Synchronize(window);
                if(refresh && (quote.ShelfRevision.Value!=window.Revision||quote.Price!=window.Backend.RefreshCost))
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The refresh cost or listing has changed.");
                var binding=refresh?null:Find(window,quote.Entry!.Id);
                if(!refresh&&binding==null)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The original item is gone.");
                order.Line=binding?.Native;order.Price=refresh?window.Backend.RefreshCost:order.Line!.Price;
                order.Before=window.Backend.Account.Money;
                var changes=frame.Transform(ShopPoints.BeforeTrade,()=>new ShopTradePreview(quote,order.Price,order.Before));
                if(!changes.IsSuccess)return Result<Unit>.Failure(changes.Error);
                foreach(var change in changes.Value)
                {
                    if(change.Price<0)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Negative shop price.");
                    if(change.RejectReason!=null)return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,change.RejectReason);
                    if(change.Price.HasValue)
                    {
                        if(refresh||order.Line?.Kind==ShopItemKind.SellCard)return Result<Unit>.Failure(CoreErrorCode.UnsupportedBoundary,"The native refresh and sale formulas own this price.");
                        order.Price=change.Price.Value;order.FixedPrice=true;
                    }
                }
                return Result<Unit>.Success(Unit.Value);
            }
            var staged=operations.StageNativeStep(access,write,"Shop/Trade/"+window.Ref.Id,Validate,()=>Perform(order),()=>After(order),
                ()=>{if(order.Receipt==null)orders.Remove(order.Id);});
            if(staged.IsSuccess)orders.Add(order.Id,order);
            return staged;
        }
        private static ShopReceipt Outcome(Order o,ShopTradeStatus status,string reason="",IEnumerable<string>? assets=null,string? target=null,
            IEnumerable<ShopOption>? options=null,int? actualAmount=null)
        {
            int after=o.Window.Backend.Account.Money;
            int actual=status==ShopTradeStatus.Rejected||status==ShopTradeStatus.Cancelled?0:
                o.Line?.Kind==ShopItemKind.SellCard?after-o.Before:o.Before-after;
            return new ShopReceipt(o.Id,status,o.Quote.Actor,o.Quote.Entry?.Id??"refresh",o.Quote.Price,actualAmount??actual,o.Before,after,
                new Revision(o.Window.Revision),reason,options,assets,target);
        }
        internal event Action<string,string,string,string,string>? JourneyOrder;
        internal event Action<ShopReceipt>? JourneyNotice;
        internal Func<string,string,string,IDisposable?>? JourneyWindow;
        internal object? JournalNativeItem {get;private set;}
        internal ShopReceipt? JournalPayment(OperationId id)
        {
            var account=AccountFor(host);var row=account==null?null:Journal.Find(account,id);
            return row!=null&&row.Phase is "Paid" or "Claiming" or "Delivered"?row.Receipt(ShopTradeStatus.ChoicePurchased):null;
        }
        internal ShopAsset[]? JournalBundle(OperationId id)
        {
            var account=AccountFor(host);var row=account==null?null:Journal.Find(account,id);
            return row?.Phase=="Delivered"?row.Options.SingleOrDefault(o=>o.Id==row.Selection)?.Assets:null;
        }
        internal ShopReceipt? JournalResult(OperationId id)
        {var read=ReadReceipt(host,id);return read.IsSuccess?read.Value:null;}
        private void Perform(Order order)
        {
            var backend=order.Window.Backend;var line=order.Line;
            JourneyOrder?.Invoke("Shop",order.Id.Value,order.Quote.Actor.Id,line?.Kind.ToString()??"Refresh",line?.Definition??"");
            try
            {
                if(line?.Kind!=ShopItemKind.SellCard&&order.Before<order.Price)
                {order.Receipt=Outcome(order,ShopTradeStatus.Rejected,"Insufficient balance.");return;}
                if(order.Quote.IsRefresh)
                {
                    if(backend.Refreshes>=backend.RefreshLimit){order.Receipt=Outcome(order,ShopTradeStatus.Rejected,"Refresh limit reached.");return;}
                    SettleNative(order,null,()=>{
                        long beforeShelf=order.Window.Revision;int beforeCount=backend.Refreshes;backend.Refresh();
                        if(beforeShelf==order.Window.Revision&&backend.Refreshes!=beforeCount)Discover(backend,true);
                        bool matches=backend.Refreshes==beforeCount+1&&backend.Account.Money==order.Before-order.Price;
                        order.Receipt=Outcome(order,matches?ShopTradeStatus.Refreshed:ShopTradeStatus.NeedsReconciliation,
                            matches?"":"Native refresh count, shelf and wallet did not settle together.");
                    });return;
                }
                if(line!.Kind==ShopItemKind.Enchantment)
                {
                    var targets=backend.EnchantTargets(line);
                    order.Receipt=Outcome(order,targets.Count==0?ShopTradeStatus.Rejected:ShopTradeStatus.AwaitingTarget,
                        targets.Count==0?"No eligible card to enchant.":"",options:targets);return;
                }
                if(line.Kind==ShopItemKind.RandomBlessing)
                {
                    if(ActiveAccount()?.Adventure!=backend.Account.Adventure||!backend.Account.CanCheckpoint)
                    {order.Receipt=Outcome(order,ShopTradeStatus.Rejected,"The payer's original save cannot be checkpointed.");return;}
                    var row=Journal.Prepare(backend.Account,order.Id,order.Quote.Entry!.Id,order.Window.Revision,order.Quote.Price,order.Price,backend.DrawBlessings);
                    order.Receipt=row.Receipt(row.Status);return;
                }
                if(line.Kind==ShopItemKind.Relic&&backend.NeedsRelicConfirmation(line))
                {order.Receipt=Outcome(order,ShopTradeStatus.AwaitingConfirmation);return;}
                Deliver(order);
            }
            catch(EmptyShopPoolException ex){order.Receipt=Outcome(order,ShopTradeStatus.Rejected,ex.Message);}
            catch(Exception ex){order.Receipt=Outcome(order,ShopTradeStatus.NeedsReconciliation,ex.GetBaseException().Message);}
        }
        private void SettleNative(Order order,string? target,Action effect)
        {
            var account=order.Window.Backend.Account;
            if(!account.CanCheckpoint)
            {
                order.Receipt=Outcome(order,ShopTradeStatus.Rejected,"The original payer's native save cannot checkpoint this settlement.");return;
            }
            var prepared=Settlements.Begin(account,order.Id,order.Quote,order.Line,order.Price,order.Before,target);
            if(!prepared.New){order.Receipt=Settlements.Find(account,order.Id)!;return;}
            using(var observation=JourneyWindow?.Invoke(account.Player,order.Id.Value,order.Quote.IsRefresh?"Shop.Refreshed":"Shop.Delivered"))
            try{effect();}
            catch(Exception ex){order.Receipt=Outcome(order,ShopTradeStatus.NeedsReconciliation,ex.GetBaseException().Message,target:target);}
            Settlements.Finish(account,prepared.Entry,order.Receipt!);
        }
        private void Deliver(Order order,string? target=null)=>SettleNative(order,target,()=>DeliverOriginal(order,target));
        private void DeliverOriginal(Order order,string? target)
        {
            var backend=order.Window.Backend;var line=order.Line!;
            var previous=JournalNativeItem;NativeTrade settled;
            try{JournalNativeItem=line.Subject;settled=target==null?backend.Trade(line,order.Price):backend.Enchant(line,target,order.Price);}
            finally{JournalNativeItem=previous;}
            if(settled.Delivered)
            {
                order.Window.Consumed.Add(line.Key);Synchronize(order.Window);
                order.Receipt=Outcome(order,ShopTradeStatus.Delivered,settled.Reason,settled.Instances,target,actualAmount:settled.SettlementAmount);
                if(line.Kind!=ShopItemKind.SellCard&&order.Receipt.ActualAmount!=order.Price)
                    order.Receipt=Outcome(order,ShopTradeStatus.NeedsReconciliation,"Observed delivery and wallet differ from the settlement.",settled.Instances,target,actualAmount:settled.SettlementAmount);
            }
            else order.Receipt=Outcome(order,backend.Account.Money==order.Before?ShopTradeStatus.Rejected:ShopTradeStatus.NeedsReconciliation,settled.Reason);
        }
        private void After(Order order)
        {
            if(order.Receipt==null)return;
            Log(order.Receipt);
            var backend=order.Window.Backend;
            switch(order.Receipt.Status)
            {
                case ShopTradeStatus.AwaitingConfirmation:
                case ShopTradeStatus.AwaitingTarget:
                    queuedPrompts.Enqueue(order);PresentNextPrompt();break;
                case ShopTradeStatus.AwaitingReveal:
                    var result=Resume(host,order.Window.Ref.Adventure,order.Id);
                    if(!result.IsSuccess)Diag.For(log, "shop.choice-deferred")?.Write(("order", order.Id), ("reason", result.Error.Message));break;
                default: PublishFact(order.Receipt,order.Window.Ref.Scope);break;
            }
        }
        private readonly Queue<Order> queuedPrompts=new Queue<Order>();
        private Order? activePrompt;
        private IDisposable? nativeInput;
        private void PresentNextPrompt()
        {
            if(closed||activePrompt!=null||choices.HasPendingInput)return;
            while(queuedPrompts.Count>0)
            {
                var order=queuedPrompts.Dequeue();var state=order.Receipt?.Status;
                if(state!=ShopTradeStatus.AwaitingTarget&&state!=ShopTradeStatus.AwaitingConfirmation)continue;
                if(!Locate(host,order.Window.Ref).IsSuccess){order.Receipt=Outcome(order,ShopTradeStatus.Cancelled,"The original shop closed.");continue;}
                var focus=choices.OpenReadOnly(order.Window.Ref.Scope);
                if(!focus.IsSuccess){order.Receipt=Outcome(order,ShopTradeStatus.Cancelled,focus.Error.Message);continue;}
                nativeInput=focus.Value;activePrompt=order;
                try
                {
                    if(state==ShopTradeStatus.AwaitingConfirmation)
                        order.Window.Backend.AskRelic(()=>Confirm(host,order.Id,"confirm"),()=>Cancel(host,order.Id));
                    else order.Window.Backend.AskEnchantment(order.Line!,id=>EndEnchantment(order,id),()=>EndEnchantment(order,null));
                }
                catch(Exception ex)
                {
                    order.Receipt=Outcome(order,ShopTradeStatus.Cancelled,ex.GetBaseException().Message);
                    ReleasePrompt(order);Log(order.Receipt);
                }
                return;
            }
        }
        private void EndEnchantment(Order order,string? selection)
        {
            // SelectCardEnd closes the native picker. Only an open API request can retry.
            if(!ReferenceEquals(activePrompt,order)||order.Settling)return;
            string failure="选牌窗口已关闭。";
            try
            {
                var result=selection==null?Cancel(host,order.Id):Confirm(host,order.Id,selection);
                if(!result.IsSuccess)failure=result.Error.Message;
            }
            finally
            {
                if(ReferenceEquals(activePrompt,order)&&order.Receipt?.Status==ShopTradeStatus.AwaitingTarget&&!order.Settling)
                {
                    try
                    {
                        order.Receipt=Outcome(order,ShopTradeStatus.Cancelled,failure);
                        Log(order.Receipt);
                    }
                    finally{ReleasePrompt(order);}
                }
            }
        }
        private void ReleasePrompt(Order order)
        {
            if(!ReferenceEquals(activePrompt,order))return;
            activePrompt=null;
            try{order.Window.Backend.DismissPrompt();}
            finally{var lease=nativeInput;nativeInput=null;lease?.Dispose();}
        }
        private IShopAccount? AccountFor(SessionAccess access)
        {
            var a=ActiveAccount();return a!=null&&access.HasLocalPlayer&&a.Player==access.LocalPlayer.Id&&!string.IsNullOrEmpty(a.Adventure)?a:null;
        }
        private static CoreError JournalError(Exception ex)=>new CoreError(ex is IOException||ex is InvalidDataException||ex is JsonException||ex is UnauthorizedAccessException?CoreErrorCode.NeedsReconciliation:
            CoreErrorCode.Conflict,ex.GetBaseException().Message);
        private Result<ShopReceipt> ReadReceipt(SessionAccess access,OperationId id)
        {
            var check=access.CheckRead(access.Runtime);if(!check.IsSuccess)return Result<ShopReceipt>.Failure(check.Error);
            if(orders.TryGetValue(id,out var order)&&order.Receipt!=null&&order.Quote.Actor.Equals(access.LocalPlayer)&&access.HasLocalPlayer)
            {
                if(order.Line?.Kind!=ShopItemKind.RandomBlessing||order.Receipt.Status==ShopTradeStatus.Rejected||order.Receipt.Status==ShopTradeStatus.NeedsReconciliation)
                    return Result<ShopReceipt>.Success(order.Receipt);
            }
            try
            {
                var account=AccountFor(access);var row=account==null?null:Journal.Find(account,id);
                var receipt=row?.Receipt(row.Status)??(account==null?null:Settlements.Find(account,id));
                return receipt==null?Failed<ShopReceipt>(CoreErrorCode.SourceUnavailable,"No visible local shop receipt."):Result<ShopReceipt>.Success(receipt);
            }catch(Exception ex){return Result<ShopReceipt>.Failure(JournalError(ex));}
        }
        private Result<ShopReceipt> Confirm(SessionAccess access,OperationId id,string selection)
        {
            var control=access.CheckControl();if(!control.IsSuccess)return Result<ShopReceipt>.Failure(control.Error);
            if(string.IsNullOrWhiteSpace(selection))return Failed<ShopReceipt>(CoreErrorCode.InvalidInput,"A concrete target is required.");
            if(!orders.TryGetValue(id,out var order)||order.Line?.Kind==ShopItemKind.RandomBlessing)return ConfirmChoice(access,id,selection);
            if(!access.HasLocalPlayer||!order.Quote.Actor.Equals(access.LocalPlayer))return Failed<ShopReceipt>(CoreErrorCode.NotAuthorized,"Foreign shop order.");
            var prev=order.Receipt;
            if(prev==null)return Failed<ShopReceipt>(CoreErrorCode.Conflict,"The shop transaction has not committed.");
            if(prev.Status!=ShopTradeStatus.AwaitingConfirmation&&prev.Status!=ShopTradeStatus.AwaitingTarget)
                return Result<ShopReceipt>.Success(prev);
            if(!ReferenceEquals(activePrompt,order))return Failed<ShopReceipt>(CoreErrorCode.Conflict,"The original shop prompt has not acquired player input.");
            if(order.Settling)return Failed<ShopReceipt>(CoreErrorCode.Conflict,"Shop settlement is in progress.");
            var active=Locate(access,order.Window.Ref);if(!active.IsSuccess)return Result<ShopReceipt>.Failure(active.Error);
            Synchronize(order.Window);var current=Find(order.Window,order.Quote.Entry!.Id);
            if(current==null){order.Receipt=Outcome(order,ShopTradeStatus.Cancelled,"Original shop row was replaced.");ReleasePrompt(order);return Result<ShopReceipt>.Success(order.Receipt);}
            if(prev.Status==ShopTradeStatus.AwaitingConfirmation&&selection!="confirm"||
                prev.Status==ShopTradeStatus.AwaitingTarget&&!order.Window.Backend.EnchantTargets(current.Native).Any(t=>t.Id==selection))
                return Failed<ShopReceipt>(CoreErrorCode.InvalidInput,"The selected original target is unavailable.");
            order.Line=current.Native;order.Before=order.Window.Backend.Account.Money;if(!order.FixedPrice)order.Price=current.Native.Price;
            order.Settling=true;
            try
            {
                if(order.Before<order.Price)order.Receipt=Outcome(order,ShopTradeStatus.Rejected,"Insufficient balance at confirmation.");
                else Deliver(order,prev.Status==ShopTradeStatus.AwaitingTarget?selection:null);
            }
            catch(Exception ex){order.Receipt=Outcome(order,ShopTradeStatus.NeedsReconciliation,ex.GetBaseException().Message);}
            finally{order.Settling=false;ReleasePrompt(order);}
            Log(order.Receipt!);PublishFact(order.Receipt!,order.Window.Ref.Scope);return Result<ShopReceipt>.Success(order.Receipt!);
        }
        private Result<ShopReceipt> Cancel(SessionAccess access,OperationId id)
        {
            var control=access.CheckControl();if(!control.IsSuccess)return Result<ShopReceipt>.Failure(control.Error);
            var previous=ReadReceipt(access,id);if(!previous.IsSuccess)return previous;
            if(previous.Value.Status==ShopTradeStatus.AwaitingTarget||previous.Value.Status==ShopTradeStatus.AwaitingConfirmation)
            {
                var order=orders[id];order.Before=order.Window.Backend.Account.Money;
                order.Receipt=Outcome(order,ShopTradeStatus.Cancelled,"Selection cancelled.");ReleasePrompt(order);Log(order.Receipt);return Result<ShopReceipt>.Success(order.Receipt);
            }
            DismissChoice(id);
            if(previous.Value.Status==ShopTradeStatus.AwaitingReveal)
            {
                var account=AccountFor(access);if(account==null)return Failed<ShopReceipt>(CoreErrorCode.ScopeClosed,"The original payer is unavailable.");
                try {var row=Journal.CancelUnrevealed(account,id);return Result<ShopReceipt>.Success(row.Receipt(row.Status));}
                catch(Exception ex){return Result<ShopReceipt>.Failure(JournalError(ex));}
            }
            return previous;
        }
        private void DismissChoice(OperationId id)
        {
            if(!displayedChoices.TryGetValue(id,out var display))return;
            var cancelled=choices.Cancel(display);
            if(!cancelled.IsSuccess&&scopes.IsLive(display))scopes.Close(display);
            displayedChoices.Remove(id);
        }
        private Result<ShopReceipt> ConfirmChoice(SessionAccess access,OperationId id,string selected)
        {
            var account=AccountFor(access);var parent=Adventure();
            if(account==null||!parent.HasValue)return Failed<ShopReceipt>(CoreErrorCode.ScopeClosed,"No original player or adventure.");
            try
            {
                var row=Journal.Find(account,id);
                if(row==null)
                {
                    var stored=Settlements.Find(account,id);
                    if(stored==null)return Failed<ShopReceipt>(CoreErrorCode.SourceUnavailable,"No local shop order.");
                    return stored.TargetCard!=null&&stored.TargetCard!=selected?Failed<ShopReceipt>(CoreErrorCode.Conflict,"This native transaction already selected a different target."):
                        Result<ShopReceipt>.Success(stored);
                }
                if(row.Phase=="Delivered"||row.Phase=="Claiming")return Claim(access,id,selected);
                if(row.Phase!="Paid")return Failed<ShopReceipt>(CoreErrorCode.Conflict,"This choice is not available for submission.");
                if(!displayedChoices.TryGetValue(id,out var active))
                {
                    var opened=Resume(access,parent.Value,id);if(!opened.IsSuccess)return opened;
                    if(!displayedChoices.TryGetValue(id,out active))return Failed<ShopReceipt>(CoreErrorCode.ScopeClosed,"The choice request closed.");
                }
                var confirmed=choices.Confirm(active,selected);
                return confirmed.IsSuccess?ReadReceipt(access,id):Result<ShopReceipt>.Failure(confirmed.Error);
            }
            catch(Exception ex){return Result<ShopReceipt>.Failure(JournalError(ex));}
        }
        private Result<IReadOnlyList<ShopReceipt>> Pending(SessionAccess access,ScopeRef adventure)
        {
            var check=access.CheckRead(adventure);if(!check.IsSuccess)return Result<IReadOnlyList<ShopReceipt>>.Failure(check.Error);
            var actor=AccountFor(access);if(adventure.Kind!=ScopeKind.Adventure||actor==null||!adventure.Equals(Adventure()))
                return Failed<IReadOnlyList<ShopReceipt>>(CoreErrorCode.ScopeClosed,"The original adventure or payer is unavailable.");
            try{return Result<IReadOnlyList<ShopReceipt>>.Success(Array.AsReadOnly(Journal.Pending(actor).Select(r=>r.Receipt(r.Status)).ToArray()));}
            catch(Exception ex){return Result<IReadOnlyList<ShopReceipt>>.Failure(JournalError(ex));}
        }
        private Result<ShopReceipt> Claim(SessionAccess access,OperationId id,string selected)
        {
            var actor=AccountFor(access);var adventure=Adventure();
            if(actor==null||!adventure.HasValue)return Failed<ShopReceipt>(CoreErrorCode.ScopeClosed,"The original adventure is unavailable.");
            try
            {
                var existing=Journal.Find(actor,id);
                if(existing==null)return Failed<ShopReceipt>(CoreErrorCode.SourceUnavailable,"No purchased shop option under this player and save.");
                if(existing.Selection!=null&&existing.Selection!=selected)return Failed<ShopReceipt>(CoreErrorCode.Conflict,"This transaction already chose a different option.");
                if(!existing.Options.Any(o=>o.Id==selected))return Failed<ShopReceipt>(CoreErrorCode.InvalidInput,"Unknown frozen option.");
                if(existing.Phase=="Prepared"||existing.Phase=="Cancelled")return Failed<ShopReceipt>(CoreErrorCode.Conflict,"These options were not purchased.");
                if(existing.Phase!="Delivered"&&ChoiceRestriction(adventure.Value,true) is {Length:>0} reason)
                    return Failed<ShopReceipt>(CoreErrorCode.Conflict,reason);
                ChoiceOrder order;using(JourneyWindow?.Invoke(actor.Player,id.Value,"Shop.Delivered"))order=Journal.Claim(actor,id,selected);
                var fact=order.Receipt(order.Status);Log(fact);
                PublishFact(fact,adventure.Value);return Result<ShopReceipt>.Success(fact);
            }catch(Exception ex){return Result<ShopReceipt>.Failure(JournalError(ex));}
        }
        private Result<ShopReceipt> Resume(SessionAccess access,ScopeRef adventure,OperationId id)
        {
            var check=access.CheckWrite(adventure);if(!check.IsSuccess)return Result<ShopReceipt>.Failure(check.Error);
            var actor=AccountFor(access);
            if(actor==null||!adventure.Equals(Adventure()))return Failed<ShopReceipt>(CoreErrorCode.ScopeClosed,"The original player and adventure are required.");
            try
            {
                var row=Journal.Find(actor,id);if(row==null)return Failed<ShopReceipt>(CoreErrorCode.SourceUnavailable,"Missing purchased or prepared shop choice.");
                if(row.Phase is not ("Delivered" or "Cancelled")&&ChoiceRestriction(adventure,true) is {Length:>0} reason)
                    return Failed<ShopReceipt>(CoreErrorCode.Conflict,reason);
                if(row.Phase=="Charging")row=Journal.Reveal(actor,id);
                if(row.Phase=="Claiming"||row.Phase=="Delivered")return Claim(access,id,row.Selection!);
                if(row.Phase=="Cancelled")return Result<ShopReceipt>.Success(row.Receipt(row.Status));
                if(displayedChoices.TryGetValue(id,out var old)&&choices.Read(old).IsSuccess)return Result<ShopReceipt>.Success(row.Receipt(row.Status));
                var opened=choices.Request(ShopBlessings.Request(id.Value,adventure,row.Options),
                    selected=>{var claimed=Claim(host,id,selected);return claimed.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(claimed.Error);},
                    state=>{
                        if(state.Status==ChoiceStatus.Active)
                        {
                            var current=AccountFor(host);if(current==null||current.Adventure!=row.Adventure||!scopes.IsLive(adventure))return;
                            try
                            {
                                // A queued request can be activated after another mechanism has frozen the role.
                                // Dismiss only the transient prompt. Preserve the journal and resume once unlocked.
                                if(ChoiceRestriction(adventure,true).Length!=0)
                                {
                                    recoveredAdventure=null;deferredClose.Add(id);return;
                                }
                                int? price=null;
                                if(Journal.Find(current,id)?.Phase=="Prepared")
                                {
                                    if(!orders.TryGetValue(id,out var live)||!Locate(host,live.Window.Ref).IsSuccess)
                                        throw new InvalidOperationException("The source shop closed before this order's first reveal.");
                                    Synchronize(live.Window);
                                    var binding=Find(live.Window,live.Quote.Entry!.Id);
                                    if(binding==null)throw new InvalidOperationException("The original random listing was replaced.");
                                    price=live.FixedPrice?live.Price:binding.Native.Price;
                                }
                                ChoiceOrder paid;using(JourneyWindow?.Invoke(current.Player,id.Value,"Shop.ChoicePurchased"))paid=Journal.Reveal(current,id,price);
                                var fact=paid.Receipt(paid.Status);JourneyNotice?.Invoke(fact);Log(fact);
                                if(orders.TryGetValue(id,out var liveOrder)){liveOrder.Receipt=fact;liveOrder.Window.Backend.RepaintRandom();}
                                pendingFacts[id]=new QueuedFact(fact,adventure);
                            }
                            catch(Exception ex)
                            {
                                Diag.For(log, "shop.reveal-blocked")?.Write(("order", id), ("reason", ex.GetBaseException()));
                                Journal.CancelUnrevealed(current,id);deferredClose.Add(id);
                            }
                        }
                        if(state.Status==ChoiceStatus.Cancelled||state.Status==ChoiceStatus.Invalidated||state.Status==ChoiceStatus.Submitted)displayedChoices.Remove(id);
                    });
                if(!opened.IsSuccess)return Result<ShopReceipt>.Failure(opened.Error);
                displayedChoices[id]=opened.Value;
                Tick();
                var latest=Journal.Find(actor,id)!;return Result<ShopReceipt>.Success(latest.Receipt(latest.Status));
            }catch(Exception ex){return Result<ShopReceipt>.Failure(JournalError(ex));}
        }
        private sealed class QueuedFact
        {internal readonly ShopReceipt Fact;internal readonly ScopeRef Scope;internal QueuedFact(ShopReceipt fact,ScopeRef scope){Fact=fact;Scope=scope;}}
        private readonly Dictionary<OperationId,QueuedFact> pendingFacts=new Dictionary<OperationId,QueuedFact>();
        private readonly HashSet<OperationId> deferredClose=new HashSet<OperationId>();
        internal Func<ScopeRef,bool,string> ChoiceRestriction=(_,_)=>"";
        private ScopeRef? recoveredAdventure;
        internal void RestorePurchasedChoices()
        {
            var adventure=Adventure();var actor=AccountFor(host);
            if(actor==null||!actor.CanCheckpoint||!adventure.HasValue||recoveredAdventure.Equals(adventure))return;
            if(ChoiceRestriction(adventure.Value,true).Length!=0)return;
            foreach(var fact in Journal.Unpublished(actor))PublishFact(fact,adventure.Value);
            foreach(var fact in Settlements.Unpublished(actor))PublishFact(fact,adventure.Value);
            foreach(var pending in Journal.Pending(actor))
            {
                if(ChoiceRestriction(adventure.Value,true).Length!=0)return;
                if(pending.Phase=="Prepared"&&!orders.ContainsKey(new OperationId(pending.Operation)))
                {Journal.CancelUnrevealed(actor,new OperationId(pending.Operation));continue;}
                var resumed=Resume(host,adventure.Value,new OperationId(pending.Operation));
                if(!resumed.IsSuccess)Diag.For(log, "shop.restore-blocked")?.Write(("order", pending.Operation), ("reason", resumed.Error.Message));
            }
            if(ChoiceRestriction(adventure.Value,true).Length==0)recoveredAdventure=adventure;
        }
        internal void Tick()
        {
            // Choice observers are read-only; publish their committed facts after returning to the host scheduler.
            if(closed||!host.CheckControl().IsSuccess)return;
            PresentNextPrompt();
            foreach(var id in deferredClose.ToArray())
            {deferredClose.Remove(id);DismissChoice(id);}
            foreach(var item in pendingFacts.ToArray()){pendingFacts.Remove(item.Key);PublishFact(item.Value.Fact,item.Value.Scope);}
        }
        private void PublishFact(ShopReceipt receipt,ScopeRef scope)
        {
            JourneyNotice?.Invoke(receipt);
            if(receipt.Status!=ShopTradeStatus.Delivered&&receipt.Status!=ShopTradeStatus.ChoicePurchased&&receipt.Status!=ShopTradeStatus.Refreshed)return;
            var begin=hostOps.BeginOperation(FactRequest(scope,receipt.Operation,receipt.Status,receipt.Actor));
            if(!begin.IsSuccess||!begin.Value.IsNew)return;
            var frame=orders.TryGetValue(receipt.Operation,out var original)&&original.Facts.TryGetValue(receipt.Status,out var captured)&&
                captured.Scope.Equals(scope)&&captured.Operation.Equals(begin.Value.Operation)?captured:
                registry.Capture(scope,begin.Value.Operation,receipt.ShelfRevision,"Shop."+receipt.Status);
            var committed=hostOps.Commit(begin.Value.Transaction!);if(!committed.IsSuccess)return;
            try
            {
                var account=AccountFor(host);
                bool durableChoice=account!=null&&Journal.Find(account,receipt.Operation)!=null;
                bool durableNative=!durableChoice&&account!=null&&Settlements.Find(account,receipt.Operation)!=null;
                if(durableChoice&&!Journal.BeginFact(account!,receipt,begin.Value.Operation))return;
                if(durableNative&&!Settlements.UpdateFact(account!,receipt,begin.Value.Operation,false))return;
                var steps=frame.Append(ShopPoints.AfterTrade,()=>receipt,committed.Value,operations.RunChild);
                if(!steps.IsSuccess){Diag.For(log, "shop.append-rejected")?.Write(("order", receipt.Operation), ("reason", steps.Error.Message));return;}
                if(durableChoice)Journal.CompleteFact(account!,receipt,begin.Value.Operation);
                if(durableNative)Settlements.UpdateFact(account!,receipt,begin.Value.Operation,true);
            }
            catch(Exception ex){Diag.For(log, "shop.append-reconciliation")?.Write(("order", receipt.Operation), ("reason", ex.GetBaseException()));}
        }
        private static OperationRequest FactRequest(ScopeRef scope,OperationId order,ShopTradeStatus status,OwnerRef actor)=>
            new OperationRequest(scope,"fact/"+order.Value+"/"+status,actor,"Shop.AfterTrade");
        private void Log(ShopReceipt receipt)=>Diag.For(log, "shop.trade")?.Write(
            ("order", receipt.Operation.Value), ("owner", receipt.Actor.Id), ("entry", receipt.EntryId),
            ("shelf", receipt.ShelfRevision.Value), ("status", receipt.Status), ("seen", receipt.SeenPrice),
            ("actual", receipt.ActualAmount), ("walletBefore", receipt.WalletBefore), ("walletAfter", receipt.WalletAfter),
            ("target", receipt.TargetCard), ("instances", string.Join(",",receipt.DeliveredInstances)), ("reason", receipt.Reason));
    }
}
