using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Networking.Commands;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Shop;
using Aura.Core.Shop;
using Newtonsoft.Json.Linq;

namespace Aura.Economy.Tests
{
    public static class ShopContractChecks
    {
        internal static T Take<T>(Result<T> value)=>value.IsSuccess?value.Value:throw new InvalidOperationException(value.Error.Code+" "+value.Error.Message);
        private static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
        private static void MarketSources()
        {
            const string pack="Example.Dimensions";
            var rule=new PersonalMarket("Shop","map","destination",new[]{pack},new[]{3,4},3,8,8,1).WithBuyback(20,70);
            Dictionary<string,string> Card(string id,string source=pack)=>new() {["Id"]=id,["PackBelong"]=source};
            var cards = new[]{Card("E"),Card("B"),Card("C"),Card("D"),Card("A"),Card("D"),Card("*disabled"),
                Card("template",""),Card("other","AnotherPack")};
            var relics = new[]{new Dictionary<string,string>{{"Id","R3"},{"Rarity","3"}},
                new Dictionary<string,string>{{"Id","R4"},{"Rarity","4"}},new Dictionary<string,string>{{"Id","R1"},{"Rarity","1"}}};
            var frozen=MarketCatalog.Freeze(rule,"Example/Shop","run-1","seed",cards,relics);
            cards[0]["Id"]="changed";relics[0]["Rarity"]="1";
            Check(frozen.Cards.SequenceEqual(new[]{"A","B","C","D","E"}) && frozen.Relics.SequenceEqual(new[]{"R3","R4"}),
                "The market must use its own pack and rarity sources, deduplicate definitions and freeze the resulting IDs.");
            Check(frozen.Save=="run-1" && frozen.Seed=="seed" && frozen.Slots==3 && frozen.CardPrice==8 &&
                frozen.RelicPrice==8 && frozen.RefreshPrice==1 && rule.Buyback?.CardGold==20 && rule.Buyback.RelicGold==70,
                "Buyback registration changed the original market identity or quote.");
        }
        private static void MarketReceiptIdentity()
        {
            NetworkMembership Room(string id,long version,string host="host",string player="me")=>
                new NetworkMembership(id,version,host,player,new[]{host,player},false);
            var scope=new ScopeRef(ScopeKind.Adventure,"trip",1,OwnerRef.System);
            var next=new ScopeRef(ScopeKind.Adventure,"trip",2,OwnerRef.System);
            var ticket=new PersonalMarketService.MarketReceipt(new NetworkTicket("paid"),Room("one",1),scope,
                "save","profile","intent",TimeSpan.Zero,false,"paid",0);
            var current=Room("one",2);
            Check(ticket.Matches(current,scope,"save","profile","intent")&&
                !ticket.Matches(Room("two",2),scope,"save","profile","intent")&&
                !ticket.Matches(Room("one",2,"other"),scope,"save","profile","intent")&&
                !ticket.Matches(Room("one",2,player:"other"),scope,"save","profile","intent")&&
                !ticket.Matches(current,next,"save","profile","intent")&&
                !ticket.Matches(current,scope,"other","profile","intent")&&
                !ticket.Matches(current,scope,"save","other","intent")&&
                !ticket.Matches(current,scope,"save","profile","other"),
                "A market receipt escaped its original adventure, profile, parties or intent.");
            ticket.Observe("profile","other","Paid",0);ticket.Observe("profile","intent","AwaitingTruth",0);
            Check(!ticket.Observed,"Another purchase or an old status released the payment projection.");
            ticket.Observe("profile","intent","Delivered",0);
            Check(ticket.Observed,"An advanced payment projection did not end recovery.");
        }
        public static void Run(string root)
        {
            MarketReceiptIdentity();
            MarketSources();
            MissingSaleSources();
            ObservedMarketItem();
            MarketPageChecks.Run();
            var order=new MarketOrder{Save="adventure",Player="self",Profile="owner",Id="first"};
            foreach(string reason in new[]{"withdrawn","no-space","insufficient"})
            {
                order.Id=reason;
                var original=new MarketDecline(root,order);
                Check(original.Read()==""&&original.Keep(reason)==reason,"First refusal was not durable.");
                var resumed=new MarketDecline(root,order);
                Check(resumed.Read()==reason&&resumed.Keep("insufficient")==reason,"Delayed projection changed the original refusal.");
                order.Id="another";
                Check(new MarketDecline(root,order).Read()=="","Another purchase inherited a refusal.");
            }
            FrozenRole(Path.Combine(root,"frozen-role"));
            Orders(Path.Combine(root,"orders"));Edits(Path.Combine(root,"edits"));RandomOrders(Path.Combine(root,"random"));
            Evidence(Path.Combine(root,"evidence"));FrozenFacts(Path.Combine(root,"facts"));Queued(Path.Combine(root,"queue"));
            IsolatedDamage(Path.Combine(root,"isolation"));NativeRecovery(Path.Combine(root,"native-recovery"));
            IsolatedProviders(Path.Combine(root,"providers"));StalePrompts(Path.Combine(root,"stale-prompts"));
            string extended=root;
            while(extended.Length<118)extended=Path.Combine(extended,"long-root");
            Evidence(Path.Combine(extended,"wal"));
            Console.WriteLine("shop assertions: materialized price, inventory, refresh, native prompts, protected edits, frozen options, crash evidence, durable continuations and long Unity Mono paths");
        }
        private static void MissingSaleSources()
        {
            var item=new Dictionary<string,string>{{"Id","card"}};
            var enchant=new Dictionary<string,string>{{"Id","enchant"}};
            var page=new Aura.Core.Presentation.MarketPage();
            var missing=new Aura.Core.Presentation.MarketPage.Lot{Location="已装备遗物"};
            var attached=new Aura.Core.Presentation.MarketPage.Lot{Name="原卡牌"};
            var ready=new Aura.Core.Presentation.MarketPage.Lot{Name="正常物品"};
            page.Backpack.Add(missing);
            Check(PersonalMarketService.BlockUnavailableSale(page,missing,MarketSale.SourceIssue(null,false,null),true)&&
                missing.Price?.Enabled==false&&missing.Unequip?.Enabled==false&&missing.Description.Length>0,
                "A missing item definition must leave the slot visible and block both sale and unequip.");
            page.Backpack.Add(attached);
            Check(PersonalMarketService.BlockUnavailableSale(page,attached,MarketSale.SourceIssue(item,true,null),false)&&
                attached.Price?.Enabled==false&&attached.Name=="原卡牌"&&attached.Description.Contains("附魔"),
                "An unresolved enchantment must block the quote without losing its parent card.");
            page.Backpack.Add(ready);
            Check(!PersonalMarketService.BlockUnavailableSale(page,ready,MarketSale.SourceIssue(item,false,null),false)&&
                !page.Busy&&ready.Price==null&&MarketSale.SourceIssue(item,true,enchant)==null&&
                MarketSale.SourceIssue(item,true,new Dictionary<string,string>())!=null&&
                MarketSale.SourceIssue(new Dictionary<string,string>(),false,null)!=null,
                "Missing rows must not block unrelated stock, or a quote after its definition returns.");
            var neighbor=page.Command("SellReady","出售");
            var controls=page.Publish().Children;
            Check(controls.Single(c=>c.Key==neighbor.Key).Enabled&&neighbor.Enabled&&controls.All(c=>!c.Key.StartsWith("SaleBlocked",StringComparison.Ordinal)||!c.Enabled)&&
                page.Backpack.SequenceEqual(new[]{missing,attached,ready})&&item.Count==1&&enchant.Count==1,
                "A missing definition changed the rest of the backpack or its active controls.");
        }
        private static void ObservedMarketItem()
        {
            var order=new MarketOrder{State="Observed",Kind="card",Instance="held",Definition="card",Source="frozen"};
            var vars=new Dictionary<string,string>{{"Id","card"},{"InstanceID","held"}};
            var absent=new Dictionary<string,string>();
            var data=new Dictionary<string,string>{{"Id","card"}};
            var terms=order.Terms();
            var savedRelic=new Dictionary<string,string>{{"Id","owned"}};
            Check(MarketShelf.HeldRelicId(null,savedRelic)=="owned" &&
                MarketShelf.HeldRelicId(absent,savedRelic)=="owned" &&
                MarketShelf.HeldRelicId(new Dictionary<string,string>{{"Id","current"}},savedRelic)=="current" &&
                MarketShelf.HeldRelicId(absent,null)=="" && MarketSale.SourceIssue(absent,false,null)!=null,
                "A restored relic must still exclude duplicates without making an unavailable relic sellable.");
            Check(order.MatchesInventory(true,vars,absent,ownershipOnly:true)&&
                order.MatchesInventory(true,vars,null,ownershipOnly:true)&&
                !order.MatchesInventory(true,vars,absent,ownershipOnly:false)&&
                !order.MatchesInventory(true,vars,null,ownershipOnly:false)&&
                MarketSale.SourceIssue(absent,false,null)!=null&&order.MatchesInventory(true,vars,data,ownershipOnly:false),
                "An observed purchase can be displayed from saved identity only. Delivery and sale require its active definition.");
            Check(!order.MatchesInventory(false,vars,absent,ownershipOnly:true)&&
                !order.MatchesInventory(true,new Dictionary<string,string>(vars){["InstanceID"]="other"},absent,ownershipOnly:true)&&
                !order.MatchesInventory(true,new Dictionary<string,string>(vars){["Id"]="other"},data,ownershipOnly:true)&&
                !order.MatchesInventory(true,vars,new Dictionary<string,string>{{"Id","other"}},ownershipOnly:true)&&
                !order.MatchesInventory(true,new Dictionary<string,string>{{"InstanceID","held"}},absent,ownershipOnly:true)&&
                order.Terms()==terms&&order.State=="Observed"&&absent.Count==0,
                "Missing or conflicting purchase identity must not certify ownership or change the original order.");
        }
        private static void RestoredSaleIdentity()
        {
            var vars=new Dictionary<string,string>{{"Id","projection"},{"InstanceID","physical"},{"Tag","Burnout"}};
            var row=new Dictionary<string,string>
            {
                ["Id"]="projection",
                ["InitScript"]=@"self.Vars:set_Item(""BaseScript"", ""CommonCardItem""); self.Vars:set_Item(""CanSelf"", ""True"");"
            };
            var sale=new MarketSale{Action="sell-card",Definition="projection",Physical="physical",
                ItemProof=MarketSale.Contents(vars),ItemDataProof=MarketSale.Contents(row)};
            var restored=new Dictionary<string,string>(vars) {["BaseScript"]="CommonCardItem",["CanSelf"]="True"};
            Check(sale.ItemContents(restored,row)==sale.ItemProof && restored.Count==5 && vars.Count==3,
                "Reopening the original sale lost its identity after native InitScript filled its own two keys.");
            Check(MarketSale.CardContents(restored,row)==MarketSale.CardContents(vars,row),
                "Previewing a warehouse card on just one peer changed the next quote.");
            var authorized=sale.Terms();
            var partial=new Dictionary<string,string>(vars) {["BaseScript"]="CommonCardItem"};
            Check(sale.ItemContents(partial,row)==sale.ItemProof&&sale.Terms()==authorized&&partial.Count==4,
                "A partially initialized card changed an authorized quote or the original variables.");
            restored["CanSelf"]="False";
            Check(sale.ItemContents(restored,row)!=sale.ItemProof,"A changed targeting rule was accepted as a default.");
            restored["CanSelf"]="True";
            restored["Tag"]="Eternal";
            Check(sale.ItemContents(restored,row)!=sale.ItemProof,"The loader hid a changed card tag.");
            restored["Tag"]="Burnout";
            row["InitScript"]+=@" self.Vars:set_Item(""NeedRemove"", ""True"");";
            restored["NeedRemove"]="True";
            Check(MarketSale.CardContents(restored,row)==sale.ItemProof&&MarketSale.CardContents(partial,row)==sale.ItemProof&&
                MarketSale.CardContents(vars,row)==sale.ItemProof&&sale.Terms()==authorized,
                "The three literal defaults must normalize consistently without rewriting the accepted quote.");
            const string prepare="CS.Aura.Core.Combat.Careers.CareerScriptBridge.Prepare(self);";
            row["InitScript"]+=prepare;
            Check(sale.ItemContents(restored,row)!=sale.ItemProof,"A replaced initialization table was accepted.");
            sale.ItemDataProof=MarketSale.Contents(row);
            Check(sale.ItemContents(restored,row)==sale.ItemProof,"Managed preparation hid a literal default.");
            restored["Usable"]="0";
            Check(sale.ItemContents(restored,row)!=sale.ItemProof,"A dynamic usability change was ignored.");
            restored.Remove("Usable");
            const string basic=@"self.Vars:set_Item(""BaseScript"", ""CommonCardItem"");";
            const string target=@"self.Vars:set_Item(""CanSelf"", ""True"");";
            var preview=new Dictionary<string,string>(vars) {["BaseScript"]="CommonCardItem"};
            var polymorph=new Dictionary<string,string>{{"InitScript",basic+prepare}};
            Check(MarketSale.CardContents(preview,polymorph)==sale.ItemProof,"Polymorph lost its quote after preparation.");
            polymorph["InitScript"]+=prepare;
            Check(MarketSale.CardContents(preview,polymorph)!=sale.ItemProof,"Two consecutive preparation hooks were accepted.");
            polymorph["InitScript"]=prepare+basic;
            Check(MarketSale.CardContents(preview,polymorph)!=sale.ItemProof,"A non-terminal preparation hook was accepted.");
            polymorph["InitScript"]=target+prepare;
            var missingBase=new Dictionary<string,string>(vars) {["CanSelf"]="True"};
            Check(MarketSale.CardContents(missingBase,polymorph)!=sale.ItemProof,"Preparation without a base script was accepted.");
            row["InitScript"]+=" self:Run();";
            sale.ItemDataProof=MarketSale.Contents(row);
            Check(sale.ItemContents(restored,row)!=sale.ItemProof,"An unverified script was treated as a literal initializer.");
        }

