using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Shop;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.Registration;
using Aura.Core.Shop;
using Aura.Core.State.Transactions;

namespace Aura.Economy.Tests
{
    internal sealed class ShopAccountFixture : IShopAccount
    {
        public string Player {get;set;}="buyer";
        public string Adventure {get;set;}="save-a@2026-10-01";
        public int Money {get;set;}=1500;
        public int Purchases {get;set;}
        public bool CanCheckpoint {get;set;}=true;
        internal readonly Dictionary<string,string> Markers=new Dictionary<string,string>();
        internal readonly HashSet<string> Assets=new HashSet<string>();
        internal int Charges,Grants,Checkpoints;
        public string? PaymentMarker(string key)=>Markers.TryGetValue(key,out string value)?value:null;
        public void SetPaymentMarker(string key,string stage)=>Markers[key]=stage;
        public void Charge(int amount){Money-=amount;Charges++;}
        public void CountPurchase()=>Purchases++;
        public bool Owns(ShopAsset asset)=>Assets.Contains(asset.Instance);
        public void Grant(ShopAsset asset){if(!Assets.Add(asset.Instance))throw new Exception("Duplicate native grant.");Grants++;}
        public void Checkpoint(){Checkpoints++;}
    }
    internal sealed class ShopWindowFixture : IShopWindow
    {
        internal readonly ShopAccountFixture Buyer;
        public string Name=>"OrdinaryStore";
        public bool Active{get;set;}=true;
        public IShopAccount Account=>Buyer;
        public int Refreshes{get;private set;}
        public int RefreshLimit{get;set;}=2;
        public int RefreshCost=>20+Refreshes*10;
        internal bool FullCards,ConfirmStorage,Eternal,EmptyPool,PartialRefresh;
        internal int Draws,Trades,Edits,Enchants,Repaints;
        internal Action<string>? Selection;
        internal Action? Cancel,Warehouse;
        internal readonly List<ShopLine> Stock=new List<ShopLine>();
        internal readonly List<string> Targets=new List<string>{"owned/first","owned/second"};
        private int sequence;
        internal ShopWindowFixture(ShopAccountFixture buyer){Buyer=buyer;Reset();}
        private ShopLine New(string key,string name,ShopItemKind kind,int cost)=>new ShopLine(key,name,"native/"+ ++sequence,name,kind,cost,new object());
        internal void Reset()
        {
            Stock.Clear();
            Stock.Add(New("slot/0","ShopCard",ShopItemKind.Card,40));Stock.Add(New("slot/1","ShopRelic",ShopItemKind.Relic,90));
            Stock.Add(New("slot/2","ShopBless",ShopItemKind.Blessing,22));Stock.Add(New("slot/3","ShopEnchant",ShopItemKind.Enchantment,62));
            Stock.Add(New("slot/4","BlindChoice",ShopItemKind.RandomBlessing,70));Stock.Add(New("slot/5","OwnedCard",ShopItemKind.SellCard,20));
        }
        internal void SetPrice(ShopLine line,int price)
        {int i=Stock.FindIndex(x=>x.Key==line.Key);Stock[i]=new ShopLine(line.Key,line.Definition,line.Instance,line.Title,line.Kind,price,line.Subject);}
        public IReadOnlyList<ShopLine> Lines()=>Stock.ToArray();
        public Result<Unit> CheckChanges(IReadOnlyList<ShelfChange> changes)=>changes.Any(c=>c.Change.DefinitionId=="Missing")
            ?Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Unresolved definition."):Result<Unit>.Success(Unit.Value);
        public void ApplyChanges(IReadOnlyList<ShelfChange> changes)
        {
            Edits++;
            foreach(var change in changes)
            {
                var spec=change.Change;var line=change.Target;
                int index=spec.Index>=0?Math.Min(spec.Index,Stock.Count):line==null?Stock.Count:Stock.IndexOf(line);
                switch(spec.Change)
                {
                    case ShopChangeKind.SetPrice:SetPrice(line!,spec.Price!.Value);break;
                    case ShopChangeKind.Remove:Stock.Remove(line!);break;
                    case ShopChangeKind.Replace:Stock.Remove(line!);goto case ShopChangeKind.Insert;
                    case ShopChangeKind.Insert:Stock.Insert(index,New("added/"+ ++sequence,spec.DefinitionId,spec.Kind,spec.Price??15));break;
                    case ShopChangeKind.Move:Stock.Remove(line!);Stock.Insert(Math.Min(index,Stock.Count),line!);break;
                }
            }
        }
        public bool NeedsRelicConfirmation(ShopLine line)=>ConfirmStorage;
        public void AskRelic(Action confirm,Action cancel){Warehouse=confirm;Cancel=cancel;ConfirmStorage=false;}
        public NativeTrade Trade(ShopLine line,int price)
        {
            Trades++;
            if(line.Kind==ShopItemKind.Card&&FullCards||line.Kind==ShopItemKind.SellCard&&Eternal)
                return new NativeTrade(false,"Native card capacity / eternal restriction.");
            Stock.RemoveAll(l=>l.Key==line.Key);
            if(line.Kind==ShopItemKind.SellCard)Buyer.Money+=price+3;
            else{Buyer.Charge(price);Buyer.Assets.Add(line.Instance);}
            return new NativeTrade(true,"",line.Instance);
        }
        public IReadOnlyList<ShopOption> EnchantTargets(ShopLine line)=>Targets.Select(t=>new ShopOption(t,t,new[]{"Card"})).ToArray();
        public void AskEnchantment(ShopLine line,Action<string> select,Action cancel){Selection=select;Cancel=cancel;}
        public void DismissPrompt(){}
        public NativeTrade Enchant(ShopLine line,string target,int price)
        {if(!Targets.Remove(target))return new NativeTrade(false,"Target lost.");Buyer.Charge(price);Stock.RemoveAll(l=>l.Key==line.Key);Enchants++;return new NativeTrade(true,"",line.Instance);}
        public void Refresh(){Buyer.Charge(RefreshCost);if(!PartialRefresh){Refreshes++;Reset();}}
        public ShopBundle[] DrawBlessings()
        {
            Draws++;
            if(EmptyPool)return new[]{new ShopBundle{Id="Empty",Title="Empty"}};
            ShopAsset Asset(string n)=>new ShopAsset{Definition="Bless"+n,Instance="issued/"+Draws+"/"+n};
            return new[]{new ShopBundle{Id="left",Title="Left",IllustratedCount=1,Assets=new[]{Asset("A"),Asset("B")}},
                new ShopBundle{Id="right",Title="Right",Assets=new[]{Asset("C")}}};
        }
        public void RepaintRandom(){Repaints++;var row=Stock.Single(l=>l.Kind==ShopItemKind.RandomBlessing);SetPrice(row,70+Buyer.Purchases*40);}
    }
    internal sealed class ShopFixture : IDisposable
    {
        internal readonly ShopAccountFixture Account;
        internal readonly ShopWindowFixture Native;
        internal readonly ScopeCatalog Scopes;
        internal readonly ScopeRef Adventure;
        internal readonly SessionAccess A,B;
        internal readonly OperationCoordinator Operations;
        internal readonly RegistrationRegistry Registry;
        internal readonly ShopService Service;
        internal readonly IOperationApi Ops;
        internal readonly ChoiceRouter Choices;
        internal readonly IShopApi Api,Other;
        internal readonly ShopRef Shop;
        internal ShopFixture(string root,ShopAccountFixture? account=null)
        {
            Account=account??new ShopAccountFixture();Native=new ShopWindowFixture(Account);
            Scopes=new ScopeCatalog(Guid.NewGuid().ToString("N"),1,Console.WriteLine){LocalPlayer=new OwnerRef(OwnerKind.Player,Account.Player)};
            Adventure=Scopes.Open(ScopeKind.Adventure,Scopes.Root,OwnerRef.System,"adventure");
            A=new SessionAccess(Scopes,"AtlasA","Shop",Console.WriteLine);B=new SessionAccess(Scopes,"AtlasB","Shop",Console.WriteLine);
            Operations=new OperationCoordinator(root,Console.WriteLine);Ops=Operations.Bind(A);Choices=new ChoiceRouter(Scopes,Console.WriteLine);
            Registry=new RegistrationRegistry(Scopes.Contains,Console.WriteLine,ShopPoints.BeforeShelf,ShopPoints.BeforeTrade,ShopPoints.AfterTrade);
            Service=new ShopService(Scopes,Operations,Registry,Choices,root,Console.WriteLine){ActiveAccount=()=>Account};
            Api=Service.Bind(A);Other=Service.Bind(B);
            Shop=Service.Discover(Native,true)??throw new InvalidOperationException("Shop did not open.");
        }
        internal ShopShelf Shelf()=>ShopContractChecks.Take(Api.GetShopEntries(Shop));
        internal ShopQuote Quote(ShopItemKind kind)=>ShopContractChecks.Take(Api.GetQuote(Shop,Shelf().Entries.First(e=>e.Kind==kind).Id,A.LocalPlayer));
        internal ShopReceipt Buy(ShopItemKind kind,string intent)=>ShopContractChecks.Take(Api.Trade(Quote(kind),intent));
        internal void RegisterFacts(List<string> actions)
        {
            var hooks=Registry.Bind(B);
            ShopContractChecks.Take(hooks.RegisterHandler(new HandlerSpec<string>("Observe",Scopes.Root,"1"),ctx=>{
                var staged=Operations.StageMemory(B,ctx.Staging,"ShopTest/Counter",()=>Result<Unit>.Success(Unit.Value),()=>actions.Add(ctx.Args));
                return staged.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(staged.Error);
            }));
            ShopContractChecks.Take(hooks.RegisterHook(new HookDeclaration("ObserveShop",Scopes.Root,"ObserveShop","1"),ShopPoints.AfterTrade,
                ctx=>Result<StepPlan>.Success(new StepPlan(PlannedStep.Create("Count",new HandlerRef("Observe","1"),ctx.Fact.Status.ToString())))));
        }
        public void Dispose(){Service.Close();Scopes.Close(Adventure);A.Close();B.Close();}
    }
}