        private static void Orders(string root)
        {
            RestoredSaleIdentity();
            using var f=new ShopFixture(root);var facts=new List<string>();f.RegisterFacts(facts);
            Check(Take(f.Other.GetShops(f.Adventure)).Single().Id==f.Shop.Id,"Shop objects were not shared.");
            var first=f.Quote(ShopItemKind.Card);int wallet=f.Account.Money;
            Check(f.Quote(ShopItemKind.Card).Price==first.Price&&f.Native.Trades==0&&f.Native.Draws==0,"Read rolled or purchased.");
            Check(!f.Api.GetQuote(f.Shop,first.Entry!.Id,new OwnerRef(OwnerKind.Player,"foreign")).IsSuccess,"Quoted a foreign payer.");
            var physical=f.Native.Stock.First();f.Native.SetPrice(physical,57);
            var paid=Take(f.Api.Trade(first,"buy"));
            Check(paid.Status==ShopTradeStatus.Delivered&&paid.WalletBefore==wallet&&paid.WalletAfter==wallet-57&&paid.SeenPrice==40&&paid.ActualAmount==57&&
                paid.DeliveredInstances.Single()==physical.Instance,"Same-item repricing did not preserve seen and actual amounts.");
            Check(Take(f.Api.Trade(first,"buy")).Operation.Equals(paid.Operation)&&Take(f.Other.GetTradeReceipt(paid.Operation)).Status==paid.Status&&f.Native.Trades==1&&facts.SequenceEqual(new[]{"Delivered"}),"Double-click duplicated settlement/continuation.");
            var relic=f.Quote(ShopItemKind.Relic);
            Check(!f.Api.Trade(relic,"buy").IsSuccess,"Same intent with a different target was accepted.");
            f.Native.ConfirmStorage=true;wallet=f.Account.Money;
            var waiting=Take(f.Api.Trade(relic,"full-relic"));Check(waiting.Status==ShopTradeStatus.AwaitingConfirmation&&f.Account.Money==wallet,"Warehouse confirmation charged early.");
            f.Native.SetPrice(f.Native.Stock.Single(x=>x.Kind==ShopItemKind.Relic),87);f.Native.Warehouse!();f.Native.Warehouse!();
            var stored=Take(f.Api.GetTradeReceipt(waiting.Operation));
            Check(stored.Status==ShopTradeStatus.Delivered&&stored.SeenPrice==90&&stored.ActualAmount==87&&f.Account.Money==wallet-87,"Warehouse did not recheck/replay.");
            var sale=f.Quote(ShopItemKind.SellCard);wallet=f.Account.Money;f.Native.Eternal=true;
            Check(Take(f.Api.Trade(sale,"eternal")).Status==ShopTradeStatus.Rejected&&wallet==f.Account.Money,"Native eternal card was sold.");
            f.Native.Eternal=false;var sold=Take(f.Api.Trade(sale,"sell"));
            Check(sold.SeenPrice==20&&sold.ActualAmount==23&&f.Account.Money==wallet+23,"Native gain multiplier lost.");
            var ench=f.Quote(ShopItemKind.Enchantment);wallet=f.Account.Money;
            var select=Take(f.Api.Trade(ench,"enchant/cancel"));var late=f.Native.Selection;
            Check(select.Status==ShopTradeStatus.AwaitingTarget&&select.Options.Count==2&&wallet==f.Account.Money,"Opening enchant charged early.");
            f.Native.Cancel!();late!("owned/first");
            Check(Take(f.Api.GetTradeReceipt(select.Operation)).Status==ShopTradeStatus.Cancelled&&wallet==f.Account.Money&&f.Native.Enchants==0,"Closed selector modified a card.");
            var lost=Take(f.Api.Trade(ench,"enchant/moved"));
            var closed=f.Native.Selection!;
            f.Native.Targets.Remove("owned/first");closed("owned/first");
            var expired=Take(f.Api.GetTradeReceipt(lost.Operation));
            Check(expired.Status==ShopTradeStatus.Cancelled&&expired.ActualAmount==0&&f.Account.Money==wallet&&f.Native.Enchants==0,
                "Closing a stale enchantment selection charged the player or kept the order open.");
            var next=Take(f.Api.Trade(ench,"enchant/confirm"));
            closed("owned/second");
            Check(f.Native.Selection!=closed&&Take(f.Api.GetTradeReceipt(next.Operation)).Status==ShopTradeStatus.AwaitingTarget,
                "The closed selector blocked or confirmed its successor.");
            Check(!f.Api.ConfirmTrade(next.Operation,"foreign").IsSuccess,"A foreign enchant target was accepted.");
            f.Native.Selection!("owned/second");f.Native.Selection!("owned/second");
            var enchanted=Take(f.Api.GetTradeReceipt(next.Operation));Check(enchanted.TargetCard=="owned/second"&&enchanted.ActualAmount==62&&f.Native.Enchants==1&&wallet-62==f.Account.Money,"Enchantment did not commit once.");
            var refresh=Take(f.Api.GetRefreshQuote(f.Shop,f.A.LocalPlayer));var old=f.Quote(ShopItemKind.Blessing);wallet=f.Account.Money;
            var rotated=Take(f.Api.RefreshShop(refresh,"refresh"));
            Check(rotated.Status==ShopTradeStatus.Refreshed&&rotated.ActualAmount==20&&f.Native.Refreshes==1&&f.Account.Money==wallet-20,"Refresh did not settle.");
            Check(Take(f.Api.RefreshShop(refresh,"refresh")).Operation.Equals(rotated.Operation)&&f.Native.Refreshes==1,"Repeat refresh rerolled.");
            var stale=f.Api.Trade(old,"stale");Check(!stale.IsSuccess&&stale.Error.Code==CoreErrorCode.StaleRevision&&f.Account.Money==wallet-20,"Old position bought a replacement item.");
            Check(!f.Api.RefreshShop(refresh,"second/old").IsSuccess,"Stale refresh button accepted.");
            f.Native.FullCards=true;wallet=f.Account.Money;Check(f.Buy(ShopItemKind.Card,"fullcard").Status==ShopTradeStatus.Rejected&&f.Account.Money==wallet,"Card capacity charged.");
            f.Account.Money=1;Check(f.Buy(ShopItemKind.Relic,"poor").Status==ShopTradeStatus.Rejected&&f.Account.Money==1,"Insufficient funds changed wallet.");
            f.Account.Money=300;f.Native.RefreshLimit=1;
            Check(Take(f.Api.RefreshShop(Take(f.Api.GetRefreshQuote(f.Shop,f.A.LocalPlayer)),"limit")).Status==ShopTradeStatus.Rejected&&f.Account.Money==300,"Exhausted refresh charged.");
            f.Native.RefreshLimit=4;f.Native.PartialRefresh=true;
            var part=Take(f.Api.RefreshShop(Take(f.Api.GetRefreshQuote(f.Shop,f.A.LocalPlayer)),"partial"));
            Check(part.Status==ShopTradeStatus.NeedsReconciliation&&part.ActualAmount==30,"Partial native refresh was hidden.");
            f.Service.End(f.Native);Check(!f.Api.GetShopEntries(f.Shop).IsSuccess,"Closed shop still writable.");
        }
        private static void Edits(string root)
        {
            using var f=new ShopFixture(root);
            var hooks=f.Registry.Bind(f.A);
            int passes=0;
            var spec=new HookDeclaration("InsertOnShelf",f.Scopes.Root,"Stock","1");
            Result<ShopEdit> Insert(TransformContext<ShopShelf> ctx){passes++;return Result<ShopEdit>.Success(new ShopEdit(new ShopChange(ShopChangeKind.Insert,kind:ShopItemKind.Card,definitionId:"NewCard",price:12,index:0)));}
            var h=Take(hooks.RegisterHook(spec,ShopPoints.BeforeShelf,Insert));var duplicate=Take(hooks.RegisterHook(spec,ShopPoints.BeforeShelf,Insert));
            Check(h.Revision.Equals(duplicate.Revision),"Duplicate stock registration generated new revision.");
            f.Service.Discover(f.Native,true);
            var shelf=f.Shelf();Check(passes==1&&shelf.Entries[0].DefinitionId=="NewCard"&&shelf.Entries[0].Price==12,"BeforeShelf changed display only or duplicated.");
            Take(hooks.Unregister(h,h.Revision));
            var old=f.Quote(ShopItemKind.Card);var second=shelf.Entries[1];
            var tx=Take(f.Ops.BeginOperation(new OperationRequest(f.Adventure,"edit",f.A.LocalPlayer,"Shop.Test"))).Transaction!;
            Take(f.Api.SetShopEntries(tx,f.Shop,shelf.Revision,new ShopEdit(new ShopChange(ShopChangeKind.Replace,old.Entry!.Id,ShopItemKind.Blessing,"Replacement",37),
                new ShopChange(ShopChangeKind.SetPrice,second.Id,price:18))));
            Check(f.Shelf().Entries[0].Id==old.Entry.Id,"Shelf leaked uncommitted changes.");
            Take(f.Ops.Commit(tx));var fresh=f.Shelf();
            Check(fresh.Entries.Any(e=>e.DefinitionId=="Replacement"&&e.Price==37)&&fresh.Entries.Single(e=>e.Id==second.Id).Price==18&&
                !f.Api.Trade(old,"retired").IsSuccess,"Replacing targeted a position, or failed to retire old quote.");
            var staleTx=Take(f.Ops.BeginOperation(new OperationRequest(f.Adventure,"stale-edit",f.A.LocalPlayer,"Shop.Test"))).Transaction!;
            Check(!f.Api.SetShopEntries(staleTx,f.Shop,shelf.Revision,new ShopEdit(new ShopChange(ShopChangeKind.Remove,second.Id))).IsSuccess,"Stale authoring revision accepted.");
            Take(f.Ops.Cancel(staleTx,CancelReason.PrerequisiteLost));
            var abort=Take(f.Ops.BeginOperation(new OperationRequest(f.Adventure,"cancel-edit",f.A.LocalPlayer,"Shop.Test"))).Transaction!;
            Take(f.Api.SetShopEntries(abort,f.Shop,fresh.Revision,new ShopEdit(new ShopChange(ShopChangeKind.Remove,second.Id))));
            Take(f.Ops.Cancel(abort,CancelReason.PrerequisiteLost));Check(f.Shelf().Entries.Any(e=>e.Id==second.Id),"Cancelled staging removed a stock item.");
            var mixed=Take(f.Ops.BeginOperation(new OperationRequest(f.Adventure,"mixed",f.A.LocalPlayer,"Shop.Test"))).Transaction!;
            var card=f.Quote(ShopItemKind.Card);Take(f.Api.Trade(mixed,card));int wallet=f.Account.Money;
            var memory=f.Operations.StageMemory(f.A,mixed,"Other",()=>Result<Unit>.Success(Unit.Value),()=>throw new Exception("Unexpected mixed side effect"));
            if(memory.IsSuccess)Check(!f.Ops.Commit(mixed).IsSuccess,"Mixed native and memory settlements were accepted.");
            else Take(f.Ops.Cancel(mixed,CancelReason.PrerequisiteLost));
            Check(wallet==f.Account.Money&&f.Shelf().Entries.Any(e=>e.Id==card.Entry!.Id),"Denied mixed settlement changed native state.");
            Take(f.Registry.Bind(f.B).RegisterHook(new HookDeclaration("Price",f.Scopes.Root,"Price","1"),ShopPoints.BeforeTrade,_=>Result<ShopTradeChange>.Success(new ShopTradeChange(9))));
            Take(hooks.RegisterHook(new HookDeclaration("Price",f.Scopes.Root,"Price","1"),ShopPoints.BeforeTrade,_=>Result<ShopTradeChange>.Success(new ShopTradeChange(7))));
            var priced=Take(f.Api.Trade(card,"ordered-price"));Check(priced.ActualAmount==9,"Provider-stable replacement price changed with registration order.");
        }
        private static void FrozenRole(string root)
        {
            var account=new ShopAccountFixture();OperationId id;
            using(var f=new ShopFixture(root,account))
            {
                var choices=f.Choices.Bind(f.A);
                var block=Take(choices.Request(new ChoiceRequest("hold",f.Adventure,"hold",new[]{new ChoiceOption("go","go")},canCancel:true),_=>Result<Unit>.Success(Unit.Value)));
                var queued=f.Buy(ShopItemKind.RandomBlessing,"freeze");id=queued.Operation;
                Check(Take(f.Api.GetPendingChoices(f.Adventure)).Single().Continuation==ShopContinuation.Reveal,"Unpaid order appeared as a paid choice.");
                f.Service.ChoiceRestriction=(_,_)=>"held";
                Take(choices.Cancel(block));f.Service.Tick();f.Service.RestorePurchasedChoices();
                Check(account.Purchases==0&&!choices.HasPendingInput,"Queued reveal charged a frozen player.");
                f.Service.ChoiceRestriction=(_,_)=>"";
                f.Service.RestorePurchasedChoices();
                Check(account.Purchases==1&&Take(f.Api.GetPendingChoices(f.Adventure)).Single().Continuation==ShopContinuation.Choose,"Unlock did not restore the same order.");
                f.Service.ChoiceRestriction=(_,_)=>"held";
                Check(!f.Api.ConfirmTrade(id,"left").IsSuccess&&account.Grants==0,"Open choice granted into a frozen role.");
                if(choices.HasPendingInput)Take(f.Api.CancelTrade(id));
            }
            using var next=new ShopFixture(root,account);
            next.Service.ChoiceRestriction=(_,_)=>"waiting for original player";
            next.Service.RestorePurchasedChoices();
            Check(!next.Choices.Bind(next.A).HasPendingInput&&!next.Api.ResumeChoice(next.Adventure,id).IsSuccess,"Recovery bypassed the freeze.");
            next.Service.ChoiceRestriction=(_,_)=>"";
            next.Service.RestorePurchasedChoices();
            Check(next.Choices.Bind(next.A).HasPendingInput,"A blocked recovery was marked complete.");
            var restored=next.Choices.Active!.Definition;
            Check(!restored.AllowInspection&&ShopBlessings.TryGet(restored,out var frozen)&&frozen.Length==2&&
                frozen[0].IllustratedCount==1&&frozen[0].Assets.Select(a=>a.Definition).SequenceEqual(new[]{"BlessA","BlessB"}),
                "Recovered native blessing columns rerolled, lost split or exposed the generic inspector.");
            Take(next.Api.ConfirmTrade(id,"left"));
            Check(account.Grants==2&&account.Purchases==1,"Recovery paid twice or lost the frozen grant.");
        }
        private static void Queued(string root)
        {
            using var f=new ShopFixture(root);
            var controls=f.Choices.Bind(f.A);
            var blocker=Take(controls.Request(new ChoiceRequest("block",f.Adventure,"block",new[]{new ChoiceOption("next","Next")},canCancel:true),_=>Result<Unit>.Success(Unit.Value)));
            int before=f.Account.Money;var q=f.Buy(ShopItemKind.RandomBlessing,"queue/cancel");
            Check(q.Status==ShopTradeStatus.AwaitingReveal&&q.Options.Count==0&&Take(f.Api.GetPendingChoices(f.Adventure)).Single().Options.Count==0&&
                f.Account.Money==before&&f.Account.Purchases==0,"Unpaid queued choices exposed candidate data or charged.");
            Take(f.Api.CancelTrade(q.Operation));Take(controls.Cancel(blocker));
            Check(!controls.HasPendingInput&&f.Account.Money==before&&Take(f.Api.GetTradeReceipt(q.Operation)).Status==ShopTradeStatus.Cancelled,"Cancelled unseen order charged or took input when promoted.");
            f.Native.EmptyPool=true;var empty=f.Buy(ShopItemKind.RandomBlessing,"empty");
            Check(empty.Status==ShopTradeStatus.Rejected&&f.Account.Purchases==0&&before==f.Account.Money&&!Take(f.Api.GetPendingChoices(f.Adventure)).Any(),"Empty candidates sold an entitlement.");
            f.Native.EmptyPool=false;
            var hold=Take(controls.Request(new ChoiceRequest("again",f.Adventure,"work",new[]{new ChoiceOption("go","go")}),_=>Result<Unit>.Success(Unit.Value)));
            var a=f.Buy(ShopItemKind.RandomBlessing,"queued/1");var b=f.Buy(ShopItemKind.RandomBlessing,"queued/2");
            Check(a.Options.Count==0&&b.Options.Count==0&&f.Account.Purchases==0,"Unseen orders billed early.");
            Take(controls.Cancel(hold));Check(f.Account.Purchases==1&&f.Account.Money==before-70,"Promotion purchased more than the first order.");
            Take(f.Api.CancelTrade(a.Operation));Check(f.Account.Purchases==2&&f.Account.Money==before-70-110&&Take(f.Api.GetTradeReceipt(b.Operation)).SeenPrice==70,"Second purchase bypassed the visible native price increase.");
            Take(f.Api.ResumeChoice(f.Adventure,a.Operation));
            Check(!f.Api.ConfirmTrade(a.Operation,"left").IsSuccess,"Queued input bypassed the currently active order.");
            Take(f.Api.ConfirmTrade(b.Operation,"right"));Take(f.Api.ConfirmTrade(a.Operation,"left"));
            Check(f.Account.Grants==3&&!Take(f.Api.GetPendingChoices(f.Adventure)).Any(),"Two independent queued entitlements did not settle.");
        }
        private static void RandomOrders(string root)
        {
            var account=new ShopAccountFixture();var facts=new List<string>();OperationId id,secondId;string[] options;
            using(var f=new ShopFixture(root,account))
            {
                f.RegisterFacts(facts);
                int before=account.Money;var quote=f.Quote(ShopItemKind.RandomBlessing);var bought=Take(f.Api.Trade(quote,"blind"));
                Check(bought.Status==ShopTradeStatus.ChoicePurchased&&bought.Options.Count==2&&account.Money==before-bought.ActualAmount&&account.Purchases==1,"First reveal did not sell the choice.");
                id=bought.Operation;options=bought.Options.SelectMany(o=>o.DefinitionIds).ToArray();
                Check(Take(f.Api.Trade(quote,"blind")).Operation.Equals(id)&&f.Native.Draws==1,"Retry redrew or paid twice.");
                Take(f.Api.CancelTrade(id));
                Check(Take(f.Api.GetPendingChoices(f.Adventure)).Single().Operation.Equals(id)&&account.Purchases==1,"Closing paid UI lost entitlement.");
                var another=f.Buy(ShopItemKind.RandomBlessing,"another");secondId=another.Operation;
                Check(another.Status==ShopTradeStatus.ChoicePurchased&&another.ActualAmount==110&&f.Native.Draws==2&&Take(f.Api.GetPendingChoices(f.Adventure)).Count==2,"Native random offer did not accept the independent second purchase.");
                Take(f.Api.CancelTrade(secondId));
                Check(facts.SequenceEqual(new[]{"ChoicePurchased","ChoicePurchased"}),"Purchase continuation count mismatch.");
            }
            using(var reopened=new ShopFixture(root,account))
            {
                reopened.RegisterFacts(facts);
                var before=account.Money;var same=Take(reopened.Api.ResumeChoice(reopened.Adventure,id));
                Check(same.Options.SelectMany(o=>o.DefinitionIds).SequenceEqual(options)&&account.Money==before&&account.Purchases==2&&reopened.Native.Draws==0,"Reopen rerolled or debited.");
                var delivered=Take(reopened.Api.ConfirmTrade(id,"left"));var repeated=Take(reopened.Other.ConfirmTrade(id,"left"));
                Check(delivered.Status==ShopTradeStatus.Delivered&&delivered.DeliveredInstances.Count==2&&repeated.DeliveredInstances.SequenceEqual(delivered.DeliveredInstances)&&account.Grants==2&&!reopened.Api.ConfirmTrade(id,"right").IsSuccess,"Claim was duplicated or changed.");
                Take(reopened.Api.ConfirmTrade(secondId,"right"));Check(account.Grants==3&&account.Money==before,"Second entitlement changed the wrong inventory or wallet.");
            }
            using(var again=new ShopFixture(root,account))
            {
                again.RegisterFacts(facts);again.Service.RestorePurchasedChoices();
                Take(again.Api.ConfirmTrade(id,"left"));Take(again.Api.ResumeChoice(again.Adventure,id));
                Check(facts.SequenceEqual(new[]{"ChoicePurchased","ChoicePurchased","Delivered","Delivered"})&&!Take(again.Api.GetPendingChoices(again.Adventure)).Any(),"A new scope reran an acknowledged third-party continuation.");
            }
            using var foreign=new ShopFixture(root,new ShopAccountFixture{Player="other"});
            Check(!foreign.Api.GetTradeReceipt(id).IsSuccess&&!foreign.Api.ConfirmTrade(id,"left").IsSuccess,"Different native payer claimed this order.");
        }
        private static void ExpectInterrupt(Action call)
        {
            try{call();}catch(IOException){return;}throw new InvalidOperationException("Expected injected interruption.");
        }
        private static void Evidence(string root)
        {
            var actor=new ShopAccountFixture();var stock=new ShopWindowFixture(actor);
            var journal=new ShopChoiceJournal(root,Console.WriteLine);
            var one=new OperationId("same-amount-on-other-item");
            journal.Prepare(actor,one,"row",1,70,70,stock.DrawBlessings);
            journal.AfterNativeWrite=point=>{if(point=="before-payment")throw new IOException("power loss before native payment");};
            ExpectInterrupt(()=>journal.Reveal(actor,one));actor.Charge(70);journal.AfterNativeWrite=null;
            bool conflicted=false;try{journal.Reveal(actor,one);}catch(InvalidDataException){conflicted=true;}
            Check(conflicted&&actor.Purchases==0&&actor.PaymentMarker(one.Value)==null,"Unrelated spending was attributed to a shop order.");
            var two=new OperationId("interrupted-paid-choice");
            var original=journal.Prepare(actor,two,"row",2,70,70,stock.DrawBlessings);
            journal.AfterNativeWrite=point=>{if(point=="payment")throw new IOException("power loss after native checkpoint");};
            ExpectInterrupt(()=>journal.Reveal(actor,two));int after=actor.Money;
            journal=new ShopChoiceJournal(root,Console.WriteLine);
            var charging=journal.Find(actor,two)!;
            Check(charging.Receipt(charging.Status).Continuation==ShopContinuation.ReconcilePayment,"Interrupted payment was offered for selection.");
            Check(journal.Reveal(actor,two).Phase=="Paid"&&actor.Money==after&&actor.Purchases==1,"Native payment was repeated after interruption.");
            journal.AfterNativeWrite=point=>{if(point=="grant")throw new IOException("power loss after one native grant");};
            ExpectInterrupt(()=>journal.Claim(actor,two,"left"));
            string consumed=original.Options[0].Assets[0].Instance;Check(actor.Assets.Remove(consumed),"No first grant to consume.");
            journal=new ShopChoiceJournal(root,Console.WriteLine);
            var delivering=journal.Find(actor,two)!;
            Check(delivering.Receipt(delivering.Status).Continuation==ShopContinuation.ResumeDelivery,"Interrupted delivery was offered for reselection.");
            var complete=journal.Claim(actor,two,"left");journal.Claim(actor,two,"left");
            Check(complete.Phase=="Delivered"&&actor.Grants==2&&!actor.Assets.Contains(consumed)&&actor.Money==after,"An already consumed grant was reissued.");
            string file=Directory.EnumerateFiles(Path.Combine(root,"Shop"),"*.json",SearchOption.AllDirectories).First(p=>(string)JObject.Parse(File.ReadAllText(p))["Operation"]! == two.Value);
            var text=JObject.Parse(File.ReadAllText(file));text["Identity"]="wrong";File.WriteAllText(file,text.ToString());
            string originalBytes=File.ReadAllText(file);bool held=false;try{journal.Find(actor,two);}catch(InvalidDataException){held=true;}
            Check(held&&File.ReadAllText(file)==originalBytes,"Corrupt order was applied or overwritten.");
        }
        private static void FrozenFacts(string root)
        {
            // A crash between an outside continuation and its acknowledgment must never rerun that continuation against a new adventure.
            var account=new ShopAccountFixture();var journal=new ShopChoiceJournal(root,Console.WriteLine);
            var operation=new OperationId("external-fact");journal.Prepare(account,operation,"Random",9,70,70,new ShopWindowFixture(account).DrawBlessings);
            var paid=journal.Reveal(account,operation);var fact=paid.Receipt(ShopTradeStatus.ChoicePurchased);
            Check(journal.BeginFact(account,fact,new OperationId("original-parent")),"Original fact did not reserve dispatch.");
            var log=new List<string>();using var reopened=new ShopFixture(root,account);reopened.RegisterFacts(log);
            reopened.Service.RestorePurchasedChoices();Check(log.Count==0,"Ambiguous interrupted callback was repeated.");
            Check(new ShopChoiceJournal(root,Console.WriteLine).Find(account,operation)!.Facts["ChoicePurchased"]=="Dispatching/original-parent","Original continuation identity was discarded.");
        }
        private static void IsolatedDamage(string root)
        {
            var account=new ShopAccountFixture();var diagnostics=new List<string>();
            var archive=new ShopChoiceJournal(root,diagnostics.Add);var source=new ShopWindowFixture(account);
            var invalid=new OperationId("cancelled");archive.Prepare(account,invalid,"row",2,70,70,source.DrawBlessings);
            archive.CancelUnrevealed(account,invalid);
            var file=Directory.EnumerateFiles(Path.Combine(root,"Shop"),"*.json",SearchOption.AllDirectories).Single();
            File.WriteAllText(file,"{\"Operation\":");
            var paid=new OperationId("valid-paid");archive.Prepare(account,paid,"row",3,70,70,source.DrawBlessings);archive.Reveal(account,paid);
            Check(archive.Pending(account).Single().Operation==paid.Value&&archive.Unpublished(account).Single().Operation.Equals(paid),"A damaged unrelated order hid the valid paid entitlement.");
            using var f=new ShopFixture(root,account);f.Service.RestorePurchasedChoices();
            Check(Take(f.Api.GetPendingChoices(f.Adventure)).Single().Operation.Equals(paid)&&Take(f.Api.ResumeChoice(f.Adventure,paid)).Status==ShopTradeStatus.ChoicePurchased,
                "Recovery stopped at an unrelated damaged file.");
            Check(!f.Api.GetTradeReceipt(invalid).IsSuccess&&File.ReadAllText(file)=="{\"Operation\":"&&diagnostics.Any(s=>s.Contains("choice-file-rejected")),
                "Damaged order was overwritten, accepted, or hidden from diagnostics.");
        }
        private static void NativeRecovery(string root)
        {
            var account=new ShopAccountFixture();OperationId original,interrupted;var actions=new List<string>();
            using(var first=new ShopFixture(root,account))
            {
                first.RegisterFacts(actions);original=first.Buy(ShopItemKind.Card,"card").Operation;
                first.Service.Settlements.AfterWrite=phase=>{if(phase=="native-checkpoint")throw new IOException("lost receipt acknowledgement");};
                var observed=first.Buy(ShopItemKind.Relic,"interrupted");interrupted=observed.Operation;
                Check(observed.Status==ShopTradeStatus.NeedsReconciliation&&account.Assets.Count==2,"Expected a physical receipt interruption after exactly one delivery.");
            }
            int wallet=account.Money;
            using(var next=new ShopFixture(root,account))
            {
                next.RegisterFacts(actions);next.Service.RestorePurchasedChoices();
                var first=Take(next.Other.GetTradeReceipt(original));var second=Take(next.Other.GetTradeReceipt(interrupted));
                Check(first.Status==ShopTradeStatus.Delivered&&second.Status==ShopTradeStatus.Delivered&&first.DeliveredInstances.Count==1&&
                    second.DeliveredInstances.Count==1&&account.Money==wallet&&actions.Count==2,"Confirmed native receipt could not be recovered or reran an acknowledged hook.");
                account.Markers.Remove(interrupted.Value+"/settlement");
                Check(Take(next.Api.GetTradeReceipt(interrupted)).Status==ShopTradeStatus.NeedsReconciliation&&account.Money==wallet,"Missing native proof reissued an item or fabricated success.");
            }
        }
        private static void IsolatedProviders(string root)
        {
            using var f=new ShopFixture(root);
            var a=f.Registry.Bind(f.A);var b=f.Registry.Bind(f.B);
            Take(a.RegisterHook(new HookDeclaration("PriceA",f.Scopes.Root,"Edit","1"),ShopPoints.BeforeShelf,c=>
                Result<ShopEdit>.Success(new ShopEdit(new ShopChange(ShopChangeKind.SetPrice,c.Snapshot.Entries[0].Id,price:99)))));
            var bad=Take(b.RegisterHook(new HookDeclaration("BadB",f.Scopes.Root,"Edit","1"),ShopPoints.BeforeShelf,c=>
                Result<ShopEdit>.Success(new ShopEdit(new ShopChange(ShopChangeKind.SetPrice,c.Snapshot.Entries[1].Id,price:3),
                    new ShopChange(ShopChangeKind.Insert,definitionId:"Missing")))));
            f.Service.Discover(f.Native,true);
            Check(f.Shelf().Entries[0].Price==99&&f.Shelf().Entries[1].Price==90,"Invalid second provider cancelled an independent price or leaked its own partial edits.");
            Take(b.Unregister(bad,bad.Revision));
            Take(b.RegisterHook(new HookDeclaration("Compete",f.Scopes.Root,"Edit","1"),ShopPoints.BeforeShelf,c=>
                Result<ShopEdit>.Success(new ShopEdit(new ShopChange(ShopChangeKind.SetPrice,c.Snapshot.Entries[0].Id,price:5)))));
            f.Native.Reset();f.Service.Discover(f.Native,true);
            Check(f.Shelf().Entries[0].Price==40,"Competing owners modified the same physical row.");
        }
        private static void StalePrompts(string root)
        {
            using var f=new ShopFixture(root);f.Native.ConfirmStorage=true;
            int observed=f.Account.Money;var quote=f.Quote(ShopItemKind.Relic);
            var wait=Take(f.Api.Trade(quote,"confirm-later"));var nativeConfirm=f.Native.Warehouse!;
            var refreshed=Take(f.Other.RefreshShop(Take(f.Other.GetRefreshQuote(f.Shop,f.A.LocalPlayer)),"another-provider"));
            Check(refreshed.ActualAmount==20&&wait.Status==ShopTradeStatus.AwaitingConfirmation,"Independent refresh did not settle.");
            nativeConfirm();var cancelled=Take(f.Api.GetTradeReceipt(wait.Operation));
            Check(cancelled.Status==ShopTradeStatus.Cancelled&&cancelled.ActualAmount==0&&cancelled.WalletBefore==observed&&
                cancelled.WalletAfter==observed-20&&f.Native.Trades==0,"Another transaction's refresh fee was attributed to the cancelled warehouse prompt.");
            var controls=f.Choices.Bind(f.A);
            var blocker=Take(controls.Request(new ChoiceRequest("other",f.Adventure,"other",new[]{new ChoiceOption("go","go")}),_=>Result<Unit>.Success(Unit.Value)));
            var enchant=f.Buy(ShopItemKind.Enchantment,"queued-native");
            Check(f.Native.Selection==null&&!f.Api.ConfirmTrade(enchant.Operation,"owned/first").IsSuccess,"Native card selector overlaid another Core interaction.");
            Take(controls.Cancel(blocker));f.Service.Tick();
            Check(f.Native.Selection!=null,"Native prompt did not receive input after the prior choice closed.");
            f.Service.End(f.Native);
            Check(Take(f.Api.GetTradeReceipt(enchant.Operation)).Status==ShopTradeStatus.Cancelled,"Closing a native window left a payable stale selector.");
        }
    }
}
